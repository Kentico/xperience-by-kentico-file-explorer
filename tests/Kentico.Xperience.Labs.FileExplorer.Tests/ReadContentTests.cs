using System.Text;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

internal sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

public class ReadContentTests
{
    private sealed class RecordingAuditor : IFileContentAuditor
    {
        public List<FileContentView> Views { get; } = [];

        public Task Record(FileContentView view)
        {
            Views.Add(view);
            return Task.CompletedTask;
        }

        public Task RecordDelete(FileDeletion deletion) => Task.CompletedTask;
    }

    private sealed class FixedRoots(params FileExplorerRoot[] roots) : IFileExplorerRootProvider
    {
        public IReadOnlyList<FileExplorerRoot> GetRoots() => roots;
    }

    private sealed class LocalEnvironment : IFileExplorerEnvironment
    {
        public bool IsSaaS => false;
    }

    private static readonly FileExplorerUser editor = new(42, "editor", CanViewSensitive: false);
    private static readonly FileExplorerUser sensitiveUser = new(7, "admin", CanViewSensitive: true);

    private string rootPath = "";
    private RecordingAuditor auditor = null!;
    private FileExplorerOptions options = null!;

    [SetUp]
    public void SetUp()
    {
        rootPath = Path.Combine(Path.GetTempPath(), "fe-read-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Path.Combine(rootPath, "Views"));
        File.WriteAllText(Path.Combine(rootPath, "Views", "Index.cshtml"), "<h1>@Model.Title</h1>\n<p>x</p>");
        File.WriteAllText(Path.Combine(rootPath, "appsettings.json"), "{ \"ConnectionStrings\": {} }");
        File.WriteAllText(Path.Combine(rootPath, "secrets.json"), "{}");
        File.WriteAllBytes(Path.Combine(rootPath, "binary.txt"), [0x41, 0x00, 0x42]);
        File.WriteAllBytes(Path.Combine(rootPath, "app.dll"), [0x4D, 0x5A]);
        File.WriteAllBytes(Path.Combine(rootPath, "logo.png"), [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllBytes(Path.Combine(rootPath, "big.png"), new byte[2048]);
        File.WriteAllText(Path.Combine(rootPath, "long.txt"), string.Join('\n', Enumerable.Range(1, 20)));

        auditor = new RecordingAuditor();
        options = new FileExplorerOptions();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(rootPath))
        {
            Directory.Delete(rootPath, true);
        }
    }

    private FileExplorerService CreateService()
    {
        var root = new FileExplorerRoot("content", "Content root", FileExplorerRootKind.ContentRoot, rootPath,
            StorageProviderKind.Local, FileSourceKind.System);
        return new FileExplorerService(
            new FixedRoots(root),
            new FileSourceResolver([new SystemFileSource()]),
            new LocalEnvironment(),
            auditor,
            new TestOptionsMonitor<FileExplorerOptions>(options),
            NullLogger<FileExplorerService>.Instance);
    }

    private Task<FileContentResult> Read(string path, FileExplorerUser? user = null) => CreateService().ReadContent("content", path, user ?? editor, CancellationToken.None);

    [Test]
    public async Task Regular_Text_File_Is_Returned_Without_Audit()
    {
        var result = await Read("Views/Index.cshtml");

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Content!.Kind, Is.EqualTo(FileContentKinds.TEXT));
            Assert.That(result.Content.Text, Does.StartWith("<h1>"));
            Assert.That(result.Content.LineCount, Is.EqualTo(2));
            Assert.That(result.Content.Truncated, Is.False);
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Sensitive_File_Is_Returned_And_Audited_With_Sensitive_Permission()
    {
        var result = await Read("appsettings.json", sensitiveUser);

        Assert.Multiple(() =>
        {
            Assert.That(result.Content?.Text, Does.Contain("ConnectionStrings"));
            Assert.That(auditor.Views, Has.Count.EqualTo(1));
            Assert.That(auditor.Views[0].UserID, Is.EqualTo(7));
            Assert.That(auditor.Views[0].Path, Is.EqualTo("appsettings.json"));
            Assert.That(auditor.Views[0].BytesReturned, Is.EqualTo(result.Content!.BytesReturned));
        });
    }

    [Test]
    public async Task Line_Limit_Truncates_And_Audits_Truncated()
    {
        options.Content.MaxTextLines = 5;
        options.SensitivePaths = new ListOptions { Add = [@"^long\.txt$"] };

        var result = await Read("long.txt", sensitiveUser);

        Assert.Multiple(() =>
        {
            Assert.That(result.Content!.LineCount, Is.EqualTo(5));
            Assert.That(result.Content.TruncatedBy, Is.EqualTo(TruncationReasons.LINES));
            Assert.That(auditor.Views.Single().Truncated, Is.True);
        });
    }

    [TestCase("appsettings.json", "sensitive")]
    [TestCase("secrets.json", "notFound")]
    [TestCase("../outside.txt", "outsideRoot")]
    [TestCase("missing.txt", "notFound")]
    [TestCase("Views", "noViewer")]
    [TestCase("", "notAFile")]
    [TestCase("app.dll", "noViewer")]
    [TestCase("binary.txt", "binary")]
    public async Task Rejected_Reads_Return_Fixed_Errors_And_No_Audit(string path, string code)
    {
        var result = await Read(path);

        Assert.Multiple(() =>
        {
            Assert.That(result.Content, Is.Null);
            Assert.That(result.Error?.Code, Is.EqualTo(code));
            Assert.That(result.Error?.Message, Does.Not.Contain(rootPath));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Unknown_Root_Is_Rejected() =>
        Assert.That((await CreateService().ReadContent("nope", "a.txt", editor, CancellationToken.None)).Error?.Code, Is.EqualTo("unknownRoot"));

    [Test]
    public async Task Removed_Pattern_Makes_File_Regular()
    {
        options.SensitivePaths = new ListOptions { Remove = [@"(^|/)appsettings[^/]*\.json$"] };

        var result = await Read("appsettings.json");

        Assert.Multiple(() =>
        {
            Assert.That(result.Content?.Text, Does.Contain("ConnectionStrings"));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Image_Is_Returned_As_Base64()
    {
        var result = await Read("logo.png");

        Assert.Multiple(() =>
        {
            Assert.That(result.Content!.Kind, Is.EqualTo(FileContentKinds.IMAGE));
            Assert.That(result.Content.MediaType, Is.EqualTo("image/png"));
            Assert.That(Convert.FromBase64String(result.Content.Base64!), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
            Assert.That(result.Content.Text, Is.Null);
        });
    }

    [Test]
    public async Task Image_Over_Limit_Is_Too_Large()
    {
        options.Content.MaxImageBytes = 1024;

        var result = await Read("big.png");

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("tooLarge"));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public void Details_Report_Content_Kind_And_Sensitive_Pattern()
    {
        var service = CreateService();
        var sensitive = service.GetDetails("content", "appsettings.json").Details!;
        var view = service.GetDetails("content", "Views/Index.cshtml").Details!;
        var folder = service.GetDetails("content", "Views").Details!;

        Assert.Multiple(() =>
        {
            Assert.That(sensitive.SensitiveBy, Is.EqualTo(@"(^|/)appsettings[^/]*\.json$"));
            Assert.That(sensitive.ContentKind, Is.EqualTo(FileContentKinds.TEXT));
            Assert.That(view.SensitiveBy, Is.Null);
            Assert.That(view.ContentKind, Is.EqualTo(FileContentKinds.TEXT));
            Assert.That(folder.ContentKind, Is.EqualTo(FileContentKinds.NONE));
        });
    }

    [Test]
    public async Task Utf8_Bom_File_Is_Read()
    {
        await File.WriteAllBytesAsync(Path.Combine(rootPath, "bom.json"), [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("{}")]);

        var result = await Read("bom.json");

        Assert.That(result.Content?.Text, Is.EqualTo("{}"));
    }
}
