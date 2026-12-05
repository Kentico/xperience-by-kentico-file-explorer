using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.Extensions.Logging.Abstractions;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

/// <summary>
/// Download and delete through <see cref="FileExplorerService"/> on a real temp folder: permissions, lists, traversal, links, mounts, audit.
/// </summary>
public class FileOperationsTests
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

    private sealed class FixedRoots(params FileExplorerRoot[] roots) : IFileExplorerRootProvider
    {
        public IReadOnlyList<FileExplorerRoot> GetRoots() => roots;
    }

    private sealed class LocalEnvironment : IFileExplorerEnvironment
    {
        public bool IsSaaS => false;
    }

    private static readonly FileExplorerUser viewer = new(42, "viewer", CanViewSensitive: false);
    private static readonly FileExplorerUser deleter = new(43, "deleter", CanViewSensitive: false, CanDelete: true);
    private static readonly FileExplorerUser sensitiveDeleter = new(7, "admin", CanViewSensitive: true, CanDelete: true);
    private static readonly FileExplorerUser sensitiveViewer = new(8, "auditor", CanViewSensitive: true);

    private string rootPath = "";
    private string outsidePath = "";
    private RecordingAuditor auditor = null!;
    private FileExplorerOptions options = null!;

    [SetUp]
    public void SetUp()
    {
        rootPath = Path.Combine(Path.GetTempPath(), "fe-ops-" + Guid.NewGuid().ToString("N"));
        outsidePath = rootPath + "-outside";
        _ = Directory.CreateDirectory(Path.Combine(rootPath, "Views"));
        _ = Directory.CreateDirectory(Path.Combine(rootPath, "bin"));
        _ = Directory.CreateDirectory(Path.Combine(rootPath, "mapped", "inner"));
        _ = Directory.CreateDirectory(outsidePath);
        File.WriteAllText(Path.Combine(rootPath, "Views", "Index.cshtml"), "<h1>x</h1>");
        File.WriteAllText(Path.Combine(rootPath, "temp.txt"), "delete me");
        File.WriteAllText(Path.Combine(rootPath, "appsettings.json"), "{ \"ConnectionStrings\": {} }");
        File.WriteAllText(Path.Combine(rootPath, "notes.key.txt"), "regular");
        File.WriteAllText(Path.Combine(rootPath, "secrets.json"), "{}");
        File.WriteAllText(Path.Combine(rootPath, "site.pem"), "hidden");
        File.WriteAllBytes(Path.Combine(rootPath, "bin", "App.dll"), [0x4D, 0x5A]);
        File.WriteAllBytes(Path.Combine(rootPath, "big.bin"), new byte[4096]);
        File.WriteAllText(Path.Combine(rootPath, "mapped", "inner", "a.txt"), "under a mount");
        File.WriteAllText(Path.Combine(outsidePath, "victim.txt"), "outside");

        auditor = new RecordingAuditor();
        options = new FileExplorerOptions { Delete = new FileExplorerDeleteOptions { Enabled = true } };
    }

    [TearDown]
    public void TearDown()
    {
        foreach (string dir in new[] { rootPath, outsidePath })
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    private FileExplorerService CreateService(bool withMount = false)
    {
        var root = new FileExplorerRoot("content", "Content root", FileExplorerRootKind.ContentRoot, rootPath,
            StorageProviderKind.Local, FileSourceKind.System);
        var roots = withMount
            ? new[] { root, new FileExplorerRoot("mapped-x", "~/mapped", FileExplorerRootKind.MappedPath, Path.Combine(rootPath, "mapped"),
                StorageProviderKind.Local, FileSourceKind.System) }
            : [root];

        return new FileExplorerService(
            new FixedRoots(roots),
            new FileSourceResolver([new SystemFileSource()]),
            new LocalEnvironment(),
            auditor,
            new TestOptionsMonitor<FileExplorerOptions>(options),
            NullLogger<FileExplorerService>.Instance);
    }

    private Task<FileDeleteResult> Delete(string? path, FileExplorerUser user, string rootId = "content", bool withMount = false) =>
        CreateService(withMount).DeleteFile(rootId, path, user);

    private bool Exists(string relative) => File.Exists(Path.Combine(rootPath, relative.Replace('/', Path.DirectorySeparatorChar)));

    // ---- Delete ----

    [Test]
    public async Task Regular_File_Is_Deleted_And_Audited()
    {
        var result = await Delete("temp.txt", deleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Deleted, Is.True);
            Assert.That(Exists("temp.txt"), Is.False);
            Assert.That(auditor.Deletions, Has.Count.EqualTo(1));
            Assert.That(auditor.Deletions[0].UserID, Is.EqualTo(43));
            Assert.That(auditor.Deletions[0].Path, Is.EqualTo("temp.txt"));
            Assert.That(auditor.Deletions[0].Size, Is.EqualTo(9));
            Assert.That(auditor.Deletions[0].Sensitive, Is.False);
        });
    }

    [Test]
    public async Task Kill_Switch_Off_Refuses_Everyone()
    {
        options.Delete.Enabled = false;

        var result = await Delete("temp.txt", sensitiveDeleter);

        AssertRefused(result, "deleteOff", "temp.txt");
    }

    [Test]
    public void Delete_Is_Off_By_Default() => Assert.That(new FileExplorerOptions().Delete.Enabled, Is.False);

    [Test]
    public async Task Without_Delete_Permission_Is_Refused()
    {
        var result = await Delete("temp.txt", sensitiveViewer);

        AssertRefused(result, "deleteNotPermitted", "temp.txt");
    }

    [TestCase("bin/App.dll")]
    [TestCase("BIN/APP.DLL")]
    [TestCase(@"bin\App.dll")]
    [TestCase("/bin//App.dll")]
    [TestCase("appsettings.json")]
    [TestCase("APPSETTINGS.JSON")]
    public async Task Delete_Disabled_List_Blocks_Even_Full_Permissions(string path)
    {
        var result = await Delete(path, sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("deleteDisabled"));
            Assert.That(Exists("bin/App.dll") && Exists("appsettings.json"), Is.True);
            Assert.That(auditor.Deletions, Is.Empty);
        });
    }

    [Test]
    public async Task Configured_Disabled_Entry_With_Backslash_Blocks()
    {
        options.DeleteDisabledPaths = new ListOptions { Add = [@"Views\Index.cshtml"] };

        AssertRefused(await Delete("views/INDEX.cshtml", sensitiveDeleter), "deleteDisabled", "Views/Index.cshtml");
    }

    [Test]
    public async Task Invalid_Disabled_Entry_Blocks_Every_Delete()
    {
        options.DeleteDisabledPaths = new ListOptions { Add = ["../typo"] };

        AssertRefused(await Delete("temp.txt", sensitiveDeleter), "deleteDisabled", "temp.txt");
    }

    [Test]
    public async Task Sensitive_File_Needs_Sensitive_Permission_Too()
    {
        options.DeleteDisabledPaths = new ListOptions { Remove = ["appsettings*.json"] };

        AssertRefused(await Delete("appsettings.json", deleter), "sensitive", "appsettings.json");

        var allowed = await Delete("appsettings.json", sensitiveDeleter);
        Assert.Multiple(() =>
        {
            Assert.That(allowed.Deleted, Is.True);
            Assert.That(auditor.Deletions.Single().Sensitive, Is.True);
        });
    }

    [Test]
    public async Task Invalid_Sensitive_Pattern_Fails_Closed_For_Delete()
    {
        options.SensitivePaths = new ListOptions { Add = ["([unclosed"] };

        AssertRefused(await Delete("temp.txt", deleter), "sensitive", "temp.txt");
    }

    [TestCase("secrets.json")]
    [TestCase("site.pem")]
    [TestCase(".git/config")]
    public async Task Hidden_Files_Are_Not_Found(string path)
    {
        var result = await Delete(path, sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("notFound"));
            Assert.That(Exists("secrets.json") && Exists("site.pem"), Is.True);
        });
    }

    [TestCase("../" + "{outside}/victim.txt", "outsideRoot")]
    [TestCase(@"..\{outside}\victim.txt", "outsideRoot")]
    [TestCase("Views/../../{outside}/victim.txt", "outsideRoot")]
    [TestCase("%2e%2e/{outside}/victim.txt", "notFound")]
    [TestCase("..%2f{outside}%2fvictim.txt", "notFound")]
    [TestCase("%252e%252e/{outside}/victim.txt", "notFound")]
    [TestCase("\uFF0E\uFF0E/{outside}/victim.txt", "notFound")]
    [TestCase("C:/Windows/win.ini", "invalidPath")]
    [TestCase("\\\\?\\C:\\Windows\\win.ini", "invalidPath")]
    [TestCase("temp.txt::$DATA", "invalidPath")]
    [TestCase("temp.txt.", "invalidPath")]
    [TestCase("temp.txt ", "invalidPath")]
    public async Task Traversal_And_Encoded_Paths_Never_Delete_Outside(string template, string code)
    {
        string path = template.Replace("{outside}", Path.GetFileName(outsidePath));

        var result = await Delete(path, sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error?.Code, Is.EqualTo(code));
            Assert.That(File.Exists(Path.Combine(outsidePath, "victim.txt")), Is.True);
            Assert.That(Exists("temp.txt"), Is.True);
            Assert.That(result.Error?.Message, Does.Not.Contain(rootPath));
        });
    }

    [Test]
    public async Task Windows_Short_Names_Never_Reach_The_File()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("8.3 short names exist on Windows only.");
        }

        var delete = await Delete("APPSET~1.JSO", sensitiveDeleter);
        var download = await CreateService().OpenDownload("content", "APPSET~1.JSO", viewer);

        Assert.Multiple(() =>
        {
            Assert.That(delete.Error?.Code, Is.EqualTo("invalidPath"));
            Assert.That(download.Error?.Code, Is.EqualTo("invalidPath"));
            Assert.That(Exists("appsettings.json"), Is.True);
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Rooted_Absolute_Path_Stays_Inside_Root()
    {
        // A leading separator is dropped: "/<abs path>" is read as root-relative segments, never as the absolute path.
        string absolute = Path.Combine(outsidePath, "victim.txt").Replace('\\', '/');

        var result = await Delete("/" + absolute.TrimStart('/'), sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.False);
            Assert.That(File.Exists(Path.Combine(outsidePath, "victim.txt")), Is.True);
        });
    }

    [TestCase("", "notAFile")]
    [TestCase("Views", "notAFile")]
    [TestCase("missing.txt", "notFound")]
    public async Task Root_Folders_And_Missing_Files_Are_Refused(string path, string code)
    {
        AssertRefused(await Delete(path, sensitiveDeleter), code, "Views/Index.cshtml");
        Assert.That(Directory.Exists(Path.Combine(rootPath, "Views")), Is.True);
    }

    [Test]
    public async Task Unknown_Root_Is_Refused() =>
        AssertRefused(await Delete("temp.txt", sensitiveDeleter, "nope"), "unknownRoot", "temp.txt");

    [Test]
    public async Task Path_Below_Another_Roots_Mount_Is_Refused_From_The_Outer_Root()
    {
        AssertRefused(await Delete("mapped/inner/a.txt", sensitiveDeleter, withMount: true), "inMount", "mapped/inner/a.txt");

        var fromMappedRoot = await Delete("inner/a.txt", sensitiveDeleter, "mapped-x", withMount: true);
        Assert.That(fromMappedRoot.Deleted, Is.True);
    }

    [Test]
    public async Task Outer_Root_Lists_Apply_Through_A_Nested_Root()
    {
        // Entries written for the content root ("mapped/...") still apply when the file is reached through the nested root.
        options.DeleteDisabledPaths = new ListOptions { Add = ["mapped/inner"] };
        options.SensitivePaths = new ListOptions { Add = ["^mapped/inner/"] };
        var service = CreateService(withMount: true);

        var delete = await service.DeleteFile("mapped-x", "inner/a.txt", sensitiveDeleter);
        var download = service.CheckDownload("mapped-x", "inner/a.txt", viewer);
        var details = service.GetDetails("mapped-x", "inner/a.txt").Details!;

        Assert.Multiple(() =>
        {
            Assert.That(delete.Error?.Code, Is.EqualTo("deleteDisabled"));
            Assert.That(download.Error?.Code, Is.EqualTo("sensitive"));
            Assert.That(details.SensitiveBy, Is.EqualTo("^mapped/inner/"));
            Assert.That(details.DeleteDisabledBy, Is.EqualTo("mapped/inner"));
            Assert.That(Exists("mapped/inner/a.txt"), Is.True);
        });
    }

    [Test]
    public async Task Nested_Root_Inside_A_Hidden_Folder_Is_Left_Out()
    {
        options.HiddenPaths = new ListOptions { Add = ["mapped"] };
        var service = CreateService(withMount: true);

        var delete = await service.DeleteFile("mapped-x", "inner/a.txt", sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(service.GetRoots().Select(r => r.Id), Is.EqualTo(new[] { "content" }));
            Assert.That(delete.Error?.Code, Is.EqualTo("unknownRoot"));
            Assert.That(service.ListChildren("content", "", null, CancellationToken.None).Items.Select(i => i.Name),
                Has.None.EqualTo("mapped"));
            Assert.That(Exists("mapped/inner/a.txt"), Is.True);
        });
    }

    [Test]
    public async Task File_Behind_A_Directory_Link_Is_Not_Deleted()
    {
        if (!TryCreateDirectoryLink(Path.Combine(rootPath, "link"), outsidePath))
        {
            Assert.Ignore("Could not create a symlink or junction here.");
        }

        try
        {
            var result = await Delete("link/victim.txt", sensitiveDeleter);

            Assert.Multiple(() =>
            {
                Assert.That(result.Error?.Code, Is.EqualTo("link"));
                Assert.That(File.Exists(Path.Combine(outsidePath, "victim.txt")), Is.True);
            });
        }
        finally
        {
            Directory.Delete(Path.Combine(rootPath, "link"));
        }
    }

    [Test]
    public async Task File_Symlink_Is_Not_Deleted()
    {
        string link = Path.Combine(rootPath, "victim-link.txt");
        try
        {
            _ = File.CreateSymbolicLink(link, Path.Combine(outsidePath, "victim.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Ignore("Could not create a file symlink here (needs Developer Mode on Windows).");
        }

        var result = await Delete("victim-link.txt", sensitiveDeleter);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error?.Code, Is.EqualTo("link"));
            Assert.That(File.Exists(link), Is.True);
            Assert.That(File.Exists(Path.Combine(outsidePath, "victim.txt")), Is.True);
        });
    }

    [Test]
    public void Details_Report_Delete_Disabled_Pattern()
    {
        var service = CreateService();

        Assert.Multiple(() =>
        {
            Assert.That(service.GetDetails("content", "bin/App.dll").Details!.DeleteDisabledBy, Is.EqualTo("*.dll"));
            Assert.That(service.GetDetails("content", "temp.txt").Details!.DeleteDisabledBy, Is.Null);
            Assert.That(service.GetDetails("content", "Views").Details!.DeleteDisabledBy, Is.Null);
        });
    }

    // ---- Download ----

    [Test]
    public async Task Regular_Download_Is_Streamed_And_Audited()
    {
        var service = CreateService();
        Assert.That(service.CheckDownload("content", "Views/Index.cshtml", viewer).Error, Is.Null);

        var opened = await service.OpenDownload("content", "Views/Index.cshtml", viewer);
        using var reader = new StreamReader(opened.Stream!);
        string text = await reader.ReadToEndAsync();

        Assert.Multiple(() =>
        {
            Assert.That(opened.Error, Is.Null);
            Assert.That(text, Is.EqualTo("<h1>x</h1>"));
            Assert.That(opened.File!.Name, Is.EqualTo("Index.cshtml"));
            Assert.That(auditor.Views, Has.Count.EqualTo(1));
            Assert.That(auditor.Views[0].Action, Is.EqualTo(FileContentAccessActions.DOWNLOAD));
            Assert.That(auditor.Views[0].Sensitive, Is.False);
            Assert.That(auditor.Views[0].UserID, Is.EqualTo(42));
            Assert.That(auditor.Views[0].BytesReturned, Is.EqualTo(10));
        });
    }

    [Test]
    public async Task Sensitive_Download_Needs_Sensitive_Permission()
    {
        var service = CreateService();
        var refused = await service.OpenDownload("content", "appsettings.json", viewer);

        Assert.Multiple(() =>
        {
            Assert.That(service.CheckDownload("content", "appsettings.json", viewer).Error?.Code, Is.EqualTo("sensitive"));
            Assert.That(refused.Stream, Is.Null);
            Assert.That(refused.Error?.Code, Is.EqualTo("sensitive"));
            Assert.That(auditor.Views, Is.Empty);
        });

        var opened = await service.OpenDownload("content", "appsettings.json", sensitiveViewer);
        await opened.Stream!.DisposeAsync();
        Assert.That(auditor.Views.Single().Sensitive, Is.True);
    }

    [TestCase("secrets.json", "notFound")]
    [TestCase("../x.txt", "outsideRoot")]
    [TestCase("", "notAFile")]
    [TestCase("Views", "notAFile")]
    [TestCase("missing.txt", "notFound")]
    public async Task Rejected_Downloads_Open_Nothing_And_Audit_Nothing(string path, string code)
    {
        var opened = await CreateService().OpenDownload("content", path, sensitiveViewer);

        Assert.Multiple(() =>
        {
            Assert.That(opened.Stream, Is.Null);
            Assert.That(opened.Error?.Code, Is.EqualTo(code));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Download_Over_Limit_Is_Refused()
    {
        options.Download.MaxBytes = 1024;

        var opened = await CreateService().OpenDownload("content", "big.bin", viewer);

        Assert.Multiple(() =>
        {
            Assert.That(opened.Error?.Code, Is.EqualTo("tooLarge"));
            Assert.That(auditor.Views, Is.Empty);
        });
    }

    [Test]
    public async Task Download_Below_A_Mount_Is_Refused() =>
        Assert.That((await CreateService(withMount: true).OpenDownload("content", "mapped/inner/a.txt", viewer)).Error?.Code,
            Is.EqualTo("inMount"));

    [TestCase(0L, FileExplorerService.MIN_DOWNLOAD_BYTES)]
    [TestCase(long.MaxValue, FileExplorerService.MAX_DOWNLOAD_BYTES)]
    [TestCase(5000L, 5000L)]
    public void Download_Limit_Is_Clamped(long configured, long expected) =>
        Assert.That(FileExplorerService.ClampDownloadBytes(configured), Is.EqualTo(expected));

    private void AssertRefused(FileDeleteResult result, string code, string mustStillExist) =>
        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error?.Code, Is.EqualTo(code));
            Assert.That(result.Error?.Message, Does.Not.Contain(rootPath));
            Assert.That(Exists(mustStillExist), Is.True);
            Assert.That(auditor.Deletions, Is.Empty);
        });

    private static bool TryCreateDirectoryLink(string linkPath, string target)
    {
        try
        {
            _ = Directory.CreateSymbolicLink(linkPath, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }
        }

        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", linkPath, target },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        });
        process?.WaitForExit(10_000);
        return Directory.Exists(linkPath);
    }
}
