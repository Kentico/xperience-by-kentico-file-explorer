using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// The storage account: its containers and how registered storage paths map to them. No blobs.
/// </summary>
/// <param name="Available">False when this environment has no Azure storage account (local development); the rest is then empty.</param>
/// <param name="AccountName">Storage account name.</param>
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
/// <param name="ModifiedUtc">Last modified (UTC); null when the container does not exist.</param>
/// <param name="RegisteredPaths">Registered paths served from this container; empty = no mapping uses it.</param>
public sealed record StorageContainerDto(string Name, bool Exists, DateTime? ModifiedUtc, IReadOnlyList<string> RegisteredPaths);

/// <param name="RegisteredPath">The registered storage path.</param>
/// <param name="PathType">The registration's path type.</param>
/// <param name="Container">Null when the path is not served from Azure Blob.</param>
/// <param name="Prefix">Blob name prefix CMS.IO uses for the path.</param>
public sealed record StorageMappingDto(string RegisteredPath, string PathType, string? Container, string Prefix);

/// <summary>
/// One scan of a container (below <paramref name="Prefix"/>): totals, the next folder level grouped, and unmapped blobs at this level.
/// When it stops early, <paramref name="NextToken"/> continues it (SDK continuation token); totals then cover only what was scanned.
/// </summary>
public sealed record StorageScanResult(
    string Container,
    string Prefix,
    bool ContainerUsed,
    int BlobsScanned,
    int HiddenSkipped,
    int MappedCount,
    long MappedBytes,
    int UnmappedCount,
    long UnmappedBytes,
    IReadOnlyList<StoragePrefixGroupDto> Groups,
    int MoreGroups,
    IReadOnlyList<StorageBlobDto> Blobs,
    int MoreBlobs,
    string? StoppedBy,
    string? NextToken,
    long ElapsedMs,
    FileExplorerError? Error);

/// <summary>
/// Blobs whose name continues below <paramref name="Prefix"/> (a virtual folder).
/// </summary>
public sealed record StoragePrefixGroupDto(string Name, string Prefix, int UnmappedCount, long UnmappedBytes, int MappedCount, long MappedBytes);

/// <param name="Name">Blob name.</param>
/// <param name="Size">Size in bytes, if known.</param>
/// <param name="ModifiedUtc">Last modified (UTC), if known.</param>
/// <param name="Reason">One of <see cref="BlobClassificationReasons"/>.</param>
/// <param name="RegisteredPath">The registered path the reason refers to, if any.</param>
public sealed record StorageBlobDto(string Name, long? Size, DateTime? ModifiedUtc, string Reason, string? RegisteredPath);

public sealed record StorageBlobDetailsDto(
    string Container,
    string Name,
    string FileName,
    long? Size,
    string? ContentType,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc,
    string? AccessTier,
    string? BlobType,
    string Reason,
    string? RegisteredPath,
    string ContentKind,
    string? SensitiveBy,
    string? DeleteDisabledBy);

public sealed record StorageBlobDetailsResult(StorageBlobDetailsDto? Details, long ElapsedMs, FileExplorerError? Error);

/// <summary>
/// A blob address sent by the client.
/// </summary>
public sealed record StorageBlobParams(string? Container, string? Name);

public sealed record StorageScanParams(string? Container, string? Prefix, string? Token);
