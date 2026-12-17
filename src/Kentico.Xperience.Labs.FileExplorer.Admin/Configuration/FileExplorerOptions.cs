namespace Kentico.Xperience.Labs.FileExplorer.Configuration;

/// <summary>
/// File Explorer (Labs) options. Bound from the <see cref="SECTION_NAME"/> configuration section
/// or set in code with <c>services.Configure&lt;FileExplorerOptions&gt;(...)</c>. Not editable in the admin UI.
/// </summary>
public class FileExplorerOptions
{
    public const string SECTION_NAME = "KenticoLabsFileExplorer";

    /// <summary>
    /// Turns the application off in this environment. Pages and commands deny access when <c>false</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Shows roots whose files exist only on the instance serving the request: the content root, the web root, and mapped paths
    /// served by the local file system provider without a <c>CustomRootPath</c>. Set <c>false</c> where several instances run
    /// without sticky sessions (e.g. an autoscaled production environment): those roots are then hidden and refused.
    /// Shared storage stays: blob providers, a file system provider with a <c>CustomRootPath</c> (such as a network share) or
    /// created with <c>isSharedStorage: true</c>, the content and web roots when <c>CMSSharedFileSystem</c> is true, and every local
    /// root on the Azure App Service <c>%HOME%</c> share (all instances see it, so App Service needs no change here).
    /// </summary>
    public bool InstanceLocalFiles { get; set; } = true;

    /// <summary>
    /// Roots shown in the tree. Entries are <see cref="FileExplorerRootTokens"/> values or registered storage paths (e.g. <c>~/assets/media</c>).
    /// Defaults: <see cref="FileExplorerDefaults.Roots"/>.
    /// </summary>
    public ListOptions Roots { get; set; } = new();

    /// <summary>
    /// Paths never shown and never scanned. Entry without <c>/</c> matches any file or folder name
    /// (<c>*</c> and <c>?</c> wildcards); entry with <c>/</c> matches a root-relative path and everything below it.
    /// Defaults: <see cref="FileExplorerDefaults.HiddenPaths"/>.
    /// </summary>
    public ListOptions HiddenPaths { get; set; } = new();

    /// <summary>
    /// Sensitive files: regular expressions (case-insensitive) matched against the root-relative path, <c>/</c> separators.
    /// Viewing a sensitive file needs the View sensitive contents permission and raises an audit event;
    /// other files raise none. An invalid pattern matches every file. Defaults: <see cref="FileExplorerDefaults.SensitivePaths"/>.
    /// </summary>
    public ListOptions SensitivePaths { get; set; } = new();

    /// <summary>
    /// Files that can never be deleted, by anyone, under any permission. Same syntax as <see cref="HiddenPaths"/>
    /// (entry without <c>/</c> = any file or folder name, <c>*</c> and <c>?</c> wildcards; entry with <c>/</c> = root-relative path and below).
    /// Case-insensitive. Fails closed: an invalid entry blocks every delete. Defaults: <see cref="FileExplorerDefaults.DeleteDisabledPaths"/>.
    /// </summary>
    public ListOptions DeleteDisabledPaths { get; set; } = new();

    /// <summary>
    /// File download.
    /// </summary>
    public FileExplorerDownloadOptions Download { get; set; } = new();

    /// <summary>
    /// Single-file delete (the app's only write).
    /// </summary>
    public FileExplorerDeleteOptions Delete { get; set; } = new();

    /// <summary>
    /// Content viewer limits.
    /// </summary>
    public FileExplorerContentLimits Content { get; set; } = new();

    /// <summary>
    /// Audit events raised when file contents are viewed.
    /// </summary>
    public FileExplorerAuditOptions Audit { get; set; } = new();

    /// <summary>
    /// Search and folder-size limits.
    /// </summary>
    public FileExplorerSearchLimits Search { get; set; } = new();
}

/// <summary>
/// A configurable list layered on built-in defaults: <see cref="Replace"/> (whole list) or defaults,
/// then minus <see cref="Remove"/>, then plus <see cref="Add"/>.
/// </summary>
public class ListOptions
{
    /// <summary>
    /// Entries added to the defaults (or to <see cref="Replace"/>).
    /// </summary>
    public List<string> Add { get; set; } = [];

    /// <summary>
    /// Single default entries to drop.
    /// </summary>
    public List<string> Remove { get; set; } = [];

    /// <summary>
    /// When set, replaces the defaults entirely.
    /// </summary>
    public List<string>? Replace { get; set; }
}

/// <summary>
/// Limits for search and on-demand folder size calculation. Server clamps values to sane maximums.
/// </summary>
public class FileExplorerSearchLimits
{
    public int MaxResults { get; set; } = 200;
    public int MaxDepth { get; set; } = 12;
    public int MaxEntriesScanned { get; set; } = 50_000;
    public int TimeoutSeconds { get; set; } = 20;
    public int MaxPatternLength { get; set; } = 128;

    /// <summary>
    /// Entries per tree page.
    /// </summary>
    public int PageSize { get; set; } = 200;

