using System.Diagnostics;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.Search;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// The external storage views: every container of a provider's account, items classified as mapped (reachable through a registered
/// storage path, so already in the Files tree) or unmapped. Reads, downloads and deletes only unmapped items; mapped ones belong to the
/// Files tab. Same lists, limits, kill switch and audit events as the Files tab. Every method takes the provider id; an unknown id or a
/// provider without an account gives a fixed error. The caller checks the provider's permission and View. Never creates a container.
/// Errors are fixed messages, never exception text.
/// </summary>
public interface IExternalStorageService
{
    /// <summary>
    /// Registered providers, in registration order.
    /// </summary>
    public IReadOnlyList<IExternalStorageProvider> Providers { get; }

    /// <summary>
    /// The provider with this id (ordinal), or null.
    /// </summary>
    public IExternalStorageProvider? FindProvider(string? providerId);

    public Task<StorageAccountResult> GetAccount(string? providerId, CancellationToken cancellationToken);

    /// <summary>
    /// Scans <paramref name="container"/> below <paramref name="prefix"/>, one provider page at a time, until the search limits
    /// (<c>MaxEntriesScanned</c>, <c>TimeoutSeconds</c>) or the end. <paramref name="token"/> continues an earlier scan.
    /// </summary>
    public Task<StorageScanResult> Scan(string? providerId, string? container, string? prefix, string? token, CancellationToken cancellationToken);

    public Task<StorageItemDetailsResult> GetDetails(string? providerId, string? container, string? name, CancellationToken cancellationToken);

    public Task<FileContentResult> ReadContent(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken);

    public Task<FileDownloadCheckResult> CheckDownload(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken);

    public Task<FileDownloadOpenResult> OpenDownload(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken);

    public Task<FileDeleteResult> DeleteItem(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken);
}

