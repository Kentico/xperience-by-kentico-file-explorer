using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class PathGuardTests
{
    private static readonly string rootPath = Path.Combine(Path.GetTempPath(), "fe-guard-root");

    private static readonly FileExplorerRoot contentRoot = new(
        "content", "Content root", FileExplorerRootKind.ContentRoot, rootPath, StorageProviderKind.Local, FileSourceKind.System);

    private sealed class FakeProbe(params string[] linkPaths) : IReparsePointProbe
    {
        private readonly HashSet<string> links = new(linkPaths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);

        public bool IsReparsePoint(FileExplorerRoot root, string fullPath) => links.Contains(Path.GetFullPath(fullPath));
    }

    private static PathGuard CreateGuard(params string[] linkPaths) =>
        new(new HiddenPathMatcher(FileExplorerDefaults.HiddenPaths), new FakeProbe(linkPaths));

    [Test]
    public void Empty_Path_Resolves_To_Root()
    {
        var result = CreateGuard().Resolve(contentRoot, "");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Path!.FullPath, Is.EqualTo(PathGuard.NormalizeRoot(rootPath)));
            Assert.That(result.Path.Segments, Is.Empty);
        });
    }

    [TestCase("Views/Shared")]
    [TestCase("Views\\Shared")]
    [TestCase("/Views/Shared/")]
    [TestCase("Views//Shared")]
    public void Relative_Path_Is_Normalized_Inside_Root(string input)
    {
        var result = CreateGuard().Resolve(contentRoot, input);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Path!.RelativePath, Is.EqualTo("Views/Shared"));
            Assert.That(result.Path.FullPath, Is.EqualTo(Path.Combine(PathGuard.NormalizeRoot(rootPath), "Views", "Shared")));
        });
    }

    [TestCase("..")]
    [TestCase("../outside")]
    [TestCase("Views/../../outside")]
    [TestCase("Views\\..\\..\\outside")]
    [TestCase("Views/./Shared")]
    public void Dot_Segments_Are_Rejected(string input) =>
        Assert.That(CreateGuard().Resolve(contentRoot, input).Error, Is.EqualTo(PathErrorCode.OutsideRoot));

    [TestCase("C:/Windows")]
    [TestCase("C:")]
    [TestCase("file.txt:stream")]
    [TestCase("a*b")]
    [TestCase("secrets.json.")]
    [TestCase("folder /x")]
    [TestCase("bad\u0001name")]
    public void Invalid_Segments_Are_Rejected(string input) =>
        Assert.That(CreateGuard().Resolve(contentRoot, input).Error, Is.EqualTo(PathErrorCode.InvalidPath));

    [TestCase("APPSET~1.JSO")]
    [TestCase("PROGRA~1/x.txt")]
    [TestCase("Views/INDEX~12.CSH")]
    public void Short_Name_Lookalikes_Are_Rejected_When_On(string input)
    {
        var guard = new PathGuard(new HiddenPathMatcher(FileExplorerDefaults.HiddenPaths), new FakeProbe()) { RejectShortNames = true };

        Assert.That(guard.Resolve(contentRoot, input).Error, Is.EqualTo(PathErrorCode.InvalidPath));
    }

    [TestCase("~$draft.docx", false)]
    [TestCase("backup~.txt", false)]
    [TestCase("a~b1.txt", false)]
    [TestCase("APPSET~1.JSO", true)]
    [TestCase("x~9", true)]
    public void Short_Name_Shape(string segment, bool expected) =>
        Assert.That(PathGuard.LooksLikeShortName(segment), Is.EqualTo(expected));

    [Test]
    public void Short_Names_Are_Rejected_By_Default_On_Windows_Only() =>
        Assert.That(CreateGuard().RejectShortNames, Is.EqualTo(OperatingSystem.IsWindows()));

    [TestCase("%2e%2e/outside")]
    [TestCase("..%2foutside")]
    [TestCase("%252e%252e%252foutside")]
    [TestCase("．．/outside")]
    [TestCase("....//outside")]
    public void Encoded_Traversal_Is_A_Literal_Name_Inside_Root(string input)
    {
        // The guard never URL-decodes: encoded dots are plain characters of a file name inside the root.
        var result = CreateGuard().Resolve(contentRoot, input);

        Assert.That(!result.IsSuccess || PathGuard.IsInside(rootPath, result.Path!.FullPath), Is.True);
    }

    [TestCase("/etc/passwd")]
    [TestCase("\\Windows\\win.ini")]
    public void Rooted_Paths_Become_Root_Relative(string input)
    {
        var result = CreateGuard().Resolve(contentRoot, input);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(PathGuard.IsInside(rootPath, result.Path!.FullPath), Is.True);
        });
    }

    [Test]
    public void Overlong_Path_Is_Rejected() =>
        Assert.That(CreateGuard().Resolve(contentRoot, new string('a', PathGuard.MAX_RELATIVE_PATH_LENGTH + 1)).Error,
            Is.EqualTo(PathErrorCode.InvalidPath));

    [Test]
    public void Unc_Like_Input_Stays_Relative_To_Root()
    {
        var result = CreateGuard().Resolve(contentRoot, "\\\\server\\share");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(PathGuard.IsInside(rootPath, result.Path!.FullPath), Is.True);
        });
    }

    [TestCase(".git")]
    [TestCase(".git/config")]
    [TestCase(".GIT/config")]
    [TestCase("Client/node_modules/react/index.js")]
    [TestCase("App_Data/secrets.json")]
    [TestCase("certs/site.pfx")]
    public void Hidden_Paths_Are_Rejected(string input) =>
        Assert.That(CreateGuard().Resolve(contentRoot, input).Error, Is.EqualTo(PathErrorCode.Hidden));

    [Test]
    public void Link_On_The_Way_Is_Not_Followed()
    {
        var guard = CreateGuard(Path.Combine(rootPath, "linked"));

        Assert.Multiple(() =>
        {
            Assert.That(guard.Resolve(contentRoot, "linked").Error, Is.EqualTo(PathErrorCode.Link));
            Assert.That(guard.Resolve(contentRoot, "linked/inner/file.txt").Error, Is.EqualTo(PathErrorCode.Link));
            Assert.That(guard.Resolve(contentRoot, "other/file.txt").IsSuccess, Is.True);
        });
    }

    [Test]
    public void Real_Directory_Symlink_Is_Detected()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "fe-guard-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(Path.GetTempPath(), "fe-guard-target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(target);
        try
        {
            if (!TryCreateDirectoryLink(Path.Combine(baseDir, "link"), target))
            {
                Assert.Ignore("Could not create a symlink or junction here.");
            }

            var root = contentRoot with { FullPath = baseDir };
            var guard = new PathGuard(new HiddenPathMatcher([]), new FileSourceResolver([new SystemFileSource()]));

            Assert.That(guard.Resolve(root, "link/anything").Error, Is.EqualTo(PathErrorCode.Link));
        }
        finally
        {
            string link = Path.Combine(baseDir, "link");
            if (Directory.Exists(link))
            {
                // Non-recursive delete removes the link itself, never the target's contents.
                Directory.Delete(link);
            }

            Directory.Delete(baseDir, true);
            Directory.Delete(target, true);
        }
    }

    /// <summary>
    /// Symlink, or on Windows without Developer Mode a junction (no elevation needed). Both are reparse points.
    /// </summary>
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

    [Test]
    public void Containment_Does_Not_Match_Sibling_With_Same_Prefix()
    {
        string root = Path.Combine(Path.GetTempPath(), "App");

        Assert.Multiple(() =>
        {
            Assert.That(PathGuard.IsInside(root, root + "Data"), Is.False);
            Assert.That(PathGuard.IsInside(root, Path.Combine(root, "Data")), Is.True);
            Assert.That(PathGuard.IsInside(root, root + Path.DirectorySeparatorChar), Is.True);
        });
    }

    [Test]
    public void Containment_Ignores_Case_And_Separators_On_Windows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Windows path semantics.");
        }

        Assert.Multiple(() =>
        {
            Assert.That(PathGuard.IsInside(@"C:\Sites\App", @"c:\sites\app\Views"), Is.True);
            Assert.That(PathGuard.IsInside(@"C:\Sites\App\", @"C:/Sites/App/Views"), Is.True);
            Assert.That(PathGuard.IsInside(@"C:\Sites\App", @"C:\Sites\Other"), Is.False);
        });
    }
}
