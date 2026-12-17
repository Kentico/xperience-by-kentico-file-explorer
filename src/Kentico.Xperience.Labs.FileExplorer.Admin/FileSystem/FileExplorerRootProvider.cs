using System.Text.RegularExpressions;

using Kentico.Xperience.Labs.FileExplorer.Configuration;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

using IStoragePathRegistry = CMS.IO.IStoragePathRegistry;
using StorageHelper = CMS.IO.StorageHelper;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// Builds the roots (content root, web root, mapped storage paths) live on every call.
/// </summary>
public interface IFileExplorerRootProvider
{
    public IReadOnlyList<FileExplorerRoot> GetRoots();
}

/// <summary>
/// One <see cref="IStoragePathRegistry"/> registration with the provider serving it in this environment.
/// </summary>
/// <param name="RegisteredPath">As registered (some registrations use full paths, some <c>~/</c> paths).</param>
/// <param name="DisplayPath"><c>~/</c>-relative when inside the content root.</param>
/// <param name="PathType">The registration's path type.</param>
/// <param name="Provider">Storage provider serving the path.</param>
/// <param name="ProviderLabel">Display name of <paramref name="Provider"/>.</param>
/// <param name="FullPath">Full path of the registration (virtual for blob storage).</param>
/// <param name="RootId">ID of the root built from this mapping.</param>
/// <param name="IsInstanceLocal">Served by the local file system provider without a <c>CustomRootPath</c> and not marked shared.</param>
public sealed record StoragePathMapping(
    string RegisteredPath,
    string DisplayPath,
    string PathType,
    StorageProviderKind Provider,
    string ProviderLabel,
    string FullPath,
    string RootId,
    bool IsInstanceLocal);

/// <summary>
/// The CMS.IO provider serving a path: its kind, whether it has a <c>CustomRootPath</c> (e.g. a network share), and its
/// <c>IsSharedStorage</c> flag (<c>CreateFileSystemStorageProvider(isSharedStorage: true)</c>, or the <c>CMSSharedFileSystem</c>
/// app setting for the default provider). <c>IsExternalStorage</c> is not used: it is false for every file system provider, UNC
/// shares included.
/// </summary>
public readonly record struct StorageLocation(StorageProviderKind Provider, bool HasCustomRootPath, bool IsSharedStorage)
{
    /// <summary>
    /// Not marked shared. Kept for callers built against the two-value version.
    /// </summary>
    /// <remarks>Parameter names match the original positional record so named-argument calls keep compiling.</remarks>
#pragma warning disable IDE1006 // Naming: kept PascalCase for source compatibility with the original positional parameters.
    public StorageLocation(StorageProviderKind Provider, bool HasCustomRootPath)
        : this(Provider, HasCustomRootPath, false)
    {
    }

    /// <summary>
    /// Two-value deconstruction, kept for callers built against the two-value version.
    /// </summary>
    public void Deconstruct(out StorageProviderKind Provider, out bool HasCustomRootPath)
    {
        Provider = this.Provider;
        HasCustomRootPath = this.HasCustomRootPath;
    }
#pragma warning restore IDE1006

    /// <summary>
    /// Files exist only on this instance: local file system provider reading below the application, not marked shared.
    /// </summary>
    public bool IsInstanceLocal => Provider == StorageProviderKind.Local && !HasCustomRootPath && !IsSharedStorage;
}

