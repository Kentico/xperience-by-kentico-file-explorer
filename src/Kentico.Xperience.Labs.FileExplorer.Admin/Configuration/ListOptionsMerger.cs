namespace Kentico.Xperience.Labs.FileExplorer.Configuration;

/// <summary>
/// Applies <see cref="ListOptions"/> to built-in defaults.
/// </summary>
public static class ListOptionsMerger
{
    /// <summary>
    /// (<see cref="ListOptions.Replace"/> ?? <paramref name="defaults"/>) - <see cref="ListOptions.Remove"/> + <see cref="ListOptions.Add"/>.
    /// Trims entries, drops blanks and case-insensitive duplicates, keeps first-seen order. No logging.
    /// </summary>
    public static IReadOnlyList<string> Merge(IEnumerable<string> defaults, ListOptions? options)
    {
        var baseList = options?.Replace ?? defaults;
        var remove = new HashSet<string>(Clean(options?.Remove ?? []), StringComparer.OrdinalIgnoreCase);

        // Distinct keeps the first-seen entry and order.
        return Clean(baseList)
            .Where(e => !remove.Contains(e))
            .Concat(Clean(options?.Add ?? []))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IEnumerable<string> Clean(IEnumerable<string?> entries) =>
        entries.Select(e => e?.Trim() ?? "").Where(e => e.Length > 0);
}
