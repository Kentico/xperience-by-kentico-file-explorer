using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Search;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileSearchRequestValidatorTests
{
    private static readonly FileSearchLimitsSnapshot defaultLimits = FileSearchLimitsSnapshot.From(new FileExplorerSearchLimits
    {
        MaxResults = 50,
        MaxPatternLength = 20,
    });

    private static FileSearchRequest Request(
        string? rootId = "content",
        string? path = "",
        string? query = "",
        string[]? extensions = null,
        long? minSize = null,
        long? maxSize = null,
        DateTime? from = null,
        DateTime? to = null,
        int? maxResults = null) =>
        new(rootId, path, query, true, extensions, minSize, maxSize, from, to, maxResults);

    private static IEnumerable<string> ErrorFields(FileSearchRequest? request) =>
        FileSearchRequestValidator.Validate(request, defaultLimits).Errors.Select(e => e.Field);

    [Test]
    public void Null_Request_Is_Invalid() =>
        Assert.That(FileSearchRequestValidator.Validate(null, defaultLimits).IsValid, Is.False);

    [Test]
    public void Valid_Request_Uses_Configured_Max_Results()
    {
        var result = FileSearchRequestValidator.Validate(Request(query: "Index"), defaultLimits);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Criteria!.MaxResults, Is.EqualTo(50));
            Assert.That(result.Criteria.MatchKind, Is.EqualTo(NameMatchKind.Text));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Missing_Root_Is_Invalid(string? rootId) =>
        Assert.That(ErrorFields(Request(rootId: rootId)), Does.Contain("rootId"));

    [Test]
    public void Pattern_Longer_Than_Limit_Is_Invalid() =>
        Assert.That(ErrorFields(Request(query: new string('a', 21))), Does.Contain("query"));

    [TestCase("Views/*.cshtml")]
    [TestCase("..\\secrets.json")]
    [TestCase("c:*")]
    [TestCase("**/*.cs")]
    [TestCase("a|b")]
    public void Path_Like_Patterns_Are_Invalid(string query) =>
        Assert.That(ErrorFields(Request(query: query)), Does.Contain("query"));

    [TestCase("*.cshtml", NameMatchKind.Glob)]
    [TestCase("Index?.cs", NameMatchKind.Glob)]
    [TestCase("layout", NameMatchKind.Text)]
    [TestCase("", NameMatchKind.Any)]
    public void Match_Kind_Is_Detected(string query, NameMatchKind expected) =>
        Assert.That(FileSearchRequestValidator.Validate(Request(query: query), defaultLimits).Criteria!.MatchKind, Is.EqualTo(expected));

    [Test]
    public void Glob_Matches_Names_Case_Insensitive()
    {
        var criteria = FileSearchRequestValidator.Validate(Request(query: "*.cshtml"), defaultLimits).Criteria!;
        var matches = FileSearchRequestValidator.CreateNameMatcher(criteria);

        Assert.Multiple(() =>
        {
            Assert.That(matches("_Layout.cshtml"), Is.True);
            Assert.That(matches("INDEX.CSHTML"), Is.True);
            Assert.That(matches("Index.cs"), Is.False);
            Assert.That(matches("Index.cshtml.cs"), Is.False);
        });
    }

    [Test]
    public void Text_Matches_Substring_Case_Insensitive()
    {
        var criteria = FileSearchRequestValidator.Validate(Request(query: "layout"), defaultLimits).Criteria!;
        var matches = FileSearchRequestValidator.CreateNameMatcher(criteria);

        Assert.Multiple(() =>
        {
            Assert.That(matches("_Layout.cshtml"), Is.True);
            Assert.That(matches("Index.cshtml"), Is.False);
        });
    }

    [Test]
    public void Extensions_Are_Normalized()
    {
        var criteria = FileSearchRequestValidator.Validate(Request(extensions: ["cshtml", ".JSON", "*.css", " "]), defaultLimits).Criteria!;

        Assert.That(criteria.Extensions, Is.EquivalentTo(new[] { ".cshtml", ".JSON", ".css" }));
    }

    [Test]
    public void Invalid_Extension_Is_Rejected() =>
        Assert.That(ErrorFields(Request(extensions: ["c/s"])), Does.Contain("extensions"));

    [Test]
    public void Too_Many_Extensions_Are_Rejected() =>
        Assert.That(ErrorFields(Request(extensions: [.. Enumerable.Range(0, 21).Select(i => "e" + i)])), Does.Contain("extensions"));

    [Test]
    public void Negative_And_Inverted_Sizes_Are_Rejected() => Assert.Multiple(() =>
    {
        Assert.That(ErrorFields(Request(minSize: -1)), Does.Contain("minSize"));
        Assert.That(ErrorFields(Request(maxSize: -1)), Does.Contain("maxSize"));
        Assert.That(ErrorFields(Request(minSize: 10, maxSize: 5)), Does.Contain("maxSize"));
    });

    [Test]
    public void Inverted_Dates_Are_Rejected() =>
        Assert.That(ErrorFields(Request(from: new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), to: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))), Does.Contain("modifiedTo"));

    [Test]
    public void Requested_Max_Results_Is_Capped_And_Must_Be_Positive() => Assert.Multiple(() =>
    {
        Assert.That(FileSearchRequestValidator.Validate(Request(maxResults: 10), defaultLimits).Criteria!.MaxResults, Is.EqualTo(10));
        Assert.That(FileSearchRequestValidator.Validate(Request(maxResults: 5000), defaultLimits).Criteria!.MaxResults, Is.EqualTo(50));
        Assert.That(ErrorFields(Request(maxResults: 0)), Does.Contain("maxResults"));
    });

    [Test]
    public void Overlong_Or_Control_Path_Is_Rejected() => Assert.Multiple(() =>
    {
        Assert.That(ErrorFields(Request(path: new string('a', 2000))), Does.Contain("path"));
        Assert.That(ErrorFields(Request(path: "a\nb")), Does.Contain("path"));
    });

    [Test]
    public void Configured_Limits_Are_Clamped_To_Hard_Maximums()
    {
        var limits = FileSearchLimitsSnapshot.From(new FileExplorerSearchLimits
        {
            MaxResults = int.MaxValue,
            MaxDepth = -5,
            MaxEntriesScanned = 0,
            TimeoutSeconds = 100_000,
            MaxPatternLength = 10_000,
        });

        Assert.Multiple(() =>
        {
            Assert.That(limits.MaxResults, Is.EqualTo(FileSearchLimitsSnapshot.HARD_MAX_RESULTS));
            Assert.That(limits.MaxDepth, Is.EqualTo(0));
            Assert.That(limits.MaxEntriesScanned, Is.EqualTo(1));
            Assert.That(limits.Timeout, Is.EqualTo(TimeSpan.FromSeconds(FileSearchLimitsSnapshot.HARD_MAX_TIMEOUT_SECONDS)));
            Assert.That(limits.MaxPatternLength, Is.EqualTo(FileSearchLimitsSnapshot.HARD_MAX_PATTERN_LENGTH));
        });
    }
}
