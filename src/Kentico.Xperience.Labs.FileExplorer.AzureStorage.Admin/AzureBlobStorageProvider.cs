using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

namespace Kentico.Xperience.Labs.FileExplorer.AzureStorage;

/// <summary>
/// Azure Blob storage through the Azure SDK (<see cref="IAzureStorageClientFactory"/>): containers are blob containers, items are blobs.
/// SDK exceptions are translated to <see cref="ExternalStorageException"/> (404 = not found, 412 = changed); the rest propagate and the
/// base reports them as unavailable.
/// </summary>
public sealed partial class AzureBlobStorageProvider(IAzureStorageClientFactory clientFactory) : IExternalStorageProvider
{
    public const string PROVIDER_ID = "azure";

    private readonly IAzureStorageClientFactory clientFactory = clientFactory;

    public string Id => PROVIDER_ID;

    public string DisplayName => "Azure storage";

    public string PermissionName => AzureStoragePermissions.BROWSE_AZURE_STORAGE;

    public bool IsConfigured => clientFactory.IsConfigured;

    public string? AccountName => clientFactory.AccountName;

    public async IAsyncEnumerable<ExternalStorageContainer> ListContainers([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = Client();
        await foreach (var item in client.GetBlobContainersAsync(BlobContainerTraits.None, BlobContainerStates.None, null, cancellationToken))
        {
            yield return new ExternalStorageContainer(item.Name, item.Properties.LastModified.UtcDateTime);
        }
    }

    public async Task<ExternalStorageItemPage> ListItems(string container, string prefix, string? continuationToken, int pageSizeHint,
        CancellationToken cancellationToken)
    {
        var containerClient = Client().GetBlobContainerClient(container);
        try
        {
            await using var pages = containerClient
                .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix.Length == 0 ? null : prefix, cancellationToken)
                .AsPages(continuationToken, pageSizeHint)
                .GetAsyncEnumerator(CancellationToken.None); // GetBlobsAsync already has the token
            if (!await pages.MoveNextAsync())
            {
                return new([], null);
            }

            var page = pages.Current;
            return new([.. page.Values.Select(b => new ExternalStorageItem(b.Name, b.Properties.ContentLength, b.Properties.LastModified?.UtcDateTime))],
                string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken);
        }
        catch (RequestFailedException ex) when (Translate(ex) is { } translated)
        {
            throw translated;
        }
    }

    public async Task<ExternalStorageItemProperties> GetProperties(string container, string name, CancellationToken cancellationToken)
    {
        var blob = Blob(container, name);
        try
        {
            BlobProperties p = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            var attributes = new List<StorageItemAttributeDto> { new("Blob type", p.BlobType.ToString()) };
            if (!string.IsNullOrEmpty(p.AccessTier))
            {
                attributes.Add(new("Access tier", p.AccessTier));
            }

            return new ExternalStorageItemProperties(
                p.ContentLength,
                p.ContentType,
                p.CreatedOn == default ? null : p.CreatedOn.UtcDateTime,
                p.LastModified == default ? null : p.LastModified.UtcDateTime,
                p.ETag.ToString(),
                attributes);
        }
        catch (RequestFailedException ex) when (Translate(ex) is { } translated)
        {
            throw translated;
        }
    }

    public async Task<Stream> OpenRead(string container, string name, string? version, CancellationToken cancellationToken)
    {
        var blob = Blob(container, name);
        try
        {
            var stream = await blob.OpenReadAsync(new BlobOpenReadOptions(allowModifications: false)
            {
                Conditions = version is null ? null : new BlobRequestConditions { IfMatch = new ETag(version) },
            }, cancellationToken);
            return new TranslatingStream(stream);
        }
        catch (RequestFailedException ex) when (Translate(ex) is { } translated)
        {
            throw translated;
        }
    }

    public async Task Delete(string container, string name, string? version, CancellationToken cancellationToken)
    {
        var blob = Blob(container, name);
        try
        {
            // Snapshots are not deleted, so a blob with snapshots fails (409, reported as a failed delete).
            _ = await blob.DeleteAsync(DeleteSnapshotsOption.None,
                version is null ? null : new BlobRequestConditions { IfMatch = new ETag(version) }, cancellationToken);
        }
        catch (RequestFailedException ex) when (Translate(ex) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Azure container name rules: 3–63 chars, lower-case letters, digits and single hyphens, starting and ending with a letter or digit;
    /// or one of the system containers <c>$root</c>, <c>$logs</c>, <c>$web</c>.
    /// </summary>
    public bool IsValidContainer(string container) => IsValidContainerName(container);

    /// <summary>
    /// No <c>\</c>, and <c>/</c>-separated segments that are not empty, <c>.</c> or <c>..</c>. The SDK builds a URI from the name, and a URI
    /// collapses dot segments and trims slashes, so such a name would address a different blob (even in another container) than the one
    /// the checks ran on. Blobs that really have such names are listed by scans but can't be opened here.
    /// </summary>
    public bool IsValidItemName(string name) => IsValidBlobName(name);

    public static bool IsValidContainerName(string? container) =>
        container is not null
        && (container is "$root" or "$logs" or "$web" || (container.Length is >= 3 and <= 63 && ContainerName().IsMatch(container)));

    public static bool IsValidBlobName(string? name) =>
        !string.IsNullOrEmpty(name)
        && !name.Contains('\\')
        && name.Split('/').All(s => s.Length > 0 && s is not ("." or ".."));

    private BlobServiceClient Client() =>
        clientFactory.GetClient() ?? throw new ExternalStorageException(ExternalStorageErrorCode.Unavailable);

    /// <summary>
    /// The client must address exactly the blob the checks ran on (no URI normalization moved it).
    /// </summary>
    private BlobClient Blob(string container, string name)
    {
        var client = Client();
        var blob = client.GetBlobContainerClient(container).GetBlobClient(name);
        if (!string.Equals(blob.BlobContainerName, container, StringComparison.Ordinal)
            || !string.Equals(blob.Name, name, StringComparison.Ordinal)
            || !string.Equals(blob.AccountName, client.AccountName, StringComparison.Ordinal))
        {
            throw new ExternalStorageException(ExternalStorageErrorCode.NotFound);
        }

        return blob;
    }

    private static ExternalStorageException? Translate(RequestFailedException ex) => ex.Status switch
    {
        404 => new ExternalStorageException(ExternalStorageErrorCode.NotFound, ex),
        412 => new ExternalStorageException(ExternalStorageErrorCode.Changed, ex),
        _ => null,
    };

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9]))*$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();

    /// <summary>
    /// Read-only stream that translates SDK failures while reading (the blob changed or was deleted after it was opened).
    /// </summary>
    private sealed class TranslatingStream(Stream inner) : Stream
    {
        private readonly Stream inner = inner;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                return inner.Read(buffer, offset, count);
            }
            catch (RequestFailedException ex) when (Translate(ex) is { } translated)
            {
                throw translated;
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                return await inner.ReadAsync(buffer, cancellationToken);
            }
            catch (RequestFailedException ex) when (Translate(ex) is { } translated)
            {
                throw translated;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }
}
