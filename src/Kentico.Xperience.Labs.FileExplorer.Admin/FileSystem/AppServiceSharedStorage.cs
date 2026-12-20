namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// The Azure App Service content share: <c>%HOME%</c> (Windows, e.g. <c>D:\home</c>) or <c>/home</c> (Linux), one Azure Storage
/// share that every instance of the app sees. Files below it are the same on every instance, whatever CMS.IO provider serves them;
/// per-instance storage (<c>%SystemDrive%\local</c>, Linux container disk outside <c>/home</c>) is not below it.
/// </summary>
/// <remarks>
/// App Service is detected by <c>WEBSITE_SITE_NAME</c> and <c>HOME</c>. Code and zip deployments always have the share; only a
/// custom container can run without it, so the share counts unless <c>WEBSITES_ENABLE_APP_SERVICE_STORAGE</c> is <c>false</c>.
/// A Linux custom container without that setting also has no share, but Xperience needs a writable file system shared by its
/// instances, so that setup is not supported. App Service remaps <c>D:\</c> to the system drive, so on Windows the same path on
/// <c>D:</c> and on the system drive both count. Windows Local Cache (<c>WEBSITE_LOCAL_CACHE_OPTION=Always</c>) gives each
/// instance its own copy of the site, so nothing counts as shared then.
/// </remarks>
internal static class AppServiceSharedStorage
{
    private static readonly Lazy<IReadOnlyList<string>> current = new(() =>
        GetSharedRoots(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows()));

    /// <summary>
    /// Shared roots of this process (empty when not on App Service or the share is off).
    /// </summary>
    public static IReadOnlyList<string> Current => current.Value;

    /// <summary>
    /// Full paths of the App Service content share from the environment; empty when not on App Service or the share is off.
    /// </summary>
    public static IReadOnlyList<string> GetSharedRoots(Func<string, string?> getEnvironmentVariable, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(getEnvironmentVariable("WEBSITE_SITE_NAME")))
        {
            return [];
        }

        if (string.Equals(getEnvironmentVariable("WEBSITES_ENABLE_APP_SERVICE_STORAGE")?.Trim(), "false",
            StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        // Local Cache: the site content is a per-instance copy, not the share.
        if (isWindows && string.Equals(getEnvironmentVariable("WEBSITE_LOCAL_CACHE_OPTION")?.Trim(), "Always",
            StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        string? home = getEnvironmentVariable("HOME")?.Trim();
        if (string.IsNullOrEmpty(home) || !Path.IsPathFullyQualified(home))
        {
            return [];
        }

        var roots = new List<string> { PathGuard.NormalizeRoot(home) };
        if (!isWindows)
        {
            return roots;
        }

        // App Service remaps D:\ to the system drive, so a path can show up with either drive letter.
        string homeDrive = Path.GetPathRoot(home)?.TrimEnd('\\', '/') ?? "";
        string systemDrive = getEnvironmentVariable("SystemDrive")?.Trim().TrimEnd('\\', '/') is { Length: > 0 } drive ? drive : "C:";
        string[] aliases = [LEGACY_DRIVE, systemDrive];
        if (!aliases.Contains(homeDrive, StringComparer.OrdinalIgnoreCase))
        {
            return roots;
        }

        string relative = home[homeDrive.Length..].TrimStart('\\', '/');
        foreach (string alias in aliases)
        {
            string aliased = PathGuard.NormalizeRoot(Path.Combine(alias + Path.DirectorySeparatorChar, relative));
            if (!roots.Contains(aliased, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(aliased);
            }
        }

        return roots;
    }

    private const string LEGACY_DRIVE = "D:";

    /// <summary>
    /// Whether <paramref name="fullPath"/> is at or below one of <paramref name="sharedRoots"/>.
    /// </summary>
    public static bool Contains(IReadOnlyList<string> sharedRoots, string fullPath) =>
        sharedRoots.Any(root => PathGuard.IsInside(root, fullPath));
}
