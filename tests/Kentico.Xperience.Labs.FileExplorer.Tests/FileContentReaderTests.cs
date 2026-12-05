using System.Text;

using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileContentReaderTests
{
    private static FileContentLimitsSnapshot Limits(int maxBytes = 1024 * 1024, int maxLines = 5000) => new(maxBytes, maxLines, 1024 * 1024);

    private static TextReadResult Read(byte[] bytes, FileContentLimitsSnapshot? limits = null) =>
        FileContentReader.ReadText(new MemoryStream(bytes), limits ?? Limits());

    [Test]
    public void Utf8_Without_Bom_Is_Decoded()
    {
        var result = Read(Encoding.UTF8.GetBytes("héllo\nwörld"));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsBinary, Is.False);
            Assert.That(result.Text, Is.EqualTo("héllo\nwörld"));
            Assert.That(result.LineCount, Is.EqualTo(2));
            Assert.That(result.Encoding, Is.EqualTo("UTF-8"));
            Assert.That(result.TruncatedBy, Is.Null);
        });
    }

    [Test]
    public void Utf8_Bom_Is_Detected_And_Stripped()
    {
        var result = Read([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("{}")]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Text, Is.EqualTo("{}"));
            Assert.That(result.Encoding, Is.EqualTo("UTF-8 (BOM)"));
        });
    }

    [Test]
    public void Utf16_Le_Bom_Is_Decoded_Not_Treated_As_Binary()
    {
        var result = Read([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("abc")]);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsBinary, Is.False);
            Assert.That(result.Text, Is.EqualTo("abc"));
            Assert.That(result.Encoding, Is.EqualTo("UTF-16 LE"));
        });
    }

    [Test]
    public void Nul_Byte_Means_Binary() =>
        Assert.That(Read([0x41, 0x00, 0x42]).IsBinary, Is.True);

    [Test]
    public void Size_Limit_Truncates()
    {
        var result = Read(Encoding.UTF8.GetBytes(new string('a', 2000)), Limits(maxBytes: 1024));

        Assert.Multiple(() =>
        {
            Assert.That(result.Text, Has.Length.EqualTo(1024));
            Assert.That(result.BytesRead, Is.EqualTo(1024));
            Assert.That(result.TruncatedBy, Is.EqualTo(TruncationReasons.SIZE));
        });
    }

    [Test]
    public void Size_Truncation_Inside_Multibyte_Char_Adds_No_Replacement_Char()
    {
        // 1023 ASCII bytes + a 2-byte char: the limit cuts the char in half.
        var result = Read(Encoding.UTF8.GetBytes(new string('a', 1023) + "é"), Limits(maxBytes: 1024));

        Assert.Multiple(() =>
        {
            Assert.That(result.Text, Is.EqualTo(new string('a', 1023)));
            Assert.That(result.TruncatedBy, Is.EqualTo(TruncationReasons.SIZE));
        });
    }

    [Test]
    public void Line_Limit_Truncates()
    {
        var result = Read(Encoding.UTF8.GetBytes("1\n2\n3\n4\n5"), Limits(maxLines: 3));

        Assert.Multiple(() =>
        {
            Assert.That(result.Text, Is.EqualTo("1\n2\n3"));
            Assert.That(result.LineCount, Is.EqualTo(3));
            Assert.That(result.TruncatedBy, Is.EqualTo(TruncationReasons.LINES));
        });
    }

    [Test]
    public void Trailing_Line_Break_At_Line_Limit_Is_Not_Truncation() =>
        Assert.That(Read(Encoding.UTF8.GetBytes("1\n2\n3\n"), Limits(maxLines: 3)).TruncatedBy, Is.Null);

    [Test]
    public void Bounded_Read_Reports_Exceeded()
    {
        byte[] bytes = FileContentReader.ReadBounded(new MemoryStream(new byte[10]), 5, out bool exceeded);

        Assert.Multiple(() =>
        {
            Assert.That(bytes, Has.Length.EqualTo(5));
            Assert.That(exceeded, Is.True);
        });
    }

    [Test]
    public void Limits_Are_Clamped()
    {
        var limits = FileContentLimitsSnapshot.From(new FileExplorerContentLimits { MaxTextBytes = int.MaxValue, MaxTextLines = 0, MaxImageBytes = -1 });

        Assert.Multiple(() =>
        {
            Assert.That(limits.MaxTextBytes, Is.EqualTo(FileContentLimitsSnapshot.MAX_TEXT_BYTES));
            Assert.That(limits.MaxTextLines, Is.EqualTo(1));
            Assert.That(limits.MaxImageBytes, Is.EqualTo(1024));
        });
    }

    [TestCase("a.cshtml", FileContentKinds.TEXT)]
    [TestCase("A.JSON", FileContentKinds.TEXT)]
    [TestCase("logo.svg", FileContentKinds.IMAGE)]
    [TestCase("photo.JPEG", FileContentKinds.IMAGE)]
    [TestCase("app.dll", FileContentKinds.NONE)]
    [TestCase("README", FileContentKinds.NONE)]
    public void Kind_Is_Decided_By_Extension(string name, string kind) =>
        Assert.That(FileContentKinds.Classify(name), Is.EqualTo(kind));
}
