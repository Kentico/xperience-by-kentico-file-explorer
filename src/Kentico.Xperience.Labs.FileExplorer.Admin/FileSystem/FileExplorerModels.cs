namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// Error sent to the client. Messages are fixed strings: never raw exception text (it leaks server paths).
/// </summary>
public sealed record FileExplorerError(string Code, string Message)
{
    public static FileExplorerError From(PathErrorCode code) => code switch
    {
        PathErrorCode.UnknownRoot => new("unknownRoot", "This root is not available."),
        PathErrorCode.InvalidPath => new("invalidPath", "The path is not valid."),
        PathErrorCode.OutsideRoot => new("outsideRoot", "The path is outside of the allowed roots."),
        PathErrorCode.Link => new("link", "Links (symlinks, junctions) are not followed."),
        PathErrorCode.Unreadable => new("unreadable", "The item can't be read."),
        // Hidden paths are reported like missing ones so the response does not confirm they exist.
        PathErrorCode.NotFound or PathErrorCode.Hidden or PathErrorCode.None => new("notFound", "The item was not found."),
        _ => new("notFound", "The item was not found."),
    };

    public static FileExplorerError Sensitive { get; } =
        new("sensitive", "This file is sensitive. Viewing it needs the View sensitive contents permission.");

    public static FileExplorerError NotAFile { get; } = new("notAFile", "Only file contents can be viewed.");

    public static FileExplorerError NoViewer { get; } = new("noViewer", "There is no viewer for this file type.");

    public static FileExplorerError Binary { get; } = new("binary", "The file looks binary, so it is not shown as text.");

    public static FileExplorerError TooLarge { get; } = new("tooLarge", "The file is larger than the preview limit.");

    public static FileExplorerError NotAFileDownload { get; } = new("notAFile", "Only single files can be downloaded.");

    public static FileExplorerError SensitiveDownload { get; } =
        new("sensitive", "This file is sensitive. Downloading it needs the View sensitive contents permission.");

    public static FileExplorerError TooLargeToDownload { get; } = new("tooLarge", "The file is larger than the download limit.");

    public static FileExplorerError DownloadExpired { get; } =
        new("downloadExpired", "The download link expired. Start the download again.");

    /// <summary>
    /// The path is at or below another root's mount point: it is read (and listed) only from that root, so that root's lists apply.
    /// </summary>
    public static FileExplorerError InMount { get; } =
        new("inMount", "This path belongs to another root (a mapped path). Open it from that root.");

    public static FileExplorerError DeleteTurnedOff { get; } = new("deleteOff", "Delete disabled globally.");

    public static FileExplorerError DeleteNotPermitted { get; } = new("deleteNotPermitted", "Deleting files needs the Delete files permission.");

    public static FileExplorerError NotAFileDelete { get; } = new("notAFile", "Only single files can be deleted.");

    public static FileExplorerError DeleteSensitive { get; } =
        new("sensitive", "This file is sensitive. Deleting it needs the View sensitive contents permission too.");

    public static FileExplorerError DeleteFailed { get; } = new("deleteFailed", "The file could not be deleted.");

    public static FileExplorerError UnknownStorageProvider { get; } = new("unknownStorage", "This storage is not available.");

    public static FileExplorerError NoStorageAccount { get; } =
        new("noStorageAccount", "No account for this storage is configured in this environment.");

    public static FileExplorerError StorageUnavailable { get; } = new("storageUnavailable", "The storage account could not be read.");

    /// <summary>
    /// The item is reachable through a registered path: it is read, downloaded and deleted from the Files tab, where that root's rules apply.
    /// </summary>
    public static FileExplorerError MappedItem { get; } =
        new("mapped", "This item is in a mapped path. Open it from the Files tab.");

    public static FileExplorerError MappingsUnresolved { get; } =
        new("mappingsUnresolved", "Delete disabled: a registered storage path could not be resolved, so this item may be in use.");

    public static FileExplorerError ItemChanged { get; } =
        new("changed", "The item changed while it was read. Load it again.");

    /// <summary>
    /// Delete-disabled list match. The pattern comes from configuration, not from the file system.
    /// </summary>
    public static FileExplorerError DeleteDisabled(string pattern) =>
        new("deleteDisabled", $"Delete disabled (rule: {pattern}).");
}

