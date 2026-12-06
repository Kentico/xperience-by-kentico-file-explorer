# Slice 3 – multiple instances (D7.2–7.5)

Decisions: D7 in `PLAN.md`. Spike: `spike-web-farm-servers.md`.

Out of scope: network share add-on (D9).

## 1. `InstanceLocalFiles` (D7.2)

- `FileExplorerOptions.InstanceLocalFiles` (default `true`).
- `FileExplorerRoot.IsInstanceLocal`: content root, web root, mapped path served by the local provider without `CustomRootPath` (`StorageLocation` from `FileExplorerRootProvider.InspectStorage`).
- Off: `GetRoots()` leaves instance-only roots out; every command resolves roots from that list, so their ids are refused (`unknownRoot`). Download redeem goes through the service: same.
- Shared mapping (blob or local provider with `CustomRootPath`) on the same folder as content/web root replaces that root when configured (was: blob only).
- `RootDto.InstanceLocal`; template property `InstanceLocalFilesHidden`; client notice.
- Tests: `InstanceLocalRootsTests` (static `BuildRoots`), page flag test.

## 2. Web farm awareness (D7.3)

- `IWebFarmServers` (`WebFarm/`): `CurrentServerName` = `IWebFarmService.ServerName`; `GetActive` = `WebFarmServerInfo` rows with `Status` Healthy/Transitioning, sorted by name; empty when web farm off. Public API only (no `.Internal`). No last-seen (no public API; status is enough).
- Page command `GetInstances` (View) → `WebFarmInstancesResult(CurrentServer, Servers)`. `ListChildrenResult.ServerName` set by the page.
- Client: poll every 10 s, paused while tab hidden; count > 1: banner "You are viewing local files on web farm server X (i of N)" + server list; server change: reload cached levels of instance-local roots, notice. Labels only.
- Tests: page tests with fake `IWebFarmServers`; e2e stubs `GetInstances` (`page.route`). No `CMS_WebFarmServer` rows.

## 3. Delete wording (D7.4)

- Delete dialog for an instance-local root with > 1 active server: deletes on this server only.

## 4. Docs (D7.5)

- Usage guide "Multiple instances": what differs vs shared, banner/switch notice, affinity, `InstanceLocalFiles: false` per environment (appsettings and `IsProduction()` example).

## Done when

- Build 0 warnings, unit tests, `dotnet format --verify-no-changes`, client lint/typecheck/format/build, e2e pass.
