namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

public enum PathErrorCode
{
    None,
    UnknownRoot,
    InvalidPath,
    OutsideRoot,

    /// <summary>
    /// Hidden-list match. Reported to the client as not found.
    /// </summary>
    Hidden,

    /// <summary>
    /// A symlink or junction on the way. Links are never followed.
    /// </summary>
    Link,
    NotFound,
    Unreadable,
}

/// <summary>
/// A path checked by <see cref="PathGuard"/>.
/// </summary>
/// <param name="Root">The root.</param>
/// <param name="FullPath">Full path inside <paramref name="Root"/>.</param>
/// <param name="Segments">Root-relative segments (empty = root).</param>
public sealed record GuardedPath(FileExplorerRoot Root, string FullPath, IReadOnlyList<string> Segments)
{
    /// <summary>
    /// Root-relative path with <c>/</c> separators, no leading slash. Empty for the root.
    /// </summary>
    public string RelativePath => string.Join('/', Segments);

    public string Name => Segments.Count == 0 ? Root.Label : Segments[^1];

    public GuardedPath Child(string name, string fullPath) => new(Root, fullPath, [.. Segments, name]);
}

public sealed record PathGuardResult(GuardedPath? Path, PathErrorCode Error)
{
    public bool IsSuccess => Path is not null && Error == PathErrorCode.None;

    public static PathGuardResult Ok(GuardedPath path) => new(path, PathErrorCode.None);

    public static PathGuardResult Fail(PathErrorCode error) => new(null, error);
}

/// <summary>
/// Reports whether a path is a symlink / junction (reparse point). Separate for tests.
/// </summary>
public interface IReparsePointProbe
{
    /// <summary>
    /// True when <paramref name="fullPath"/> exists and is a reparse point. False when missing or unreadable.
    /// </summary>
    public bool IsReparsePoint(FileExplorerRoot root, string fullPath);
}

/// <summary>
/// The one place every user-supplied path goes through. The client sends a root id and a root-relative path,
/// never an absolute path. Rejects <c>..</c>, rooted paths, invalid names, escapes, hidden paths and links.
/// </summary>
public sealed class PathGuard(HiddenPathMatcher hiddenPaths, IReparsePointProbe reparsePointProbe)
{
    public const int MAX_RELATIVE_PATH_LENGTH = 1024;

    private static readonly char[] invalidSegmentChars =
        [.. Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*']).Distinct()];

    private readonly HiddenPathMatcher hiddenPaths = hiddenPaths;
    private readonly IReparsePointProbe reparsePointProbe = reparsePointProbe;

    /// <summary>
    /// Path comparison used for containment. Case-insensitive on Windows (and macOS), ordinal elsewhere.
    /// </summary>
    public static StringComparison PathComparison { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public PathGuardResult Resolve(FileExplorerRoot root, string? relativePath)
    {
        string raw = relativePath ?? "";
        if (raw.Length > MAX_RELATIVE_PATH_LENGTH || raw.Any(char.IsControl))
        {
            return PathGuardResult.Fail(PathErrorCode.InvalidPath);
        }

        string[] segments = raw.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in segments)
        {
            if (segment is "." or "..")
            {
                return PathGuardResult.Fail(PathErrorCode.OutsideRoot);
            }

            // Windows trims trailing dots/spaces ("secrets.json." opens "secrets.json"), which would dodge the hidden list.
            if (segment.IndexOfAny(invalidSegmentChars) >= 0 || segment.EndsWith('.') || segment.EndsWith(' ') || segment.Trim().Length == 0)
            {
                return PathGuardResult.Fail(PathErrorCode.InvalidPath);
            }

            // Windows 8.3 short names ("APPSET~1.JSO" opens "appsettings.json") would dodge every name list.
            if (RejectShortNames && LooksLikeShortName(segment))
            {
                return PathGuardResult.Fail(PathErrorCode.InvalidPath);
            }
        }

        string rootFull = NormalizeRoot(root.FullPath);
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine([rootFull, .. segments]));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return PathGuardResult.Fail(PathErrorCode.InvalidPath);
        }

        if (!IsInside(rootFull, fullPath))
        {
            return PathGuardResult.Fail(PathErrorCode.OutsideRoot);
        }

        if (IsHidden(root, segments))
        {
            return PathGuardResult.Fail(PathErrorCode.Hidden);
        }

        // Each folder from the root down: a link anywhere on the way is not followed.
        string current = rootFull;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            if (reparsePointProbe.IsReparsePoint(root, current))
            {
                return PathGuardResult.Fail(PathErrorCode.Link);
            }
        }

        return PathGuardResult.Ok(new GuardedPath(root with { FullPath = rootFull }, fullPath, segments));
    }

    /// <summary>
    /// Root-relative segments of the given root inside each enclosing root (e.g. <c>["wwwroot"]</c> for the web root inside
    /// the content root). Lists are matched against the path from every enclosing root too, so an entry written for the outer root
    /// still applies when the same file is reached through the inner one. Empty by default.
    /// </summary>
    public Func<FileExplorerRoot, IReadOnlyList<IReadOnlyList<string>>> EnclosingPrefixes { get; init; } = _ => [];

    /// <summary>
    /// Hidden from <paramref name="root"/> or from any enclosing root. A match timeout counts as hidden.
    /// </summary>
    public bool IsHidden(FileExplorerRoot root, IReadOnlyList<string> segments)
    {
        try
        {
            return ScopedPaths(EnclosingPrefixes(root), segments).Any(hiddenPaths.IsHidden);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// <paramref name="segments"/>, then each enclosing prefix + <paramref name="segments"/>.
    /// </summary>
    public static IEnumerable<IReadOnlyList<string>> ScopedPaths(IReadOnlyList<IReadOnlyList<string>> prefixes, IReadOnlyList<string> segments)
    {
        yield return segments;
        foreach (var prefix in prefixes)
        {
            yield return [.. prefix, .. segments];
        }
    }

    /// <summary>
    /// Whether 8.3 short-name lookalikes are rejected. On for Windows, where the file system resolves them.
    /// </summary>
    public bool RejectShortNames { get; init; } = OperatingSystem.IsWindows();

    /// <summary>
    /// A <c>~</c> followed by a digit: the shape of an 8.3 short name (<c>PROGRA~1</c>, <c>APPSET~1.JSO</c>).
    /// Such names are rejected on Windows, so a real file named like that can't be opened (rare; documented).
    /// </summary>
    public static bool LooksLikeShortName(string segment)
    {
        int tilde = segment.IndexOf('~');
        while (tilde >= 0)
        {
            if (tilde + 1 < segment.Length && char.IsAsciiDigit(segment[tilde + 1]))
            {
                return true;
            }

            tilde = segment.IndexOf('~', tilde + 1);
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="fullPath"/> is <paramref name="rootFull"/> or below it.
    /// </summary>
    public static bool IsInside(string rootFull, string fullPath)
    {
        string root = NormalizeRoot(rootFull);
        string path = NormalizeRoot(fullPath);

        return path.Equals(root, PathComparison)
            || path.StartsWith(root + Path.DirectorySeparatorChar, PathComparison);
    }

    public static string NormalizeRoot(string rootFullPath) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFullPath));
}
