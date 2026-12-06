using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.AzureStorage;
using Kentico.Xperience.Labs.FileExplorer.UIPages;

[assembly: PageExtender(typeof(AzureStorageApplicationExtender))]

namespace Kentico.Xperience.Labs.FileExplorer.AzureStorage;

/// <summary>
/// Permission of the Azure storage tab.
/// </summary>
public static class AzureStoragePermissions
{
    /// <summary>
    /// The Azure storage tab: every container and blob of the Azure storage account, including blobs no registered path maps
    /// (outside the Files tree). Needs View too; viewing, downloading and deleting those blobs need the same permissions as files.
    /// Administrators have it implicitly.
    /// </summary>
    public const string BROWSE_AZURE_STORAGE = "BrowseAzureStorage";
}

/// <summary>
/// Adds <see cref="AzureStoragePermissions.BROWSE_AZURE_STORAGE"/> to the File Explorer application's permissions (Role management).
/// The base page checks it in code for the Azure provider's storage commands (<see cref="AzureBlobStorageProvider.PermissionName"/>).
/// </summary>
[UIPermission(AzureStoragePermissions.BROWSE_AZURE_STORAGE, "Browse Azure storage")]
public sealed class AzureStorageApplicationExtender : PageExtender<FileExplorerApplicationPage>
{
}
