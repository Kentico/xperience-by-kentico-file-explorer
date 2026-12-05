using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.Admin;

[assembly: CMS.RegisterModule(typeof(FileExplorerAdminModule))]

// Adds a new application category
[assembly: UICategory(FileExplorerAdminModule.CUSTOM_CATEGORY, "File Explorer", Icons.CustomElement, 100)]

namespace Kentico.Xperience.Labs.FileExplorer.Admin;

internal class FileExplorerAdminModule : AdminModule
{
    public const string CUSTOM_CATEGORY = "Kentico.Xperience.Labs.FileExplorer.Admin.Category";

    public FileExplorerAdminModule()
        : base("Kentico.Xperience.Labs.FileExplorer.Admin")
    {
    }

    protected override void OnInit()
    {
        base.OnInit();

        // Makes the module accessible to the admin UI
        // Must match AdminOrgName/ProjectName in the .csproj and orgName/projectName in Client/webpack.config.js
        RegisterClientModule("kentico", "xperience-labs-file-explorer-admin");
    }
}
