using System.Text.RegularExpressions;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// The sensitive list: regular expressions matched against the root-relative path (<c>/</c> separators, no leading <c>/</c>).
/// Case-insensitive. Fails closed: an invalid pattern, or one that times out, counts as a match.
/// </summary>
public sealed class SensitivePathMatcher
{
    private static readonly TimeSpan matchTimeout = TimeSpan.FromMilliseconds(100);

    private readonly List<(string Pattern, Regex? Rule)> rules = [];

    public SensitivePathMatcher(IEnumerable<string> patterns)
    {
        foreach (string raw in patterns)
        {
            string pattern = raw.Trim();
            if (pattern.Length == 0)
            {
                continue;
            }

            Regex? rule;
            try
            {
                rule = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeout);
            }
            catch (ArgumentException)
            {
                // Invalid pattern: matches everything, so a typo never makes a sensitive file unaudited.
                rule = null;
            }

            rules.Add((pattern, rule));
        }
    }

    /// <summary>
    /// The first pattern (as configured) matching <paramref name="relativeSegments"/>, or null when the file is not sensitive.
    /// </summary>
    public string? FindMatch(IReadOnlyList<string> relativeSegments)
    {
        string path = string.Join('/', relativeSegments);
        foreach (var (pattern, rule) in rules)
        {
            if (rule is null)
            {
                return pattern;
            }

            try
            {
                if (rule.IsMatch(path))
                {
                    return pattern;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                return pattern;
            }
        }

        return null;
    }

    public bool IsSensitive(IReadOnlyList<string> relativeSegments) => FindMatch(relativeSegments) is not null;
}
