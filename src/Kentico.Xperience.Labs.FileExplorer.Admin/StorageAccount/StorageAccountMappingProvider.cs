using Azure.Storage.Blobs;

using CMS.Core;
using CMS.IO;

using Kentico.Xperience.AzureStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// Turns every <see cref="IStoragePathRegistry"/> registration into the container + blob prefix CMS.IO uses for it in this environment.
/// </summary>
public interface IStorageAccountMappingProvider
{
    public Task<StorageMappings> GetMappings(BlobServiceClient client, CancellationToken cancellationToken);
}

/// <summary>
/// Container: <c>CustomRootPath</c> (lower case) of the provider CMS.IO resolves for the registered path; without one, the
/// <c>CMSAzureRootContainer</c> setting, else <c>cmsroot</c> when that container exists, else <c>cmsstorage</c> (the provider's own
/// fallback). Prefix: <see cref="AzureStorage.Directory.GetBlobPathFromPath"/> of the full path. Paths whose
/// provider is not Azure get a null container (they still shadow blobs below them, see <see cref="BlobMappingClassifier"/>).
/// </summary>
public sealed class StorageAccountMappingProvider(
    IStoragePathRegistry storagePathRegistry,
    IWebHostEnvironment environment,
    IAppSettingsService appSettings,
    ILogger<StorageAccountMappingProvider> logger) : IStorageAccountMappingProvider
{
    public const string ROOT_CONTAINER_SETTING = "CMSAzureRootContainer";

    private readonly IStoragePathRegistry storagePathRegistry = storagePathRegistry;
    private readonly IWebHostEnvironment environment = environment;
    private readonly IAppSettingsService appSettings = appSettings;
    private readonly ILogger<StorageAccountMappingProvider> logger = logger;

    public async Task<StorageMappings> GetMappings(BlobServiceClient client, CancellationToken cancellationToken)
    {
        var result = new List<BlobPathMapping>();
        var unresolved = new List<string>();
        string? defaultContainer = null;
        foreach (var registration in storagePathRegistry.GetRegistrations())
        {
            string? fullPath = ToFullPath(registration);
            if (fullPath is null)
            {
                unresolved.Add(registration.RegisteredPath);
                logger.LogWarning("File Explorer could not resolve the full path of {RegisteredPath} ({MappedPath})", registration.RegisteredPath, registration.MappedPath);
                continue;
            }

            string? container = null;
            try
            {
                var provider = StorageHelper.GetStorageProvider(fullPath);
                if (FileExplorerRootProvider.FromProviderName(provider.Name) == StorageProviderKind.AzureBlob)
                {
                    container = provider.HasCustomRootPath && !string.IsNullOrWhiteSpace(provider.CustomRootPath)
                        ? provider.CustomRootPath.ToLowerInvariant()
                        : defaultContainer ??= await DefaultContainer(client, cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // Unknown provider: treated as not Azure for classification, and recorded so deletes fail closed.
                unresolved.Add(registration.RegisteredPath);
                logger.LogWarning(ex, "File Explorer could not resolve the storage provider of {RegisteredPath}", registration.RegisteredPath);
            }

            string prefix = BlobMappingClassifier.NormalizePrefix(AzureStorage.Directory.GetBlobPathFromPath(fullPath, false));
            result.Add(new BlobPathMapping(registration.RegisteredPath, registration.PathType.ToString(), container, prefix));
        }

        return new StorageMappings(result, unresolved);
    }

    /// <summary>
    /// The full path CMS.IO maps (<see cref="PathRegistration.MappedPath"/>): it also resolves relative registrations such as
    /// <c>assets\contentitems</c> (content item assets) against the application root. Falls back to the registered path.
    /// </summary>
    private string? ToFullPath(PathRegistration registration)
    {
        string? mapped = registration.MappedPath;
        if (!string.IsNullOrWhiteSpace(mapped) && System.IO.Path.IsPathFullyQualified(mapped))
        {
            try
            {
                return PathGuard.NormalizeRoot(System.IO.Path.GetFullPath(mapped));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                logger.LogWarning(ex, "File Explorer could not normalize the mapped path of {RegisteredPath}", registration.RegisteredPath);
            }
        }

        return FileExplorerRootProvider.ToVirtualFullPath(environment.ContentRootPath, registration.RegisteredPath);
    }

    private async Task<string> DefaultContainer(BlobServiceClient client, CancellationToken cancellationToken)
    {
        string? configured = appSettings[ROOT_CONTAINER_SETTING];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim().ToLowerInvariant();
        }

        // Read-only check (HEAD); never creates the container.
        var exists = await client.GetBlobContainerClient("cmsroot").ExistsAsync(cancellationToken);
        return exists.Value ? "cmsroot" : AzureStoragePathMappingOptions.DEFAULT_CONTAINER_NAME;
    }
}

/// <param name="Mappings">Resolved registered paths with their container and blob prefix.</param>
/// <param name="Unresolved">Registered paths whose full path or provider could not be resolved. Blobs they serve may be classified as
/// unmapped, so the service refuses deletes while any are unresolved.</param>
public sealed record StorageMappings(IReadOnlyList<BlobPathMapping> Mappings, IReadOnlyList<string> Unresolved);
