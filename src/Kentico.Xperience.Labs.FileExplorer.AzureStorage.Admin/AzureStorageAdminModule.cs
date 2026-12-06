using CMS;
using CMS.Core;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.AzureStorage;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: RegisterModule(typeof(AzureStorageAdminModule))]

namespace Kentico.Xperience.Labs.FileExplorer.AzureStorage;

/// <summary>
/// Registers the Azure storage provider and its mappings with File Explorer (Labs): installing the package adds the Azure storage tab.
/// No client module: the base package ships the storage UI.
/// </summary>
internal sealed class AzureStorageAdminModule : AdminModule
{
    public const string MODULE_NAME = "Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin";

    public AzureStorageAdminModule() : base(MODULE_NAME) { }

    protected override void OnPreInit(ModulePreInitParameters parameters)
    {
        base.OnPreInit(parameters);

        RegisterServices(parameters.Services);
    }

    internal static void RegisterServices(IServiceCollection services)
    {
        // No account configured = the tab says so; nothing throws.
        services.TryAddSingleton<IAzureStorageClientFactory, AzureStorageClientFactory>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExternalStorageProvider, AzureBlobStorageProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<IExternalStorageMappingProvider, AzureStorageMappingProvider>());
    }
}
