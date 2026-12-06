using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class HiddenPathMatcherTests
{
    [Test]
    public void Name_Rule_Matches_Any_Segment_Case_Insensitive()
    {
        var sut = new HiddenPathMatcher(["node_modules"]);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHidden(["Client", "Node_Modules", "x.js"]), Is.True);
            Assert.That(sut.IsHidden(["Client", "src"]), Is.False);
        });
    }

    [Test]
    public void Wildcard_Name_Rule_Matches_Whole_Name_Only()
    {
        var sut = new HiddenPathMatcher(["*.pfx", ".env.*"]);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHiddenName("site.pfx"), Is.True);
            Assert.That(sut.IsHiddenName("site.pfx.txt"), Is.False);
            Assert.That(sut.IsHiddenName(".env.local"), Is.True);
            Assert.That(sut.IsHiddenName(".env"), Is.False);
        });
    }

    [Test]
    public void Path_Rule_Matches_Root_Relative_Prefix()
    {
        var sut = new HiddenPathMatcher(["App_Data/Private", "\\logs\\*\\"]);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHidden(["App_Data", "Private"]), Is.True);
            Assert.That(sut.IsHidden(["app_data", "private", "a.txt"]), Is.True);
            Assert.That(sut.IsHidden(["App_Data"]), Is.False);
            Assert.That(sut.IsHidden(["Other", "App_Data", "Private"]), Is.False);
            Assert.That(sut.IsHidden(["logs", "2026"]), Is.True);
        });
    }

    [Test]
    public void Blank_Entries_Are_Ignored() =>
        Assert.That(new HiddenPathMatcher(["", "  ", "/"]).IsHidden(["anything"]), Is.False);
}
