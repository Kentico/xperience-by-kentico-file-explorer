using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.StorageAccount;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class BlobMappingClassifierTests
{
    private static BlobMappingClassifier Sut(params BlobPathMapping[] mappings) => new(mappings);

    private static BlobPathMapping Azure(string path, string container, string prefix) => new(path, "SharedPersistent", container, prefix);

    [Test]
    public void Blob_Under_Mapping_Prefix_In_Its_Container_Is_Mapped()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        var result = sut.Classify("default", "assets/media/library/a.png");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsMapped, Is.True);
            Assert.That(result.Mapping?.RegisteredPath, Is.EqualTo("~/assets/media"));
        });
    }

    [Test]
    public void Prefix_Matches_Whole_Segments_Only()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.Classify("default", "assets/media-old/a.png").Reason, Is.EqualTo(BlobClassificationReasons.NO_MAPPING));
            Assert.That(sut.Classify("default", "assets/media").Reason, Is.EqualTo(BlobClassificationReasons.NO_MAPPING));
        });
    }

    [Test]
    public void Same_Prefix_In_Another_Container_Is_Unmapped()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.That(sut.Classify("support-dead-letters", "assets/media/a.png").Reason,
            Is.EqualTo(BlobClassificationReasons.UNUSED_CONTAINER));
    }

    [Test]
    public void Used_Container_Outside_Every_Prefix_Is_No_Mapping()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.That(sut.Classify("default", "old-feature/export.json").Reason, Is.EqualTo(BlobClassificationReasons.NO_MAPPING));
    }

    [Test]
    public void More_Specific_Mapping_Elsewhere_Shadows_The_Blob()
    {
        var sut = Sut(
            Azure("~/assets", "default", "assets"),
            new BlobPathMapping("~/assets/temp", "SharedTemp", null, "assets/temp"));

        var result = sut.Classify("default", "assets/temp/x.tmp");

        Assert.Multiple(() =>
        {
            Assert.That(result.Reason, Is.EqualTo(BlobClassificationReasons.SHADOWED));
            Assert.That(result.Mapping?.RegisteredPath, Is.EqualTo("~/assets/temp"));
            Assert.That(sut.Classify("default", "assets/x.png").IsMapped, Is.True);
        });
    }

    [Test]
    public void More_Specific_Mapping_On_Another_Container_Owns_Its_Prefix()
    {
        var sut = Sut(
            Azure("~/assets", "default", "assets"),
            Azure("~/assets/private", "private", "assets/private"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.Classify("private", "assets/private/a.pdf").IsMapped, Is.True);
            Assert.That(sut.Classify("default", "assets/private/a.pdf").Reason, Is.EqualTo(BlobClassificationReasons.SHADOWED));
        });
    }

    [TestCase("assets/media/Photo.png")]
    [TestCase("Assets/media/photo.png")]
    [TestCase("assets/media//photo.png")]
    [TestCase("assets/media/sub\\photo.png")]
    [TestCase("assets/media/../photo.png")]
    public void Name_CMS_IO_Cannot_Build_Is_Not_Addressable(string name)
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.That(sut.Classify("default", name).Reason, Is.EqualTo(BlobClassificationReasons.NOT_ADDRESSABLE));
    }

    [Test]
    public void Empty_Prefix_Maps_The_Whole_Container()
    {
        var sut = Sut(Azure("~", "cmsstorage", ""));

        Assert.That(sut.Classify("cmsstorage", "anything/at/all.txt").IsMapped, Is.True);
    }

    [Test]
    public void Container_Use_Lists_Registered_Paths()
    {
        var sut = Sut(
            Azure("~/assets/media", "default", "assets/media"),
            Azure("~/App_Data/LuceneSearch", "default", "app_data/lucenesearch"),
            new BlobPathMapping("~/App_Data/CMSTemp", "SharedTemp", null, "app_data/cmstemp"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsContainerUsed("default"), Is.True);
            Assert.That(sut.IsContainerUsed("support-messages"), Is.False);
            Assert.That(sut.MappingsFor("default").Select(m => m.RegisteredPath),
                Is.EquivalentTo(new[] { "~/assets/media", "~/App_Data/LuceneSearch" }));
        });
    }

    [TestCase("/Assets/Media/", "assets/media")]
    [TestCase("assets\\media", "assets/media")]
    [TestCase(null, "")]
    public void NormalizePrefix(string? input, string expected) =>
        Assert.That(BlobMappingClassifier.NormalizePrefix(input), Is.EqualTo(expected));
}

