# Spike: web farm servers API

Xperience 31.11.0 (`examples/Directory.Packages.props`). Evidence: reflection + ilspycmd decompile of `examples/DancingGoat/bin/Debug/net10.0/CMS.WebFarmSync.dll`, `CMS.Helpers.dll`, `CMS.Base.dll`; read-only SELECTs against local DancingGoat DB; docs.kentico.com.

Legend: **[V]** verified in decompiled code / DB. **[I]** inferred.

## Question

Public API to (a) list web farm servers, (b) get current instance's server name, (c) tell active from stale/scaled-in servers. Feature: "You are viewing local files on web farm server X (1 of N)" when N > 1 active, polled every 10 s.

## Findings

### 1. Types (`CMS.WebFarmSync.dll`, namespace `CMS.WebFarmSync`, all public) [V]

```csharp
public class WebFarmServerInfo : AbstractInfo<WebFarmServerInfo, IWebFarmServerInfoProvider>, IInfoWithId, IInfoWithGuid, IInfoWithName
  const string OBJECT_TYPE = "cms.webfarmserver";   // table CMS_WebFarmServer
  int ServerID; string ServerName; string ServerDisplayName; Guid ServerGUID;
  DateTime ServerLastModified; bool ServerEnabled;
  WebFarmServerStatusEnum Status { get; }           // computed, not a column

public enum WebFarmServerStatusEnum { Healthy = 0, Transitioning = 1, NotResponding = 2, AutoDisabled = 3 }

public interface IWebFarmServerInfoProvider : IInfoProvider<WebFarmServerInfo>, IInfoByIdProvider<..>, IInfoByNameProvider<..>
public class WebFarmServerInfoProvider   // static helpers GetAllEnabledServers etc. are [Obsolete]

public class WebFarmServerLogInfo        // table CMS_WebFarmServerLog: WebFarmServerLogID, ServerID, LogTime, LogCode (status changes)
```

- `CMS_WebFarmServer` columns [V, DB]: ServerID, ServerDisplayName, ServerName, ServerGUID, ServerLastModified, ServerEnabled. **No heartbeat column.** `ServerLastModified` = row edit time, not liveness.
- Heartbeats live in `CMS_WebFarmServerMonitoring` (WebFarmServerMonitoringID, ServerID, ServerPing). Its Info class `WebFarmServerMonitoringInfo` is **internal**. [V]
- Internal-namespace (public, but "may change") [V]:
  `CMS.WebFarmSync.Internal.IOperatingWebFarmServersProvider { Task<IEnumerable<WebFarmServerInfo>> Get(CancellationToken) }` — impl returns all servers where `Status is Healthy or Transitioning`. Used by scheduler (`CorruptedTasksReInitializer.GetOperatingServerNames`).
- `CMS.Core.IWebFarmService` (public): `string ServerName`, `bool WebFarmEnabled`, `IEnumerable<string> GetEnabledServerNames()` (enabled rows from cached `WebFarmContext.EnabledServers`; **not** liveness-filtered).

### 2. Current server name [V]

- `WebFarmHelper.ServerName` / `IWebFarmService.ServerName` → `SystemContext.ServerName` (CMS.Base).
- `SystemContext.ServerName` = app setting `CMSWebFarmServerName`, else generated:
  - Azure App Service (`WEBSITE_INSTANCE_ID` set): `CodeName(WEBSITE_DEPLOYMENT_ID ?? WEBSITE_SITE_NAME ?? MachineName) + "_" + WEBSITE_INSTANCE_ID[..8]` + suffix.
  - Else: `CodeName(MachineName)` + suffix. Suffix = `"_" + CMSInstanceNameSuffix` if set.
- Same value as `WebFarmServerInfo.ServerName`: `AutomaticServerCreator.Ensure()` calls `Proc_CMS_WebFarmServer_EnsureServer(@ServerName = SystemContext.ServerName, @ServerDisplayName = same)`; `WebFarmContext.ServerId` looks the row up by `SystemContext.ServerName`. Local DB row: `NO-59-NTB` (name = display name). Display name differs only if an admin edits it (Manual mode).

### 3. Liveness / mode [V unless marked]

- Mode: `WebFarmContext.WebFarmMode` (internal) = app setting `CMSWebFarmMode` (Disabled/Automatic/Manual, parsed by name) else settings key `CMSWebFarmMode` (int). `CMSWWAGInstallation=true` app setting forces Automatic. Local DB: `CMSWebFarmMode = 1` (Automatic).
- `WebFarmEnabled` = not read-only && ServerName non-empty && (Automatic || (Manual && own name in enabled rows)). Automatic → enabled **even with one instance**.
- Single instance: row still registered. Local DB has 1 row, pings every 20 s, log Healthy.
- Heartbeat: `WebFarmMonitor` thread worker, `DefaultInterval = 20000` ms. Each tick: `DoPing(ServerId, DateTime.Now)` inserts `CMS_WebFarmServerMonitoring` row (keeps ~20 newest per server), then `WebFarmServerLogInfoProvider.CheckServerStatusChanges()` evaluates **every** server and writes a `CMS_WebFarmServerLog` row on status change.
- Status rules (`StatusCommandFactory`):
  - pings exist but none in last `CMSWebFarmNotRespondingInterval` min (default 120) → AutoDisabled → in Automatic mode the server row is **deleted** (`AutoDisabledCommand`); Manual: only its memory tasks are deleted.
  - 0 pings in last 3 min, or `!ServerEnabled` → NotResponding (event log warning).
  - 1–7 pings in last 3 min → Transitioning (startup, or dying).
  - \> 7 → Healthy.
