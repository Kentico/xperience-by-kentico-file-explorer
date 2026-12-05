namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// One registered storage path as CMS.IO serves it: the blob container its provider uses (null when the provider at that path is
/// not Azure Blob, e.g. a <c>SharedTemp</c> path on the local file system) and the blob name prefix CMS.IO builds for that path.
/// </summary>
/// <param name="RegisteredPath">As registered in <c>IStoragePathRegistry</c>.</param>
/// <param name="PathType"><c>CMS.IO.PathType</c> name.</param>
/// <param name="Container">Lower-case container name, or null when the path is not served from Azure Blob.</param>
/// <param name="Prefix">Lower-case blob name prefix without leading or trailing <c>/</c>; empty = the whole container.</param>
public sealed record BlobPathMapping(string RegisteredPath, string PathType, string? Container, string Prefix);

/// <summary>
/// Why a blob is (not) visible in the mapped-roots tree.
/// </summary>
public static class BlobClassificationReasons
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
    /// The container is used, but no registered path's prefix covers this blob.
    /// </summary>
    public const string NO_MAPPING = "noMapping";

    /// <summary>
    /// Under a registered prefix in this container, but a more specific registered path is served from somewhere else
    /// (another container or the local file system), so CMS.IO never reads this blob.
    /// </summary>
    public const string SHADOWED = "shadowed";

    /// <summary>
    /// Under a registered prefix, but CMS.IO can't address the name (it lower-cases paths and joins single segments with <c>/</c>).
    /// </summary>
    public const string NOT_ADDRESSABLE = "notAddressable";
}

/// <param name="Reason">One of <see cref="BlobClassificationReasons"/>.</param>
/// <param name="Mapping">The registered path that serves the blob (<see cref="BlobClassificationReasons.MAPPED"/>), or that shadows it
/// (<see cref="BlobClassificationReasons.SHADOWED"/>) or would serve it (<see cref="BlobClassificationReasons.NOT_ADDRESSABLE"/>).</param>
public sealed record BlobClassification(string Reason, BlobPathMapping? Mapping)
{
    public bool IsMapped => Reason == BlobClassificationReasons.MAPPED;
}

/// <summary>
/// Classifies blobs as mapped (reachable through a registered storage path, so already in the tree) or unmapped. Pure: no storage access.
/// </summary>
/// <remarks>
/// Rule (CMS.IO + Kentico.Xperience.AzureStorage 31.11): for a path below the content root, CMS.IO picks the provider mapped to the
/// longest matching registered path. The Azure provider reads container <c>CustomRootPath</c> (lower-cased) and blob name
/// <c>Directory.GetBlobPathFromPath(path)</c>: the path lower-cased, relative to the application root, <c>/</c> separators, trimmed of
/// <c>/</c>. So a blob is mapped when the longest registered prefix covering its lower-cased name belongs to its container and the
/// name is exactly what CMS.IO would build (lower case, no empty / <c>.</c> / <c>..</c> segments, no <c>\</c>).
/// </remarks>
public sealed class BlobMappingClassifier
{
    private readonly IReadOnlyList<BlobPathMapping> byPrefixLength;

    public BlobMappingClassifier(IEnumerable<BlobPathMapping> mappings)
    {
        Mappings = [.. mappings];
        byPrefixLength = [.. Mappings.OrderByDescending(m => m.Prefix.Length)];
    }

    public IReadOnlyList<BlobPathMapping> Mappings { get; }

    /// <summary>
    /// Registered paths served from <paramref name="container"/>.
    /// </summary>
    public IReadOnlyList<BlobPathMapping> MappingsFor(string container) =>
        [.. Mappings.Where(m => string.Equals(m.Container, container, StringComparison.Ordinal))];

    public bool IsContainerUsed(string container) =>
        Mappings.Any(m => string.Equals(m.Container, container, StringComparison.Ordinal));

    public BlobClassification Classify(string container, string blobName)
    {
        string lowered = blobName.ToLowerInvariant();
        var owner = byPrefixLength.FirstOrDefault(m => IsUnder(lowered, m.Prefix));
        if (owner is not null && string.Equals(owner.Container, container, StringComparison.Ordinal))
        {
            return IsAddressable(blobName)
                ? new(BlobClassificationReasons.MAPPED, owner)
                : new(BlobClassificationReasons.NOT_ADDRESSABLE, owner);
        }

        if (owner is not null
            && byPrefixLength.Any(m => string.Equals(m.Container, container, StringComparison.Ordinal) && IsUnder(lowered, m.Prefix)))
        {
            return new(BlobClassificationReasons.SHADOWED, owner);
        }

        return IsContainerUsed(container)
            ? new(BlobClassificationReasons.NO_MAPPING, null)
            : new(BlobClassificationReasons.UNUSED_CONTAINER, null);
    }

    /// <summary>
    /// True when <paramref name="name"/> is <paramref name="prefix"/> + <c>/</c> + something, or <paramref name="prefix"/> is empty.
    /// </summary>
    public static bool IsUnder(string name, string prefix) =>
        prefix.Length == 0 || (name.Length > prefix.Length + 1 && name.StartsWith(prefix, StringComparison.Ordinal) && name[prefix.Length] == '/');

    /// <summary>
    /// True when CMS.IO builds exactly this blob name for some path: lower case, <c>/</c>-separated non-empty segments, no <c>.</c> or <c>..</c>, no <c>\</c>.
    /// </summary>
    public static bool IsAddressable(string blobName) =>
        blobName.Length > 0
        && string.Equals(blobName, blobName.ToLowerInvariant(), StringComparison.Ordinal)
        && !blobName.Contains('\\')
        && blobName.Split('/').All(s => s.Length > 0 && s is not ("." or ".."));

    /// <summary>
    /// Normalizes a CMS.IO blob path (as built by <c>GetBlobPathFromPath</c>) into a mapping prefix: lower case, <c>/</c>, trimmed.
    /// </summary>
    public static string NormalizePrefix(string? blobPath) =>
        (blobPath ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
}