public sealed class ExternalStorageService : IExternalStorageService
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
    /// Page size hint passed to providers (Azure's own maximum).
    /// </summary>
    public const int PAGE_SIZE_HINT = 5_000;

    private readonly IReadOnlyList<IExternalStorageMappingProvider> mappingProviders;
    private readonly IFileContentAuditor auditor;
    private readonly IOptionsMonitor<FileExplorerOptions> options;
    private readonly ILogger<ExternalStorageService> logger;

    public ExternalStorageService(
        IEnumerable<IExternalStorageProvider> providers,
        IEnumerable<IExternalStorageMappingProvider> mappingProviders,
        IFileContentAuditor auditor,
        IOptionsMonitor<FileExplorerOptions> options,
        ILogger<ExternalStorageService> logger)
    {
        // First registration of an id wins, so a duplicate id can't shadow another provider's permission.
        Providers = [.. providers.DistinctBy(p => p.Id, StringComparer.Ordinal)];
        this.mappingProviders = [.. mappingProviders];
        this.auditor = auditor;
        this.options = options;
        this.logger = logger;
    }

    public IReadOnlyList<IExternalStorageProvider> Providers { get; }

    public IExternalStorageProvider? FindProvider(string? providerId) =>
        providerId is null ? null : Providers.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.Ordinal));

    public async Task<StorageAccountResult> GetAccount(string? providerId, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        if (FindProvider(providerId) is not { } provider)
        {
            return new(false, null, [], false, [], [], stopwatch.ElapsedMilliseconds, FileExplorerError.UnknownStorageProvider);
        }

        if (!provider.IsConfigured)
        {
            return new(false, null, [], false, [], [], stopwatch.ElapsedMilliseconds, null);
        }

        var limits = FileSearchLimitsSnapshot.From(options.CurrentValue.Search);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        try
        {
            var resolved = await GetMappings(provider, timeout.Token);
            var mappings = resolved.Mappings;
            var classifier = new ItemMappingClassifier(mappings);
            var containers = new List<StorageContainerDto>();
            bool truncated = false;
            await foreach (var item in provider.ListContainers(timeout.Token).WithCancellation(timeout.Token))
            {
                if (containers.Count >= MAX_CONTAINERS)
                {
                    truncated = true;
                    break;
                }

                containers.Add(new(item.Name, true, item.ModifiedUtc, RegisteredPaths(classifier, item.Name)));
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

            return new(true, provider.AccountName, [.. containers.OrderBy(c => c.Name, StringComparer.Ordinal)], truncated,
                [.. mappings.Select(m => new StorageMappingDto(m.RegisteredPath, m.PathType, m.Container, m.Prefix))],
                resolved.Unresolved, stopwatch.ElapsedMilliseconds, null);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not read the {ProviderId} storage account", provider.Id);
            return new(true, provider.AccountName, [], false, [], [], stopwatch.ElapsedMilliseconds, FileExplorerError.StorageUnavailable);
        }
    }

    public async Task<StorageScanResult> Scan(string? providerId, string? container, string? prefix, string? token,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        prefix ??= "";
        StorageScanResult Fail(FileExplorerError error) =>
            new(container ?? "", prefix, false, 0, 0, 0, 0, 0, 0, [], 0, [], 0, null, null, stopwatch.ElapsedMilliseconds, error);

        var (provider, providerError) = ConfiguredProvider(providerId);
        if (provider is null)
        {
            return Fail(providerError!);
        }

        if (!IsValidContainer(provider, container) || !StorageItemAddress.IsValidPrefix(prefix)
            || !StorageItemAddress.IsValidContinuation(token))
        {
            return Fail(FileExplorerError.From(PathErrorCode.InvalidPath));
        }

        var limits = FileSearchLimitsSnapshot.From(options.CurrentValue.Search);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);

        var lists = CreateLists();
        var groups = new SortedDictionary<string, GroupTotals>(StringComparer.Ordinal);
        var items = new List<StorageItemDto>();
        int scanned = 0, hidden = 0, mappedCount = 0, unmappedCount = 0, moreItems = 0, moreGroups = 0;
        long mappedBytes = 0, unmappedBytes = 0;
        string? next = string.IsNullOrEmpty(token) ? null : token;
        string? stoppedBy = null;
        bool used = false;

        try
        {
            var classifier = new ItemMappingClassifier((await GetMappings(provider, timeout.Token)).Mappings);
            used = classifier.IsContainerUsed(container!);
            while (true)
            {
                int remaining = limits.MaxEntriesScanned - scanned;
                if (remaining <= 0)
                {
                    stoppedBy = ScanStopReasons.MAX_ENTRIES;
                    break;
                }

                // One provider page per request, continued with its continuation token, so a stop leaves a token the user can continue from.
                var page = await provider.ListItems(container!, prefix, next, Math.Min(PAGE_SIZE_HINT, remaining), timeout.Token);
                foreach (var item in page.Items)
                {
                    scanned++;
                    if (lists.IsHidden(container!, item.Name))
                    {
                        hidden++;
                        continue;
                    }

                    long size = item.Size ?? 0;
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
                        if (items.Count < limits.PageSize)
                        {
                            items.Add(new(item.Name, item.Size, item.ModifiedUtc, classification.Reason, classification.Mapping?.RegisteredPath));
                        }
                        else
                        {
                            moreItems++;
                        }
                    }
                }

                next = string.IsNullOrEmpty(page.NextToken) ? null : page.NextToken;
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
        catch (ExternalStorageException ex) when (ex.Code == ExternalStorageErrorCode.NotFound)
        {
            return Fail(FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not scan {ProviderId} container {Container}", provider.Id, container);
            return Fail(FileExplorerError.StorageUnavailable);
        }

        return new(container!, prefix, used, scanned, hidden, mappedCount, mappedBytes, unmappedCount, unmappedBytes,
            [.. groups.Select(g => new StoragePrefixGroupDto(g.Key, prefix + g.Key + "/", g.Value.UnmappedCount, g.Value.UnmappedBytes,
                g.Value.MappedCount, g.Value.MappedBytes))],
            moreGroups, items, moreItems, stoppedBy, stoppedBy is null ? null : next, stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<StorageItemDetailsResult> GetDetails(string? providerId, string? container, string? name,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var (target, error) = await Resolve(providerId, container, name, cancellationToken);
        if (target is null)
        {
            return new(null, stopwatch.ElapsedMilliseconds, error);
        }

        var p = target.Properties;
        string fileName = StorageItemAddress.FileName(target.Name);
        return new(new StorageItemDetailsDto(
            target.Container,
            target.Name,
            fileName,
            p.Size,
            NullIfEmpty(p.ContentType),
            p.CreatedUtc,
            p.ModifiedUtc,
            p.Attributes,
            target.Classification.Reason,
            target.Classification.Mapping?.RegisteredPath,
            FileContentKinds.Classify(fileName),
            target.SensitiveBy,
            target.DeleteDisabledBy), stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<FileContentResult> ReadContent(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var (target, error) = await Resolve(providerId, container, name, cancellationToken);
        if (target is null)
        {
            return new(null, stopwatch.ElapsedMilliseconds, error);
        }

        // Before reading the item: a sensitive item is opened only for users with the sensitive permission.
        bool sensitive = target.SensitiveBy is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.Sensitive);
        }

        string fileName = StorageItemAddress.FileName(target.Name);
        string kind = FileContentKinds.Classify(fileName);
        if (kind == FileContentKinds.NONE)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.NoViewer);
        }

        var limits = FileContentLimitsSnapshot.From(options.CurrentValue.Content);
        long size = target.Properties.Size;
        if (kind == FileContentKinds.IMAGE && size > limits.MaxImageBytes)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.TooLarge);
        }

        string rootId = target.RootId;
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
                        : new FileContentDto(rootId, target.Name, fileName, kind, size, bytes.Length, false, null,
                            null, null, null, FileContentKinds.ImageMediaTypes[Path.GetExtension(fileName)], Convert.ToBase64String(bytes));
                }

                var text = FileContentReader.ReadText(stream, limits);
                return text.IsBinary
                    ? new FileContentDto(rootId, target.Name, fileName, "binary", size, 0, false, null, null, null, null, null, null)
                    : new FileContentDto(rootId, target.Name, fileName, kind, size, text.BytesRead,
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
                RootId = rootId,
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

    public async Task<FileDownloadCheckResult> CheckDownload(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken)
    {
        var (file, _, error) = await CheckDownloadTarget(providerId, container, name, user, cancellationToken);
        return new(file, error);
    }

    public async Task<FileDownloadOpenResult> OpenDownload(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken)
    {
        long maxBytes = FileExplorerService.ClampDownloadBytes(options.CurrentValue.Download?.MaxBytes);
        var (file, target, error) = await CheckDownloadTarget(providerId, container, name, user, cancellationToken);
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
            RootId = target.RootId,
            Container = target.Container,
            Path = target.Name,
            ViewedUtc = DateTime.UtcNow,
            Kind = "file",
            BytesReturned = file.Size ?? 0,
            Truncated = false,
        });

        return new(file, stream, maxBytes, null);
    }

    public async Task<FileDeleteResult> DeleteItem(string? providerId, string? container, string? name, FileExplorerUser user,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string rootId = StorageItemAddress.RootId(FindProvider(providerId)?.Id ?? "");
        FileDeleteResult Fail(FileExplorerError error)
        {
            logger.LogWarning("File Explorer refused an item delete by user {UserID} ({UserName}) of {ProviderId}:{Container}/{Name}: {Code}",
                user.UserID, user.UserName, providerId, container, name, error.Code);
            return new(rootId, name ?? "", false, stopwatch.ElapsedMilliseconds, error);
        }

        if (!options.CurrentValue.Delete.Enabled)
        {
            return Fail(FileExplorerError.DeleteTurnedOff);
        }

        if (!user.CanDelete)
        {
            return Fail(FileExplorerError.DeleteNotPermitted);
        }

        var (target, error) = await Resolve(providerId, container, name, cancellationToken);
        if (target is null)
        {
            return Fail(error!);
        }

        // A registered path that could not be resolved may serve this item: fail closed, never delete a possibly mapped item.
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
            // Only the version that passed the checks.
            await target.Provider.Delete(target.Container, target.Name, target.Properties.Version, cancellationToken);
        }
        catch (ExternalStorageException ex) when (ex.Code == ExternalStorageErrorCode.NotFound)
        {
            return Fail(FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (ExternalStorageException ex) when (ex.Code == ExternalStorageErrorCode.Changed)
        {
            return Fail(FileExplorerError.ItemChanged);
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not delete {ProviderId} item {Container}/{Name}", target.Provider.Id, target.Container, target.Name);
            return Fail(FileExplorerError.DeleteFailed);
        }

        await auditor.RecordDelete(new FileDeletion
        {
            UserID = user.UserID,
            UserName = user.UserName,
            RootId = rootId,
            Container = target.Container,
            Path = target.Name,
            DeletedUtc = DateTime.UtcNow,
            Size = target.Properties.Size,
            Sensitive = sensitive,
        });

        return new(rootId, target.Name, true, stopwatch.ElapsedMilliseconds, null);
    }

    private async Task<(FileDownloadInfo? File, ItemTarget? Target, FileExplorerError? Error)> CheckDownloadTarget(
        string? providerId, string? container, string? name, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var (target, error) = await Resolve(providerId, container, name, cancellationToken);
        if (target is null)
        {
            return (null, null, error);
        }

        bool sensitive = target.SensitiveBy is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            logger.LogWarning("File Explorer refused a sensitive item download by user {UserID} ({UserName}) of {ProviderId}:{Container}/{Name}",
                user.UserID, user.UserName, target.Provider.Id, target.Container, target.Name);
            return (null, null, FileExplorerError.SensitiveDownload);
        }

        if (target.Properties.Size > FileExplorerService.ClampDownloadBytes(options.CurrentValue.Download?.MaxBytes))
        {
            return (null, null, FileExplorerError.TooLargeToDownload);
        }

        return (new FileDownloadInfo(target.RootId, target.Name, StorageItemAddress.FileName(target.Name),
            target.Properties.Size, sensitive), target, null);
    }

    /// <summary>
    /// The one gate for single-item commands: provider, account, address rules, hidden list (reported as not found), mapped items
    /// (refused: they belong to the Files tab), then the item's properties (it must exist). Sensitive and delete-disabled matches are
    /// returned for the caller to apply.
    /// </summary>
    private async Task<(ItemTarget? Target, FileExplorerError? Error)> Resolve(string? providerId, string? container, string? name,
        CancellationToken cancellationToken)
    {
        var (provider, providerError) = ConfiguredProvider(providerId);
        if (provider is null)
        {
            return (null, providerError);
        }

        if (!IsValidContainer(provider, container) || !StorageItemAddress.IsWithinItemNameLimits(name) || !provider.IsValidItemName(name!))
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
            var mappings = await GetMappings(provider, cancellationToken);
            var classification = new ItemMappingClassifier(mappings.Mappings).Classify(container!, name!);
            if (classification.IsMapped)
            {
                return (null, FileExplorerError.MappedItem);
            }

            var properties = await provider.GetProperties(container!, name!, cancellationToken);
            return (new ItemTarget(provider, container!, name!, properties, classification, lists.SensitiveMatch(container!, name!),
                lists.DeleteDisabledMatch(container!, name!), mappings.Unresolved.Count == 0), null);
        }
        catch (ExternalStorageException ex) when (ex.Code == ExternalStorageErrorCode.NotFound)
        {
            return (null, FileExplorerError.From(PathErrorCode.NotFound));
        }
        catch (Exception ex) when (IsStorageFailure(ex, cancellationToken))
        {
            logger.LogWarning(ex, "File Explorer could not read {ProviderId} item {Container}/{Name}", provider.Id, container, name);
            return (null, FileExplorerError.From(PathErrorCode.Unreadable));
        }
    }

    private (IExternalStorageProvider? Provider, FileExplorerError? Error) ConfiguredProvider(string? providerId)
    {
        if (FindProvider(providerId) is not { } provider)
        {
            return (null, FileExplorerError.UnknownStorageProvider);
        }

        return provider.IsConfigured ? (provider, null) : (null, FileExplorerError.NoStorageAccount);
    }

    /// <summary>
    /// A provider without a mapping provider fails closed: its mappings count as unresolved, so deletes are refused
    /// (items CMS.IO serves could otherwise be classified as unmapped).
    /// </summary>
    private Task<StorageMappings> GetMappings(IExternalStorageProvider provider, CancellationToken cancellationToken) =>
        mappingProviders.FirstOrDefault(m => string.Equals(m.ProviderId, provider.Id, StringComparison.Ordinal)) is { } mappingProvider
            ? mappingProvider.GetMappings(cancellationToken)
            : Task.FromResult(new StorageMappings([], [NO_MAPPING_PROVIDER]));

    /// <summary>
    /// Unresolved entry reported when a provider has no registered <see cref="IExternalStorageMappingProvider"/>.
    /// </summary>
    internal const string NO_MAPPING_PROVIDER = "(no mapping provider registered)";

    private static bool IsValidContainer(IExternalStorageProvider provider, string? container) =>
        StorageItemAddress.IsWithinContainerLimits(container) && provider.IsValidContainer(container!);

    /// <summary>
    /// Reads only the version that passed the checks: an item replaced since then fails with <see cref="ExternalStorageErrorCode.Changed"/>.
    /// </summary>
    private static Task<Stream> OpenRead(ItemTarget target, CancellationToken cancellationToken) =>
        target.Provider.OpenRead(target.Container, target.Name, target.Properties.Version, cancellationToken);

    private FileExplorerError ReadFailure(Exception ex, ItemTarget target)
    {
        if (ex is ExternalStorageException { Code: ExternalStorageErrorCode.NotFound })
        {
            return FileExplorerError.From(PathErrorCode.NotFound);
        }

        if (ex is ExternalStorageException { Code: ExternalStorageErrorCode.Changed })
        {
            return FileExplorerError.ItemChanged;
        }

        logger.LogWarning(ex, "File Explorer could not read {ProviderId} item {Container}/{Name}", target.Provider.Id, target.Container, target.Name);
        return FileExplorerError.From(PathErrorCode.Unreadable);
    }

    private ItemLists CreateLists()
    {
        var current = options.CurrentValue;
        return new ItemLists(
            new HiddenPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.HiddenPaths, current.HiddenPaths)),
            new SensitivePathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.SensitivePaths, current.SensitivePaths)),
            new DeleteDisabledPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.DeleteDisabledPaths, current.DeleteDisabledPaths)));
    }

    private static IReadOnlyList<string> RegisteredPaths(ItemMappingClassifier classifier, string container) =>
        [.. classifier.MappingsFor(container).Select(m => m.RegisteredPath)];

    /// <summary>
    /// Failures reported as fixed errors. Providers may throw their own exception types, so anything but the caller's cancellation counts.
    /// </summary>
    private static bool IsStorageFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is not OutOfMemoryException && !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested);

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private sealed record ItemTarget(
        IExternalStorageProvider Provider,
        string Container,
        string Name,
        ExternalStorageItemProperties Properties,
        ItemClassification Classification,
        string? SensitiveBy,
        string? DeleteDisabledBy,
        bool MappingsComplete)
    {
        public string RootId => StorageItemAddress.RootId(Provider.Id);
    }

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
