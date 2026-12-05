using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.Extensions.FileSystemGlobbing;

namespace Kentico.Xperience.Labs.FileExplorer.Search;

/// <summary>
/// Validates <see cref="FileSearchRequest"/> field by field and clamps limits.
/// </summary>
public static class FileSearchRequestValidator
{
    public const int MAX_EXTENSIONS = 20;
    public const int MAX_EXTENSION_LENGTH = 16;
    public const int MAX_ROOT_ID_LENGTH = 200;

    public static FileSearchValidation Validate(FileSearchRequest? request, FileSearchLimitsSnapshot limits)
    {
        var errors = new List<FileSearchFieldError>();
        if (request is null)
        {
            return new(null, [new("request", "Search input is missing.")]);
        }

        string rootId = request.RootId?.Trim() ?? "";
        if (rootId.Length is 0 or > MAX_ROOT_ID_LENGTH)
        {
            errors.Add(new("rootId", "Select a root."));
        }

        string path = request.Path ?? "";
        if (path.Length > PathGuard.MAX_RELATIVE_PATH_LENGTH || path.Any(char.IsControl))
        {
            errors.Add(new("path", "The search folder is not valid."));
        }

        string query = request.Query?.Trim() ?? "";
        var matchKind = NameMatchKind.Any;
        if (query.Length > limits.MaxPatternLength)
        {
            errors.Add(new("query", $"Use at most {limits.MaxPatternLength} characters."));
        }
        else if (query.Length > 0)
        {
            if (query.Any(char.IsControl) || query.IndexOfAny(['/', '\\', ':', '"', '<', '>', '|']) >= 0)
            {
                errors.Add(new("query", "Search matches names only: do not use path separators or : \" < > |."));
            }
            else if (query.Contains("**", StringComparison.Ordinal))
            {
                errors.Add(new("query", "Use * or ?, not **. Turn on \"Include subfolders\" to search below the folder."));
            }
            else
            {
                matchKind = query.IndexOfAny(['*', '?']) >= 0 ? NameMatchKind.Glob : NameMatchKind.Text;
            }
        }

        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] rawExtensions = request.Extensions ?? [];
        if (rawExtensions.Length > MAX_EXTENSIONS)
        {
            errors.Add(new("extensions", $"Use at most {MAX_EXTENSIONS} extensions."));
        }
        else
        {
            foreach (string raw in rawExtensions)
            {
                string ext = (raw ?? "").Trim().TrimStart('*').TrimStart('.');
                if (ext.Length == 0)
                {
                    continue;
                }

                if (ext.Length > MAX_EXTENSION_LENGTH || !ext.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
                {
                    errors.Add(new("extensions", "Extensions use letters, digits, '.', '_' and '-' only."));
                    break;
                }

                _ = extensions.Add("." + ext);
            }
        }

        if (request.MinSize is < 0)
        {
            errors.Add(new("minSize", "Minimum size can't be negative."));
        }

        if (request.MaxSize is < 0)
        {
            errors.Add(new("maxSize", "Maximum size can't be negative."));
        }

        if (request.MinSize is { } min && request.MaxSize is { } max && min > max)
        {
            errors.Add(new("maxSize", "Maximum size must be at least the minimum size."));
        }

        if (request.ModifiedFrom is { } from && request.ModifiedTo is { } to && from > to)
        {
            errors.Add(new("modifiedTo", "\"Modified to\" must be after \"Modified from\"."));
        }

        int maxResults = limits.MaxResults;
        if (request.MaxResults is { } requested)
        {
            if (requested < 1)
            {
                errors.Add(new("maxResults", "Ask for at least one result."));
            }
            else
            {
                maxResults = Math.Min(requested, limits.MaxResults);
            }
        }

        if (errors.Count > 0)
        {
            return new(null, errors);
        }

        return new(new FileSearchCriteria(
            rootId,
            path,
            matchKind,
            query,
            request.IncludeSubfolders,
            extensions,
            request.MinSize,
            request.MaxSize,
            ToUtc(request.ModifiedFrom),
            ToUtc(request.ModifiedTo),
            maxResults), []);
    }

    /// <summary>
    /// Builds the name predicate. Globs use <see cref="Matcher"/> on the name only.
    /// </summary>
    public static Func<string, bool> CreateNameMatcher(FileSearchCriteria criteria)
    {
        switch (criteria.MatchKind)
        {
            case NameMatchKind.Text:
                string text = criteria.Query;
                return name => name.Contains(text, StringComparison.OrdinalIgnoreCase);
            case NameMatchKind.Glob:
                var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
                _ = matcher.AddInclude(criteria.Query);
                return name => matcher.Match(name).HasMatches;
            case NameMatchKind.Any:
            default:
                return _ => true;
        }
    }

    private static DateTime? ToUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Unspecified } v => DateTime.SpecifyKind(v, DateTimeKind.Utc),
        { } v => v.ToUniversalTime(),
    };
}

/// <summary>
/// Search limits after clamping configured values to hard maximums.
/// </summary>
public sealed record FileSearchLimitsSnapshot(
    int MaxResults,
    int MaxDepth,
    int MaxEntriesScanned,
    TimeSpan Timeout,
    int MaxPatternLength,
    int PageSize,
    int MaxFolderEntries)
{
    public const int HARD_MAX_RESULTS = 2_000;
    public const int HARD_MAX_DEPTH = 64;
    public const int HARD_MAX_ENTRIES_SCANNED = 1_000_000;
    public const int HARD_MAX_TIMEOUT_SECONDS = 120;
    public const int HARD_MAX_PATTERN_LENGTH = 512;
    public const int HARD_MAX_PAGE_SIZE = 1_000;
    public const int HARD_MAX_FOLDER_ENTRIES = 200_000;

    public static FileSearchLimitsSnapshot From(FileExplorerSearchLimits? limits)
    {
        var l = limits ?? new FileExplorerSearchLimits();
        return new(
            Math.Clamp(l.MaxResults, 1, HARD_MAX_RESULTS),
            Math.Clamp(l.MaxDepth, 0, HARD_MAX_DEPTH),
            Math.Clamp(l.MaxEntriesScanned, 1, HARD_MAX_ENTRIES_SCANNED),
            TimeSpan.FromSeconds(Math.Clamp(l.TimeoutSeconds, 1, HARD_MAX_TIMEOUT_SECONDS)),
            Math.Clamp(l.MaxPatternLength, 1, HARD_MAX_PATTERN_LENGTH),
            Math.Clamp(l.PageSize, 1, HARD_MAX_PAGE_SIZE),
            Math.Clamp(l.MaxFolderEntries, 1, HARD_MAX_FOLDER_ENTRIES));
    }
}
