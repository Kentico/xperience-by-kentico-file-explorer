using Kentico.Xperience.Labs.FileExplorer.Configuration;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class ListOptionsMergerTests
{
    private static readonly string[] defaults = [".git", "node_modules", "secrets.json"];

    [Test]
    public void No_Options_Returns_Defaults() =>
        Assert.That(ListOptionsMerger.Merge(defaults, null), Is.EqualTo(defaults));

    [Test]
    public void Add_Appends_To_Defaults() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Add = ["*.log"] }),
            Is.EqualTo(new[] { ".git", "node_modules", "secrets.json", "*.log" }));

    [Test]
    public void Remove_Drops_Single_Default_Case_Insensitive() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Remove = ["NODE_MODULES"] }),
            Is.EqualTo(new[] { ".git", "secrets.json" }));

    [Test]
    public void Replace_Discards_Defaults() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Replace = ["bin"] }),
            Is.EqualTo(new[] { "bin" }));

    [Test]
    public void Replace_With_Empty_List_Clears_Defaults() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Replace = [] }), Is.Empty);

    [Test]
    public void Replace_Then_Remove_Then_Add() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Replace = ["a", "b"], Remove = ["a"], Add = ["c"] }),
            Is.EqualTo(new[] { "b", "c" }));

    [Test]
    public void Add_Wins_Over_Remove_For_Same_Entry() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Remove = [".git"], Add = [".git"] }),
            Is.EqualTo(new[] { "node_modules", "secrets.json", ".git" }));

    [Test]
    public void Trims_Drops_Blanks_And_Duplicates() =>
        Assert.That(ListOptionsMerger.Merge(defaults, new ListOptions { Add = ["  .GIT ", "", "   ", "x", "X"] }),
            Is.EqualTo(new[] { ".git", "node_modules", "secrets.json", "x" }));
}
