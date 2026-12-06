namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// Where CMS.IO stores each registered storage path in one provider's storage, so the base can classify items as mapped (in the Files
/// tree) or unmapped. One per provider, matched by <see cref="ProviderId"/>. A provider without one has no mappings: all its items
/// count as unmapped.
/// </summary>
public interface IExternalStorageMappingProvider
{
    /// <summary>
    /// <see cref="IExternalStorageProvider.Id"/> of the provider these mappings belong to.
    /// </summary>
    public string ProviderId { get; }

    /// <summary>
    /// Every registered storage path (<c>IStoragePathRegistry</c>) with the container and item name prefix CMS.IO uses for it in this
    /// environment. Called only when the provider is configured.
    /// </summary>
    public Task<StorageMappings> GetMappings(CancellationToken cancellationToken);
}

/// <summary>
/// One registered storage path as CMS.IO serves it: the container its provider uses (null when the CMS.IO provider at that path is
/// not this storage, e.g. a <c>SharedTemp</c> path on the local file system) and the item name prefix CMS.IO builds for that path.
/// </summary>
/// <param name="RegisteredPath">As registered in <c>IStoragePathRegistry</c>.</param>
/// <param name="PathType"><c>CMS.IO.PathType</c> name.</param>
/// <param name="Container">Container name, or null when the path is not served from this storage.</param>
/// <param name="Prefix">Lower-case item name prefix without leading or trailing <c>/</c>; empty = the whole container.</param>
public sealed record StorageItemMapping(string RegisteredPath, string PathType, string? Container, string Prefix);

/// <param name="Mappings">Resolved registered paths with their container and prefix.</param>
/// <param name="Unresolved">Registered paths whose full path or provider could not be resolved. Items they serve may be classified as
/// unmapped, so the service refuses deletes while any are unresolved.</param>
public sealed record StorageMappings(IReadOnlyList<StorageItemMapping> Mappings, IReadOnlyList<string> Unresolved)
{
    public static StorageMappings Empty { get; } = new([], []);
}
