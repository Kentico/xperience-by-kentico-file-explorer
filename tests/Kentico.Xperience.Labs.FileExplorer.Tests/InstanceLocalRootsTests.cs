using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

/// <summary>
/// <see cref="FileExplorerOptions.InstanceLocalFiles"/>: instance-only roots (application files, local provider without a
/// <c>CustomRootPath</c>) are left out when off; shared storage stays.
/// </summary>
public class InstanceLocalRootsTests
{
    private static readonly string contentRoot = Path.Combine(Path.GetTempPath(), "fe-app");
    private static readonly string webRoot = Path.Combine(contentRoot, "wwwroot");

    private static StoragePathMapping Mapping(string relative, StorageLocation location) =>
        new("~/" + relative, "~/" + relative, "SharedPersistent", location.Provider,
            FileExplorerRootProvider.ProviderLabel(location.Provider), Path.Combine(contentRoot, relative),
            FileExplorerRootProvider.ToRootId("~/" + relative), location.IsInstanceLocal);

    private static readonly StoragePathMapping localMapping = Mapping("assets/local", new(StorageProviderKind.Local, false));
    private static readonly StoragePathMapping shareMapping = Mapping("assets/share", new(StorageProviderKind.Local, true));
    private static readonly StoragePathMapping blobMapping = Mapping("assets/media", new(StorageProviderKind.AzureBlob, false));

    private static IReadOnlyList<FileExplorerRoot> Build(bool instanceLocal, params StoragePathMapping[] mappings) =>
        FileExplorerRootProvider.BuildRoots(new FileExplorerOptions { InstanceLocalFiles = instanceLocal }, contentRoot, webRoot, mappings);

    [Test]
    public void On_By_Default_Keeps_All_Roots()
    {
        var roots = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions(), contentRoot, webRoot, [localMapping, shareMapping, blobMapping]);