    /// <summary>
    /// Maximum entries read from one folder to build a sorted tree page. Larger folders are truncated.
    /// </summary>
    public int MaxFolderEntries { get; set; } = 20_000;
}

/// <summary>
/// Content viewer limits. Server clamps values to sane ranges.
/// </summary>
public class FileExplorerContentLimits
{
    /// <summary>
    /// Maximum bytes of a text file returned to the viewer. Larger files are truncated.
    /// </summary>
    public int MaxTextBytes { get; set; } = 1024 * 1024;

    /// <summary>
    /// Maximum lines of a text file returned to the viewer. Longer files are truncated.
    /// </summary>
    public int MaxTextLines { get; set; } = 5_000;

    /// <summary>
    /// Maximum size of a previewed image. Larger images show metadata only.
    /// </summary>
    public int MaxImageBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>
/// File download. Needs View (regular files) or View + View sensitive contents (sensitive files). Every download is audited.
/// </summary>
public class FileExplorerDownloadOptions
{
    /// <summary>
    /// Largest file that can be downloaded. Server clamps to 1 KB – 2 GB.
    /// </summary>
    public long MaxBytes { get; set; } = 100L * 1024 * 1024;
}

/// <summary>
/// Single-file delete. Needs the Delete files permission (and View sensitive contents for sensitive files);
/// <see cref="FileExplorerOptions.DeleteDisabledPaths"/> files are never deleted. Every delete is audited.
/// </summary>
public class FileExplorerDeleteOptions
{
    /// <summary>
    /// Kill switch. Off by default: a host turns delete on explicitly. When off, delete is refused for everyone (administrators too).
    /// </summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Audit: sensitive content views and every download (<c>FileContentViewedEvent</c> / <c>FileContentViewsBatchedEvent</c>),
/// every delete (<c>FileDeletedEvent</c>, never batched). Regular content views, tree browsing and search raise no events.
/// </summary>
public class FileExplorerAuditOptions
{
    /// <summary>
    /// Empty (default): one <c>FileContentViewedEvent</c> per view.
    /// Set (e.g. <c>"00:05:00"</c>): views are buffered in memory per user and raised as one <c>FileContentViewsBatchedEvent</c>
    /// per user per interval, also when <see cref="MaxBatchSize"/> is reached and on app shutdown.
    /// </summary>
    public TimeSpan? BatchInterval { get; set; }

    /// <summary>
    /// Views buffered per user before the batch is raised early. Only used with <see cref="BatchInterval"/>.
    /// </summary>
    public int MaxBatchSize { get; set; } = 100;

    /// <summary>
    /// Turns on the built-in handler that writes views and downloads (one entry each, or per batch) and deletes to the Xperience event log. Off by default.
    /// </summary>
    public bool WriteToEventLog { get; set; }
}

/// <summary>
/// Special <see cref="FileExplorerOptions.Roots"/> entries.
/// </summary>
public static class FileExplorerRootTokens
{
    public const string CONTENT_ROOT = "ContentRoot";
    public const string WEB_ROOT = "WebRoot";

    /// <summary>
    /// All paths in <c>IStoragePathRegistry</c>.
    /// </summary>
    public const string MAPPED_PATHS = "MappedPaths";
}

public static class FileExplorerDefaults
{
    public static IReadOnlyList<string> Roots { get; } =
    [
        FileExplorerRootTokens.CONTENT_ROOT,
        FileExplorerRootTokens.WEB_ROOT,
        FileExplorerRootTokens.MAPPED_PATHS,
    ];

    public static IReadOnlyList<string> HiddenPaths { get; } =
    [
        ".git",
        ".vs",
        "node_modules",
        "secrets.json",
        "UserSecrets",
        ".env",
        ".env.*",
        "*.pfx",
        "*.p12",
        "*.pem",
        "*.key",
        "*.snk",
        "appsettings.*.local.json",
        "Tests.Local.config",
    ];

    /// <summary>
    /// Files that usually hold credentials (regular expressions on the root-relative path).
    /// Some are hidden by default too; listing them here keeps them sensitive when a host un-hides them.
    /// </summary>
    public static IReadOnlyList<string> SensitivePaths { get; } =
    [
        @"(^|/)appsettings[^/]*\.json$",
        @"(^|/)web\.config$",
        @"(^|/)secrets\.json$",
        @"(^|/)\.env(\.[^/]*)?$",
        @"\.(pfx|p12|pem|key|snk)$",
        @"\.pubxml(\.user)?$",
        @"\.publishsettings$",
    ];

    /// <summary>
    /// Files never deleted (wildcards, see <see cref="FileExplorerOptions.DeleteDisabledPaths"/>): binaries, runtime and app configuration,
    /// and the CI repository (deleting single files there corrupts the CI store).
    /// </summary>
    public static IReadOnlyList<string> DeleteDisabledPaths { get; } =
    [
        "*.dll",
        "*.pdb",
        "*.exe",
        "*.so",
        "*.dylib",
        "*.deps.json",
        "*.runtimeconfig.json",
        "*.staticwebassets.*.json",
        "appsettings*.json",
        "web.config",
        "CIRepository",
    ];
}
