namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// Thin I/O contract for one external storage (Azure Blob storage, S3, a network share): containers (Azure container, S3 bucket,
/// top-level folder of a share) holding items (blobs, objects, files) addressed by a <c>/</c>-separated name. The base
/// (<see cref="ExternalStorageService"/>) owns every rule (lists, limits, mapped/unmapped classification, sensitive, delete-disabled,
/// kill switch, audit); a provider only reads, lists and deletes. Register implementations as singletons with
/// <c>TryAddEnumerable</c>; registration is the switch (no provider = no storage tab).
/// </summary>
/// <remarks>
/// No SDK types cross this contract. Failures: throw <see cref="ExternalStorageException"/> with an
/// <see cref="ExternalStorageErrorCode"/>; any other exception (except the caller's cancellation) counts as
/// <see cref="ExternalStorageErrorCode.Unavailable"/>. Exception text never reaches the client.
/// </remarks>
public interface IExternalStorageProvider
{
    /// <summary>
    /// Stable id sent by the client with every storage command, e.g. <c>azure</c>. Unique; lower-case letters, digits and <c>-</c>.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Tab label, e.g. "Azure storage".
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// File Explorer application permission (code name) that grants this provider's tab and commands, unique per provider,
    /// e.g. <c>BrowseAzureStorage</c>. The provider's package declares it (<c>[UIPermission]</c> on a page extender of
    /// the File Explorer application page). Users also need View.
    /// </summary>
    public string PermissionName { get; }

    /// <summary>
    /// True when this environment has an account configured for the provider. No network call.
    /// </summary>
    public bool IsConfigured { get; }

    /// <summary>
    /// Account name shown in the tree (storage account, AWS account alias, share path); null when not configured.
    /// </summary>
    public string? AccountName { get; }

    /// <summary>
    /// Containers in the account, in any order. The caller stops enumerating at its limit.
    /// </summary>
    public IAsyncEnumerable<ExternalStorageContainer> ListContainers(CancellationToken cancellationToken);

    /// <summary>
    /// One page of a flat listing of <paramref name="container"/>: items whose name starts with <paramref name="prefix"/>
    /// (empty = all), in name order. <paramref name="continuationToken"/> (from an earlier page) continues the listing.
    /// <paramref name="pageSizeHint"/> is the most items the caller wants in this page.
    /// </summary>
    public Task<ExternalStorageItemPage> ListItems(string container, string prefix, string? continuationToken, int pageSizeHint,
        CancellationToken cancellationToken);

    /// <summary>
    /// Properties of one item. Throws <see cref="ExternalStorageException"/> with <see cref="ExternalStorageErrorCode.NotFound"/> when
    /// it does not exist.
    /// </summary>
    public Task<ExternalStorageItemProperties> GetProperties(string container, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the item for reading. With <paramref name="version"/> (from <see cref="ExternalStorageItemProperties.Version"/>), only
    /// that version is read: a changed item fails with <see cref="ExternalStorageErrorCode.Changed"/> (also while the stream is read).
    /// </summary>
    public Task<Stream> OpenRead(string container, string name, string? version, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes one item. With <paramref name="version"/>, only that version is deleted (<see cref="ExternalStorageErrorCode.Changed"/>
    /// otherwise).
    /// </summary>
    public Task Delete(string container, string name, string? version, CancellationToken cancellationToken);

    /// <summary>
    /// The provider's container naming rules. The base checks length limits first (<see cref="StorageItemAddress"/>).
    /// </summary>
    public bool IsValidContainer(string container);

    /// <summary>
    /// Item names the single-item commands accept, beyond the base length and control character rules: names the provider would
    /// address differently (e.g. dot segments a URI collapses) must be refused, so the checks run on the item that is read or deleted.
    /// </summary>
    public bool IsValidItemName(string name);
}

/// <param name="Name">Container name.</param>
/// <param name="ModifiedUtc">Last modified (UTC), if known.</param>
public sealed record ExternalStorageContainer(string Name, DateTime? ModifiedUtc);

/// <param name="Name">Full item name (from the container root).</param>
/// <param name="Size">Size in bytes, if known.</param>
/// <param name="ModifiedUtc">Last modified (UTC), if known.</param>
public sealed record ExternalStorageItem(string Name, long? Size, DateTime? ModifiedUtc);

/// <param name="Items">Items of this page.</param>
/// <param name="NextToken">Continues the listing; null at the end.</param>
public sealed record ExternalStorageItemPage(IReadOnlyList<ExternalStorageItem> Items, string? NextToken);

/// <param name="Size">Size in bytes.</param>
/// <param name="ContentType">Content type, if stored.</param>
/// <param name="CreatedUtc">Created (UTC), if known.</param>
/// <param name="ModifiedUtc">Last modified (UTC), if known.</param>
/// <param name="Version">Opaque version (e.g. ETag) for <see cref="IExternalStorageProvider.OpenRead"/> and
/// <see cref="IExternalStorageProvider.Delete"/>; null when the provider has none.</param>
/// <param name="Attributes">Provider-specific attributes shown in the details panel (label + value), e.g. access tier.</param>
public sealed record ExternalStorageItemProperties(
    long Size,
    string? ContentType,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc,
    string? Version,
    IReadOnlyList<StorageItemAttributeDto> Attributes);

/// <summary>
/// A provider-specific attribute of an item, shown as a row in the details panel.
/// </summary>
public sealed record StorageItemAttributeDto(string Label, string Value);

/// <summary>
/// Provider failures the base maps to fixed messages.
/// </summary>
public enum ExternalStorageErrorCode
{
    /// <summary>
    /// The account or service could not be reached or refused the request.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The container or item does not exist.
    /// </summary>
    NotFound,

    /// <summary>
    /// The item changed since its properties were read (version mismatch).
    /// </summary>
    Changed,
}

/// <summary>
/// A provider failure. The message is never shown to users; the base logs the exception and maps <see cref="Code"/> to a fixed message.
/// </summary>
public sealed class ExternalStorageException : Exception
{
    public ExternalStorageException(ExternalStorageErrorCode code, Exception? innerException = null)
        : base($"External storage failure: {code}", innerException) => Code = code;

    public ExternalStorageException() : this(ExternalStorageErrorCode.Unavailable) { }

    public ExternalStorageException(string message) : base(message) => Code = ExternalStorageErrorCode.Unavailable;

    public ExternalStorageException(string message, Exception innerException) : base(message, innerException) =>
        Code = ExternalStorageErrorCode.Unavailable;

    public ExternalStorageErrorCode Code { get; }
}