- `WebFarmServerInfo.Status` reads latest log row from a 30 s cache (`WebFarmServerLogsDataAreCached`, dependency `cms.webfarmserverlog|all`); no log → `NotResponding` if disabled, else `Transitioning`.
- So a scaled-in instance: counted active up to ~3 min (+ ≤30 s cache + ≤20 s tick) after it stops; row removed after ~120 min. A new instance shows `Transitioning` immediately (counts as active).
- Ping times are each server's `DateTime.Now` (local, not UTC). [V] Clock skew between instances affects status. [I]
- No public `IsActive`/last-seen API. `WebFarmServerStatusEnum` + `Status` is the public signal. [V]

### 4. Existing helpers returning active list/count

- `IOperatingWebFarmServersProvider.Get()` — exactly "Healthy or Transitioning". `.Internal` namespace. [V] DI-registered? Implementation is consumed via DI by scheduler [I: registration not directly inspected].
- `IWebFarmService.GetEnabledServerNames()` — enabled rows only, includes dead-but-not-yet-deleted servers (up to 120 min). Not suitable alone. [V]
- No public count helper.

### 5. SaaS names

- Docs: SaaS needs no config; plan-based instances + 1 temporary auto-scale instance ([auto-scaling-support](https://docs.kentico.com/documentation/developers-and-admins/configuration/auto-scaling-support)). Docs do not state server names.
- If SaaS runs on Azure App Service (env `WEBSITE_INSTANCE_ID` present) names look like `<deploymentid-or-sitename codename>_<8 hex chars>`, e.g. `mysite_ab12cd34`. [I: SaaS hosting platform not confirmed]. Names are opaque; display "1 of N" index + name.
- Docs also say multi-instance is **not supported locally**. Two local instances on one machine get the same name (machine name) unless `CMSWebFarmServerName` or `CMSInstanceNameSuffix` differs. [V code / docs]

## Recommendation

Internal interface; implementation uses only public non-`.Internal` API, mirrors `OperatingWebFarmServersProvider` filter:

```csharp
internal interface IWebFarmServers
{
    string CurrentServerName { get; }
    Task<IReadOnlyList<WebFarmServerSummary>> GetActive(CancellationToken ct);
}
internal sealed record WebFarmServerSummary(string Name, string DisplayName, WebFarmServerStatusEnum Status, DateTime? LastSeen);

internal sealed class WebFarmServers(IWebFarmService webFarm, IInfoProvider<WebFarmServerInfo> servers) : IWebFarmServers
{
    public string CurrentServerName => webFarm.ServerName;   // == WebFarmServerInfo.ServerName

    public async Task<IReadOnlyList<WebFarmServerSummary>> GetActive(CancellationToken ct)
    {
        if (!webFarm.WebFarmEnabled) return [];               // treat as single server
        var all = await servers.Get().GetEnumerableTypedResultAsync(cancellationToken: ct);
        return all.Where(s => s.Status is WebFarmServerStatusEnum.Healthy or WebFarmServerStatusEnum.Transitioning)
                  .OrderBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
                  .Select(s => new WebFarmServerSummary(s.ServerName, s.ServerDisplayName, s.Status, null))
                  .ToList();
    }
}
```

- UI: show banner when `active.Count > 1`; index = position of `CurrentServerName` (OrdinalIgnoreCase, as `WebFarmContext` compares) in sorted list. If current not in list (just started, cache lag), still show name and N.
- Polling every 10 s is fine: one small query per poll; `Status` is cached 30 s anyway. Changes in N lag ~3–4 min on scale-in, by design.
- `LastSeen` (optional): no public API. If wanted, `ConnectionHelper.ExecuteQuery("SELECT ServerID, MAX(ServerPing) AS LastPing FROM CMS_WebFarmServerMonitoring GROUP BY ServerID", null, QueryTypeEnum.SQLQuery)`; relies on undocumented schema, server-local time. Recommend skip; status is enough.
- Alternative: inject `CMS.WebFarmSync.Internal.IOperatingWebFarmServersProvider` (same result, less code) — avoid; `.Internal` may break across minor versions.
- Unit tests: `WebFarmServerInfo.Status` hits static cache/DB; wrap behind `IWebFarmServers` and fake it.

## Open questions

- SaaS server name format and whether `WEBSITE_INSTANCE_ID` is set there — check on a SaaS deployment (System > Overview "Machine name" or `CMS_WebFarmServer`).
- Whether SaaS deployment slots / QA env share DB with prod (would mix servers) — assumed no. [I]
- Show `ServerDisplayName` or `ServerName`? Same in Automatic mode; prefer `ServerName` (matches current).
- E2E: multi-instance not supported locally; test banner logic with a fake `IWebFarmServers`, or two instances with distinct `CMSWebFarmServerName` (unsupported, may be flaky).
