using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.Extensions.Logging.Abstractions;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class ExternalStorageServiceTests
{
    private sealed class RecordingAuditor : IFileContentAuditor
    {
        public List<FileContentView> Views { get; } = [];
        public List<FileDeletion> Deletions { get; } = [];

        public Task Record(FileContentView view)
        {
            Views.Add(view);
            return Task.CompletedTask;
        }

        public Task RecordDelete(FileDeletion deletion)
        {
            Deletions.Add(deletion);
            return Task.CompletedTask;
        }
    }

    private static readonly FileExplorerUser viewer = new(42, "editor", CanViewSensitive: false);
    private static readonly FileExplorerUser sensitiveViewer = new(7, "admin", CanViewSensitive: true);
    private static readonly FileExplorerUser deleter = new(42, "editor", CanViewSensitive: false, CanDelete: true);
    private static readonly FileExplorerUser fullDeleter = new(7, "admin", CanViewSensitive: true, CanDelete: true);

    private FakeStorageProvider fake = null!;
    private RecordingAuditor auditor = null!;
    private FileExplorerOptions options = null!;
    private List<IExternalStorageMappingProvider> mappingProviders = null!;

    [SetUp]
    public void SetUp()
    {
        // "default" holds the mapped path assets/media; "old" is not used by any mapping.
        fake = new FakeStorageProvider("fake")
            .Add("default", "assets/media/a.png")
            .Add("default", "assets/media/b.png")
            .Add("default", "orphans/x.txt", "orphan")
            .Add("default", "readme.txt", "hello")
            .Add("default", "appsettings.json", "{}")
            .Add("default", "lib.dll")
            .Add("default", ".git/config")
            .Add("old", "backup/appsettings.Production.json", "{\"secret\":1}")
            .Add("old", "notes.txt", "notes");
        auditor = new RecordingAuditor();
        options = new FileExplorerOptions();
        options.Delete.Enabled = true;
        mappingProviders = [new FakeMappingProvider("fake", [new("~/assets/media", "SharedPersistent", "default", "assets/media"),
            new("~/unused", "SharedPersistent", "notcreated", "unused")])];
    }

    private ExternalStorageService Sut(params IExternalStorageProvider[] providers) =>
        new(providers.Length == 0 ? [fake] : providers, mappingProviders, auditor, new TestOptionsMonitor<FileExplorerOptions>(options),
            NullLogger<ExternalStorageService>.Instance);

    [Test]
    public async Task Unknown_Provider_Is_Refused_With_A_Fixed_Error()
    {
        var sut = Sut();

        var account = await sut.GetAccount("nope", CancellationToken.None);
        var scan = await sut.Scan("nope", "default", "", null, CancellationToken.None);
        var details = await sut.GetDetails(null, "default", "readme.txt", CancellationToken.None);
        var delete = await sut.DeleteItem("nope", "old", "notes.txt", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(account.Error?.Code, Is.EqualTo("unknownStorage"));
            Assert.That(scan.Error?.Code, Is.EqualTo("unknownStorage"));
            Assert.That(details.Error?.Code, Is.EqualTo("unknownStorage"));
            Assert.That(delete.Error?.Code, Is.EqualTo("unknownStorage"));
            Assert.That(fake.Exists("old", "notes.txt"), Is.True);
            Assert.That(sut.FindProvider("FAKE"), Is.Null, "ids are ordinal");
        });
    }

    [Test]
    public async Task Unconfigured_Provider_Has_No_Account_And_Refuses_Commands()
    {
        fake.IsConfigured = false;
        var sut = Sut();

        var account = await sut.GetAccount("fake", CancellationToken.None);
        var scan = await sut.Scan("fake", "default", "", null, CancellationToken.None);
        var content = await sut.ReadContent("fake", "old", "notes.txt", viewer, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(account.Available, Is.False);
            Assert.That(account.Error, Is.Null);
            Assert.That(scan.Error?.Code, Is.EqualTo("noStorageAccount"));
            Assert.That(content.Error?.Code, Is.EqualTo("noStorageAccount"));
            Assert.That(fake.ListItemsCalls, Is.Zero);
        });
    }

    [Test]
    public async Task Account_Lists_Containers_Mappings_And_Missing_Containers()
    {
        var account = await Sut().GetAccount("fake", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(account.Available, Is.True);
            Assert.That(account.AccountName, Is.EqualTo("fake-account"));
            Assert.That(account.Containers.Select(c => c.Name), Is.EqualTo(new[] { "default", "notcreated", "old" }));
            Assert.That(account.Containers.Single(c => c.Name == "default").RegisteredPaths, Is.EqualTo(new[] { "~/assets/media" }));
            Assert.That(account.Containers.Single(c => c.Name == "notcreated").Exists, Is.False);
            Assert.That(account.Containers.Single(c => c.Name == "old").RegisteredPaths, Is.Empty);
            Assert.That(account.Mappings, Has.Count.EqualTo(2));
            Assert.That(account.ContainersTruncated, Is.False);
        });
    }

    [Test]
    public async Task Container_List_Is_Cut_Off_At_The_Limit()
    {
        for (int i = 0; i <= ExternalStorageService.MAX_CONTAINERS; i++)
        {
            fake.Container($"c{i:D5}");
        }

        var account = await Sut().GetAccount("fake", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(account.ContainersTruncated, Is.True);
            Assert.That(account.Containers, Has.Count.EqualTo(ExternalStorageService.MAX_CONTAINERS));
        });
    }

    [Test]
    public async Task Scan_Classifies_Groups_And_Skips_Hidden()
    {
        var scan = await Sut().Scan("fake", "default", "", null, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(scan.Error, Is.Null);
            Assert.That(scan.ContainerUsed, Is.True);
            Assert.That(scan.ItemsScanned, Is.EqualTo(7));
            Assert.That(scan.HiddenSkipped, Is.EqualTo(1), ".git is hidden");
            Assert.That(scan.MappedCount, Is.EqualTo(2));
            Assert.That(scan.UnmappedCount, Is.EqualTo(4));
            Assert.That(scan.Groups.Select(g => g.Name), Is.EqualTo(new[] { "assets", "orphans" }));
            Assert.That(scan.Groups.Single(g => g.Name == "assets").MappedCount, Is.EqualTo(2));
            Assert.That(scan.Items.Select(i => i.Name), Is.EquivalentTo(new[] { "appsettings.json", "lib.dll", "readme.txt" }));
            Assert.That(scan.Items.Select(i => i.Reason).Distinct(), Is.EqualTo(new[] { ItemClassificationReasons.NO_MAPPING }));
            Assert.That(scan.NextToken, Is.Null);
            Assert.That(scan.StoppedBy, Is.Null);
        });
    }

    [Test]
    public async Task Scan_Of_Unused_Container_Marks_Every_Item_Unmapped()
    {
        var scan = await Sut().Scan("fake", "old", "", null, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(scan.ContainerUsed, Is.False);
            Assert.That(scan.UnmappedCount, Is.EqualTo(2));
            Assert.That(scan.Items.Single().Reason, Is.EqualTo(ItemClassificationReasons.UNUSED_CONTAINER));
        });
    }

    [Test]
    public async Task Scan_Stops_At_The_Entry_Limit_And_Continues_From_The_Token()
    {
        options.Search.MaxEntriesScanned = 3;
        var sut = Sut();

        var first = await sut.Scan("fake", "default", "", null, CancellationToken.None);
        var rest = await sut.Scan("fake", "default", "", first.NextToken, CancellationToken.None);
        var last = await sut.Scan("fake", "default", "", rest.NextToken, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.ItemsScanned, Is.EqualTo(3));
            Assert.That(first.StoppedBy, Is.EqualTo(ScanStopReasons.MAX_ENTRIES));
            Assert.That(first.NextToken, Is.Not.Null);
            Assert.That(rest.ItemsScanned, Is.EqualTo(3));
            Assert.That(last.ItemsScanned, Is.EqualTo(1));
            Assert.That(last.NextToken, Is.Null);
        });
    }

    [Test]
    public async Task Scan_Groups_Are_Capped_At_The_Limit()
    {
        for (int i = 0; i <= ExternalStorageService.MAX_GROUPS; i++)
        {
            fake.Add("many", $"g{i:D5}/a.txt");
        }

        var scan = await Sut().Scan("fake", "many", "", null, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(scan.Groups, Has.Count.EqualTo(ExternalStorageService.MAX_GROUPS));
            Assert.That(scan.MoreGroups, Is.EqualTo(1));
        });
    }

    [TestCase("Default", "", null)]
    [TestCase("a/b", "", null)]
    [TestCase("", "", null)]
    [TestCase("default", "\u0001", null)]
    public async Task Scan_Refuses_Invalid_Input(string container, string prefix, string? token)
    {
        var scan = await Sut().Scan("fake", container, prefix, token, CancellationToken.None);

        Assert.That(scan.Error?.Code, Is.EqualTo("invalidPath"));
    }

    [Test]
    public async Task Scan_Refuses_An_Overlong_Token() =>
        Assert.That((await Sut().Scan("fake", "default", "", new string('a', StorageItemAddress.MAX_CONTINUATION_LENGTH + 1),
            CancellationToken.None)).Error?.Code, Is.EqualTo("invalidPath"));

    [Test]
    public async Task Scan_Of_Missing_Container_Is_Not_Found() =>
        Assert.That((await Sut().Scan("fake", "missing", "", null, CancellationToken.None)).Error?.Code, Is.EqualTo("notFound"));

    [Test]
    public async Task Provider_Exception_Text_Never_Reaches_The_Result()
    {
        fake.Failure = new InvalidOperationException("secret endpoint https://acct.example/?sig=abc");
        var sut = Sut();

        var account = await sut.GetAccount("fake", CancellationToken.None);
        var scan = await sut.Scan("fake", "default", "", null, CancellationToken.None);
        var details = await sut.GetDetails("fake", "old", "notes.txt", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(account.Error?.Code, Is.EqualTo("storageUnavailable"));
            Assert.That(scan.Error?.Code, Is.EqualTo("storageUnavailable"));
            Assert.That(details.Error?.Code, Is.EqualTo("unreadable"));
            Assert.That(new[] { account.Error!.Message, scan.Error!.Message, details.Error!.Message }, Has.None.Contains("secret"));
        });
    }

    [Test]
    public async Task Details_Of_Unmapped_Item_Carry_Provider_Attributes_And_List_Matches()
    {
        var result = await Sut().GetDetails("fake", "default", "appsettings.json", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Details?.FileName, Is.EqualTo("appsettings.json"));
            Assert.That(result.Details?.Attributes.Single().Label, Is.EqualTo("Kind"));
            Assert.That(result.Details?.SensitiveBy, Is.Not.Null);
            Assert.That(result.Details?.DeleteDisabledBy, Is.EqualTo("appsettings*.json"));
            Assert.That(result.Details?.Reason, Is.EqualTo(ItemClassificationReasons.NO_MAPPING));
            Assert.That(result.Details?.ContentKind, Is.EqualTo(FileContentKinds.TEXT));
        });
    }

    [Test]
    public async Task Mapped_Items_Are_Refused()
    {
        var sut = Sut();

        var details = await sut.GetDetails("fake", "default", "assets/media/a.png", CancellationToken.None);
        var delete = await sut.DeleteItem("fake", "default", "assets/media/a.png", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(details.Error?.Code, Is.EqualTo("mapped"));
            Assert.That(delete.Error?.Code, Is.EqualTo("mapped"));
            Assert.That(fake.Exists("default", "assets/media/a.png"), Is.True);
        });
    }

    [Test]
    public async Task Hidden_Items_Are_Not_Found_And_Provider_Rules_Apply()
    {
        var sut = Sut();

        var hidden = await sut.GetDetails("fake", "default", ".git/config", CancellationToken.None);
        var invalid = await sut.GetDetails("fake", "default", "a/../readme.txt", CancellationToken.None);
        var missing = await sut.GetDetails("fake", "default", "missing.txt", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(hidden.Error?.Code, Is.EqualTo("notFound"));
            Assert.That(invalid.Error?.Code, Is.EqualTo("invalidPath"));
            Assert.That(missing.Error?.Code, Is.EqualTo("notFound"));
        });
    }

    [Test]
    public async Task Sensitive_Content_Needs_The_Permission_And_Is_Audited()
    {
        var sut = Sut();

        var refused = await sut.ReadContent("fake", "old", "backup/appsettings.Production.json", viewer, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Error?.Code, Is.EqualTo("sensitive"));
            Assert.That(auditor.Views, Is.Empty);
        });

        var allowed = await sut.ReadContent("fake", "old", "backup/appsettings.Production.json", sensitiveViewer, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(allowed.Content?.Text, Is.EqualTo("{\"secret\":1}"));
            Assert.That(allowed.Content?.RootId, Is.EqualTo("storage-fake"));
            Assert.That(auditor.Views.Single().Container, Is.EqualTo("old"));
            Assert.That(auditor.Views.Single().RootId, Is.EqualTo("storage-fake"));
            Assert.That(auditor.Views.Single().Sensitive, Is.True);
        });
    }

    [Test]
    public async Task Regular_Content_Is_Not_Audited()
    {
        var result = await Sut().ReadContent("fake", "old", "notes.txt", viewer, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Content?.Text, Is.EqualTo("notes"));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Download_Is_Audited_And_Size_Limited()
    {
        var sut = Sut();

        var opened = await sut.OpenDownload("fake", "old", "notes.txt", viewer, CancellationToken.None);
        await using (opened.Stream)
        {
            Assert.Multiple(() =>
            {
                Assert.That(opened.Error, Is.Null);
                Assert.That(opened.File?.RootId, Is.EqualTo("storage-fake"));
                Assert.That(auditor.Views.Single().Action, Is.EqualTo(FileContentAccessActions.DOWNLOAD));
            });
        }

        options.Download.MaxBytes = FileExplorerService.MIN_DOWNLOAD_BYTES;
        fake.Add("old", "big.txt", new string('a', (int)FileExplorerService.MIN_DOWNLOAD_BYTES + 1));
        Assert.That((await sut.CheckDownload("fake", "old", "big.txt", viewer, CancellationToken.None)).Error?.Code, Is.EqualTo("tooLarge"));
    }

    [Test]
    public async Task Sensitive_Download_Needs_The_Permission() =>
        Assert.That((await Sut().CheckDownload("fake", "old", "backup/appsettings.Production.json", viewer, CancellationToken.None)).Error?.Code,
            Is.EqualTo("sensitive"));

    [Test]
    public async Task Changed_Item_Is_Not_Read()
    {
        var sut = Sut();
        var check = await sut.CheckDownload("fake", "old", "notes.txt", viewer, CancellationToken.None);
        Assert.That(check.Error, Is.Null);

        fake.BeforeDelete = () => fake.Change("old", "notes.txt");
        var result = await sut.DeleteItem("fake", "old", "notes.txt", deleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("changed"));
            Assert.That(fake.Exists("old", "notes.txt"), Is.True);
            Assert.That(auditor.Deletions, Is.Empty);
        });
    }

    [Test]
    public async Task Delete_Removes_The_Item_And_Is_Audited()
    {
        var result = await Sut().DeleteItem("fake", "old", "notes.txt", deleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.True);
            Assert.That(result.RootId, Is.EqualTo("storage-fake"));
            Assert.That(fake.Exists("old", "notes.txt"), Is.False);
            Assert.That(auditor.Deletions.Single().Container, Is.EqualTo("old"));
            Assert.That(auditor.Deletions.Single().Path, Is.EqualTo("notes.txt"));
            Assert.That(auditor.Deletions.Single().RootId, Is.EqualTo("storage-fake"));
        });
    }

    [Test]
    public async Task Delete_Kill_Switch_Blocks_Everyone()
    {
        options.Delete.Enabled = false;

        var result = await Sut().DeleteItem("fake", "old", "notes.txt", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("deleteOff"));
            Assert.That(fake.Deleted, Is.Empty);
        });
    }

    [Test]
    public async Task Delete_Rules_Apply()
    {
        var sut = Sut();

        var noPermission = await sut.DeleteItem("fake", "old", "notes.txt", viewer, CancellationToken.None);
        var disabled = await sut.DeleteItem("fake", "default", "lib.dll", fullDeleter, CancellationToken.None);
        var disabledSensitive = await sut.DeleteItem("fake", "old", "backup/appsettings.Production.json", deleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(noPermission.Error?.Code, Is.EqualTo("deleteNotPermitted"));
            Assert.That(disabled.Error?.Code, Is.EqualTo("deleteDisabled"));
            Assert.That(disabledSensitive.Error?.Code, Is.EqualTo("deleteDisabled"), "delete-disabled before sensitive");
            Assert.That(fake.Deleted, Is.Empty);
        });
    }

    [Test]
    public async Task Sensitive_Delete_Needs_The_Sensitive_Permission()
    {
        options.DeleteDisabledPaths.Replace = [];
        var sut = Sut();

        var refused = await sut.DeleteItem("fake", "old", "backup/appsettings.Production.json", deleter, CancellationToken.None);
        var allowed = await sut.DeleteItem("fake", "old", "backup/appsettings.Production.json", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(refused.Error?.Code, Is.EqualTo("sensitive"));
            Assert.That(allowed.Deleted, Is.True);
            Assert.That(auditor.Deletions.Single().Sensitive, Is.True);
        });
    }

    [Test]
    public async Task Delete_Fails_Closed_While_Mappings_Are_Unresolved()
    {
        mappingProviders = [new FakeMappingProvider("fake", [], ["~/broken"])];

        var result = await Sut().DeleteItem("fake", "old", "notes.txt", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("mappingsUnresolved"));
            Assert.That(fake.Exists("old", "notes.txt"), Is.True);
        });
    }

    [Test]
    public async Task Delete_Fails_Closed_Without_A_Mapping_Provider()
    {
        var other = new FakeStorageProvider("other", "BrowseOther").Add("default", "notes.txt", "other");

        var result = await Sut(fake, other).DeleteItem("other", "default", "notes.txt", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("mappingsUnresolved"));
            Assert.That(other.Exists("default", "notes.txt"), Is.True);
        });
    }

    [Test]
    public async Task Two_Providers_Are_Kept_Apart()
    {
        var other = new FakeStorageProvider("other", "BrowseOther").Add("default", "assets/media/a.png", "other");
        mappingProviders.Add(new FakeMappingProvider("other", []));
        var sut = Sut(fake, other);

        var fakeScan = await sut.Scan("fake", "default", "assets/", null, CancellationToken.None);
        var otherScan = await sut.Scan("other", "default", "assets/", null, CancellationToken.None);
        var otherDetails = await sut.GetDetails("other", "default", "assets/media/a.png", CancellationToken.None);
        var otherDelete = await sut.DeleteItem("other", "default", "assets/media/a.png", fullDeleter, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(sut.Providers.Select(p => p.Id), Is.EqualTo(new[] { "fake", "other" }));
            Assert.That(fakeScan.MappedCount, Is.EqualTo(2), "fake's mappings apply to fake");
            Assert.That(otherScan.MappedCount, Is.Zero, "other has no mappings: everything unmapped");
            Assert.That(otherScan.ContainerUsed, Is.False);
            Assert.That(otherDetails.Details?.Reason, Is.EqualTo(ItemClassificationReasons.UNUSED_CONTAINER));
            Assert.That(otherDelete.Deleted, Is.True);
            Assert.That(otherDelete.RootId, Is.EqualTo("storage-other"));
            Assert.That(fake.Exists("default", "assets/media/a.png"), Is.True);
            Assert.That(other.Exists("default", "assets/media/a.png"), Is.False);
        });
    }

    [Test]
    public void Duplicate_Provider_Id_Keeps_The_First()
    {
        var duplicate = new FakeStorageProvider("fake", "BrowseOther");

        var sut = Sut(fake, duplicate);

        Assert.Multiple(() =>
        {
            Assert.That(sut.Providers, Has.Count.EqualTo(1));
            Assert.That(sut.FindProvider("fake"), Is.SameAs(fake));
        });
    }
}
