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
public sealed record StoragePathMapping(
    string RegisteredPath,
    string DisplayPath,
    string PathType,
    StorageProviderKind Provider,
    string ProviderLabel,
    string FullPath,
    string RootId);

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

    public IReadOnlyList<FileExplorerRoot> GetRoots()
    {
        var entries = ListOptionsMerger.Merge(FileExplorerDefaults.Roots, options.CurrentValue.Roots);
        bool allMapped = entries.Contains(FileExplorerRootTokens.MAPPED_PATHS, StringComparer.OrdinalIgnoreCase);
        var roots = new List<FileExplorerRoot>();

        if (entries.Contains(FileExplorerRootTokens.CONTENT_ROOT, StringComparer.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(environment.ContentRootPath))
        {
            roots.Add(new FileExplorerRoot(CONTENT_ROOT_ID, "Content root", FileExplorerRootKind.ContentRoot,
                PathGuard.NormalizeRoot(environment.ContentRootPath), StorageProviderKind.Local, FileSourceKind.System));
        }

        if (entries.Contains(FileExplorerRootTokens.WEB_ROOT, StringComparer.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(environment.WebRootPath))
        {
            roots.Add(new FileExplorerRoot(WEB_ROOT_ID, "Web root", FileExplorerRootKind.WebRoot,
                PathGuard.NormalizeRoot(environment.WebRootPath), StorageProviderKind.Local, FileSourceKind.System));
        }

        foreach (var mapping in GetStorageMappings())
        {
            bool configured = allMapped || entries.Any(e => SamePath(e, mapping.RegisteredPath) || SamePath(e, mapping.DisplayPath));

            // Same folder as an earlier root (e.g. ~/wwwroot = web root): keep one root that carries the registration.
            // A locally served path stays with the application-files root; an external provider (blob) wins when
            // configured, because that is what the app reads.
            int existing = roots.FindIndex(r => string.Equals(r.FullPath, mapping.FullPath, PathGuard.PathComparison));
            var mappedRoot = new FileExplorerRoot(mapping.RootId, mapping.DisplayPath, FileExplorerRootKind.MappedPath,
                mapping.FullPath, mapping.Provider, FileSourceKind.CmsIO, mapping.DisplayPath, mapping.PathType);
            if (existing < 0)
            {
                if (configured)
                {
                    roots.Add(mappedRoot);
                }
            }
            else if (configured && mapping.Provider != StorageProviderKind.Local && roots[existing].Kind != FileExplorerRootKind.MappedPath)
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
            var provider = DetectProvider(fullPath);
            result.Add(new StoragePathMapping(
                registration.RegisteredPath,
                displayPath,
                registration.PathType.ToString(),
                provider,
                ProviderLabel(provider),
                fullPath,
                ToRootId(displayPath)));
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

    public static StorageProviderKind DetectProvider(string fullPath)
    {
        try
        {
            return FromProviderName(StorageHelper.GetStorageProvider(fullPath).Name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return StorageProviderKind.Custom;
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
