using System.Diagnostics;

using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.Search;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// The storage account view: every container of the Azure storage account, blobs classified as mapped (reachable through a
/// registered storage path, so already in the Files tree) or unmapped. Reads, downloads and deletes only unmapped blobs; mapped
/// ones belong to the Files tab. Same lists, limits, kill switch and audit events as the Files tab. The caller checks the
/// Browse storage account and View permissions. Never creates a container. Errors are fixed messages, never exception text.
/// </summary>
public interface IStorageAccountService
{
    /// <summary>
    /// True when an account is configured. No network call.
    /// </summary>
    public bool IsConfigured { get; }

    public Task<StorageAccountResult> GetAccount(CancellationToken cancellationToken);

    /// <summary>
    /// Scans <paramref name="container"/> below <paramref name="prefix"/>, one SDK page at a time, until the search limits
    /// (<c>MaxEntriesScanned</c>, <c>TimeoutSeconds</c>) or the end. <paramref name="token"/> continues an earlier scan.
    /// </summary>
    public Task<StorageScanResult> Scan(string? container, string? prefix, string? token, CancellationToken cancellationToken);

    public Task<StorageBlobDetailsResult> GetDetails(string? container, string? name, CancellationToken cancellationToken);

    public Task<FileContentResult> ReadContent(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken);

    public Task<FileDownloadCheckResult> CheckDownload(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken);

    public Task<FileDownloadOpenResult> OpenDownload(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken);

    public Task<FileDeleteResult> DeleteBlob(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken);
}

