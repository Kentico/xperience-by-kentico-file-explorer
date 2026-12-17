namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

public enum FileExplorerRootKind
{
    ContentRoot,
    WebRoot,
    MappedPath,
}

/// <summary>
/// Storage provider serving a root in the current environment.
/// </summary>
public enum StorageProviderKind
{
    Local,
    AzureBlob,
    AmazonS3,
    Custom,
}

/// <summary>
/// How a root is read. Application files use .NET file APIs, mapped storage paths use <c>CMS.IO</c>.
/// </summary>
public enum FileSourceKind
{
    System,
    CmsIO,
}

/// <summary>
/// A tree root. <paramref name="FullPath"/> is the full path the source reads (for blob storage it is the virtual path CMS.IO maps).
/// <paramref name="IsInstanceLocal"/>: files exist only on the instance serving the request (application files, or the local file
/// system provider without a <c>CustomRootPath</c>; neither marked shared through CMS.IO <c>IsSharedStorage</c>); other instances
/// can have different files.
/// </summary>
public sealed record FileExplorerRoot(
    string Id,
    string Label,
    FileExplorerRootKind Kind,
    string FullPath,
    StorageProviderKind Provider,
    FileSourceKind Source,
    string? RegisteredPath = null,
    string? PathType = null,
    bool IsInstanceLocal = true)
{
    /// <summary>
    /// Blob providers have virtual folders: no attributes, no folder dates.
    /// </summary>
    public bool IsVirtualFolderStorage => Provider is StorageProviderKind.AzureBlob or StorageProviderKind.AmazonS3;

    public string ProviderLabel => Provider switch
    {
        StorageProviderKind.AzureBlob => "Azure Blob",
        StorageProviderKind.AmazonS3 => "Amazon S3",
        StorageProviderKind.Custom => "Custom",
        StorageProviderKind.Local => "Local",
        _ => "Local",
    };
}

/// <summary>
/// Another root nested inside a root's folder structure, shown as a mount-point node.
/// </summary>
/// <param name="ParentSegments">Root-relative segments of the folder that contains the mount.</param>
/// <param name="Name">Mount folder name.</param>
/// <param name="Target">Root the mount navigates to.</param>
public sealed record FileExplorerMount(IReadOnlyList<string> ParentSegments, string Name, FileExplorerRoot Target)
{
    public IEnumerable<string> Segments => ParentSegments.Append(Name);
}
