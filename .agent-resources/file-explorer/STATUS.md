# File Explorer port – status

Slices 1, 2 and 3 (D7.2–7.5 multiple instances; `implementation-spec-3.md`) done and committed. Source: Community Portal commit `825f7d657`.

| Part | State |
| --- | --- |
| Packages | Base `Kentico.Xperience.Labs.FileExplorer.Admin` (no Azure deps, provider-neutral storage contract `IExternalStorageProvider` / `IExternalStorageMappingProvider`, no storage permission); add-on `Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin` (provider `azure`, "Azure storage" tab, permission "Browse Azure storage" `BrowseAzureStorage` via page extender, minimum-version dependency on the base, SemVer). Core project removed (D4). Pipeline has both artifacts |
| Backend | Download tickets are Data Protection time-limited tokens (60 s, reusable by the same user, any instance sharing the key ring). Storage commands take `providerId`; audit root id `storage-{providerId}`. Builds with 0 warnings |
| Client | One storage tab per provider in `storageProviders` the user can browse; "blob" names now "item". Lint, typecheck, format, build pass |
| Unit tests | Pass; storage tests on `ExternalStorageService` with a fake provider, Azure tests with the add-on, cross-instance ticket tests (1 skipped: symlink test needs symlink rights) |
| E2E | 21 pass locally (`npm test` in `tests/e2e`), including Azure storage specs against Azurite; endpoints in `examples/DancingGoat/FileExplorerE2ETesting.cs` |
| Azurite | AppHost container (`azurite:3.38.0`, port 10000) and `ci.yml` service, same pinned image; DancingGoat Dev/CI `CMSAzure*` settings, Development-only mapping of `~/App_Data/FileExplorerE2EAzure` |
| Docs | Usage guide (installation with add-on, permissions, download links, external storage + Azure add-on sections), README, Contributing-Setup (Azurite, releasing both packages), setup-local skill, overlay doc |

Open checks:

- CI workflow run with Azurite not run yet (only local).
- Base-only install (no add-on) not checked at runtime: no storage tab, no storage permission (unit-tested only).
- `InstanceLocalFiles: false` notice has no e2e (needs config); unit-tested.
- Web farm banner checked only with stubbed `GetInstances` (multi-instance not supported locally); real multi-instance/SaaS not checked. SaaS server name format unknown.
- Shared detection now also uses CMS.IO `IsSharedStorage` of mapped providers; content/web roots count as shared only on the App Service share. `IsExternalStorage` is false for all file system providers, UNC included. Unit-tested only; no real UNC/shared setup checked.
- App Service: local roots under the `%HOME%` share count as shared (`AppServiceSharedStorage`: `WEBSITE_SITE_NAME` + `HOME`; shared unless `WEBSITES_ENABLE_APP_SERVICE_STORAGE=false`, Windows and Linux; `D:\` also matched on `%SystemDrive%`). Unit-tested only; env values and the content root path format on a real App Service / SaaS instance not checked.
- Screenshot `images/screenshots/admin-file-explorer.png` shows the local full path of the content root. README also shows `admin-file-explorer-azure-storage.png` (Azurite sample items, captured by `npm run screenshots`).

Pending decisions: none open. See `PLAN.md`.

Slice 3: `InstanceLocalFiles` option (hides instance-only roots, server refuses them); `GetInstances` command (`IWebFarmServers`, Healthy/Transitioning servers) polled every 10 s; banner, server list, switch notice (reloads instance-local levels); delete dialog instance-only line; usage guide "Multiple instances". Unit tests 372 pass; e2e web farm spec (stubbed) passes.

Planned: network share add-on (D9). See `PLAN.md`.
