using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class TreePagingTests
{
    private static TreeNodeDto Node(string name, bool isDirectory) => new(name, name, isDirectory, null, null, false, null, false);

    private static List<TreeNodeDto> Sorted(params TreeNodeDto[] nodes)
    {
        var list = nodes.ToList();
        list.Sort(FileExplorerService.CompareNodes);
        return list;
    }

    [Test]
    public void Folders_Sort_Before_Files_Then_By_Name()
    {
        var sorted = Sorted(Node("b.txt", false), Node("Zeta", true), Node("a.txt", false), Node("alpha", true));

        Assert.That(sorted.Select(n => n.Name), Is.EqualTo(new[] { "alpha", "Zeta", "a.txt", "b.txt" }));
    }

    [Test]
    public void Cursor_Pages_Through_All_Items_Once()
    {
        var sorted = Sorted([.. Enumerable.Range(0, 7).Select(i => Node($"f{i}.txt", false)), Node("dir", true)]);
        var seen = new List<string>();
        string? cursor = null;
        int pages = 0;

        do
        {
            var page = FileExplorerService.ApplyCursor(sorted, cursor, 3, out cursor);
            seen.AddRange(page.Select(p => p.Name));
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(sorted.Select(s => s.Name)));
            Assert.That(pages, Is.EqualTo(3));
        });
    }

    [Test]
    public void Cursor_Survives_Removed_Item()
    {
        var sorted = Sorted(Node("a", false), Node("b", false), Node("c", false), Node("d", false));
        _ = FileExplorerService.ApplyCursor(sorted, null, 2, out string? cursor);

        // "b" (the cursor key) is deleted before the next page is requested.
        sorted.RemoveAll(n => n.Name == "b");
        var next = FileExplorerService.ApplyCursor(sorted, cursor, 2, out _);

        Assert.That(next.Select(n => n.Name), Is.EqualTo(new[] { "c", "d" }));
    }

    [TestCase("not base64 !!")]
    [TestCase("eHl6")]
    public void Garbage_Cursor_Starts_From_Beginning(string cursor)
    {
        var sorted = Sorted(Node("a", false), Node("b", false));

        Assert.That(FileExplorerService.ApplyCursor(sorted, cursor, 10, out _).Select(n => n.Name), Is.EqualTo(new[] { "a", "b" }));
    }
}
