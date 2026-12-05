using CMS.LicenseProvider.Internal;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// Facts about the hosting environment.
/// </summary>
public interface IFileExplorerEnvironment
{
    /// <summary>
    /// True in Xperience Cloud (SaaS).
    /// </summary>
    public bool IsSaaS { get; }
}

/// <remarks>
/// Uses <c>CMS.LicenseProvider.Internal.ICloudEnvironmentArbiter</c> (true when a SaaS license token is present):
/// there is no public API for this in Kentico.Xperience.Core 31.11, and the package should not depend on Kentico.Xperience.Cloud.
/// </remarks>
public sealed class FileExplorerEnvironment(ICloudEnvironmentArbiter cloudEnvironmentArbiter) : IFileExplorerEnvironment
{
    private readonly ICloudEnvironmentArbiter cloudEnvironmentArbiter = cloudEnvironmentArbiter;

    public bool IsSaaS => cloudEnvironmentArbiter.IsCloudEnvironment();
}
