using System.Diagnostics;
using System.Reflection;

using CMS.Base;

using Microsoft.Extensions.FileSystemGlobbing;

namespace Kentico.Xperience.Labs.FileExplorer.Diagnostics;

public sealed record AssemblyVersionDto(
    string Name,
    string? Version,
    string? FileVersion,
    string? ProductVersion,
    string? InformationalVersion,
    bool IsDynamic);

public sealed record AssemblyVersionsResult(
    string XperienceVersion,
    string RuntimeVersion,
    int TotalLoaded,
    IReadOnlyList<AssemblyVersionDto> Items,
    string? Error);

/// <summary>
/// Lists assemblies loaded in the app domain (not DLLs on disk). Metadata only, so no path guard.
/// </summary>
public interface IAssemblyVersionProvider
{
    public AssemblyVersionsResult GetAssemblies(string? nameFilter);
}

public sealed class AssemblyVersionProvider : IAssemblyVersionProvider
{
    public const int MAX_FILTER_LENGTH = 128;

    public AssemblyVersionsResult GetAssemblies(string? nameFilter)
    {
        string filter = nameFilter?.Trim() ?? "";
        string xperienceVersion = GetXperienceVersion();
        string runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        if (filter.Length > MAX_FILTER_LENGTH || filter.Any(char.IsControl) || filter.IndexOfAny(['/', '\\']) >= 0)
        {
            return new(xperienceVersion, runtime, assemblies.Length, [], $"Use a name or a pattern such as Kentico.* (at most {MAX_FILTER_LENGTH} characters).");
        }

        Func<string, bool> matches = _ => true;
        if (filter.IndexOfAny(['*', '?']) >= 0)
        {
            var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
            _ = matcher.AddInclude(filter);
            matches = name => matcher.Match(name).HasMatches;
        }
        else if (filter.Length > 0)
        {
            matches = name => name.Contains(filter, StringComparison.OrdinalIgnoreCase);
        }

        var items = assemblies
            .Select(ToDto)
            .Where(a => matches(a.Name))
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new(xperienceVersion, runtime, assemblies.Length, items, null);
    }

    /// <summary>
    /// <c>CMSVersion.Version</c> plus the informational version of CMS.Core (includes hotfix/build suffixes when present).
    /// </summary>
    public static string GetXperienceVersion()
    {
        string version = CMSVersion.Version.ToString();
        string? informational = typeof(CMSVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        return string.IsNullOrEmpty(informational) || informational == version ? version : $"{version} ({informational})";
    }

    private static AssemblyVersionDto ToDto(Assembly assembly)
    {
        var name = assembly.GetName();
        string? fileVersion = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string? productVersion = null;

        if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(assembly.Location);
                fileVersion ??= info.FileVersion;
                productVersion = info.ProductVersion;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Version resource unreadable: keep attribute values.
            }
        }

        return new AssemblyVersionDto(
            name.Name ?? assembly.FullName ?? "(unknown)",
            name.Version?.ToString(),
            fileVersion,
            productVersion,
            informational,
            assembly.IsDynamic);
    }
}
