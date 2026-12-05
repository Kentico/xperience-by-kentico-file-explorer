using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileExplorerServiceCollectionExtensionsTests
{
    [Test]
    public void AddFileExplorer_Returns_Same_ServiceCollection()
    {
        var services = new ServiceCollection();

        var result = services.AddFileExplorer();

        Assert.That(result, Is.SameAs(services));
    }
}