public sealed class StorageAccountService(
    IStorageAccountClientFactory clientFactory,
    IStorageAccountMappingProvider mappingProvider,
    IFileContentAuditor auditor,
    IOptionsMonitor<FileExplorerOptions> options,
    ILogger<StorageAccountService> logger) : IStorageAccountService
{
    /// <summary>
    /// Containers listed at most (the rest are cut off and flagged).
    /// </summary>
    public const int MAX_CONTAINERS = 1_000;

    /// <summary>
    /// Folder groups returned per scan; the rest are counted in <see cref="StorageScanResult.MoreGroups"/>.
    /// </summary>
    public const int MAX_GROUPS = 1_000;

    /// <summary>
    /// SDK page size hint (the service's own maximum).
    /// </summary>
    public const int SDK_PAGE_SIZE = 5_000;

    private readonly IStorageAccountClientFactory clientFactory = clientFactory;
    private readonly IStorageAccountMappingProvider mappingProvider = mappingProvider;
    private readonly IFileContentAuditor auditor = auditor;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;
    private readonly ILogger<StorageAccountService> logger = logger;

    public bool IsConfigured => clientFactory.IsConfigured;

    public async Task<StorageAccountResult> GetAccount(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        if (clientFactory.GetClient() is not { } client)
        {
            return new(false, null, [], false, [], [], stopwatch.ElapsedMilliseconds, null);
        }

        var limits = FileSearchLimitsSnapshot.From(options.CurrentValue.Search);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        try
        {
            var resolved = await mappingProvider.GetMappings(client, timeout.Token);
            var mappings = resolved.Mappings;
            var classifier = new BlobMappingClassifier(mappings);
            var containers = new List<StorageContainerDto>();
            bool truncated = false;
            await foreach (var item in client.GetBlobContainersAsync(BlobContainerTraits.None, BlobContainerStates.None, null, timeout.Token))
            {
                if (containers.Count >= MAX_CONTAINERS)
                {
                    truncated = true;
                    break;
                }

                containers.Add(new(item.Name, true, item.Properties.LastModified.UtcDateTime, RegisteredPaths(classifier, item.Name)));
            }

            // A container a mapping uses but nobody wrote to yet: listed so the mapping is not silently missing.
            if (!truncated)
            {
                var missing = mappings.Select(m => m.Container).OfType<string>().Distinct(StringComparer.Ordinal)
                    .Where(name => !containers.Any(c => c.Name == name)).ToList();
                foreach (string name in missing)
                {
                    containers.Add(new(name, false, null, RegisteredPaths(classifier, name)));
                }
            }

            return new(true, clientFactory.AccountName, [.. containers.OrderBy(c => c.Name, StringComparer.Ordinal)], truncated,
                [.. mappings.Select(m => new StorageMappingDto(m.RegisteredPath, m.PathType, m.Container, m.Prefix))],
                resolved.Unresolved, stopwatch.ElapsedMilliseconds, null);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not read the storage account");
            return new(true, clientFactory.AccountName, [], false, [], [], stopwatch.ElapsedMilliseconds, FileExplorerError.StorageUnavailable);
        }
    }

    public async Task<StorageScanResult> Scan(string? container, string? prefix, string? token, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        prefix ??= "";
        StorageScanResult Fail(FileExplorerError error) =>
            new(container ?? "", prefix, false, 0, 0, 0, 0, 0, 0, [], 0, [], 0, null, null, stopwatch.ElapsedMilliseconds, error);

        if (clientFactory.GetClient() is not { } client)
        {
            return Fail(FileExplorerError.NoStorageAccount);
        }

        if (!StorageBlobAddress.IsValidContainer(container) || !StorageBlobAddress.IsValidPrefix(prefix)
            || token?.Length > StorageBlobAddress.MAX_CONTINUATION_LENGTH)
        {
            return Fail(FileExplorerError.From(PathErrorCode.InvalidPath));
        }

        var limits = FileSearchLimitsSnapshot.From(options.CurrentValue.Search);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);

        var lists = CreateLists();
        var groups = new SortedDictionary<string, GroupTotals>(StringComparer.Ordinal);
        var blobs = new List<StorageBlobDto>();
        int scanned = 0, hidden = 0, mappedCount = 0, unmappedCount = 0, moreBlobs = 0, moreGroups = 0;
        long mappedBytes = 0, unmappedBytes = 0;
        string? next = string.IsNullOrEmpty(token) ? null : token;
        string? stoppedBy = null;
        bool used = false;

        try
        {
            var classifier = new BlobMappingClassifier((await mappingProvider.GetMappings(client, timeout.Token)).Mappings);
            used = classifier.IsContainerUsed(container!);
            var containerClient = client.GetBlobContainerClient(container);
            while (true)
            {
                int remaining = limits.MaxEntriesScanned - scanned;
                if (remaining <= 0)
                {
                    stoppedBy = ScanStopReasons.MAX_ENTRIES;
                    break;
                }

                // One SDK page per request, continued with its continuation token, so a stop leaves a token the user can continue from.
                Page<BlobItem>? page;
                await using (var pages = containerClient
                    .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix.Length == 0 ? null : prefix, timeout.Token)
                    .AsPages(next, Math.Min(SDK_PAGE_SIZE, remaining))
                    .GetAsyncEnumerator(CancellationToken.None)) // GetBlobsAsync already has the token
                {
                    page = await pages.MoveNextAsync() ? pages.Current : null;
                }

                if (page is null)
                {
                    next = null;
                    break;
                }

                foreach (var item in page.Values)
                {
                    scanned++;
                    if (lists.IsHidden(container!, item.Name))
                    {
                        hidden++;
                        continue;
                    }

                    long size = item.Properties.ContentLength ?? 0;
                    var classification = classifier.Classify(container!, item.Name);
                    if (classification.IsMapped)
                    {
                        mappedCount++;
                        mappedBytes += size;
                    }
                    else
                    {
                        unmappedCount++;
                        unmappedBytes += size;
                    }

                    string rest = item.Name.StartsWith(prefix, StringComparison.Ordinal) ? item.Name[prefix.Length..] : item.Name;
                    int slash = rest.IndexOf('/');
                    if (slash >= 0)
                    {
                        string group = rest[..slash];
                        if (!groups.TryGetValue(group, out var totals))
                        {
                            if (groups.Count >= MAX_GROUPS)
                            {
                                moreGroups++;
                                continue;
                            }

                            totals = new GroupTotals();
                            groups[group] = totals;
                        }

                        totals.Add(classification.IsMapped, size);
                    }
                    else if (!classification.IsMapped)
                    {
                        if (blobs.Count < limits.PageSize)
                        {
                            blobs.Add(new(item.Name, item.Properties.ContentLength, item.Properties.LastModified?.UtcDateTime,
                                classification.Reason, classification.Mapping?.RegisteredPath));
                        }
                        else
                        {
                            moreBlobs++;
                        }
                    }
                }

                next = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
                if (next is null)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Timeout: totals cover the pages read so far; `next` is the page that was being fetched.
            stoppedBy = ScanStopReasons.TIMEOUT;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return Fail(FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not scan container {Container}", container);
            return Fail(FileExplorerError.StorageUnavailable);
        }

        return new(container!, prefix, used, scanned, hidden, mappedCount, mappedBytes, unmappedCount, unmappedBytes,
            [.. groups.Select(g => new StoragePrefixGroupDto(g.Key, prefix + g.Key + "/", g.Value.UnmappedCount, g.Value.UnmappedBytes,
                g.Value.MappedCount, g.Value.MappedBytes))],
            moreGroups, blobs, moreBlobs, stoppedBy, stoppedBy is null ? null : next, stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<StorageBlobDetailsResult> GetDetails(string? container, string? name, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var (target, error) = await Resolve(container, name, cancellationToken);
        if (target is null)
        {
            return new(null, stopwatch.ElapsedMilliseconds, error);
        }

        var p = target.Properties;
        return new(new StorageBlobDetailsDto(
            target.Container,
            target.Name,
            StorageBlobAddress.FileName(target.Name),
            p.ContentLength,
            NullIfEmpty(p.ContentType),
            p.CreatedOn == default ? null : p.CreatedOn.UtcDateTime,
            p.LastModified == default ? null : p.LastModified.UtcDateTime,
            NullIfEmpty(p.AccessTier),
            p.BlobType.ToString(),
            target.Classification.Reason,
            target.Classification.Mapping?.RegisteredPath,
            FileContentKinds.Classify(StorageBlobAddress.FileName(target.Name)),
            target.SensitiveBy,
            target.DeleteDisabledBy), stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<FileContentResult> ReadContent(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var (target, error) = await Resolve(container, name, cancellationToken);
        if (target is null)
        {
            return new(null, stopwatch.ElapsedMilliseconds, error);
        }

        // Before reading the blob: a sensitive blob is opened only for users with the sensitive permission.
        bool sensitive = target.SensitiveBy is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.Sensitive);
        }

        string fileName = StorageBlobAddress.FileName(target.Name);
        string kind = FileContentKinds.Classify(fileName);
        if (kind == FileContentKinds.NONE)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.NoViewer);
        }

        var limits = FileContentLimitsSnapshot.From(options.CurrentValue.Content);
        long size = target.Properties.ContentLength;
        if (kind == FileContentKinds.IMAGE && size > limits.MaxImageBytes)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.TooLarge);
        }

        FileContentDto? content;
        try
        {
            await using var stream = await OpenRead(target, cancellationToken);
            content = await Task.Run(() =>
            {
                if (kind == FileContentKinds.IMAGE)
                {
                    byte[] bytes = FileContentReader.ReadBounded(stream, limits.MaxImageBytes, out bool exceeded);
                    return exceeded
                        ? null
                        : new FileContentDto(StorageBlobAddress.ROOT_ID, target.Name, fileName, kind, size, bytes.Length, false, null,
                            null, null, null, FileContentKinds.ImageMediaTypes[Path.GetExtension(fileName)], Convert.ToBase64String(bytes));
                }

                var text = FileContentReader.ReadText(stream, limits);
                return text.IsBinary
                    ? new FileContentDto(StorageBlobAddress.ROOT_ID, target.Name, fileName, "binary", size, 0, false, null, null, null, null, null, null)
                    : new FileContentDto(StorageBlobAddress.ROOT_ID, target.Name, fileName, kind, size, text.BytesRead,
                        text.TruncatedBy is not null, text.TruncatedBy, text.Text, text.LineCount, text.Encoding, null, null);
            }, cancellationToken);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            return new(null, stopwatch.ElapsedMilliseconds, ReadFailure(ex, target));
        }

        if (content is null)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.TooLarge);
        }

        if (content.Kind == "binary")
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.Binary);
        }

        if (sensitive)
        {
            await auditor.Record(new FileContentView
            {
                Action = FileContentAccessActions.VIEW,
                Sensitive = true,
                UserID = user.UserID,
                UserName = user.UserName,
                RootId = StorageBlobAddress.ROOT_ID,
                Container = target.Container,
                Path = target.Name,
                ViewedUtc = DateTime.UtcNow,
                Kind = content.Kind,
                BytesReturned = content.BytesReturned,
                Truncated = content.Truncated,
            });
        }

        return new(content, stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<FileDownloadCheckResult> CheckDownload(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var (file, _, error) = await CheckDownloadTarget(container, name, user, cancellationToken);
        return new(file, error);
    }

    public async Task<FileDownloadOpenResult> OpenDownload(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        long maxBytes = FileExplorerService.ClampDownloadBytes(options.CurrentValue.Download?.MaxBytes);
        var (file, target, error) = await CheckDownloadTarget(container, name, user, cancellationToken);
        if (file is null || target is null)
        {
            return new(null, null, maxBytes, error);
        }

        Stream stream;
        try
        {
            stream = await OpenRead(target, cancellationToken);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            return new(null, null, maxBytes, ReadFailure(ex, target));
        }

        // Every download is audited, before the first byte is sent.
        await auditor.Record(new FileContentView
        {
            Action = FileContentAccessActions.DOWNLOAD,
            Sensitive = file.Sensitive,
            UserID = user.UserID,
            UserName = user.UserName,
            RootId = StorageBlobAddress.ROOT_ID,
            Container = target.Container,
            Path = target.Name,
            ViewedUtc = DateTime.UtcNow,
            Kind = "file",
            BytesReturned = file.Size ?? 0,
            Truncated = false,
        });

        return new(file, stream, maxBytes, null);
    }

    public async Task<FileDeleteResult> DeleteBlob(string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        FileDeleteResult Fail(FileExplorerError error)
        {
            logger.LogWarning("File Explorer refused a blob delete by user {UserID} ({UserName}) of {Container}/{Name}: {Code}",
                user.UserID, user.UserName, container, name, error.Code);
            return new(StorageBlobAddress.ROOT_ID, name ?? "", false, stopwatch.ElapsedMilliseconds, error);
        }

        if (!options.CurrentValue.Delete.Enabled)
        {
            return Fail(FileExplorerError.DeleteTurnedOff);
        }

        if (!user.CanDelete)
        {
            return Fail(FileExplorerError.DeleteNotPermitted);
        }

        var (target, error) = await Resolve(container, name, cancellationToken);
        if (target is null)
        {
            return Fail(error!);
        }

        // A registered path that could not be resolved may serve this blob: fail closed, never delete a possibly mapped blob.
        if (!target.MappingsComplete)
        {
            return Fail(FileExplorerError.MappingsUnresolved);
        }

        // The delete-disabled list blocks everyone, before any permission-dependent rule.
        if (target.DeleteDisabledBy is { } disabledBy)
        {
            return Fail(FileExplorerError.DeleteDisabled(disabledBy));
        }

        bool sensitive = target.SensitiveBy is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            return Fail(FileExplorerError.DeleteSensitive);
        }

        try
        {
            // Only the blob that passed the checks (ETag); snapshots are not deleted, so a blob with snapshots fails (409).
            _ = await target.Client.DeleteAsync(DeleteSnapshotsOption.None,
                new BlobRequestConditions { IfMatch = target.Properties.ETag }, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return Fail(FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            return Fail(FileExplorerError.BlobChanged);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not delete blob {Container}/{Name}", target.Container, target.Name);
            return Fail(FileExplorerError.DeleteFailed);
        }

        await auditor.RecordDelete(new FileDeletion
        {
            UserID = user.UserID,
            UserName = user.UserName,
            RootId = StorageBlobAddress.ROOT_ID,
            Container = target.Container,
            Path = target.Name,
            DeletedUtc = DateTime.UtcNow,
            Size = target.Properties.ContentLength,
            Sensitive = sensitive,
        });

        return new(StorageBlobAddress.ROOT_ID, target.Name, true, stopwatch.ElapsedMilliseconds, null);
    }

    private async Task<(FileDownloadInfo? File, BlobTarget? Target, FileExplorerError? Error)> CheckDownloadTarget(
        string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var (target, error) = await Resolve(container, name, cancellationToken);
        if (target is null)
        {
            return (null, null, error);
        }

        bool sensitive = target.SensitiveBy is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            logger.LogWarning("File Explorer refused a sensitive blob download by user {UserID} ({UserName}) of {Container}/{Name}",
                user.UserID, user.UserName, target.Container, target.Name);
            return (null, null, FileExplorerError.SensitiveDownload);
        }

        if (target.Properties.ContentLength > FileExplorerService.ClampDownloadBytes(options.CurrentValue.Download?.MaxBytes))
        {
            return (null, null, FileExplorerError.TooLargeToDownload);
        }

        return (new FileDownloadInfo(StorageBlobAddress.ROOT_ID, target.Name, StorageBlobAddress.FileName(target.Name),
            target.Properties.ContentLength, sensitive), target, null);
    }

    /// <summary>
    /// The one gate for single-blob commands: account, address rules, hidden list (reported as not found), mapped blobs (refused:
    /// they belong to the Files tab), then the blob's properties (it must exist). Sensitive and delete-disabled matches are returned
    /// for the caller to apply.
    /// </summary>
    private async Task<(BlobTarget? Target, FileExplorerError? Error)> Resolve(string? container, string? name, CancellationToken cancellationToken)
    {
        if (clientFactory.GetClient() is not { } client)
        {
            return (null, FileExplorerError.NoStorageAccount);
        }

        if (!StorageBlobAddress.IsValidContainer(container) || !StorageBlobAddress.IsValidBlobName(name))
        {
            return (null, FileExplorerError.From(PathErrorCode.InvalidPath));
        }

        var lists = CreateLists();
        if (lists.IsHidden(container!, name!))
        {
            return (null, FileExplorerError.From(PathErrorCode.NotFound));
        }

        try
        {
            var mappings = await mappingProvider.GetMappings(client, cancellationToken);
            var classifier = new BlobMappingClassifier(mappings.Mappings);
            var classification = classifier.Classify(container!, name!);
            if (classification.IsMapped)
            {
                return (null, FileExplorerError.MappedBlob);
            }

            var blob = client.GetBlobContainerClient(container).GetBlobClient(name);
            // The client must address exactly the blob the checks ran on (no URI normalization moved it).
            if (!string.Equals(blob.BlobContainerName, container, StringComparison.Ordinal)
                || !string.Equals(blob.Name, name, StringComparison.Ordinal)
                || !string.Equals(blob.AccountName, client.AccountName, StringComparison.Ordinal))
            {
                return (null, FileExplorerError.From(PathErrorCode.InvalidPath));
            }

            BlobProperties properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            return (new BlobTarget(container!, name!, blob, properties, classification, lists.SensitiveMatch(container!, name!),
                lists.DeleteDisabledMatch(container!, name!), mappings.Unresolved.Count == 0), null);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return (null, FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not read blob {Container}/{Name}", container, name);
            return (null, FileExplorerError.From(PathErrorCode.Unreadable));
        }
    }

    /// <summary>
    /// Reads only the version that passed the checks: a blob replaced since then fails with 412 instead of being read.
    /// </summary>
    private static Task<Stream> OpenRead(BlobTarget target, CancellationToken cancellationToken) =>
        target.Client.OpenReadAsync(new BlobOpenReadOptions(allowModifications: false)
        {
            Conditions = new BlobRequestConditions { IfMatch = target.Properties.ETag },
        }, cancellationToken);

    private FileExplorerError ReadFailure(Exception ex, BlobTarget target)
    {
        if (ex is RequestFailedException { Status: 404 })
        {
            return FileExplorerError.From(PathErrorCode.NotFound);
        }

        if (ex is RequestFailedException { Status: 412 })
        {
            return FileExplorerError.BlobChanged;
        }

        logger.LogWarning(ex, "File Explorer could not read blob {Container}/{Name}", target.Container, target.Name);
        return FileExplorerError.From(PathErrorCode.Unreadable);
    }

    private BlobLists CreateLists()
    {
        var current = options.CurrentValue;
        return new BlobLists(
            new HiddenPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.HiddenPaths, current.HiddenPaths)),
            new SensitivePathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.SensitivePaths, current.SensitivePaths)),
            new DeleteDisabledPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.DeleteDisabledPaths, current.DeleteDisabledPaths)));
    }

    private static IReadOnlyList<string> RegisteredPaths(BlobMappingClassifier classifier, string container) =>
        [.. classifier.MappingsFor(container).Select(m => m.RegisteredPath)];

    /// <summary>
    /// Failures reported as fixed errors. The SDK throws its own exception types, so anything but the caller's cancellation counts.
    /// </summary>
    private static bool IsStorageFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is not OutOfMemoryException && !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested);

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private sealed record BlobTarget(
        string Container,
        string Name,
        BlobClient Client,
        BlobProperties Properties,
        BlobClassification Classification,
        string? SensitiveBy,
        string? DeleteDisabledBy,
        bool MappingsComplete);

    private sealed class GroupTotals
    {
        public int MappedCount { get; private set; }
        public long MappedBytes { get; private set; }
        public int UnmappedCount { get; private set; }
        public long UnmappedBytes { get; private set; }

        public void Add(bool mapped, long size)
        {
            if (mapped)
            {
                MappedCount++;
                MappedBytes += size;
            }
            else
            {
                UnmappedCount++;
                UnmappedBytes += size;
            }
        }
    }
}

/// <summary>
/// The Files tab's lists applied to a blob (see <see cref="StorageBlobAddress.ListScopes"/>): a match in any scope counts.
/// </summary>
public sealed class BlobLists(HiddenPathMatcher hidden, SensitivePathMatcher sensitive, DeleteDisabledPathMatcher deleteDisabled)
{
    private readonly HiddenPathMatcher hidden = hidden;
    private readonly SensitivePathMatcher sensitive = sensitive;
    private readonly DeleteDisabledPathMatcher deleteDisabled = deleteDisabled;

    /// <summary>
    /// Fails closed: a match timeout counts as hidden.
    /// </summary>
    public bool IsHidden(string container, string name)
    {
        try
        {
            return StorageBlobAddress.ListScopes(container, name).Any(hidden.IsHidden);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return true;
        }
    }

    public string? SensitiveMatch(string container, string name) =>
        StorageBlobAddress.ListScopes(container, name).Select(sensitive.FindMatch).FirstOrDefault(m => m is not null);

    public string? DeleteDisabledMatch(string container, string name) =>
        StorageBlobAddress.ListScopes(container, name).Select(deleteDisabled.FindMatch).FirstOrDefault(m => m is not null);
}
