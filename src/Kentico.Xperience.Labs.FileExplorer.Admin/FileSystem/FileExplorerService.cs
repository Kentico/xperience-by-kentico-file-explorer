using System.Diagnostics;
using System.Text;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Search;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// The single file system seam of File Explorer: every read, download and delete goes through here, after <see cref="PathGuard"/>.
/// Each method returns one bounded result. Nothing is cached. The only write is <see cref="DeleteFile"/>.
/// </summary>
public interface IFileExplorerService
{
    public IReadOnlyList<RootDto> GetRoots();

    public ListChildrenResult ListChildren(string? rootId, string? path, string? cursor, CancellationToken cancellationToken);

    public FileDetailsResult GetDetails(string? rootId, string? path);

    public Task<FolderStatsResult> GetFolderStats(string? rootId, string? path, CancellationToken cancellationToken);

    public Task<FileSearchResult> Search(FileSearchRequest? request, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a file's contents for the viewer: path guard (root, hidden list, links), then the sensitive list
    /// (needs <see cref="FileExplorerUser.CanViewSensitive"/>), then content limits.
    /// Records an audit view only when a sensitive file's contents are returned. The caller checks the View permission.
    /// </summary>
    public Task<FileContentResult> ReadContent(string? rootId, string? path, FileExplorerUser user, CancellationToken cancellationToken);

    /// <summary>
    /// Checks a download without opening the file: path guard, mounts, the sensitive list (needs
    /// <see cref="FileExplorerUser.CanViewSensitive"/>), a plain file, the size limit. The caller checks the View permission.
    /// </summary>
    public FileDownloadCheckResult CheckDownload(string? rootId, string? path, FileExplorerUser user);

    /// <summary>
    /// Runs every <see cref="CheckDownload"/> check again, opens the file and records the download (every download is audited).
    /// The caller streams at most <see cref="FileDownloadOpenResult.MaxBytes"/> and disposes the stream.
    /// </summary>
    public Task<FileDownloadOpenResult> OpenDownload(string? rootId, string? path, FileExplorerUser user);

    /// <summary>
    /// Deletes one file: the <c>Delete:Enabled</c> kill switch, <see cref="FileExplorerUser.CanDelete"/>, path guard, mounts,
    /// the delete-disabled list (blocks everyone), the sensitive list (needs <see cref="FileExplorerUser.CanViewSensitive"/> too),
    /// a plain file (no folders, no links). Records every delete. The caller checks the Delete files permission.
    /// </summary>
    public Task<FileDeleteResult> DeleteFile(string? rootId, string? path, FileExplorerUser user);
}

public sealed class FileExplorerService(
    IFileExplorerRootProvider rootProvider,
    FileSourceResolver sources,
    IFileExplorerEnvironment environment,
    IFileContentAuditor auditor,
    IOptionsMonitor<FileExplorerOptions> options,
    ILogger<FileExplorerService> logger) : IFileExplorerService
{
    private readonly IFileExplorerRootProvider rootProvider = rootProvider;
    private readonly FileSourceResolver sources = sources;
    private readonly IFileExplorerEnvironment environment = environment;
    private readonly IFileContentAuditor auditor = auditor;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;
    private readonly ILogger<FileExplorerService> logger = logger;

    public IReadOnlyList<RootDto> GetRoots() =>
        [.. CreateContext().Roots.Select(r => new RootDto(r.Id, r.Label, r.Kind.ToString(), r.ProviderLabel, r.RegisteredPath, r.PathType, r.IsInstanceLocal))];

    public ListChildrenResult ListChildren(string? rootId, string? path, string? cursor, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = CreateContext();
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return new(rootId ?? "", path ?? "", [], null, false, stopwatch.ElapsedMilliseconds, FileExplorerError.From(resolved.Error));
        }

        var dir = resolved.Path!;
        var mounts = context.MountsOf(dir.Root);
        var source = sources.For(dir.Root);
        var items = new List<TreeNodeDto>();
        bool truncated = false;

        try
        {
            foreach (var entry in source.EnumerateChildren(dir.Root, dir.FullPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (items.Count >= context.Limits.MaxFolderEntries)
                {
                    truncated = true;
                    break;
                }

                if (context.IsHidden(dir.Root, [.. dir.Segments, entry.Name]))
                {
                    continue;
                }

                items.Add(ToNode(dir, entry));
            }
        }
        catch (Exception ex) when (IsMissing(ex) && (dir.Segments.Count == 0 || HasMountBelow(mounts, dir.Segments)))
        {
            // Root folder not created yet (registered path with no files), or a folder that exists only on the way to a mount point.
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            LogReadFailure(ex, dir);
            return new(dir.Root.Id, dir.RelativePath, [], null, false, stopwatch.ElapsedMilliseconds,
                FileExplorerError.From(IsMissing(ex) ? PathErrorCode.NotFound : PathErrorCode.Unreadable));
        }

        ApplyMounts(items, dir, mounts);
        items.Sort(CompareNodes);

        var page = ApplyCursor(items, cursor, context.Limits.PageSize, out string? nextCursor);
        return new(dir.Root.Id, dir.RelativePath, page, nextCursor, truncated, stopwatch.ElapsedMilliseconds, null);
    }

    public FileDetailsResult GetDetails(string? rootId, string? path)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = CreateContext();
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(resolved.Error));
        }

        var target = resolved.Path!;
        var root = target.Root;
        FileEntryInfo? entry;
        try
        {
            entry = sources.For(root).GetEntry(root, target.FullPath);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            LogReadFailure(ex, target);
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(PathErrorCode.Unreadable));
        }

        bool isVirtual = false;
        if (entry is null)
        {
            // Blob roots and folders on the way to a mount may have no physical folder.
            if (target.Segments.Count == 0 || HasMountBelow(context.MountsOf(root), target.Segments))
            {
                isVirtual = true;
                entry = new FileEntryInfo(target.Name, true, null, null, null, null, false);
            }
            else
            {
                return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(PathErrorCode.NotFound));
            }
        }

        var notes = new List<string>();
        if (root.Source == FileSourceKind.System && environment.IsSaaS)
        {
            notes.Add("Running in SaaS: created and modified dates of application files mostly show the deployment time.");
        }

        if (root.IsVirtualFolderStorage)
        {
            notes.Add(entry.IsDirectory
                ? "Blob storage folders are virtual: they have no dates or attributes."
                : "Blob storage files have no file attributes (read-only, hidden, system).");
        }

        if (entry.IsLink)
        {
            notes.Add("This is a link (symlink or junction). Links are not followed.");
        }

        string? extension = entry.IsDirectory ? null : NullIfEmpty(Path.GetExtension(entry.Name));
        var details = new FileDetailsDto(
            root.Id,
            root.Label,
            target.Segments.Count == 0 ? root.Label : entry.Name,
            target.RelativePath,
            target.FullPath,
            entry.IsDirectory,
            entry.IsDirectory ? "Folder" : "File",
            extension,
            entry.Size,
            entry.CreatedUtc,
            entry.ModifiedUtc,
            entry.Attributes,
            root.ProviderLabel,
            entry.IsLink,
            isVirtual,
            target.Segments.Count == 0 ? root.RegisteredPath : null,
            target.Segments.Count == 0 ? root.PathType : null,
            root.IsVirtualFolderStorage ? ReadStorageDetails(target.FullPath) : null,
            notes,
            entry.IsDirectory || entry.IsLink ? FileContentKinds.NONE : FileContentKinds.Classify(entry.Name),
            entry.IsDirectory ? null : context.SensitiveMatch(target.Root, target.Segments),
            entry.IsDirectory ? null : context.DeleteDisabledMatch(target.Root, target.Segments));

        return new(details, stopwatch.ElapsedMilliseconds, null);
    }

    public async Task<FileContentResult> ReadContent(string? rootId, string? path, FileExplorerUser user, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = CreateContext();
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(resolved.Error));
        }

        var target = resolved.Path!;
        if (target.Segments.Count == 0)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.NotAFile);
        }

        if (IsAtOrBelowMount(context.MountsOf(target.Root), target.Segments))
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.InMount);
        }

        // Before touching the file: a sensitive file is opened only for users with the sensitive permission.
        bool sensitive = context.SensitiveMatch(target.Root, target.Segments) is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.Sensitive);
        }

        string kind = FileContentKinds.Classify(target.Name);
        if (kind == FileContentKinds.NONE)
        {
            return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.NoViewer);
        }

        var root = target.Root;
        var source = sources.For(root);
        var limits = FileContentLimitsSnapshot.From(options.CurrentValue.Content);
        (FileContentDto? Content, FileExplorerError? Error) read;
        try
        {
            var entry = source.GetEntry(root, target.FullPath);
            if (entry is null)
            {
                return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(PathErrorCode.NotFound));
            }

            if (entry.IsDirectory)
            {
                return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.NotAFile);
            }

            if (entry.IsLink)
            {
                return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.From(PathErrorCode.Link));
            }

            if (kind == FileContentKinds.IMAGE && entry.Size > limits.MaxImageBytes)
            {
                return new(null, stopwatch.ElapsedMilliseconds, FileExplorerError.TooLarge);
            }

            read = await Task.Run(() =>
            {
                using var stream = source.OpenRead(root, target.FullPath);
                return kind == FileContentKinds.IMAGE
                    ? ReadImage(target, entry, stream, limits)
                    : ReadText(target, entry, stream, limits);
            }, cancellationToken);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            LogReadFailure(ex, target);
            return new(null, stopwatch.ElapsedMilliseconds,
                FileExplorerError.From(IsMissing(ex) ? PathErrorCode.NotFound : PathErrorCode.Unreadable));
        }

        if (read.Content is not { } content)
        {
            return new(null, stopwatch.ElapsedMilliseconds, read.Error);
        }

        // Only sensitive views are audited.
        if (sensitive)
        {
            await auditor.Record(new FileContentView
            {
                Action = FileContentAccessActions.VIEW,
                Sensitive = true,
                UserID = user.UserID,
                UserName = user.UserName,
                RootId = root.Id,
                Path = target.RelativePath,
                ViewedUtc = DateTime.UtcNow,
                Kind = content.Kind,
                BytesReturned = content.BytesReturned,
                Truncated = content.Truncated,
            });
        }

        return new(content, stopwatch.ElapsedMilliseconds, null);
    }

    public FileDownloadCheckResult CheckDownload(string? rootId, string? path, FileExplorerUser user)
    {
        var context = CreateContext();
        var check = CheckDownloadTarget(context, rootId, path, user, out _);
        return new(check.File, check.Error);
    }

    public async Task<FileDownloadOpenResult> OpenDownload(string? rootId, string? path, FileExplorerUser user)
    {
        var context = CreateContext();
        long maxBytes = context.MaxDownloadBytes;
        var check = CheckDownloadTarget(context, rootId, path, user, out var target);
        if (check.File is not { } file || target is null)
        {
            return new(null, null, maxBytes, check.Error);
        }

        Stream stream;
        try
        {
            stream = sources.For(target.Root).OpenRead(target.Root, target.FullPath);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            LogReadFailure(ex, target);
            return new(null, null, maxBytes, FileExplorerError.From(IsMissing(ex) ? PathErrorCode.NotFound : PathErrorCode.Unreadable));
        }

        // Every download is audited, before the first byte is sent.
        await auditor.Record(new FileContentView
        {
            Action = FileContentAccessActions.DOWNLOAD,
            Sensitive = file.Sensitive,
            UserID = user.UserID,
            UserName = user.UserName,
            RootId = file.RootId,
            Path = file.Path,
            ViewedUtc = DateTime.UtcNow,
            Kind = "file",
            BytesReturned = file.Size ?? 0,
            Truncated = false,
        });

        return new(file, stream, maxBytes, null);
    }

    private FileDownloadCheckResult CheckDownloadTarget(ExplorerContext context, string? rootId, string? path, FileExplorerUser user, out GuardedPath? target)
    {
        target = null;
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return new(null, FileExplorerError.From(resolved.Error));
        }

        var guarded = resolved.Path!;
        if (guarded.Segments.Count == 0)
        {
            return new(null, FileExplorerError.NotAFileDownload);
        }

        if (IsAtOrBelowMount(context.MountsOf(guarded.Root), guarded.Segments))
        {
            return new(null, FileExplorerError.InMount);
        }

        // Before touching the file: same rule as viewing.
        bool sensitive = context.SensitiveMatch(guarded.Root, guarded.Segments) is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            logger.LogWarning("File Explorer refused a sensitive download by user {UserID} ({UserName}) of {RootId}:{Path}",
                user.UserID, user.UserName, guarded.Root.Id, guarded.RelativePath);
            return new(null, FileExplorerError.SensitiveDownload);
        }

        FileEntryInfo? entry;
        try
        {
            entry = sources.For(guarded.Root).GetEntry(guarded.Root, guarded.FullPath);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            LogReadFailure(ex, guarded);
            return new(null, FileExplorerError.From(PathErrorCode.Unreadable));
        }

        if (entry is null)
        {
            return new(null, FileExplorerError.From(PathErrorCode.NotFound));
        }

        if (entry.IsDirectory)
        {
            return new(null, FileExplorerError.NotAFileDownload);
        }

        if (entry.IsLink)
        {
            return new(null, FileExplorerError.From(PathErrorCode.Link));
        }

        if (entry.Size > context.MaxDownloadBytes)
        {
            return new(null, FileExplorerError.TooLargeToDownload);
        }

        target = guarded;
        return new(new FileDownloadInfo(guarded.Root.Id, guarded.RelativePath, guarded.Name, entry.Size, sensitive), null);
    }

    public async Task<FileDeleteResult> DeleteFile(string? rootId, string? path, FileExplorerUser user)
    {
        var stopwatch = Stopwatch.StartNew();
        FileDeleteResult Fail(FileExplorerError error, GuardedPath? at = null)
        {
            // Refused deletes leave a trace in the application log (only successful ones raise the audit event).
            logger.LogWarning("File Explorer refused a delete by user {UserID} ({UserName}) of {RootId}:{Path}: {Code}",
                user.UserID, user.UserName, rootId, path, error.Code);
            return new(at?.Root.Id ?? rootId ?? "", at?.RelativePath ?? path ?? "", false, stopwatch.ElapsedMilliseconds, error);
        }

        var current = options.CurrentValue;
        if (!current.Delete.Enabled)
        {
            return Fail(FileExplorerError.DeleteTurnedOff);
        }

        if (!user.CanDelete)
        {
            return Fail(FileExplorerError.DeleteNotPermitted);
        }

        var context = CreateContext();
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return Fail(FileExplorerError.From(resolved.Error));
        }

        var target = resolved.Path!;
        if (target.Segments.Count == 0)
        {
            return Fail(FileExplorerError.NotAFileDelete, target);
        }

        if (IsAtOrBelowMount(context.MountsOf(target.Root), target.Segments))
        {
            return Fail(FileExplorerError.InMount, target);
        }

        // The delete-disabled list blocks everyone, before any permission-dependent rule.
        if (context.DeleteDisabledMatch(target.Root, target.Segments) is { } disabledBy)
        {
            return Fail(FileExplorerError.DeleteDisabled(disabledBy), target);
        }

        bool sensitive = context.SensitiveMatch(target.Root, target.Segments) is not null;
        if (sensitive && !user.CanViewSensitive)
        {
            return Fail(FileExplorerError.DeleteSensitive, target);
        }

        var source = sources.For(target.Root);
        long? size;
        try
        {
            var entry = source.GetEntry(target.Root, target.FullPath);
            if (entry is null)
            {
                return Fail(FileExplorerError.From(PathErrorCode.NotFound), target);
            }

            if (entry.IsDirectory)
            {
                return Fail(FileExplorerError.NotAFileDelete, target);
            }

            if (entry.IsLink)
            {
                return Fail(FileExplorerError.From(PathErrorCode.Link), target);
            }

            size = entry.Size;
            source.DeleteFile(target.Root, target.FullPath);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            logger.LogWarning(ex, "File Explorer could not delete {RootId}:{Path}", target.Root.Id, target.RelativePath);
            return Fail(IsMissing(ex) ? FileExplorerError.From(PathErrorCode.NotFound) : FileExplorerError.DeleteFailed, target);
        }

        await auditor.RecordDelete(new FileDeletion
        {
            UserID = user.UserID,
            UserName = user.UserName,
            RootId = target.Root.Id,
            Path = target.RelativePath,
            DeletedUtc = DateTime.UtcNow,
            Size = size,
            Sensitive = sensitive,
        });

        return new(target.Root.Id, target.RelativePath, true, stopwatch.ElapsedMilliseconds, null);
    }

    /// <summary>
    /// True when <paramref name="segments"/> is a mount point of another root or below one. Such paths are listed only under
    /// that root (where its lists apply), so file operations through the outer root are refused.
    /// </summary>
    private static bool IsAtOrBelowMount(IReadOnlyList<FileExplorerMount> mounts, IReadOnlyList<string> segments) =>
        mounts.Any(m => m.ParentSegments.Count < segments.Count && StartsWith(segments, [.. m.Segments]));

    private static (FileContentDto?, FileExplorerError?) ReadText(GuardedPath target, FileEntryInfo entry, Stream stream, FileContentLimitsSnapshot limits)
    {
        var text = FileContentReader.ReadText(stream, limits);
        if (text.IsBinary)
        {
            return (null, FileExplorerError.Binary);
        }

        return (new(target.Root.Id, target.RelativePath, target.Name, FileContentKinds.TEXT, entry.Size, text.BytesRead,
            text.TruncatedBy is not null, text.TruncatedBy, text.Text, text.LineCount, text.Encoding, null, null), null);
    }

    private static (FileContentDto?, FileExplorerError?) ReadImage(GuardedPath target, FileEntryInfo entry, Stream stream, FileContentLimitsSnapshot limits)
    {
        // The size from the listing can be stale: the bounded read is the real limit.
        byte[] bytes = FileContentReader.ReadBounded(stream, limits.MaxImageBytes, out bool exceeded);
        if (exceeded)
        {
            return (null, FileExplorerError.TooLarge);
        }

        return (new(target.Root.Id, target.RelativePath, target.Name, FileContentKinds.IMAGE, entry.Size, bytes.Length, false, null,
            null, null, null, FileContentKinds.ImageMediaTypes[Path.GetExtension(target.Name)], Convert.ToBase64String(bytes)), null);
    }

    /// <summary>
    /// Reads the external storage settings of the provider mapped to <paramref name="fullPath"/>. Never reads credentials.
    /// </summary>
    private static StorageDetails? ReadStorageDetails(string fullPath)
    {
        try
        {
            var provider = CMS.IO.StorageHelper.GetStorageProvider(fullPath);
            return new StorageDetails(
                provider.Name,
                provider.HasCustomRootPath ? provider.CustomRootPath : null,
                provider.PublicExternalFolderObject,
                provider.IsSharedStorage);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public Task<FolderStatsResult> GetFolderStats(string? rootId, string? path, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = CreateContext();
        var resolved = context.Resolve(rootId, path);
        if (!resolved.IsSuccess)
        {
            return Task.FromResult(new FolderStatsResult(0, 0, 0, 0, 0, 0, 0, [], null, stopwatch.ElapsedMilliseconds,
                FileExplorerError.From(resolved.Error)));
        }

        return Task.Run(() =>
        {
            int files = 0, folders = 0;
            long size = 0;
            var scan = Walk(context, resolved.Path!, context.Limits.MaxDepth, (_, entry) =>
            {
                if (entry.IsDirectory)
                {
                    folders++;
                }
                else
                {
                    files++;
                    size += entry.Size ?? 0;
                }

                return true;
            }, cancellationToken);

            return new FolderStatsResult(files, folders, size, scan.EntriesScanned, scan.UnreadableFolders, scan.SkippedLinks,
                scan.DepthLimitedFolders, scan.SkippedMounts, scan.StoppedBy, stopwatch.ElapsedMilliseconds, null);
        }, cancellationToken);
    }

    public Task<FileSearchResult> Search(FileSearchRequest? request, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = CreateContext();
        var validation = FileSearchRequestValidator.Validate(request, context.Limits);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FileSearchResult([], 0, 0, 0, [], null, false, stopwatch.ElapsedMilliseconds, validation.Errors, null));
        }

        var criteria = validation.Criteria!;
        var resolved = context.Resolve(criteria.RootId, criteria.Path);
        if (!resolved.IsSuccess)
        {
            return Task.FromResult(new FileSearchResult([], 0, 0, 0, [], null, false, stopwatch.ElapsedMilliseconds, [],
                FileExplorerError.From(resolved.Error)));
        }

        return Task.Run(() =>
        {
            var matchesName = FileSearchRequestValidator.CreateNameMatcher(criteria);
            var items = new List<SearchResultItemDto>();
            int maxDepth = criteria.IncludeSubfolders ? context.Limits.MaxDepth : 0;

            var scan = Walk(context, resolved.Path!, maxDepth, (path, entry) =>
            {
                if (Matches(criteria, matchesName, entry))
                {
                    items.Add(new SearchResultItemDto(path.Root.Id, path.RelativePath, entry.Name, entry.IsDirectory, entry.Size, entry.ModifiedUtc));
                }

                return items.Count < criteria.MaxResults;
            }, cancellationToken);

            return new FileSearchResult(items, scan.EntriesScanned, scan.UnreadableFolders, scan.SkippedLinks, scan.SkippedMounts,
                scan.StoppedBy, scan.DepthLimitedFolders > 0, stopwatch.ElapsedMilliseconds, [], null);
        }, cancellationToken);
    }

    private static bool Matches(FileSearchCriteria criteria, Func<string, bool> matchesName, FileEntryInfo entry)
    {
        if (entry.IsDirectory && criteria.FilesOnly)
        {
            return false;
        }

        if (!matchesName(entry.Name))
        {
            return false;
        }

        if (criteria.Extensions.Count > 0 && !criteria.Extensions.Contains(Path.GetExtension(entry.Name)))
        {
            return false;
        }

        if (criteria.MinSize is { } min && (entry.Size ?? 0) < min)
        {
            return false;
        }

        if (criteria.MaxSize is { } max && (entry.Size ?? 0) > max)
        {
            return false;
        }

        if (criteria.ModifiedFrom is { } from && (entry.ModifiedUtc is not { } m1 || m1 < from))
        {
            return false;
        }

        return criteria.ModifiedTo is not { } to || (entry.ModifiedUtc is { } m2 && m2 <= to);
    }

    private sealed record ScanSummary(
        int EntriesScanned,
        int UnreadableFolders,
        int SkippedLinks,
        int DepthLimitedFolders,
        IReadOnlyList<SkippedMountDto> SkippedMounts,
        string? StoppedBy);

    /// <summary>
    /// Breadth-first walk below <paramref name="start"/>. Skips hidden paths, does not descend into links or mount points,
    /// counts unreadable folders. Stops at the scanned-entries limit, the timeout, or when <paramref name="visit"/> returns false.
    /// Client cancellation (request aborted) propagates as <see cref="OperationCanceledException"/>.
    /// </summary>
    private ScanSummary Walk(
        ExplorerContext context,
        GuardedPath start,
        int maxDepth,
        Func<GuardedPath, FileEntryInfo, bool> visit,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(context.Limits.Timeout);
        var token = timeout.Token;

        var source = sources.For(start.Root);
        var mounts = context.MountsOf(start.Root);
        var queue = new Queue<(GuardedPath Folder, int Depth)>();
        queue.Enqueue((start, 0));
        int scanned = 0, unreadable = 0, links = 0, depthLimited = 0;
        var skippedMounts = new List<SkippedMountDto>();
        string? stoppedBy = null;

        try
        {
            while (queue.Count > 0 && stoppedBy is null)
            {
                var (folder, depth) = queue.Dequeue();
                var mountNames = mounts.Where(m => SameSegments(m.ParentSegments, folder.Segments))
                    .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                skippedMounts.AddRange(mountNames.Values.Select(ToSkipped));

                try
                {
                    foreach (var entry in source.EnumerateChildren(folder.Root, folder.FullPath))
                    {
                        token.ThrowIfCancellationRequested();
                        if (mountNames.ContainsKey(entry.Name)
                            || context.IsHidden(folder.Root, [.. folder.Segments, entry.Name]))
                        {
                            continue;
                        }

                        if (++scanned > context.Limits.MaxEntriesScanned)
                        {
                            scanned = context.Limits.MaxEntriesScanned;
                            stoppedBy = ScanStopReasons.MAX_ENTRIES;
                            break;
                        }

                        var childPath = folder.Child(entry.Name, Path.Combine(folder.FullPath, entry.Name));
                        if (!visit(childPath, entry))
                        {
                            stoppedBy = ScanStopReasons.MAX_RESULTS;
                            break;
                        }

                        if (!entry.IsDirectory)
                        {
                            continue;
                        }

                        if (entry.IsLink)
                        {
                            links++;
                        }
                        else if (depth < maxDepth)
                        {
                            queue.Enqueue((childPath, depth + 1));
                        }
                        else
                        {
                            depthLimited++;
                        }
                    }
                }
                catch (Exception ex) when (IsMissing(ex) && (folder.Segments.Count == 0 || HasMountBelow(mounts, folder.Segments)))
                {
                    // Missing root folder counts as empty. A folder on the way to deeper mount points reports those as skipped.
                    skippedMounts.AddRange(mounts
                        .Where(m => m.ParentSegments.Count > folder.Segments.Count && StartsWith(m.ParentSegments, folder.Segments))
                        .Select(ToSkipped));
                }
                catch (Exception ex) when (IsReadFailure(ex))
                {
                    unreadable++;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stoppedBy = ScanStopReasons.TIMEOUT;
        }

        return new ScanSummary(scanned, unreadable, links, depthLimited, skippedMounts, stoppedBy);
    }

    private static SkippedMountDto ToSkipped(FileExplorerMount mount) =>
        new(string.Join('/', mount.Segments), mount.Target.Id, mount.Target.Label, mount.Target.ProviderLabel);

    private static void ApplyMounts(List<TreeNodeDto> items, GuardedPath dir, IReadOnlyList<FileExplorerMount> mounts)
    {
        foreach (var mount in mounts)
        {
            if (SameSegments(mount.ParentSegments, dir.Segments))
            {
                _ = items.RemoveAll(i => i.Name.Equals(mount.Name, StringComparison.OrdinalIgnoreCase));
                items.Add(new TreeNodeDto(mount.Name, JoinPath(dir.Segments, mount.Name), true, null, null, false,
                    new MountDto(mount.Target.Id, mount.Target.Label, mount.Target.ProviderLabel), false));
            }
            else if (mount.ParentSegments.Count > dir.Segments.Count && StartsWith(mount.ParentSegments, dir.Segments))
            {
                string next = mount.ParentSegments[dir.Segments.Count];
                if (!items.Any(i => i.Name.Equals(next, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new TreeNodeDto(next, JoinPath(dir.Segments, next), true, null, null, false, null, true));
                }
            }
        }
    }

    private static bool HasMountBelow(IReadOnlyList<FileExplorerMount> mounts, IReadOnlyList<string> segments) =>
        mounts.Any(m => m.ParentSegments.Count >= segments.Count && StartsWith(m.ParentSegments, segments));

    private static TreeNodeDto ToNode(GuardedPath dir, FileEntryInfo entry) =>
        new(entry.Name, JoinPath(dir.Segments, entry.Name), entry.IsDirectory, entry.Size, entry.ModifiedUtc, entry.IsLink, null, false);

    public static int CompareNodes(TreeNodeDto a, TreeNodeDto b)
    {
        int byKind = b.IsDirectory.CompareTo(a.IsDirectory);
        if (byKind != 0)
        {
            return byKind;
        }

        int byName = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        return byName != 0 ? byName : StringComparer.Ordinal.Compare(a.Name, b.Name);
    }

    /// <summary>
    /// Keyset paging on the sorted listing. The cursor is the last returned key (opaque base64url to the client),
    /// so it stays valid when entries are added or removed between pages, and can later carry a native blob continuation token.
    /// </summary>
    public static IReadOnlyList<TreeNodeDto> ApplyCursor(List<TreeNodeDto> sorted, string? cursor, int pageSize, out string? nextCursor)
    {
        int start = 0;
        if (DecodeCursor(cursor) is { } after)
        {
            start = sorted.FindIndex(n => CompareNodes(n, after) > 0);
            if (start < 0)
            {
                start = sorted.Count;
            }
        }

        var page = sorted.Skip(start).Take(pageSize).ToList();
        nextCursor = start + page.Count < sorted.Count && page.Count > 0 ? EncodeCursor(page[^1]) : null;
        return page;
    }

    public static string EncodeCursor(TreeNodeDto node) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes((node.IsDirectory ? "d|" : "f|") + node.Name))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static TreeNodeDto? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor) || cursor.Length > 2048)
        {
            return null;
        }

        try
        {
            string base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
            string value = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            if (value.Length < 3 || value[1] != '|' || value[0] is not ('d' or 'f'))
            {
                return null;
            }

            return new TreeNodeDto(value[2..], "", value[0] == 'd', null, null, false, null, false);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private ExplorerContext CreateContext()
    {
        var current = options.CurrentValue;
        var hidden = new HiddenPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.HiddenPaths, current.HiddenPaths));
        var sensitive = new SensitivePathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.SensitivePaths, current.SensitivePaths));
        var deleteDisabled = new DeleteDisabledPathMatcher(ListOptionsMerger.Merge(FileExplorerDefaults.DeleteDisabledPaths, current.DeleteDisabledPaths));
        return new ExplorerContext(rootProvider.GetRoots(), hidden, sources, sensitive, deleteDisabled,
            FileSearchLimitsSnapshot.From(current.Search), ClampDownloadBytes(current.Download?.MaxBytes));
    }

    public const long MIN_DOWNLOAD_BYTES = 1024;
    public const long MAX_DOWNLOAD_BYTES = 2L * 1024 * 1024 * 1024;

    public static long ClampDownloadBytes(long? maxBytes) =>
        Math.Clamp(maxBytes ?? new FileExplorerDownloadOptions().MaxBytes, MIN_DOWNLOAD_BYTES, MAX_DOWNLOAD_BYTES);

    private void LogReadFailure(Exception ex, GuardedPath path) =>
        logger.LogWarning(ex, "File Explorer could not read {RootId}:{Path}", path.Root.Id, path.RelativePath);

    private static bool IsMissing(Exception ex) => ex is DirectoryNotFoundException or FileNotFoundException;

    /// <summary>
    /// Read failures to report as unreadable. Blob providers throw their own exception types, so anything but cancellation counts.
    /// </summary>
    private static bool IsReadFailure(Exception ex) => ex is not (OperationCanceledException or OutOfMemoryException);

    private static bool SameSegments(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && StartsWith(a, b);

    private static bool StartsWith(IReadOnlyList<string> path, IReadOnlyList<string> prefix)
    {
        if (prefix.Count > path.Count)
        {
            return false;
        }

        for (int i = 0; i < prefix.Count; i++)
        {
            if (!path[i].Equals(prefix[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string JoinPath(IReadOnlyList<string> segments, string name) =>
        segments.Count == 0 ? name : string.Join('/', segments) + "/" + name;

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>
    /// One request's view of the options and roots. Lists are matched against the root-relative path and against the path from
    /// every enclosing root (<see cref="PathGuard.EnclosingPrefixes"/>), so a file reached through a nested root (web root inside
    /// the content root, a mapped path below <c>App_Data</c>) gets the same hidden / sensitive / delete-disabled answer.
    /// Roots that sit in a hidden folder of an enclosing root are left out.
    /// </summary>
    private sealed class ExplorerContext
    {
        private readonly Dictionary<string, IReadOnlyList<FileExplorerMount>> mounts = [];
        private readonly Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> prefixes;
        private readonly PathGuard guard;
        private readonly SensitivePathMatcher sensitive;
        private readonly DeleteDisabledPathMatcher deleteDisabled;

        public ExplorerContext(
            IReadOnlyList<FileExplorerRoot> allRoots,
            HiddenPathMatcher hidden,
            IReparsePointProbe probe,
            SensitivePathMatcher sensitive,
            DeleteDisabledPathMatcher deleteDisabled,
            FileSearchLimitsSnapshot limits,
            long maxDownloadBytes)
        {
            prefixes = allRoots.ToDictionary(r => r.Id, r => FileExplorerRootProvider.GetEnclosingPrefixes(r, allRoots), StringComparer.Ordinal);
            guard = new PathGuard(hidden, probe) { EnclosingPrefixes = r => PrefixesOf(r) };
            Roots = [.. allRoots.Where(r => !guard.IsHidden(r, []))];
            this.sensitive = sensitive;
            this.deleteDisabled = deleteDisabled;
            Limits = limits;
            MaxDownloadBytes = maxDownloadBytes;
        }

        public IReadOnlyList<FileExplorerRoot> Roots { get; }
        public FileSearchLimitsSnapshot Limits { get; }
        public long MaxDownloadBytes { get; }

        public bool IsHidden(FileExplorerRoot root, IReadOnlyList<string> segments) => guard.IsHidden(root, segments);

        /// <summary>
        /// First sensitive pattern matching the path from this root or any enclosing root; null when not sensitive.
        /// </summary>
        public string? SensitiveMatch(FileExplorerRoot root, IReadOnlyList<string> segments) =>
            PathGuard.ScopedPaths(PrefixesOf(root), segments).Select(sensitive.FindMatch).FirstOrDefault(m => m is not null);

        /// <summary>
        /// First delete-disabled entry matching the path from this root or any enclosing root; null when deletable.
        /// </summary>
        public string? DeleteDisabledMatch(FileExplorerRoot root, IReadOnlyList<string> segments) =>
            PathGuard.ScopedPaths(PrefixesOf(root), segments).Select(deleteDisabled.FindMatch).FirstOrDefault(m => m is not null);

        public PathGuardResult Resolve(string? rootId, string? relativePath)
        {
            var root = Roots.FirstOrDefault(r => string.Equals(r.Id, rootId, StringComparison.Ordinal));
            return root is null ? PathGuardResult.Fail(PathErrorCode.UnknownRoot) : guard.Resolve(root, relativePath);
        }

        private IReadOnlyList<IReadOnlyList<string>> PrefixesOf(FileExplorerRoot root) =>
            prefixes.TryGetValue(root.Id, out var result) ? result : [];

        public IReadOnlyList<FileExplorerMount> MountsOf(FileExplorerRoot root)
        {
            if (!mounts.TryGetValue(root.Id, out var result))
            {
                result = FileExplorerRootProvider.GetMounts(root, Roots);
                mounts[root.Id] = result;
            }

            return result;
        }
    }
}