public class StorageBlobAddressTests
{
    [TestCase("default", true)]
    [TestCase("support-messages", true)]
    [TestCase("$logs", true)]
    [TestCase("ab", false)]
    [TestCase("Default", false)]
    [TestCase("a--b", false)]
    [TestCase("-ab", false)]
    [TestCase("ab-", false)]
    [TestCase("a/b", false)]
    [TestCase("../x", false)]
    [TestCase(null, false)]
    public void Container_Names(string? name, bool valid) =>
        Assert.That(StorageBlobAddress.IsValidContainer(name), Is.EqualTo(valid));

    [Test]
    public void Blob_Names() => Assert.Multiple(() =>
    {
        Assert.That(StorageBlobAddress.IsValidBlobName("a/b.txt"), Is.True);
        Assert.That(StorageBlobAddress.IsValidBlobName(""), Is.False);
        Assert.That(StorageBlobAddress.IsValidBlobName(null), Is.False);
        Assert.That(StorageBlobAddress.IsValidBlobName("a\u0000b"), Is.False);
        Assert.That(StorageBlobAddress.IsValidBlobName(new string('a', 1025)), Is.False);
    });

    // The SDK builds a URI from the name: dot segments collapse and slashes are trimmed, so these would reach another blob.
    [TestCase("../cmsroot/media/x.jpg")]
    [TestCase("zzz/../media/x.jpg")]
    [TestCase("media/./x.jpg")]
    [TestCase("/media/x.jpg")]
    [TestCase("media/x.jpg/")]
    [TestCase("media//x.jpg")]
    [TestCase("media\\x.jpg")]
    [TestCase("..")]
    public void Blob_Names_That_Would_Address_Another_Blob_Are_Refused(string name) =>
        Assert.That(StorageBlobAddress.IsValidBlobName(name), Is.False);

    [Test]
    public void List_Scopes_Are_Blob_Name_Then_Container_And_Name()
    {
        var scopes = StorageBlobAddress.ListScopes("default", "App_Data\\Private//secrets.json");

        Assert.Multiple(() =>
        {
            Assert.That(scopes[0], Is.EqualTo(new[] { "App_Data", "Private", "secrets.json" }));
            Assert.That(scopes[1], Is.EqualTo(new[] { "default", "App_Data", "Private", "secrets.json" }));
        });
    }

    [TestCase("a/b/c.txt", "c.txt")]
    [TestCase("c.txt", "c.txt")]
    [TestCase("a/", "a")]
    [TestCase("a\\b.txt", "b.txt")]
    public void File_Name(string name, string expected) =>
        Assert.That(StorageBlobAddress.FileName(name), Is.EqualTo(expected));
}

public class BlobListsTests
{
    private static BlobLists Sut(string[]? hidden = null, string[]? sensitive = null, string[]? deleteDisabled = null) =>
        new(new HiddenPathMatcher(hidden ?? []), new SensitivePathMatcher(sensitive ?? []), new DeleteDisabledPathMatcher(deleteDisabled ?? []));

    [Test]
    public void Tree_Rules_Apply_To_The_Blob_Name_As_Content_Root_Path()
    {
        var sut = Sut(["App_Data/Private"], [@"(^|/)appsettings[^/]*\.json$"], ["*.lic"]);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHidden("default", "app_data/private/x.txt"), Is.True);
            Assert.That(sut.SensitiveMatch("old", "backup/appsettings.Production.json"), Is.Not.Null);
            Assert.That(sut.DeleteDisabledMatch("old", "licenses/site.lic"), Is.EqualTo("*.lic"));
            Assert.That(sut.IsHidden("default", "assets/x.png"), Is.False);
        });
    }

    [Test]
    public void Rules_Can_Name_The_Container()
    {
        var sut = Sut(["support-messages/raw"], ["^support-dead-letters/"], ["keep/*"]);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsHidden("support-messages", "raw/1.json"), Is.True);
            Assert.That(sut.SensitiveMatch("support-dead-letters", "msg-1.json"), Is.EqualTo("^support-dead-letters/"));
            Assert.That(sut.DeleteDisabledMatch("keep", "a.txt"), Is.EqualTo("keep/*"));
        });
    }

    [Test]
    public void Backslash_Names_Do_Not_Dodge_Rules()
    {
        var sut = Sut(sensitive: [@"(^|/)secrets\.json$"]);

        Assert.That(sut.SensitiveMatch("old", "config\\secrets.json"), Is.Not.Null);
    }
}
