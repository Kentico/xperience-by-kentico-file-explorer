using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Labs.FileExplorer;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Diagnostics;
using Kentico.Xperience.Labs.FileExplorer.Download;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.Search;
using Kentico.Xperience.Labs.FileExplorer.UIPages;
using Kentico.Xperience.Labs.FileExplorer.WebFarm;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

[assembly: UIPage(
    uiPageType: typeof(FileExplorerPage),
    parentType: typeof(FileExplorerApplicationPage),
    slug: "files",
    name: "Files",
    templateName: FileExplorerHostAdapter.TEMPLATE_NAME,
    order: 0,
    Icon = Icons.FolderOpened)]

namespace Kentico.Xperience.Labs.FileExplorer.UIPages;

/// <summary>
/// Files, storage mapping, assembly versions, download and single-file delete. Every command checks the View permission and the
/// <see cref="FileExplorerOptions.Enabled"/> option and returns one bounded result; DeleteFile also needs Delete files, and the
/// service applies the delete kill switch and lists.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class FileExplorerPage(
    IFileExplorerService fileExplorer,
    IExternalStorageService externalStorage,
    IAssemblyVersionProvider assemblyVersions,
    IFileExplorerEnvironment environment,
    IUIPermissionEvaluator permissionEvaluator,
    IAuthenticatedUserAccessor userAccessor,
    FileDownloadTickets downloadTickets,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<FileExplorerOptions> options,
    IWebFarmServers webFarmServers) : Page<FileExplorerClientProperties>
{
    /// <summary>
    /// Permissions a storage provider's <see cref="IExternalStorageProvider.PermissionName"/> may not reuse.
    /// </summary>
    private static readonly HashSet<string> reservedPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        SystemPermissions.VIEW, SystemPermissions.CREATE, SystemPermissions.UPDATE, SystemPermissions.DELETE,
        FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS, FileExplorerPermissions.DELETE_FILES,
    };

    public const string PREPARE_DOWNLOAD = "PrepareDownload";
    public const string DELETE_FILE = "DeleteFile";

    public const string LIST_CHILDREN = "ListChildren";
    public const string GET_DETAILS = "GetDetails";
    public const string GET_FOLDER_STATS = "GetFolderStats";
    public const string SEARCH = "Search";
    public const string GET_ASSEMBLIES = "GetAssemblies";
    public const string READ_CONTENT = "ReadContent";
    public const string GET_INSTANCES = "GetInstances";

    public const string STORAGE_GET_ACCOUNT = "StorageGetAccount";
    public const string STORAGE_SCAN = "StorageScan";
    public const string STORAGE_GET_DETAILS = "StorageGetDetails";
    public const string STORAGE_READ_CONTENT = "StorageReadContent";
    public const string STORAGE_PREPARE_DOWNLOAD = "StoragePrepareDownload";
    public const string STORAGE_DELETE_ITEM = "StorageDeleteItem";

    private readonly IFileExplorerService fileExplorer = fileExplorer;
    private readonly IExternalStorageService externalStorage = externalStorage;
    private readonly IAssemblyVersionProvider assemblyVersions = assemblyVersions;
    private readonly IFileExplorerEnvironment environment = environment;
    private readonly IUIPermissionEvaluator permissionEvaluator = permissionEvaluator;
    private readonly IAuthenticatedUserAccessor userAccessor = userAccessor;
    private readonly FileDownloadTickets downloadTickets = downloadTickets;
    private readonly IHttpContextAccessor httpContextAccessor = httpContextAccessor;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;
    private readonly IWebFarmServers webFarmServers = webFarmServers;

    public override async Task<FileExplorerClientProperties> ConfigureTemplateProperties(FileExplorerClientProperties properties)
    {
        var current = options.CurrentValue;
        properties.Enabled = current.Enabled;
        if (!current.Enabled)
        {
            return properties;
        }

        var limits = FileSearchLimitsSnapshot.From(current.Search);
        var contentLimits = FileContentLimitsSnapshot.From(current.Content);
        properties.Roots = fileExplorer.GetRoots();
        properties.InstanceLocalFilesHidden = !current.InstanceLocalFiles;
        properties.IsSaaS = environment.IsSaaS;
        properties.SearchLimits = new SearchLimitsDto(limits.MaxResults, limits.MaxDepth, limits.MaxEntriesScanned,
            (int)limits.Timeout.TotalSeconds, limits.MaxPatternLength, limits.PageSize);
        properties.ContentLimits = new ContentLimitsDto(contentLimits.MaxTextBytes, contentLimits.MaxTextLines, contentLimits.MaxImageBytes);

        // UI hints only: the commands check the permissions themselves.
        properties.CanViewSensitiveContents = await CanViewSensitive();
        properties.CanDeleteFiles = await CanDelete();
        properties.DeleteEnabled = current.Delete.Enabled;
        properties.MaxDownloadBytes = FileExplorerService.ClampDownloadBytes(current.Download?.MaxBytes);
        properties.StorageProviders = await VisibleStorageProviders();

        return properties;
    }

    [PageCommand(CommandName = LIST_CHILDREN, Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse> ListChildren(ListChildrenParams args, CancellationToken cancellationToken)
    {
        EnsureEnabled();
        // Server name: the client compares it with the instances poll (a command and the poll can hit different instances).
        var listed = fileExplorer.ListChildren(args.RootId, args.Path, args.Cursor, cancellationToken);
        var result = listed with { ServerName = webFarmServers.CurrentServerName };
        return Task.FromResult<ICommandResponse>(ResponseFrom(result));
    }

    /// <summary>
    /// Web farm server that answered and the active servers. Polled by the client for the server banner and switch notice;
    /// labels only, never used to hide roots.
    /// </summary>
    [PageCommand(CommandName = GET_INSTANCES, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> GetInstances(CancellationToken cancellationToken)
    {
        EnsureEnabled();
        return ResponseFrom(new WebFarmInstancesResult(webFarmServers.CurrentServerName, await webFarmServers.GetActive(cancellationToken)));
    }

    [PageCommand(CommandName = GET_DETAILS, Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse> GetDetails(PathParams args)
    {
        EnsureEnabled();
        return Task.FromResult<ICommandResponse>(ResponseFrom(fileExplorer.GetDetails(args.RootId, args.Path)));
    }

    [PageCommand(CommandName = GET_FOLDER_STATS, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> GetFolderStats(PathParams args, CancellationToken cancellationToken)
    {
        EnsureEnabled();
        return ResponseFrom(await fileExplorer.GetFolderStats(args.RootId, args.Path, cancellationToken));
    }

    [PageCommand(CommandName = SEARCH, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> Search(FileSearchRequest args, CancellationToken cancellationToken)
    {
        EnsureEnabled();
        return ResponseFrom(await fileExplorer.Search(args, cancellationToken));
    }

    /// <summary>
    /// Loaded assemblies. Metadata only, so no path guard.
    /// </summary>
    [PageCommand(CommandName = GET_ASSEMBLIES, Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse> GetAssemblies(AssemblyFilterParams args)
    {
        EnsureEnabled();
        return Task.FromResult<ICommandResponse>(ResponseFrom(assemblyVersions.GetAssemblies(args.Filter)));
    }

    /// <summary>
    /// File contents for the viewer. Regular files need only View; the service applies the path guard,
    /// the sensitive list (View sensitive contents, evaluated here) and limits, and raises the audit event for sensitive files.
    /// </summary>
    [PageCommand(CommandName = READ_CONTENT, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> ReadContent(PathParams args, CancellationToken cancellationToken)
    {
        EnsureEnabled();
        var user = await userAccessor.Get();
        var viewer = new FileExplorerUser(user?.UserID ?? 0, user?.UserName ?? "", await CanViewSensitive());
        return ResponseFrom(await fileExplorer.ReadContent(args.RootId, args.Path, viewer, cancellationToken));
    }

    /// <summary>
    /// First step of a download (page commands return JSON, so the file is streamed by <see cref="FileExplorerDownloadController"/>).
    /// Same rule as viewing: View for regular files, View sensitive contents for sensitive ones, evaluated here on every call.
    /// Returns the URL of a ticket (60 s, this user only, reusable until it expires). The controller repeats every file check and audits the download.
    /// </summary>
    [PageCommand(CommandName = PREPARE_DOWNLOAD, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> PrepareDownload(PathParams args)
    {
        EnsureEnabled();
        var user = await userAccessor.Get() ?? throw new ForbiddenAccessException();

        var viewer = new FileExplorerUser(user.UserID, user.UserName ?? "", await CanViewSensitive());
        var check = fileExplorer.CheckDownload(args.RootId, args.Path, viewer);
        if (check.File is not { } file)
        {
            return ResponseFrom(new PrepareDownloadResult(null, null, null, check.Error));
        }

        string token = downloadTickets.Issue(viewer.UserID, viewer.UserName, file.RootId, file.Path, viewer.CanViewSensitive);
        return ResponseFrom(new PrepareDownloadResult(DownloadUrl(token), file.Name, file.Size, null));
    }

    /// <summary>
    /// Deletes one file. Needs Delete files (attribute) and View (checked here); sensitive files also need View sensitive contents.
    /// The service applies the kill switch, path guard, delete-disabled list and sensitive list, and audits the delete.
    /// </summary>
    [PageCommand(CommandName = DELETE_FILE, Permission = FileExplorerPermissions.DELETE_FILES)]
    public async Task<ICommandResponse> DeleteFile(PathParams args)
    {
        EnsureEnabled();
        if (!(await permissionEvaluator.Evaluate(SystemPermissions.VIEW)).Succeeded)
        {
            throw new ForbiddenAccessException();
        }

        var user = await userAccessor.Get() ?? throw new ForbiddenAccessException();

        var actor = new FileExplorerUser(user.UserID, user.UserName ?? "", await CanViewSensitive(), await CanDelete());
        return ResponseFrom(await fileExplorer.DeleteFile(args.RootId, args.Path, actor));
    }

    /// <summary>
    /// External storage tab: containers and registered path mappings. Every storage command needs View and the provider's permission
    /// (<see cref="IExternalStorageProvider.PermissionName"/>), checked in code on every call (<see cref="EnsureStorageAccess"/>):
    /// a fixed attribute permission can't name a provider's permission.
    /// </summary>
    [PageCommand(CommandName = STORAGE_GET_ACCOUNT, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StorageGetAccount(StorageProviderParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        return ResponseFrom(await externalStorage.GetAccount(provider.Id, cancellationToken));
    }

    [PageCommand(CommandName = STORAGE_SCAN, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StorageScan(StorageScanParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        return ResponseFrom(await externalStorage.Scan(provider.Id, args.Container, args.Prefix, args.Token, cancellationToken));
    }

    [PageCommand(CommandName = STORAGE_GET_DETAILS, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StorageGetDetails(StorageItemParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        return ResponseFrom(await externalStorage.GetDetails(provider.Id, args.Container, args.Name, cancellationToken));
    }

    /// <summary>
    /// Item contents. Same rule as files: sensitive items need View sensitive contents (evaluated here) and are audited.
    /// </summary>
    [PageCommand(CommandName = STORAGE_READ_CONTENT, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StorageReadContent(StorageItemParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        var user = await userAccessor.Get();
        var viewer = new FileExplorerUser(user?.UserID ?? 0, user?.UserName ?? "", await CanViewSensitive());
        return ResponseFrom(await externalStorage.ReadContent(provider.Id, args.Container, args.Name, viewer, cancellationToken));
    }

    /// <summary>
    /// Like <see cref="PrepareDownload"/>, for an unmapped item. The ticket carries the provider id and container; the controller repeats
    /// the item checks.
    /// </summary>
    [PageCommand(CommandName = STORAGE_PREPARE_DOWNLOAD, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StoragePrepareDownload(StorageItemParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        var user = await userAccessor.Get() ?? throw new ForbiddenAccessException();
        var viewer = new FileExplorerUser(user.UserID, user.UserName ?? "", await CanViewSensitive());
        var check = await externalStorage.CheckDownload(provider.Id, args.Container, args.Name, viewer, cancellationToken);
        if (check.File is not { } file)
        {
            return ResponseFrom(new PrepareDownloadResult(null, null, null, check.Error));
        }

        string token = downloadTickets.Issue(viewer.UserID, viewer.UserName, file.RootId, file.Path, viewer.CanViewSensitive, args.Container,
            provider.Id);
        return ResponseFrom(new PrepareDownloadResult(DownloadUrl(token), file.Name, file.Size, null));
    }

    /// <summary>
    /// Deletes one unmapped item. Needs View and the provider's permission (checked here) and Delete files (passed to the service); the
    /// service applies the kill switch, lists and sensitive rule, and audits the delete.
    /// </summary>
    [PageCommand(CommandName = STORAGE_DELETE_ITEM, Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse> StorageDeleteItem(StorageItemParams args, CancellationToken cancellationToken)
    {
        var provider = await EnsureStorageAccess(args.ProviderId);
        var user = await userAccessor.Get() ?? throw new ForbiddenAccessException();
        var actor = new FileExplorerUser(user.UserID, user.UserName ?? "", await CanViewSensitive(), await CanDelete());
        return ResponseFrom(await externalStorage.DeleteItem(provider.Id, args.Container, args.Name, actor, cancellationToken));
    }

    /// <summary>
    /// The provider with this id when the user has View and its permission; otherwise 403 (also for an unknown id).
    /// </summary>
    private async Task<IExternalStorageProvider> EnsureStorageAccess(string? providerId)
    {
        EnsureEnabled();
        if (externalStorage.FindProvider(providerId) is not { } provider || !await CanBrowseStorage(provider))
        {
            throw new ForbiddenAccessException();
        }

        return provider;
    }

    /// <summary>
    /// Providers the user may browse: View and the provider's permission. <see cref="IExternalStorageProvider.IsConfigured"/> is read
    /// only for those.
    /// </summary>
    private async Task<IReadOnlyList<StorageProviderDto>> VisibleStorageProviders()
    {
        var visible = new List<StorageProviderDto>();
        foreach (var provider in externalStorage.Providers)
        {
            if (await CanBrowseStorage(provider))
            {
                visible.Add(new StorageProviderDto(provider.Id, provider.DisplayName, provider.IsConfigured));
            }
        }

        return visible;
    }

    /// <summary>
    /// A provider must bring its own permission: blank names and the base page's permissions are refused, so a provider can't open its
    /// storage to every viewer.
    /// </summary>
    private async Task<bool> CanBrowseStorage(IExternalStorageProvider provider) =>
        !string.IsNullOrWhiteSpace(provider.PermissionName)
        && !reservedPermissions.Contains(provider.PermissionName)
        && (await permissionEvaluator.Evaluate(SystemPermissions.VIEW)).Succeeded
        && (await permissionEvaluator.Evaluate(provider.PermissionName)).Succeeded;

    private string DownloadUrl(string token)
    {
        string pathBase = httpContextAccessor.HttpContext?.Request.PathBase.Value ?? "";
        return $"{pathBase}/{FileExplorerDownloadController.ROUTE}?t={Uri.EscapeDataString(token)}";
    }


    private async Task<bool> CanViewSensitive() =>
        (await permissionEvaluator.Evaluate(FileExplorerPermissions.VIEW_SENSITIVE_CONTENTS)).Succeeded;

    private async Task<bool> CanDelete() =>
        (await permissionEvaluator.Evaluate(FileExplorerPermissions.DELETE_FILES)).Succeeded;

    private void EnsureEnabled()
    {
        if (!options.CurrentValue.Enabled)
        {
            throw new ForbiddenAccessException();
        }
    }
}

public class FileExplorerClientProperties : TemplateClientProperties
{
    public bool Enabled { get; set; }
    public bool IsSaaS { get; set; }
    public IReadOnlyList<RootDto> Roots { get; set; } = [];

    /// <summary>
    /// <c>KenticoLabsFileExplorer:InstanceLocalFiles</c> is <c>false</c>: instance-only roots are left out of <see cref="Roots"/>.
    /// </summary>
    public bool InstanceLocalFilesHidden { get; set; }

    public SearchLimitsDto? SearchLimits { get; set; }
    public ContentLimitsDto? ContentLimits { get; set; }

    /// <summary>
    /// Whether the user has the View sensitive contents permission. UI hint; the server checks it on every read.
    /// </summary>
    public bool CanViewSensitiveContents { get; set; }

    /// <summary>
    /// Whether the user has the Delete files permission. UI hint; the server checks it on every delete.
    /// </summary>
    public bool CanDeleteFiles { get; set; }

    /// <summary>
    /// <c>KenticoLabsFileExplorer:Delete:Enabled</c>. UI hint; the server checks it on every delete.
    /// </summary>
    public bool DeleteEnabled { get; set; }

    public long MaxDownloadBytes { get; set; }

    /// <summary>
    /// External storage providers the user may browse (View + the provider's permission), one tab each; empty = no storage tab.
    /// UI hint; the server checks the permission on every storage command.
    /// </summary>
    public IReadOnlyList<StorageProviderDto> StorageProviders { get; set; } = [];
}

/// <summary>
/// <paramref name="Url"/> streams the file for the same user within 60 seconds.
/// </summary>
public sealed record PrepareDownloadResult(string? Url, string? Name, long? Size, FileExplorerError? Error);

public sealed record SearchLimitsDto(int MaxResults, int MaxDepth, int MaxEntriesScanned, int TimeoutSeconds, int MaxPatternLength, int PageSize);

public sealed record ContentLimitsDto(int MaxTextBytes, int MaxTextLines, int MaxImageBytes);

public sealed record ListChildrenParams(string? RootId, string? Path, string? Cursor);

public sealed record PathParams(string? RootId, string? Path);

public sealed record AssemblyFilterParams(string? Filter);

