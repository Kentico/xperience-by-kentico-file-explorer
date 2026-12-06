# File Explorer port – status

Slice 1 (straight port) and slice 2 (package shape: D4, D7.1, D3, D6; `implementation-spec-2.md`) done, not committed. Source: Community Portal commit `825f7d657`.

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
- Nothing committed (slices 1 and 2).
- Screenshot `images/screenshots/admin-file-explorer.png` shows the local full path of the content root.

Pending decisions: none open. See `PLAN.md`.

Planned: D7.2–7.5 (`InstanceLocalFiles`, web farm server banner/switch notice via 10 s poll, starting with a web farm API spike, local delete wording, "Multiple instances" docs; instance-only roots rule covers network shares); network share add-on (D9). See `PLAN.md`.
