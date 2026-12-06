using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class ItemMappingClassifierTests
{
    private static ItemMappingClassifier Sut(params StorageItemMapping[] mappings) => new(mappings);

    private static StorageItemMapping Azure(string path, string container, string prefix) => new(path, "SharedPersistent", container, prefix);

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
            Assert.That(sut.Classify("default", "assets/media-old/a.png").Reason, Is.EqualTo(ItemClassificationReasons.NO_MAPPING));
            Assert.That(sut.Classify("default", "assets/media").Reason, Is.EqualTo(ItemClassificationReasons.NO_MAPPING));
        });
    }

    [Test]
    public void Same_Prefix_In_Another_Container_Is_Unmapped()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.That(sut.Classify("support-dead-letters", "assets/media/a.png").Reason,
            Is.EqualTo(ItemClassificationReasons.UNUSED_CONTAINER));
    }

    [Test]
    public void Used_Container_Outside_Every_Prefix_Is_No_Mapping()
    {
        var sut = Sut(Azure("~/assets/media", "default", "assets/media"));

        Assert.That(sut.Classify("default", "old-feature/export.json").Reason, Is.EqualTo(ItemClassificationReasons.NO_MAPPING));
    }

    [Test]
    public void More_Specific_Mapping_Elsewhere_Shadows_The_Blob()
    {
        var sut = Sut(
            Azure("~/assets", "default", "assets"),
            new StorageItemMapping("~/assets/temp", "SharedTemp", null, "assets/temp"));

        var result = sut.Classify("default", "assets/temp/x.tmp");

        Assert.Multiple(() =>
        {
            Assert.That(result.Reason, Is.EqualTo(ItemClassificationReasons.SHADOWED));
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
            Assert.That(sut.Classify("default", "assets/private/a.pdf").Reason, Is.EqualTo(ItemClassificationReasons.SHADOWED));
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

        Assert.That(sut.Classify("default", name).Reason, Is.EqualTo(ItemClassificationReasons.NOT_ADDRESSABLE));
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
            new StorageItemMapping("~/App_Data/CMSTemp", "SharedTemp", null, "app_data/cmstemp"));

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
        Assert.That(ItemMappingClassifier.NormalizePrefix(input), Is.EqualTo(expected));
}

public class StorageItemAddressTests
{
    [TestCase("default", true)]
    [TestCase("My Bucket.v2", true)]
    [TestCase("", false)]
    [TestCase(null, false)]
    [TestCase("a/b", false)]
    [TestCase("a\\b", false)]
    [TestCase("a\u0000b", false)]
    public void Container_Limits(string? name, bool valid) =>
        Assert.That(StorageItemAddress.IsWithinContainerLimits(name), Is.EqualTo(valid));

    [Test]
    public void Container_Length_Limit() => Assert.Multiple(() =>
    {
        Assert.That(StorageItemAddress.IsWithinContainerLimits(new string('a', StorageItemAddress.MAX_CONTAINER_NAME_LENGTH)), Is.True);
        Assert.That(StorageItemAddress.IsWithinContainerLimits(new string('a', StorageItemAddress.MAX_CONTAINER_NAME_LENGTH + 1)), Is.False);
    });

    [Test]
    public void Item_Name_Limits() => Assert.Multiple(() =>
    {
        Assert.That(StorageItemAddress.IsWithinItemNameLimits("a/b.txt"), Is.True);
        Assert.That(StorageItemAddress.IsWithinItemNameLimits("a/../b.txt"), Is.True, "syntax is the provider's rule");
        Assert.That(StorageItemAddress.IsWithinItemNameLimits(""), Is.False);
        Assert.That(StorageItemAddress.IsWithinItemNameLimits(null), Is.False);
        Assert.That(StorageItemAddress.IsWithinItemNameLimits("a\u0000b"), Is.False);
        Assert.That(StorageItemAddress.IsWithinItemNameLimits(new string('a', 1024)), Is.True);
        Assert.That(StorageItemAddress.IsWithinItemNameLimits(new string('a', 1025)), Is.False);
    });

    [Test]
    public void Prefix_And_Continuation_Limits() => Assert.Multiple(() =>
    {
        Assert.That(StorageItemAddress.IsValidPrefix(null), Is.True);
        Assert.That(StorageItemAddress.IsValidPrefix("a/b/"), Is.True);
        Assert.That(StorageItemAddress.IsValidPrefix("a\u0001"), Is.False);
        Assert.That(StorageItemAddress.IsValidPrefix(new string('a', 1025)), Is.False);
        Assert.That(StorageItemAddress.IsValidContinuation(null), Is.True);
        Assert.That(StorageItemAddress.IsValidContinuation(new string('a', StorageItemAddress.MAX_CONTINUATION_LENGTH)), Is.True);
        Assert.That(StorageItemAddress.IsValidContinuation(new string('a', StorageItemAddress.MAX_CONTINUATION_LENGTH + 1)), Is.False);
    });

    [Test]
    public void Root_Id_Names_The_Provider() =>
        Assert.That(StorageItemAddress.RootId("azure"), Is.EqualTo("storage-azure"));

    [Test]
    public void List_Scopes_Are_Item_Name_Then_Container_And_Name()
    {
        var scopes = StorageItemAddress.ListScopes("default", "App_Data\\Private//secrets.json");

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
        Assert.That(StorageItemAddress.FileName(name), Is.EqualTo(expected));
}

public class ItemListsTests
{
    private static ItemLists Sut(string[]? hidden = null, string[]? sensitive = null, string[]? deleteDisabled = null) =>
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
