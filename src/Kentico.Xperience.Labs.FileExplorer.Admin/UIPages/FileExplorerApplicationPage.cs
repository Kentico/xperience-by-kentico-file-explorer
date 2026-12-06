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
/// and <see cref="FileExplorerPermissions.DELETE_FILES"/> to delete single files. Each external storage provider brings its own
/// permission for its tab (<c>IExternalStorageProvider.PermissionName</c>).
/// </summary>
[UIPermission(SystemPermissions.VIEW)]
[UIPermission(FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS, "View sensitive contents")]
[UIPermission(FileExplorerPermissions.DELETE_FILES, "Delete files")]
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
    /// <c>KenticoLabsFileExplorer:Delete:Enabled</c> is false. Every delete raises an audit event. Administrators have it implicitly.
    /// </summary>
    public const string DELETE_FILES = "DeleteFiles";
}
