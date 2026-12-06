using CMS;
using CMS.Base;
using CMS.Core;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer;
using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Diagnostics;
using Kentico.Xperience.Labs.FileExplorer.Download;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.WebFarm;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

[assembly: RegisterModule(typeof(FileExplorerAdminModule))]

namespace Kentico.Xperience.Labs.FileExplorer;

/// <summary>
/// Registers File Explorer (Labs) services and options. No setup code needed in the host app:
/// configure it with the <see cref="FileExplorerOptions.SECTION_NAME"/> configuration section or <c>services.Configure&lt;FileExplorerOptions&gt;</c>.
/// </summary>
internal sealed class FileExplorerAdminModule : AdminModule
{
    public const string MODULE_NAME = "Kentico.Xperience.Labs.FileExplorer.Admin";

    public FileExplorerAdminModule() : base(MODULE_NAME) { }

    protected override void OnPreInit(ModulePreInitParameters parameters)
    {
        base.OnPreInit(parameters);

        RegisterServices(parameters.Services);
    }

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);

        RegisterClientModule(FileExplorerHostAdapter.CLIENT_ORG_NAME, FileExplorerHostAdapter.CLIENT_PROJECT_NAME);
    }

    internal static void RegisterServices(IServiceCollection services)
    {
        _ = services.AddOptions<FileExplorerOptions>().BindConfiguration(FileExplorerOptions.SECTION_NAME);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFileSource, SystemFileSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFileSource, CmsIOFileSource>());
        services.TryAddSingleton<FileSourceResolver>();
        services.TryAddSingleton<IFileExplorerEnvironment, FileExplorerEnvironment>();
        services.TryAddTransient<IFileExplorerRootProvider, FileExplorerRootProvider>();
        services.TryAddTransient<IFileExplorerService, FileExplorerService>();
        services.TryAddSingleton<IAssemblyVersionProvider, AssemblyVersionProvider>();
        services.TryAddTransient<IWebFarmServers, WebFarmServers>();

        // External storage views: one tab per registered IExternalStorageProvider (none registered = no tab).
        services.TryAddTransient<IExternalStorageService, ExternalStorageService>();

        // Download: data-protected tickets issued by the page command, redeemed by FileExplorerDownloadController on any
        // instance that shares the key ring. AddDataProtection only adds what the host has not (it does not change the host's key ring).
        services.TryAddSingleton(TimeProvider.System);
        _ = services.AddDataProtection();
        services.TryAddSingleton<FileDownloadTickets>();
        _ = services.AddHttpContextAccessor();

        // Content view audit: per-view events by default, per-user batches when Audit:BatchInterval is set.
        services.TryAddSingleton<FileContentAuditPublisher>();
        services.TryAddSingleton<FileContentAuditor>();
        services.TryAddSingleton<IFileContentAuditor>(sp => sp.GetRequiredService<FileContentAuditor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, FileContentAuditFlushService>());

        // Built-in event log handler; writes only when Audit:WriteToEventLog is true.
        _ = services
            .AddEventHandler<FileContentViewedEvent, FileExplorerEventLogAuditHandler>()
            .AddEventHandler<FileContentViewsBatchedEvent, FileExplorerEventLogAuditHandler>()
            .AddEventHandler<FileDeletedEvent, FileExplorerEventLogAuditHandler>();
    }
}
