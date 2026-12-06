using CMS.Core;
using CMS.DataEngine;
using CMS.WebFarmSync;

namespace Kentico.Xperience.Labs.FileExplorer.WebFarm;

/// <summary>
/// The Xperience web farm servers: which one serves this request and which are active. Used for messages and labels only;
/// never to hide roots or change behavior (the count changes while the page is open).
/// </summary>
public interface IWebFarmServers
{
    /// <summary>
    /// Web farm server name of this instance (<c>CMSWebFarmServerName</c>, else derived from the machine or App Service instance).
    /// </summary>
    public string CurrentServerName { get; }

    /// <summary>
    /// Active servers (healthy or starting), sorted by name. Empty when web farms are off (single instance).
    /// </summary>
    public Task<IReadOnlyList<WebFarmServerDto>> GetActive(CancellationToken cancellationToken);
}

/// <param name="Name">Web farm server name.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="Status">Xperience status: <c>Healthy</c> or <c>Transitioning</c>.</param>
public sealed record WebFarmServerDto(string Name, string DisplayName, string Status);

/// <param name="CurrentServer">Server that answered this command.</param>
/// <param name="Servers">Active servers; at most one means a single instance.</param>
public sealed record WebFarmInstancesResult(string CurrentServer, IReadOnlyList<WebFarmServerDto> Servers);

/// <remarks>
/// Public API only. Mirrors Xperience's internal operating-servers filter: <see cref="WebFarmServerInfo.Status"/> is computed from
/// the servers' pings (every 20 s; no ping for 3 minutes = not responding) and cached for 30 s, so a scaled-in server counts for a few minutes.
/// </remarks>
internal sealed class WebFarmServers(IWebFarmService webFarm, IInfoProvider<WebFarmServerInfo> servers) : IWebFarmServers
{
    private readonly IWebFarmService webFarm = webFarm;
    private readonly IInfoProvider<WebFarmServerInfo> servers = servers;

    public string CurrentServerName => webFarm.ServerName;

    public async Task<IReadOnlyList<WebFarmServerDto>> GetActive(CancellationToken cancellationToken)
    {
        if (!webFarm.WebFarmEnabled)
        {
            return [];
        }

        var all = await servers.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return [.. all
            .Where(s => s.Status is WebFarmServerStatusEnum.Healthy or WebFarmServerStatusEnum.Transitioning)
            .OrderBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
            .Select(s => new WebFarmServerDto(s.ServerName, s.ServerDisplayName, s.Status.ToString()))];
    }
}
