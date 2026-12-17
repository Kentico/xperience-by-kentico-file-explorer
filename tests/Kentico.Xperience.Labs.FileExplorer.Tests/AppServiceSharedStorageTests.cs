using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

/// <summary>
/// <see cref="AppServiceSharedStorage"/>: the App Service content share from environment variables.
/// </summary>
public class AppServiceSharedStorageTests
{
    private static IReadOnlyList<string> Roots(bool isWindows, params (string Name, string Value)[] variables)
    {
        var values = variables.ToDictionary(v => v.Name, v => v.Value);
        return AppServiceSharedStorage.GetSharedRoots(name => values.GetValueOrDefault(name), isWindows);
    }

    [Test]
    public void Not_On_App_Service_Is_Empty() =>
        Assert.That(Roots(OperatingSystem.IsWindows(), ("HOME", Path.GetTempPath())), Is.Empty);

    [Test]
    public void Windows_Home_Is_Shared_By_Default()
    {
        Assume.That(OperatingSystem.IsWindows(), "Windows paths");

        var roots = Roots(true, ("WEBSITE_SITE_NAME", "app"), ("HOME", @"C:\home"), ("SystemDrive", "C:"));

        Assert.Multiple(() =>
        {
            Assert.That(roots, Is.EqualTo(new[] { @"C:\home", @"D:\home" }));
            Assert.That(AppServiceSharedStorage.Contains(roots, @"D:\home\site\wwwroot"), Is.True);
            Assert.That(AppServiceSharedStorage.Contains(roots, @"C:\local\Temp"), Is.False);
        });
    }

    [Test]
    public void Windows_Local_Cache_Is_Empty() =>
        Assert.That(Roots(true, ("WEBSITE_SITE_NAME", "app"), ("HOME", @"C:\home"), ("WEBSITE_LOCAL_CACHE_OPTION", "Always")),
            Is.Empty);

    [Test]
    public void Windows_Home_On_Other_Drive_Has_No_Alias()
    {
        Assume.That(OperatingSystem.IsWindows(), "Windows paths");

        Assert.That(Roots(true, ("WEBSITE_SITE_NAME", "app"), ("HOME", @"E:\home"), ("SystemDrive", "C:")),
            Is.EqualTo(new[] { @"E:\home" }));
    }

    [Test]
    public void Storage_Location_Keeps_Two_Value_Api()
    {
        var location = new StorageLocation(Provider: StorageProviderKind.Local, HasCustomRootPath: true);
        location.Deconstruct(Provider: out var provider, HasCustomRootPath: out bool hasCustomRootPath);

        Assert.Multiple(() =>
        {
            Assert.That(location.IsSharedStorage, Is.False);
            Assert.That(provider, Is.EqualTo(StorageProviderKind.Local));
            Assert.That(hasCustomRootPath, Is.True);
        });
    }

    [Test]
    public void Windows_Home_On_D_Also_Counts_On_System_Drive()
    {
        Assume.That(OperatingSystem.IsWindows(), "Windows paths");

        Assert.That(Roots(true, ("WEBSITE_SITE_NAME", "app"), ("HOME", @"D:\home"), ("SystemDrive", "C:")),
            Is.EqualTo(new[] { @"D:\home", @"C:\home" }));
    }

    [Test]
    public void Windows_Storage_Off_Is_Empty() =>
        Assert.That(Roots(true, ("WEBSITE_SITE_NAME", "app"), ("HOME", @"C:\home"), ("WEBSITES_ENABLE_APP_SERVICE_STORAGE", "false")),
            Is.Empty);

    [Test]
    public void Linux_Storage_Off_Is_Empty() =>
        Assert.That(Roots(false, ("WEBSITE_SITE_NAME", "app"), ("HOME", "/home"), ("WEBSITES_ENABLE_APP_SERVICE_STORAGE", "false")),
            Is.Empty);

    [Test]
    public void Linux_Home_Is_Shared_By_Default()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "Unix paths");

        Assert.That(Roots(false, ("WEBSITE_SITE_NAME", "app"), ("HOME", "/home")), Is.EqualTo(new[] { "/home" }));
    }

    [Test]
    public void Contains_Paths_Below_A_Root()
    {
        string root = Path.Combine(Path.GetTempPath(), "fe-home");

        Assert.Multiple(() =>
        {
            Assert.That(AppServiceSharedStorage.Contains([root], Path.Combine(root, "site", "wwwroot")), Is.True);
            Assert.That(AppServiceSharedStorage.Contains([root], root + "-other"), Is.False);
        });
    }
}
