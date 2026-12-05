using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Labs.FileExplorer.UIPages;

[assembly: UIApplication(
    identifier: FileExplorerApplicationPage.IDENTIFIER,
    type: typeof(FileExplorerApplicationPage),
    slug: "file-explorer-labs",
    name: "File Explorer (Labs)",
    category: BaseApplicationCategories.DEVELOPMENT,
    icon: Icons.FolderOpened,
    templateName: TemplateNames.SECTION_LAYOUT)]

namespace Kentico.Xperience.Labs.FileExplorer.UIPages;

/// <summary>
/// "File Explorer (Labs)": the environment's files. Administrators have every permission implicitly;
/// other roles need the View permission of this application (tree, contents and download of regular files),
/// <see cref="FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS"/> for contents and download of sensitive files,
/// <see cref="FileExplorerPermissions.DELETE_FILES"/> to delete single files, and <see cref="FileExplorerPermissions.BROWSE_STORAGE_ACCOUNT"/>
/// for the Storage account tab.
/// </summary>
[UIPermission(SystemPermissions.VIEW)]
[UIPermission(FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS, "View sensitive contents")]
[UIPermission(FileExplorerPermissions.DELETE_FILES, "Delete files")]
[UIPermission(FileExplorerPermissions.BROWSE_STORAGE_ACCOUNT, "Browse storage account")]
public sealed class FileExplorerApplicationPage : ApplicationPage
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.FileExplorer.Application";
}

/// <summary>
/// Custom permissions of the File Explorer application.
/// </summary>
public static class FileExplorerPermissions
{
    /// <summary>
    /// View contents of sensitive files (<c>SensitivePaths</c> option). Needs the View permission too.
    /// Every sensitive view raises an audit event. Administrators have it implicitly.
    /// </summary>
    public const string VIEW_SENSITIVE_CONTENTS = "ViewSensitiveContents";

    /// <summary>
    /// Delete single files (never folders). Needs View too; sensitive files also need <see cref="VIEW_SENSITIVE_CONTENTS"/>.
    /// Files on the delete-disabled list (<c>DeleteDisabledPaths</c> option) are never deleted, and nothing is deleted while
    /// <c>FileExplorer:Delete:Enabled</c> is false. Every delete raises an audit event. Administrators have it implicitly.
    /// </summary>
    public const string DELETE_FILES = "DeleteFiles";

    /// <summary>
    /// The Storage account tab: every container and blob of the Azure storage account, including blobs no registered path maps
    /// (outside the Files tree). Needs View too; viewing, downloading and deleting those blobs need the same permissions as files.
    /// Administrators have it implicitly.
    /// </summary>
    public const string BROWSE_STORAGE_ACCOUNT = "BrowseStorageAccount";
}
