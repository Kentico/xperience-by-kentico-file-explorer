using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Search;

/// <summary>
/// Search input from the client. Every field is validated by <see cref="FileSearchRequestValidator"/>.
/// </summary>
/// <param name="RootId">Root to search in.</param>
/// <param name="Path">Root-relative folder (scope). Empty = root.</param>
/// <param name="Query">Name text (contains) or glob (<c>*</c>, <c>?</c>), e.g. <c>*.cshtml</c>. Empty = any name.</param>
/// <param name="IncludeSubfolders">Search below the scope folder too.</param>
/// <param name="Extensions">File extensions, e.g. <c>.cshtml</c> or <c>cshtml</c>.</param>
/// <param name="MinSize">Minimum file size in bytes.</param>
/// <param name="MaxSize">Maximum file size in bytes.</param>
/// <param name="ModifiedFrom">Modified on or after (UTC).</param>
/// <param name="ModifiedTo">Modified on or before (UTC).</param>
/// <param name="MaxResults">Requested result count, capped by the configured limit.</param>
public sealed record FileSearchRequest(
    string? RootId,
    string? Path,
    string? Query,
    bool IncludeSubfolders,
    string[]? Extensions,
    long? MinSize,
    long? MaxSize,
    DateTime? ModifiedFrom,
    DateTime? ModifiedTo,
    int? MaxResults);

public enum NameMatchKind
{
    Any,
    Text,
    Glob,
}

/// <summary>
/// A validated search. Built only by <see cref="FileSearchRequestValidator"/>.
/// </summary>
public sealed record FileSearchCriteria(
    string RootId,
    string Path,
    NameMatchKind MatchKind,
    string Query,
    bool IncludeSubfolders,
    IReadOnlySet<string> Extensions,
    long? MinSize,
    long? MaxSize,
    DateTime? ModifiedFrom,
    DateTime? ModifiedTo,
    int MaxResults)
{
    /// <summary>
    /// True when only files can match (size or extension filters set).
    /// </summary>
    public bool FilesOnly => Extensions.Count > 0 || MinSize is not null || MaxSize is not null;
}

public sealed record FileSearchValidation(FileSearchCriteria? Criteria, IReadOnlyList<FileSearchFieldError> Errors)
{
    public bool IsValid => Criteria is not null && Errors.Count == 0;
}

public sealed record FileSearchFieldError(string Field, string Message);

public sealed record SearchResultItemDto(
    string RootId,
    string Path,
    string Name,
    bool IsDirectory,
    long? Size,
    DateTime? ModifiedUtc);

public sealed record FileSearchResult(
    IReadOnlyList<SearchResultItemDto> Items,
    int EntriesScanned,
    int UnreadableFolders,
    int SkippedLinks,
    IReadOnlyList<SkippedMountDto> SkippedMounts,
    string? StoppedBy,
    bool DepthLimited,
    long ElapsedMs,
    IReadOnlyList<FileSearchFieldError> ValidationErrors,
    FileExplorerError? Error);
