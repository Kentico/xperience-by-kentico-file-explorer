namespace Kentico.Xperience.Labs.FileExplorer;

/// <summary>
/// Admin client module names of File Explorer (Labs).
/// Must match <c>orgName</c> / <c>projectName</c> in <c>Client/webpack.config.js</c> and <c>AdminOrgName</c> / <c>ProjectName</c> in the .csproj.
/// </summary>
internal static class FileExplorerHostAdapter
{
    /// <summary>
    /// Client module org name (webpack <c>orgName</c>).
    /// </summary>
    public const string CLIENT_ORG_NAME = "kentico";

    /// <summary>
    /// Client module project name (webpack <c>projectName</c>).
    /// </summary>
    public const string CLIENT_PROJECT_NAME = "xperience-labs-file-explorer-admin";

    /// <summary>
    /// Template name of the File Explorer page. The client exports <c>FileExplorerTemplate</c>.
    /// </summary>
    public const string TEMPLATE_NAME = "@" + CLIENT_ORG_NAME + "/" + CLIENT_PROJECT_NAME + "/FileExplorer";
}
