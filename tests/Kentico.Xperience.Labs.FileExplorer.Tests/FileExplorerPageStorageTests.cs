using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Diagnostics;
using Kentico.Xperience.Labs.FileExplorer.Download;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.UIPages;
using Kentico.Xperience.Labs.FileExplorer.WebFarm;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

/// <summary>
/// The page's template properties and in-code checks: storage permissions (<c>StorageProviders</c> and every storage command),
/// instance-local roots and web farm instances.
/// </summary>
public class FileExplorerPageStorageTests
{
    private HashSet<string> granted = null!;
    private FileExplorerOptions options = null!;
    private IWebFarmServers webFarm = null!;

    [SetUp]
    public void SetUp()
    {
        granted = [SystemPermissions.VIEW];
        options = new FileExplorerOptions();
        webFarm = Substitute.For<IWebFarmServers>();
    }

    private FileExplorerPage Page(params IExternalStorageProvider[] providers)
    {
        var evaluator = Substitute.For<IUIPermissionEvaluator>();
        evaluator.Evaluate(Arg.Any<string>())
            .Returns(ci => Task.FromResult(new UIPermissionEvaluationResult(granted.Contains(ci.Arg<string>()))));
        var fileExplorer = Substitute.For<IFileExplorerService>();
        fileExplorer.GetRoots().Returns([]);
        var monitor = new TestOptionsMonitor<FileExplorerOptions>(options);
        var storage = new ExternalStorageService(providers, [], Substitute.For<IFileContentAuditor>(), monitor,
            NullLogger<ExternalStorageService>.Instance);

        return new FileExplorerPage(
            fileExplorer,
            storage,
            Substitute.For<IAssemblyVersionProvider>(),
            Substitute.For<IFileExplorerEnvironment>(),
            evaluator,
            Substitute.For<IAuthenticatedUserAccessor>(),
            new FileDownloadTickets(new EphemeralDataProtectionProvider(), TimeProvider.System),
            Substitute.For<IHttpContextAccessor>(),
            monitor,
            webFarm);
    }

    private static async Task<IReadOnlyList<StorageProviderDto>> Providers(FileExplorerPage page) =>
        (await page.ConfigureTemplateProperties(new FileExplorerClientProperties())).StorageProviders;

    [Test]
    public async Task No_Providers_Means_No_Storage_Tab()
    {
        granted.Add("BrowseFake");

        Assert.That(await Providers(Page()), Is.Empty);
    }