/// <summary>
/// A file that passed the download checks.
/// </summary>
public sealed record FileDownloadInfo(string RootId, string Path, string Name, long? Size, bool Sensitive);

public sealed record FileDownloadCheckResult(FileDownloadInfo? File, FileExplorerError? Error);

/// <summary>
/// An open download. The caller streams and disposes <see cref="Stream"/>.
/// </summary>
public sealed record FileDownloadOpenResult(FileDownloadInfo? File, Stream? Stream, long MaxBytes, FileExplorerError? Error);

public sealed record FileDeleteResult(string RootId, string Path, bool Deleted, long ElapsedMs, FileExplorerError? Error);

/// <summary>
/// A tree root. <c>InstanceLocal</c>: files exist only on the instance serving the request; other instances can differ.
/// </summary>
public sealed record RootDto(
    string Id,
    string Label,
    string Kind,
    string Provider,
    string? RegisteredPath,
    string? PathType,
    bool InstanceLocal);

public sealed record MountDto(string RootId, string Label, string Provider);

/// <summary>
/// One tree node. <paramref name="Mount"/> is set for mount points (another root nested here);
/// <paramref name="IsVirtual"/> for folders that exist only to reach a mount point.
/// </summary>
public sealed record TreeNodeDto(
    string Name,
    string Path,
    bool IsDirectory,
    long? Size,
    DateTime? ModifiedUtc,
    bool IsLink,
    MountDto? Mount,
    bool IsVirtual);

public sealed record ListChildrenResult(
    string RootId,
    string Path,
    IReadOnlyList<TreeNodeDto> Items,
    string? NextCursor,
    bool Truncated,
    long ElapsedMs,
    FileExplorerError? Error)
{
    /// <summary>
    /// Web farm server that listed the folder (set by the page).
    /// </summary>
    public string? ServerName { get; init; }
}

public sealed record FileDetailsDto(
    string RootId,
    string RootLabel,
    string Name,
    string Path,
    string FullPath,
    bool IsDirectory,
    string Type,
    string? Extension,
    long? Size,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc,
    FileAttributeFlags? Attributes,
    string Provider,
    bool IsLink,
    bool IsVirtual,
    string? RegisteredPath,
    string? PathType,
    StorageDetails? Storage,
    IReadOnlyList<string> Notes,
    string ContentKind,
    string? SensitiveBy,
    string? DeleteDisabledBy = null);

/// <summary>
/// External (blob) storage settings of the <c>CMS.IO</c> provider mapped to the item's path. Null for local storage.
/// </summary>
/// <param name="ProviderName">Provider name, e.g. "Azure".</param>
/// <param name="Container">Container (Azure) or bucket (S3); <c>CustomRootPath</c> of the provider, null when the default is used.</param>
/// <param name="PublicContainer">Whether the container allows public read access; null when not set on the provider.</param>
/// <param name="IsSharedStorage">Whether the storage is shared between instances.</param>
public sealed record StorageDetails(
    string ProviderName,
    string? Container,
    bool? PublicContainer,
    bool IsSharedStorage);

public sealed record FileDetailsResult(FileDetailsDto? Details, long ElapsedMs, FileExplorerError? Error);

/// <summary>
/// A nested root skipped by a scan (search or folder size). Search it separately.
/// </summary>
public sealed record SkippedMountDto(string Path, string RootId, string Label, string Provider);

/// <summary>
/// Why a scan stopped early. Null when it completed.
/// </summary>
public static class ScanStopReasons
{
    public const string MAX_RESULTS = "maxResults";
    public const string MAX_ENTRIES = "maxEntriesScanned";
    public const string TIMEOUT = "timeout";
}

public sealed record FolderStatsResult(
    int FileCount,
    int FolderCount,
    long TotalSize,
    int EntriesScanned,
    int UnreadableFolders,
    int SkippedLinks,
    int MaxDepthReachedFolders,
    IReadOnlyList<SkippedMountDto> SkippedMounts,
    string? StoppedBy,
    long ElapsedMs,
    FileExplorerError? Error);
