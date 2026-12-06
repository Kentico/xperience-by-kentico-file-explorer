using Kentico.Xperience.Labs.FileExplorer.AzureStorage;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class AzureBlobStorageProviderTests
{
    private static AzureBlobStorageProvider Sut() => new(Substitute.For<IAzureStorageClientFactory>());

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
    public void Container_Names(string name, bool valid) =>
        Assert.That(Sut().IsValidContainer(name), Is.EqualTo(valid));

    [Test]
    public void Blob_Names() => Assert.Multiple(() =>
    {
        Assert.That(Sut().IsValidItemName("a/b.txt"), Is.True);
        Assert.That(Sut().IsValidItemName("A/B.TXT"), Is.True);
        Assert.That(Sut().IsValidItemName(""), Is.False);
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
        Assert.That(Sut().IsValidItemName(name), Is.False);

    [Test]
    public void Identity_And_Permission() => Assert.Multiple(() =>
    {
        var sut = Sut();
        Assert.That(sut.Id, Is.EqualTo("azure"));
        Assert.That(sut.PermissionName, Is.EqualTo(AzureStoragePermissions.BROWSE_AZURE_STORAGE));
        Assert.That(sut.PermissionName, Is.EqualTo("BrowseAzureStorage"));
    });

    [Test]
    public void Not_Configured_Without_Account()
    {
        var factory = Substitute.For<IAzureStorageClientFactory>();
        factory.IsConfigured.Returns(false);

        Assert.That(new AzureBlobStorageProvider(factory).IsConfigured, Is.False);
    }
}
