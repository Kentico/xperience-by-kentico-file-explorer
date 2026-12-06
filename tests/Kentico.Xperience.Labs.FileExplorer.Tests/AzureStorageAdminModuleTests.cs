using System.Reflection;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.AzureStorage;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.UIPages;

using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class AzureStorageAdminModuleTests
{
    [Test]
    public void Registers_Provider_And_Mappings_Once()
    {
        var services = new ServiceCollection();

        AzureStorageAdminModule.RegisterServices(services);
        AzureStorageAdminModule.RegisterServices(services);

        Assert.Multiple(() =>
        {
            Assert.That(services.Count(d => d.ServiceType == typeof(IExternalStorageProvider)), Is.EqualTo(1));
            Assert.That(services.Single(d => d.ServiceType == typeof(IExternalStorageProvider)).ImplementationType,
                Is.EqualTo(typeof(AzureBlobStorageProvider)));
            Assert.That(services.Count(d => d.ServiceType == typeof(IExternalStorageMappingProvider)), Is.EqualTo(1));
            Assert.That(services.Count(d => d.ServiceType == typeof(IAzureStorageClientFactory)), Is.EqualTo(1));
        });
    }

    [Test]
    public void Extender_Declares_The_Provider_Permission_On_The_Application()
    {
        var permission = typeof(AzureStorageApplicationExtender).GetCustomAttribute<UIPermissionAttribute>();
        var extenders = typeof(AzureStorageApplicationExtender).Assembly.GetCustomAttributes<PageExtenderAttribute>();

        Assert.Multiple(() =>
        {
            Assert.That(typeof(PageExtender<FileExplorerApplicationPage>).IsAssignableFrom(typeof(AzureStorageApplicationExtender)), Is.True);
            Assert.That(permission?.Name, Is.EqualTo(AzureStoragePermissions.BROWSE_AZURE_STORAGE));
            Assert.That(extenders.Select(e => e.ExtenderType), Does.Contain(typeof(AzureStorageApplicationExtender)));
        });
    }

    [Test]
    public void Base_Application_Does_Not_Declare_The_Azure_Permission() =>
        Assert.That(typeof(FileExplorerApplicationPage).GetCustomAttributes<UIPermissionAttribute>().Select(p => p.Name),
            Does.Not.Contain(AzureStoragePermissions.BROWSE_AZURE_STORAGE));
}