public sealed partial class FileExplorerRootProvider(
    IWebHostEnvironment environment,
    IStoragePathRegistry storagePathRegistry,
    IOptionsMonitor<FileExplorerOptions> options) : IFileExplorerRootProvider
{
    public const string CONTENT_ROOT_ID = "content";
    public const string WEB_ROOT_ID = "web";

    private readonly IWebHostEnvironment environment = environment;
    private readonly IStoragePathRegistry storagePathRegistry = storagePathRegistry;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;

    /// <summary>
    /// Roots from <see cref="FileExplorerOptions.Roots"/>. When <see cref="FileExplorerOptions.InstanceLocalFiles"/> is <c>false</c>,
    /// instance-only roots are left out, so every command refuses them (commands resolve roots from this list).
    /// </summary>
    public IReadOnlyList<FileExplorerRoot> GetRoots() =>
        BuildRoots(options.CurrentValue, environment.ContentRootPath, environment.WebRootPath, GetStorageMappings(),
            IsDefaultStorageShared(), AppServiceSharedStorage.Current);

    /// <summary>
    /// <see cref="GetRoots"/> from its inputs. <paramref name="appFilesShared"/>: the default file system provider is marked shared
    /// (<c>CMSSharedFileSystem</c>), so the content and web roots are the same on every instance.
    /// <paramref name="sharedFileSystemRoots"/>: folders every instance sees (the App Service content share); local roots below them
    /// are shared.
    /// </summary>
    internal static IReadOnlyList<FileExplorerRoot> BuildRoots(
        FileExplorerOptions current,
        string? contentRootPath,
        string? webRootPath,
        IEnumerable<StoragePathMapping> mappings,
        bool appFilesShared = false,
        IReadOnlyList<string>? sharedFileSystemRoots = null)
    {
        var entries = ListOptionsMerger.Merge(FileExplorerDefaults.Roots, current.Roots);
        bool allMapped = entries.Contains(FileExplorerRootTokens.MAPPED_PATHS, StringComparer.OrdinalIgnoreCase);
        bool instanceLocal = current.InstanceLocalFiles;
        sharedFileSystemRoots ??= [];
        bool OnSharedFileSystem(string fullPath) => AppServiceSharedStorage.Contains(sharedFileSystemRoots, fullPath);
        var roots = new List<FileExplorerRoot>();

        void AddAppFilesRoot(string id, string label, FileExplorerRootKind kind, string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string fullPath = PathGuard.NormalizeRoot(path);
            bool shared = appFilesShared || OnSharedFileSystem(fullPath);
            if (instanceLocal || shared)
            {
                roots.Add(new FileExplorerRoot(id, label, kind, fullPath, StorageProviderKind.Local, FileSourceKind.System,
                    IsInstanceLocal: !shared));
            }
        }

        if (entries.Contains(FileExplorerRootTokens.CONTENT_ROOT, StringComparer.OrdinalIgnoreCase))
        {
            AddAppFilesRoot(CONTENT_ROOT_ID, "Content root", FileExplorerRootKind.ContentRoot, contentRootPath);
        }

        if (entries.Contains(FileExplorerRootTokens.WEB_ROOT, StringComparer.OrdinalIgnoreCase))
        {
            AddAppFilesRoot(WEB_ROOT_ID, "Web root", FileExplorerRootKind.WebRoot, webRootPath);
        }

        foreach (var registered in mappings)
        {
            // A local provider reads the physical path itself, so on the shared file system its files are shared.
            var mapping = registered.IsInstanceLocal && OnSharedFileSystem(registered.FullPath)
                ? registered with { IsInstanceLocal = false }
                : registered;
            if (!instanceLocal && mapping.IsInstanceLocal)
            {
                continue;
            }

            bool configured = allMapped || entries.Any(e => SamePath(e, mapping.RegisteredPath) || SamePath(e, mapping.DisplayPath));

            // Same folder as an earlier root (e.g. ~/wwwroot = web root): keep one root that carries the registration.
            // A locally served path stays with the application-files root; shared storage (blob, or a file system provider with a
            // CustomRootPath or marked shared) wins when configured, because that is what the app reads.
            int existing = roots.FindIndex(r => string.Equals(r.FullPath, mapping.FullPath, PathGuard.PathComparison));
            var mappedRoot = new FileExplorerRoot(mapping.RootId, mapping.DisplayPath, FileExplorerRootKind.MappedPath,
                mapping.FullPath, mapping.Provider, FileSourceKind.CmsIO, mapping.DisplayPath, mapping.PathType, mapping.IsInstanceLocal);
            if (existing < 0)
            {
                if (configured)
                {
                    roots.Add(mappedRoot);
                }
            }
            else if (configured && !registered.IsInstanceLocal && roots[existing].Kind != FileExplorerRootKind.MappedPath)
            {
                roots[existing] = mappedRoot with { Id = roots[existing].Id, Label = roots[existing].Label };
            }
            else if (roots[existing].RegisteredPath is null)
            {
                roots[existing] = roots[existing] with { RegisteredPath = mapping.DisplayPath, PathType = mapping.PathType };
            }
        }

        return roots;
    }

    private List<StoragePathMapping> GetStorageMappings()
    {
        var result = new List<StoragePathMapping>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var registration in storagePathRegistry.GetRegistrations())
        {
            string? fullPath = ToVirtualFullPath(registration.RegisteredPath);
            if (fullPath is null || !seen.Add(fullPath))
            {
                continue;
            }

            string displayPath = ToDisplayPath(fullPath);
            var location = InspectStorage(fullPath);
            result.Add(new StoragePathMapping(
                registration.RegisteredPath,
                displayPath,
                registration.PathType.ToString(),
                location.Provider,
                ProviderLabel(location.Provider),
                fullPath,
                ToRootId(displayPath),
                location.IsInstanceLocal));
        }

        return [.. result.OrderBy(r => r.DisplayPath, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// <c>~/</c>-relative path for paths inside the content root (registrations mix both forms), else the full path.
    /// </summary>
    private string ToDisplayPath(string fullPath)
    {
        if (!string.IsNullOrEmpty(environment.ContentRootPath) && PathGuard.IsInside(environment.ContentRootPath, fullPath))
        {
            string relative = Path.GetRelativePath(PathGuard.NormalizeRoot(environment.ContentRootPath), fullPath).Replace('\\', '/');
            return relative == "." ? "~" : "~/" + relative;
        }

        return fullPath.Replace('\\', '/');
    }

    /// <summary>
    /// Other roots nested inside <paramref name="root"/>, as mount points.
    /// </summary>
    public static IReadOnlyList<FileExplorerMount> GetMounts(FileExplorerRoot root, IEnumerable<FileExplorerRoot> roots)
    {
        var mounts = new List<FileExplorerMount>();
        foreach (var other in roots)
        {
            if (other.Id == root.Id || PathGuard.IsInside(other.FullPath, root.FullPath)
                || mounts.Any(m => string.Equals(m.Target.FullPath, other.FullPath, PathGuard.PathComparison))
                || !PathGuard.IsInside(root.FullPath, other.FullPath))
            {
                continue;
            }

            string relative = Path.GetRelativePath(root.FullPath, other.FullPath);
            string[] segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            mounts.Add(new FileExplorerMount(segments[..^1], segments[^1], other));
        }

        return mounts;
    }

    /// <summary>
    /// Segments of <paramref name="root"/> relative to each other root that contains it (e.g. <c>["wwwroot"]</c> for the web root
    /// inside the content root). Empty when no root contains it.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> GetEnclosingPrefixes(FileExplorerRoot root, IEnumerable<FileExplorerRoot> roots)
    {
        var result = new List<IReadOnlyList<string>>();
        foreach (var other in roots)
        {
            if (other.Id == root.Id || !PathGuard.IsInside(other.FullPath, root.FullPath))
            {
                continue;
            }

            string relative = Path.GetRelativePath(PathGuard.NormalizeRoot(other.FullPath), PathGuard.NormalizeRoot(root.FullPath));
            string[] segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 0 && relative != ".")
            {
                result.Add(segments);
            }
        }

        return result;
    }

    public static StorageProviderKind DetectProvider(string fullPath) => InspectStorage(fullPath).Provider;

    /// <summary>
    /// Provider kind, <c>CustomRootPath</c> and <c>IsSharedStorage</c> of the CMS.IO provider serving <paramref name="fullPath"/>.
    /// When the provider cannot be read: <see cref="StorageProviderKind.Custom"/> without a custom root.
    /// </summary>
    public static StorageLocation InspectStorage(string fullPath)
    {
        try
        {
            var provider = StorageHelper.GetStorageProvider(fullPath);
            return new StorageLocation(FromProviderName(provider.Name), provider.HasCustomRootPath, provider.IsSharedStorage);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new StorageLocation(StorageProviderKind.Custom, false);
        }
    }

    /// <summary>
    /// Whether the default CMS.IO provider (the one serving unmapped application files) is marked shared, from the
    /// <c>CMSSharedFileSystem</c> app setting. False when it cannot be read.
    /// </summary>
    private static bool IsDefaultStorageShared()
    {
        try
        {
            return StorageHelper.IsSharedStorage(string.Empty);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// <c>AbstractStorageProvider.Name</c>: "Local" for the file system provider, else the external storage name
    /// ("Azure" from Kentico.Xperience.AzureStorage, "Amazon" from Kentico.Xperience.AmazonStorage).
    /// </summary>
    public static StorageProviderKind FromProviderName(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        null or "" or "local" => StorageProviderKind.Local,
        "azure" => StorageProviderKind.AzureBlob,
        "amazon" => StorageProviderKind.AmazonS3,
        _ => StorageProviderKind.Custom,
    };

    public static string ProviderLabel(StorageProviderKind provider) => provider switch
    {
        StorageProviderKind.AzureBlob => "Azure Blob",
        StorageProviderKind.AmazonS3 => "Amazon S3",
        StorageProviderKind.Custom => "Custom",
        StorageProviderKind.Local => "Local",
        _ => "Local",
    };

    public static string ToRootId(string registeredPath) =>
        "mapped-" + NonSlugChars().Replace(NormalizeRegisteredPath(registeredPath).TrimStart('~', '/').ToLowerInvariant(), "-").Trim('-');

    /// <summary>
    /// <c>~/assets/media/</c> → <c>~/assets/media</c>.
    /// </summary>
    public static string NormalizeRegisteredPath(string registeredPath) =>
        registeredPath.Replace('\\', '/').TrimEnd('/');

    private string? ToVirtualFullPath(string registeredPath) => ToVirtualFullPath(environment.ContentRootPath, registeredPath);

    /// <summary>
    /// Full path of a registered path (<c>~/</c> paths resolved against <paramref name="contentRootPath"/>), or null when it is
    /// neither a <c>~/</c> path inside the content root nor a fully qualified path.
    /// </summary>
    public static string? ToVirtualFullPath(string contentRootPath, string registeredPath)
    {
        string normalized = NormalizeRegisteredPath(registeredPath);
        if (normalized.StartsWith("~/", StringComparison.Ordinal) || normalized == "~")
        {
            string relative = normalized.TrimStart('~').TrimStart('/');
            string full = Path.GetFullPath(Path.Combine(contentRootPath, relative));
            return PathGuard.IsInside(contentRootPath, full) ? PathGuard.NormalizeRoot(full) : null;
        }

        return Path.IsPathFullyQualified(normalized) ? PathGuard.NormalizeRoot(normalized) : null;
    }

    private static bool SamePath(string entry, string registeredPath) =>
        string.Equals(NormalizeRegisteredPath(entry), NormalizeRegisteredPath(registeredPath), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugChars();
}
