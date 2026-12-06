namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// Why an item is (not) visible in the mapped-roots tree.
/// </summary>
public static class ItemClassificationReasons
{
    /// <summary>
    /// Under a registered path's container and prefix, and CMS.IO can address its name: visible in the tree.
    /// </summary>
    public const string MAPPED = "mapped";

    /// <summary>
    /// No registered path uses this container.
    /// </summary>
    public const string UNUSED_CONTAINER = "unusedContainer";

    /// <summary>
    /// The container is used, but no registered path's prefix covers this item.
    /// </summary>
    public const string NO_MAPPING = "noMapping";

    /// <summary>
    /// Under a registered prefix in this container, but a more specific registered path is served from somewhere else
    /// (another container or the local file system), so CMS.IO never reads this item.
    /// </summary>
    public const string SHADOWED = "shadowed";

    /// <summary>
    /// Under a registered prefix, but CMS.IO can't address the name (it lower-cases paths and joins single segments with <c>/</c>).
    /// </summary>
    public const string NOT_ADDRESSABLE = "notAddressable";
}

/// <param name="Reason">One of <see cref="ItemClassificationReasons"/>.</param>
/// <param name="Mapping">The registered path that serves the item (<see cref="ItemClassificationReasons.MAPPED"/>), or that shadows it
/// (<see cref="ItemClassificationReasons.SHADOWED"/>) or would serve it (<see cref="ItemClassificationReasons.NOT_ADDRESSABLE"/>).</param>
public sealed record ItemClassification(string Reason, StorageItemMapping? Mapping)
{
    public bool IsMapped => Reason == ItemClassificationReasons.MAPPED;
}

/// <summary>
/// Classifies items as mapped (reachable through a registered storage path, so already in the tree) or unmapped. Pure: no storage access.
/// </summary>
/// <remarks>
/// Rule (CMS.IO + Kentico.Xperience.AzureStorage 31.11, same shape for other external CMS.IO providers): for a path below the content
/// root, CMS.IO picks the provider mapped to the longest matching registered path. The provider reads its container and an item name
/// built from the path: lower-cased, relative to the application root, <c>/</c> separators, trimmed of <c>/</c>. So an item is mapped
/// when the longest registered prefix covering its lower-cased name belongs to its container and the name is exactly what CMS.IO
/// would build (lower case, no empty / <c>.</c> / <c>..</c> segments, no <c>\</c>).
/// </remarks>
public sealed class ItemMappingClassifier
{
    private readonly IReadOnlyList<StorageItemMapping> byPrefixLength;

    public ItemMappingClassifier(IEnumerable<StorageItemMapping> mappings)
    {
        Mappings = [.. mappings];
        byPrefixLength = [.. Mappings.OrderByDescending(m => m.Prefix.Length)];
    }

    public IReadOnlyList<StorageItemMapping> Mappings { get; }

    /// <summary>
    /// Registered paths served from <paramref name="container"/>.
    /// </summary>
    public IReadOnlyList<StorageItemMapping> MappingsFor(string container) =>
        [.. Mappings.Where(m => string.Equals(m.Container, container, StringComparison.Ordinal))];

    public bool IsContainerUsed(string container) =>
        Mappings.Any(m => string.Equals(m.Container, container, StringComparison.Ordinal));

    public ItemClassification Classify(string container, string itemName)
    {
        string lowered = itemName.ToLowerInvariant();
        var owner = byPrefixLength.FirstOrDefault(m => IsUnder(lowered, m.Prefix));
        if (owner is not null && string.Equals(owner.Container, container, StringComparison.Ordinal))
        {
            return IsAddressable(itemName)
                ? new(ItemClassificationReasons.MAPPED, owner)
                : new(ItemClassificationReasons.NOT_ADDRESSABLE, owner);
        }

        if (owner is not null
            && byPrefixLength.Any(m => string.Equals(m.Container, container, StringComparison.Ordinal) && IsUnder(lowered, m.Prefix)))
        {
            return new(ItemClassificationReasons.SHADOWED, owner);
        }

        return IsContainerUsed(container)
            ? new(ItemClassificationReasons.NO_MAPPING, null)
            : new(ItemClassificationReasons.UNUSED_CONTAINER, null);
    }

    /// <summary>
    /// True when <paramref name="name"/> is <paramref name="prefix"/> + <c>/</c> + something, or <paramref name="prefix"/> is empty.
    /// </summary>
    public static bool IsUnder(string name, string prefix) =>
        prefix.Length == 0 || (name.Length > prefix.Length + 1 && name.StartsWith(prefix, StringComparison.Ordinal) && name[prefix.Length] == '/');

    /// <summary>
    /// True when CMS.IO builds exactly this item name for some path: lower case, <c>/</c>-separated non-empty segments, no <c>.</c> or <c>..</c>, no <c>\</c>.
    /// </summary>
    public static bool IsAddressable(string itemName) =>
        itemName.Length > 0
        && string.Equals(itemName, itemName.ToLowerInvariant(), StringComparison.Ordinal)
        && !itemName.Contains('\\')
        && itemName.Split('/').All(s => s.Length > 0 && s is not ("." or ".."));

    /// <summary>
    /// Normalizes a CMS.IO item path (e.g. as built by Azure's <c>GetBlobPathFromPath</c>) into a mapping prefix: lower case, <c>/</c>, trimmed.
    /// </summary>
    public static string NormalizePrefix(string? itemPath) =>
        (itemPath ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
}
