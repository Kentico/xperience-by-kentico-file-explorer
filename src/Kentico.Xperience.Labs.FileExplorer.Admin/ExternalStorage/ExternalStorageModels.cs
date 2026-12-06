using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// An external storage the user may browse (template property; one tab each).
/// </summary>
/// <param name="Id"><see cref="IExternalStorageProvider.Id"/>, sent back with every storage command.</param>
/// <param name="DisplayName">Tab label.</param>
/// <param name="Configured">Whether this environment has an account for it.</param>
public sealed record StorageProviderDto(string Id, string DisplayName, bool Configured);

/// <summary>
/// One provider's account: its containers and how registered storage paths map to them. No items.
/// </summary>
/// <param name="Available">False when this environment has no account for the provider (local development); the rest is then empty.</param>
/// <param name="AccountName">Account name.</param>
/// <param name="Containers">Containers in the account, plus containers a mapping uses that do not exist yet.</param>
/// <param name="ContainersTruncated">True when the account has more containers than were listed.</param>
/// <param name="Mappings">Registered storage paths and where they map in the account.</param>
/// <param name="UnresolvedPaths">Registered paths whose full path or provider could not be resolved.</param>
/// <param name="ElapsedMs">Time the read took, in milliseconds.</param>
/// <param name="Error">Set when the account could not be read.</param>
public sealed record StorageAccountResult(
    bool Available,
    string? AccountName,
    IReadOnlyList<StorageContainerDto> Containers,
    bool ContainersTruncated,
    IReadOnlyList<StorageMappingDto> Mappings,
    IReadOnlyList<string> UnresolvedPaths,
    long ElapsedMs,
    FileExplorerError? Error);

/// <param name="Name">Container name.</param>
/// <param name="Exists">False for a container a registered path uses that is not in the account (nothing was written there yet).</param>
/// <param name="ModifiedUtc">Last modified (UTC); null when unknown or the container does not exist.</param>
/// <param name="RegisteredPaths">Registered paths served from this container; empty = no mapping uses it.</param>
public sealed record StorageContainerDto(string Name, bool Exists, DateTime? ModifiedUtc, IReadOnlyList<string> RegisteredPaths);

/// <param name="RegisteredPath">The registered storage path.</param>
/// <param name="PathType">The registration's path type.</param>
/// <param name="Container">Null when the path is not served from this storage.</param>
/// <param name="Prefix">Item name prefix CMS.IO uses for the path.</param>
public sealed record StorageMappingDto(string RegisteredPath, string PathType, string? Container, string Prefix);

/// <summary>
/// One scan of a container (below <paramref name="Prefix"/>): totals, the next folder level grouped, and unmapped items at this level.
/// When it stops early, <paramref name="NextToken"/> continues it (provider continuation token); totals then cover only what was scanned.
/// </summary>
public sealed record StorageScanResult(
    string Container,
    string Prefix,
    bool ContainerUsed,
    int ItemsScanned,
    int HiddenSkipped,
    int MappedCount,
    long MappedBytes,
    int UnmappedCount,
    long UnmappedBytes,
    IReadOnlyList<StoragePrefixGroupDto> Groups,
    int MoreGroups,
    IReadOnlyList<StorageItemDto> Items,
    int MoreItems,
    string? StoppedBy,
    string? NextToken,
    long ElapsedMs,
    FileExplorerError? Error);

/// <summary>
/// Items whose name continues below <paramref name="Prefix"/> (a virtual folder).
/// </summary>
public sealed record StoragePrefixGroupDto(string Name, string Prefix, int UnmappedCount, long UnmappedBytes, int MappedCount, long MappedBytes);

/// <param name="Name">Item name.</param>
/// <param name="Size">Size in bytes, if known.</param>
/// <param name="ModifiedUtc">Last modified (UTC), if known.</param>
/// <param name="Reason">One of <see cref="ItemClassificationReasons"/>.</param>
/// <param name="RegisteredPath">The registered path the reason refers to, if any.</param>
public sealed record StorageItemDto(string Name, long? Size, DateTime? ModifiedUtc, string Reason, string? RegisteredPath);

/// <summary>
/// Details of one unmapped item. <c>Attributes</c> are provider-specific (e.g. Azure blob type and access tier).
/// </summary>
public sealed record StorageItemDetailsDto(
    string Container,
    string Name,
    string FileName,
    long? Size,
    string? ContentType,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc,
    IReadOnlyList<StorageItemAttributeDto> Attributes,
    string Reason,
    string? RegisteredPath,
    string ContentKind,
    string? SensitiveBy,
    string? DeleteDisabledBy);

public sealed record StorageItemDetailsResult(StorageItemDetailsDto? Details, long ElapsedMs, FileExplorerError? Error);

/// <summary>
/// Storage command without an address (<c>StorageGetAccount</c>).
/// </summary>
public sealed record StorageProviderParams(string? ProviderId);

/// <summary>
/// An item address sent by the client.
/// </summary>
public sealed record StorageItemParams(string? ProviderId, string? Container, string? Name);

public sealed record StorageScanParams(string? ProviderId, string? Container, string? Prefix, string? Token);
