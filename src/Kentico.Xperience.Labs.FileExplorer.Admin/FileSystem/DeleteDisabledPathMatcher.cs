using System.Text.RegularExpressions;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// The delete-disabled list: files that are never deleted, by anyone. Same syntax as the hidden list
/// (entry without <c>/</c> = any file or folder name on the path, <c>*</c> and <c>?</c> wildcards;
/// entry with <c>/</c> = root-relative path and everything below it). Case-insensitive, <c>\</c> and <c>/</c> both separate.
/// Fails closed: an invalid entry (<c>.</c> / <c>..</c> segments, segments with trailing dots or leading/trailing spaces,
/// 8.3 short-name shapes on Windows, characters no file name can hold, control characters)
/// or a match timeout counts as a match, so a typo blocks deletes instead of allowing them.
/// </summary>
public sealed class DeleteDisabledPathMatcher
{
    private static readonly char[] invalidEntryChars = ['<', '>', ':', '"', '|'];

    private readonly HiddenPathMatcher valid;
    private readonly string? firstInvalid;

    public DeleteDisabledPathMatcher(IEnumerable<string> entries)
    {
        var validEntries = new List<string>();
        foreach (string raw in entries)
        {
            string entry = raw.Replace('\\', '/').Trim().Trim('/');
            if (entry.Length == 0)
            {
                continue;
            }

            if (IsValid(entry))
            {
                validEntries.Add(entry);
            }
            else
            {
                firstInvalid ??= raw.Trim();
            }
        }

        valid = new HiddenPathMatcher(validEntries);
    }

    /// <summary>
    /// The first entry (as configured) that blocks deleting <paramref name="relativeSegments"/>, or null when it may be deleted.
    /// </summary>
    public string? FindMatch(IReadOnlyList<string> relativeSegments)
    {
        if (firstInvalid is not null)
        {
            return firstInvalid;
        }

        try
        {
            return valid.FindMatch(relativeSegments);
        }
        catch (RegexMatchTimeoutException)
        {
            return "(match timeout)";
        }
    }

    public bool IsDisabled(IReadOnlyList<string> relativeSegments) => FindMatch(relativeSegments) is not null;

    private static bool IsValid(string entry)
    {
        if (entry.Any(char.IsControl) || entry.IndexOfAny(invalidEntryChars) >= 0)
        {
            return false;
        }

        // A segment no real path can have (PathGuard rejects it) would never match, so it counts as invalid.
        return entry.Split('/').All(segment =>
            segment.Trim().Length > 0
            && segment is not ("." or "..")
            && !segment.EndsWith('.')
            && !segment.EndsWith(' ')
            && !segment.StartsWith(' ')
            && !(OperatingSystem.IsWindows() && PathGuard.LooksLikeShortName(segment)));
    }
}
