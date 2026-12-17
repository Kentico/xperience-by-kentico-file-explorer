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
/// instances, so that setup is not supported. App Service remaps <c>D:\</c> to <c>C:\</c>, so on Windows the same path on the
/// system drive counts too.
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

        string? home = getEnvironmentVariable("HOME")?.Trim();
        if (string.IsNullOrEmpty(home) || !Path.IsPathFullyQualified(home))
        {
            return [];
        }

        var roots = new List<string> { PathGuard.NormalizeRoot(home) };
        string? systemDrive = getEnvironmentVariable("SystemDrive")?.Trim();
        string? homeRoot = Path.GetPathRoot(home);
        if (isWindows && !string.IsNullOrEmpty(systemDrive) && !string.IsNullOrEmpty(homeRoot)
            && !string.Equals(homeRoot.TrimEnd('\\', '/'), systemDrive.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            roots.Add(PathGuard.NormalizeRoot(Path.Combine(systemDrive.TrimEnd('\\', '/') + Path.DirectorySeparatorChar,
                home[homeRoot.Length..])));
        }

        return roots;
    }

    /// <summary>
    /// Whether <paramref name="fullPath"/> is at or below one of <paramref name="sharedRoots"/>.
    /// </summary>
    public static bool Contains(IReadOnlyList<string> sharedRoots, string fullPath) =>
        sharedRoots.Any(root => PathGuard.IsInside(root, fullPath));
}