        Assert.That(roots.Select(r => r.Id), Is.EqualTo(new[] { "content", "web", "mapped-assets-local", "mapped-assets-share", "mapped-assets-media" }));
    }

    [Test]
    public void Off_Leaves_Out_Instance_Only_Roots()
    {
        var roots = Build(false, localMapping, shareMapping, blobMapping);

        Assert.That(roots.Select(r => r.Id), Is.EqualTo(new[] { "mapped-assets-share", "mapped-assets-media" }));
    }

    [Test]
    public void Roots_Carry_Instance_Local_Flag()
    {
        var roots = Build(true, localMapping, shareMapping, blobMapping).ToDictionary(r => r.Id, r => r.IsInstanceLocal);

        Assert.Multiple(() =>
        {
            Assert.That(roots["content"], Is.True);
            Assert.That(roots["web"], Is.True);
            Assert.That(roots["mapped-assets-local"], Is.True);
            Assert.That(roots["mapped-assets-share"], Is.False);
            Assert.That(roots["mapped-assets-media"], Is.False);
        });
    }

    [Test]
    public void Share_Mapped_On_Web_Root_Replaces_It()
    {
        var share = Mapping("wwwroot", new(StorageProviderKind.Local, true));

        var web = Build(true, share).Single(r => r.Id == "web");

        Assert.Multiple(() =>
        {
            Assert.That(web.Source, Is.EqualTo(FileSourceKind.CmsIO));
            Assert.That(web.IsInstanceLocal, Is.False);
        });
    }

    [Test]
    public void Off_Keeps_Share_Mapped_On_Web_Root_As_Mapped_Root()
    {
        var share = Mapping("wwwroot", new(StorageProviderKind.Local, true));

        Assert.That(Build(false, share).Select(r => r.Id), Is.EqualTo(new[] { "mapped-wwwroot" }));
    }

    [Test]
    public void Local_Provider_Marked_Shared_Is_Not_Instance_Local() => Assert.Multiple(() =>
                                                                             {
                                                                                 Assert.That(new StorageLocation(StorageProviderKind.Local, false, IsSharedStorage: true).IsInstanceLocal, Is.False);
                                                                                 Assert.That(new StorageLocation(StorageProviderKind.Local, false, IsSharedStorage: false).IsInstanceLocal, Is.True);
                                                                             });

    [Test]
    public void Off_Keeps_Mapping_Marked_Shared()
    {
        var shared = Mapping("assets/unc", new(StorageProviderKind.Local, false, IsSharedStorage: true));

        Assert.That(Build(false, localMapping, shared).Select(r => r.Id), Is.EqualTo(new[] { "mapped-assets-unc" }));
    }

    [Test]
    public void App_Files_Outside_Shared_File_System_Are_Instance_Local()
    {
        string otherShare = Path.Combine(Path.GetTempPath(), "fe-share");

        var roots = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions(), contentRoot, webRoot, [localMapping],
            sharedFileSystemRoots: [otherShare]).ToDictionary(r => r.Id, r => r.IsInstanceLocal);

        Assert.That(roots, Is.EqualTo(new Dictionary<string, bool>
        {
            ["content"] = true,
            ["web"] = true,
            ["mapped-assets-local"] = true,
        }));
    }

    [Test]
    public void Off_Keeps_App_Files_On_Shared_File_System()
    {
        var roots = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions { InstanceLocalFiles = false }, contentRoot, webRoot,
            [], sharedFileSystemRoots: [contentRoot]);

        Assert.That(roots.Select(r => r.Id), Is.EqualTo(new[] { "content", "web" }));
    }

    [Test]
    public void Web_Root_Alone_On_Shared_File_System_Is_Shared()
    {
        var roots = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions(), contentRoot, webRoot, [],
            sharedFileSystemRoots: [webRoot]).ToDictionary(r => r.Id, r => r.IsInstanceLocal);

        Assert.That(roots, Is.EqualTo(new Dictionary<string, bool> { ["content"] = true, ["web"] = false }));
    }

    [Test]
    public void Roots_On_Shared_File_System_Are_Not_Instance_Local()
    {
        string tempOutside = Path.Combine(Path.GetTempPath(), "fe-local", "temp");
        var outside = new StoragePathMapping("~/x", tempOutside, "LocalOnly", StorageProviderKind.Local, "Local", tempOutside,
            "mapped-x", true);

        var roots = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions { InstanceLocalFiles = false }, contentRoot, webRoot,
            [localMapping, outside], sharedFileSystemRoots: [contentRoot]).ToDictionary(r => r.Id, r => r.IsInstanceLocal);

        Assert.That(roots, Is.EqualTo(new Dictionary<string, bool>
        {
            ["content"] = false,
            ["web"] = false,
            ["mapped-assets-local"] = false,
        }));
    }

    [Test]
    public void Local_Mapping_On_Web_Root_On_Shared_File_System_Stays_With_Web_Root()
    {
        var local = Mapping("wwwroot", new(StorageProviderKind.Local, false));

        var web = FileExplorerRootProvider.BuildRoots(new FileExplorerOptions(), contentRoot, webRoot, [local],
            sharedFileSystemRoots: [contentRoot]).Single(r => r.Id == "web");

        Assert.Multiple(() =>
        {
            Assert.That(web.Source, Is.EqualTo(FileSourceKind.System));
            Assert.That(web.IsInstanceLocal, Is.False);
        });
    }

    [Test]
    public void Local_Mapping_On_Web_Root_Stays_With_Web_Root()
    {
        var local = Mapping("wwwroot", new(StorageProviderKind.Local, false));

        var web = Build(true, local).Single(r => r.Id == "web");

        Assert.Multiple(() =>
        {
            Assert.That(web.Source, Is.EqualTo(FileSourceKind.System));
            Assert.That(web.RegisteredPath, Is.EqualTo("~/wwwroot"));
        });
    }
}
