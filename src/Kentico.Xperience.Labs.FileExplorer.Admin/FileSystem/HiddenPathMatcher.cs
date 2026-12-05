using System.Text.RegularExpressions;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// Matches root-relative paths against the hidden list. Case-insensitive.
/// Entry without <c>/</c>: matches any path segment by name (<c>*</c>, <c>?</c> wildcards).
/// Entry with <c>/</c>: matches that root-relative path and everything below it (wildcards per segment).
/// </summary>
public sealed class HiddenPathMatcher
{
    private readonly List<(string Entry, Regex Rule)> nameRules = [];
    private readonly List<(string Entry, Regex[] Rule)> pathRules = [];

    public HiddenPathMatcher(IEnumerable<string> entries)
    {
        foreach (string raw in entries)
        {
            string entry = raw.Replace('\\', '/').Trim().Trim('/');
            if (entry.Length == 0)
            {
                continue;
            }

            if (entry.Contains('/'))
            {
                pathRules.Add((entry, [.. entry.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(ToRegex)]));
            }
            else
            {
                nameRules.Add((entry, ToRegex(entry)));
            }
        }
    }

    /// <summary>
    /// True when the name alone is hidden (any name rule matches).
    /// </summary>
    public bool IsHiddenName(string name) => FindNameMatch(name) is not null;

    /// <summary>
    /// True when any segment of <paramref name="relativeSegments"/> is hidden, or a path rule matches a prefix of it.
    /// </summary>
    public bool IsHidden(IReadOnlyList<string> relativeSegments) => FindMatch(relativeSegments) is not null;

    /// <summary>
    /// The first list entry matching <paramref name="relativeSegments"/> (as configured, <c>/</c> separators), or null.
    /// </summary>
    public string? FindMatch(IReadOnlyList<string> relativeSegments)
    {
        foreach (string segment in relativeSegments)
        {
            if (FindNameMatch(segment) is { } entry)
            {
                return entry;
            }
        }

        foreach (var (entry, rule) in pathRules)
        {
            if (rule.Length > relativeSegments.Count)
            {
                continue;
            }

            bool match = true;
            for (int i = 0; i < rule.Length; i++)
            {
                if (!rule[i].IsMatch(relativeSegments[i]))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return entry;
            }
        }

        return null;
    }

    private string? FindNameMatch(string name)
    {
        foreach (var (entry, rule) in nameRules)
        {
            if (rule.IsMatch(name))
            {
                return entry;
            }
        }

        return null;
    }

    private static Regex ToRegex(string wildcard) =>
        new("^" + Regex.Escape(wildcard).Replace("\\*", ".*").Replace("\\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
}

