using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class DeleteDisabledPathMatcherTests
{
    private static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static DeleteDisabledPathMatcher Defaults() => new(FileExplorerDefaults.DeleteDisabledPaths);

    [TestCase("bin/Kentico.Community.Portal.Web.dll", "*.dll")]
    [TestCase("bin/APP.DLL", "*.dll")]
    [TestCase("App.Pdb", "*.pdb")]
    [TestCase("tool.exe", "*.exe")]
    [TestCase("Kentico.Community.Portal.Web.deps.json", "*.deps.json")]
    [TestCase("Kentico.Community.Portal.Web.runtimeconfig.json", "*.runtimeconfig.json")]
    [TestCase("Kentico.Community.Portal.Web.staticwebassets.endpoints.json", "*.staticwebassets.*.json")]
    [TestCase("appsettings.json", "appsettings*.json")]
    [TestCase("AppSettings.Production.JSON", "appsettings*.json")]
    [TestCase("sub/appsettings.Development.json", "appsettings*.json")]
    [TestCase("Web.Config", "web.config")]
    [TestCase("App_Data/CIRepository/cms.user/administrator.xml", "CIRepository")]
    [TestCase("cirepository/x.xml", "CIRepository")]
    public void Defaults_Block_Binaries_Config_And_CI_Repository(string path, string entry) =>
        Assert.That(Defaults().FindMatch(Segments(path)), Is.EqualTo(entry));

    [TestCase("Views/Index.cshtml")]
    [TestCase("assets/media/logo.png")]
    [TestCase("App_Data/CMSTemp/e2e-temp.txt")]
    [TestCase("readme.dll.txt")]
    [TestCase("appsettings.json.bak")]
    [TestCase("my-web.config.txt")]
    public void Other_Files_Are_Deletable(string path) =>
        Assert.That(Defaults().FindMatch(Segments(path)), Is.Null);

    [TestCase(@"App_Data\Locked")]
    [TestCase("App_Data/Locked")]
    [TestCase("/App_Data/Locked/")]
    [TestCase("app_data/LOCKED")]
    public void Path_Entries_Accept_Either_Separator_And_Any_Case(string entry)
    {
        var matcher = new DeleteDisabledPathMatcher([entry]);

        Assert.Multiple(() =>
        {
            Assert.That(matcher.IsDisabled(Segments("App_Data/Locked/file.txt")), Is.True);
            Assert.That(matcher.IsDisabled(Segments("APP_DATA/locked/deep/file.txt")), Is.True);
            Assert.That(matcher.IsDisabled(Segments("App_Data/Other/file.txt")), Is.False);
            Assert.That(matcher.IsDisabled(Segments("Other/App_Data/Locked/file.txt")), Is.False);
        });
    }

    [TestCase("../outside")]
    [TestCase("App_Data/../x")]
    [TestCase("./x")]
    [TestCase("a:b")]
    [TestCase("bad|name")]
    [TestCase("<x>")]
    [TestCase("quote\"d")]
    [TestCase("tab\there")]
    [TestCase("a//b")]
    [TestCase("web.config.")]
    [TestCase("App_Data /CIRepository")]
    [TestCase("App_Data/ CIRepository")]
    public void Invalid_Entry_Blocks_Every_Delete(string invalid)
    {
        var matcher = new DeleteDisabledPathMatcher(["*.dll", invalid]);

        Assert.Multiple(() =>
        {
            Assert.That(matcher.IsDisabled(Segments("Views/Index.cshtml")), Is.True);
            Assert.That(matcher.IsDisabled(Segments("anything.txt")), Is.True);
            Assert.That(matcher.FindMatch(Segments("anything.txt")), Is.EqualTo(invalid.Trim()));
        });
    }

    [Test]
    public void Blank_Entries_Are_Ignored() =>
        Assert.That(new DeleteDisabledPathMatcher(["", "   ", "/"]).IsDisabled(Segments("a.txt")), Is.False);

    [Test]
    public void Merged_Options_Remove_And_Add()
    {
        var entries = ListOptionsMerger.Merge(FileExplorerDefaults.DeleteDisabledPaths,
            new ListOptions { Remove = ["*.pdb"], Add = ["*.lic"] });
        var matcher = new DeleteDisabledPathMatcher(entries);

        Assert.Multiple(() =>
        {
            Assert.That(matcher.IsDisabled(Segments("bin/App.pdb")), Is.False);
            Assert.That(matcher.IsDisabled(Segments("license.lic")), Is.True);
            Assert.That(matcher.IsDisabled(Segments("bin/App.dll")), Is.True);
        });
    }
}
