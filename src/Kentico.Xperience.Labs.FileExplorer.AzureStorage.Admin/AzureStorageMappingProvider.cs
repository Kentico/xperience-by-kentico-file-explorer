using CMS.Core;
using CMS.IO;

using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

using AzureDirectory = Kentico.Xperience.AzureStorage.Directory;
using AzureStoragePathMappingOptions = Kentico.Xperience.AzureStorage.AzureStoragePathMappingOptions;

namespace Kentico.Xperience.Labs.FileExplorer.AzureStorage;

/// <summary>
/// Turns every <see cref="IStoragePathRegistry"/> registration into the container + blob prefix CMS.IO uses for it in this environment.
/// Container: <c>CustomRootPath</c> (lower case) of the provider CMS.IO resolves for the registered path; without one, the
/// <c>CMSAzureRootContainer</c> setting, else <c>cmsroot</c> when that container exists, else <c>cmsstorage</c> (the provider's own
/// fallback). Prefix: <see cref="AzureDirectory.GetBlobPathFromPath"/> of the full path. Paths whose provider is not Azure get a null
/// container (they still shadow blobs below them, see <see cref="ItemMappingClassifier"/>).
/// </summary>
public sealed class AzureStorageMappingProvider(
    IStoragePathRegistry storagePathRegistry,
    IWebHostEnvironment environment,
    IAppSettingsService appSettings,
    IAzureStorageClientFactory clientFactory,
    ILogger<AzureStorageMappingProvider> logger) : IExternalStorageMappingProvider
{
    public const string ROOT_CONTAINER_SETTING = "CMSAzureRootContainer";

    private readonly IStoragePathRegistry storagePathRegistry = storagePathRegistry;
    private readonly IWebHostEnvironment environment = environment;
    private readonly IAppSettingsService appSettings = appSettings;
    private readonly IAzureStorageClientFactory clientFactory = clientFactory;
    private readonly ILogger<AzureStorageMappingProvider> logger = logger;

    public string ProviderId => AzureBlobStorageProvider.PROVIDER_ID;

    public async Task<StorageMappings> GetMappings(CancellationToken cancellationToken)
    {
        var result = new List<StorageItemMapping>();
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
                        : defaultContainer ??= await DefaultContainer(cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // Unknown provider: treated as not Azure for classification, and recorded so deletes fail closed.
                unresolved.Add(registration.RegisteredPath);
                logger.LogWarning(ex, "File Explorer could not resolve the storage provider of {RegisteredPath}", registration.RegisteredPath);
            }

            string prefix = ItemMappingClassifier.NormalizePrefix(AzureDirectory.GetBlobPathFromPath(fullPath, false));
            result.Add(new StorageItemMapping(registration.RegisteredPath, registration.PathType.ToString(), container, prefix));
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

    private async Task<string> DefaultContainer(CancellationToken cancellationToken)
    {
        string? configured = appSettings[ROOT_CONTAINER_SETTING];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim().ToLowerInvariant();
        }

        if (clientFactory.GetClient() is not { } client)
        {
            return AzureStoragePathMappingOptions.DEFAULT_CONTAINER_NAME;
        }

        // Read-only check (HEAD); never creates the container.
        var exists = await client.GetBlobContainerClient("cmsroot").ExistsAsync(cancellationToken);
        return exists.Value ? "cmsroot" : AzureStoragePathMappingOptions.DEFAULT_CONTAINER_NAME;
    }
}