    [TestCase(SystemPermissions.VIEW)]
    [TestCase("view")]
    [TestCase(FileExplorerPermissions.DELETE_FILES)]
    [TestCase(FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS)]
    public async Task Provider_Reusing_A_Base_Permission_Is_Refused(string permission)
    {
        granted.Add(FileExplorerPermissions.DELETE_FILES);
        granted.Add(FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS);
        var provider = Substitute.For<IExternalStorageProvider>();
        provider.Id.Returns("fake");
        provider.DisplayName.Returns("Fake storage");
        provider.PermissionName.Returns(permission);
        var page = Page(provider);

        var listed = await Providers(page);

        Assert.Multiple(() =>
        {
            Assert.That(listed, Is.Empty);
            Assert.That(() => page.StorageGetAccount(new("fake"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
        });
    }

    [Test]
    public async Task Provider_Without_Permission_Is_Not_Listed_And_Its_Commands_Are_Refused()
    {
        var provider = Substitute.For<IExternalStorageProvider>();
        provider.Id.Returns("fake");
        provider.DisplayName.Returns("Fake storage");
        provider.PermissionName.Returns("BrowseFake");
        var page = Page(provider);

        var listed = await Providers(page);

        Assert.Multiple(() =>
        {
            Assert.That(listed, Is.Empty);
            Assert.That(() => page.StorageGetAccount(new("fake"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StorageScan(new("fake", "c", "", null), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StorageGetDetails(new("fake", "c", "a.txt"), CancellationToken.None),
                Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StorageReadContent(new("fake", "c", "a.txt"), CancellationToken.None),
                Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StoragePrepareDownload(new("fake", "c", "a.txt"), CancellationToken.None),
                Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StorageDeleteItem(new("fake", "c", "a.txt"), CancellationToken.None),
                Throws.InstanceOf<ForbiddenAccessException>());
        });
        _ = provider.DidNotReceive().IsConfigured;
        _ = provider.DidNotReceiveWithAnyArgs().ListItems(default!, default!, default, default, default);
    }

    [Test]
    public async Task Each_Provider_Is_Listed_And_Allowed_Only_With_Its_Own_Permission()
    {
        var a = new FakeStorageProvider("a", "BrowseA").Add("c", "x.txt");
        var b = new FakeStorageProvider("b", "BrowseB").Add("c", "x.txt");
        b.IsConfigured = false;
        granted.Add("BrowseA");
        var page = Page(a, b);

        var listedA = await Providers(page);
        var accountA = (ICommandResponse<StorageAccountResult>)await page.StorageGetAccount(new("a"), CancellationToken.None);
        var scanA = (ICommandResponse<StorageScanResult>)await page.StorageScan(new("a", "c", "", null), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(listedA, Is.EqualTo(new[] { new StorageProviderDto("a", "Fake a", true) }));
            Assert.That(accountA.Result.Containers.Single().Name, Is.EqualTo("c"));
            Assert.That(scanA.Result.ItemsScanned, Is.EqualTo(1));
            Assert.That(() => page.StorageGetAccount(new("b"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
            Assert.That(() => page.StorageScan(new("b", "c", "", null), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
        });

        granted.Remove("BrowseA");
        granted.Add("BrowseB");
        var listedB = await Providers(page);

        Assert.Multiple(() =>
        {
            Assert.That(listedB, Is.EqualTo(new[] { new StorageProviderDto("b", "Fake b", false) }));
            Assert.That(() => page.StorageGetAccount(new("a"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
        });
        await Assert.ThatAsync(() => page.StorageGetAccount(new("b"), CancellationToken.None), Throws.Nothing);
    }

    [Test]
    public async Task Provider_Permission_Without_View_Grants_Nothing()
    {
        granted.Clear();
        granted.Add("BrowseA");
        var page = Page(new FakeStorageProvider("a", "BrowseA"));

        Assert.That(await Providers(page), Is.Empty);
        await Assert.ThatAsync(() => page.StorageGetAccount(new("a"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("unknown")]
    [TestCase("A")]
    public void Unknown_Provider_Id_Is_Refused(string? providerId)
    {
        granted.Add("BrowseA");
        var page = Page(new FakeStorageProvider("a", "BrowseA"));

        Assert.That(() => page.StorageGetAccount(new(providerId), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
    }

    [Test]
    public void Storage_Commands_Are_Refused_When_File_Explorer_Is_Off()
    {
        granted.Add("BrowseA");
        options.Enabled = false;
        var page = Page(new FakeStorageProvider("a", "BrowseA"));

        Assert.That(() => page.StorageGetAccount(new("a"), CancellationToken.None), Throws.InstanceOf<ForbiddenAccessException>());
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task Instance_Local_Files_Option_Sets_Hidden_Flag(bool instanceLocalFiles, bool hidden)
    {
        options.InstanceLocalFiles = instanceLocalFiles;

        var properties = await Page().ConfigureTemplateProperties(new FileExplorerClientProperties());

        Assert.That(properties.InstanceLocalFilesHidden, Is.EqualTo(hidden));
    }

    [Test]
    public async Task Get_Instances_Returns_Current_And_Active_Servers()
    {
        webFarm.CurrentServerName.Returns("web-b");
        webFarm.GetActive(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<WebFarmServerDto>>(
            [new("web-a", "web-a", "Healthy"), new("web-b", "web-b", "Transitioning")]));

        var response = (ICommandResponse<WebFarmInstancesResult>)await Page().GetInstances(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(response.Result.CurrentServer, Is.EqualTo("web-b"));
            Assert.That(response.Result.Servers.Select(s => s.Name), Is.EqualTo(new[] { "web-a", "web-b" }));
        });
    }

    [Test]
    public void Get_Instances_Is_Refused_When_Disabled()
    {
        options.Enabled = false;

        Assert.That(() => Page().GetInstances(CancellationToken.None), Throws.Exception);
    }
}
