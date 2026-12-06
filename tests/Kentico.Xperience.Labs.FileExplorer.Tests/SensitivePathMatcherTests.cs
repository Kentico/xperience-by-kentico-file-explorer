using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class SensitivePathMatcherTests
{
    private static SensitivePathMatcher Create(ListOptions? options = null) =>
        new(ListOptionsMerger.Merge(FileExplorerDefaults.SensitivePaths, options));

    private static string[] Segments(string path) => path.Split('/');

    [TestCase("appsettings.json", @"(^|/)appsettings[^/]*\.json$")]
    [TestCase("appsettings.Development.json", @"(^|/)appsettings[^/]*\.json$")]
    [TestCase("APPSETTINGS.Production.JSON", @"(^|/)appsettings[^/]*\.json$")]
    [TestCase("Views/web.config", @"(^|/)web\.config$")]
    [TestCase("certs/site.pfx", @"\.(pfx|p12|pem|key|snk)$")]
    [TestCase(".env", @"(^|/)\.env(\.[^/]*)?$")]
    [TestCase(".env.local", @"(^|/)\.env(\.[^/]*)?$")]
    [TestCase("Properties/PublishProfiles/Prod.pubxml", @"\.pubxml(\.user)?$")]
    public void Defaults_Match_Credential_Files(string path, string pattern) =>
        Assert.That(Create().FindMatch(Segments(path)), Is.EqualTo(pattern));

    [TestCase("Program.cs")]
    [TestCase("Views/Shared/_Layout.cshtml")]
    [TestCase("package.json")]
    [TestCase("appsettings.md")]
    [TestCase("myappsettings.json")]
    [TestCase("web.config.bak")]
    [TestCase("wwwroot/img/logo.svg")]
    [TestCase("environment/readme.md")]
    public void Defaults_Skip_Regular_Files(string path) =>
        Assert.That(Create().IsSensitive(Segments(path)), Is.False);

    [Test]
    public void Remove_Drops_A_Single_Default()
    {
        var matcher = Create(new ListOptions { Remove = [@"(^|/)web\.config$"] });

        Assert.Multiple(() =>
        {
            Assert.That(matcher.IsSensitive(Segments("web.config")), Is.False);
            Assert.That(matcher.IsSensitive(Segments("appsettings.json")), Is.True);
        });
    }

    [Test]
    public void Add_Folder_Pattern_Matches_Everything_Below()
    {
        var matcher = Create(new ListOptions { Add = ["^App_Data/Private/"] });

        Assert.Multiple(() =>
        {
            Assert.That(matcher.FindMatch(Segments("App_Data/Private/notes.txt")), Is.EqualTo("^App_Data/Private/"));
            Assert.That(matcher.IsSensitive(Segments("App_Data/Public/notes.txt")), Is.False);
            Assert.That(matcher.IsSensitive(Segments("appsettings.json")), Is.True);
        });
    }

    [Test]
    public void Replace_Replaces_All_Defaults()
    {
        var matcher = Create(new ListOptions { Replace = [@"\.log$"] });

        Assert.Multiple(() =>
        {
            Assert.That(matcher.IsSensitive(Segments("logs/app.log")), Is.True);
            Assert.That(matcher.IsSensitive(Segments("appsettings.json")), Is.False);
        });
    }

    [Test]
    public void Invalid_Pattern_Matches_Every_File() =>
        Assert.That(new SensitivePathMatcher(["(unclosed"]).FindMatch(Segments("Views/Index.cshtml")), Is.EqualTo("(unclosed"));

    [Test]
    public void Empty_List_Matches_Nothing() =>
        Assert.That(new SensitivePathMatcher([]).IsSensitive(Segments("appsettings.json")), Is.False);
}
