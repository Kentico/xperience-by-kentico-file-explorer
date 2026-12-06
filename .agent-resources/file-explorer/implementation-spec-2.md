# Slice 2 – package shape: core removal, download fix, storage add-on

Decisions: D3, D4, D6, D7.1, D8 in `PLAN.md`. Spike evidence: `spike-extender-permissions.md`.

Out of scope (later slices): D7.2–7.5 (`InstanceLocalFiles`, instance id/notice, local delete wording, "Multiple instances" docs).

D6 (Azurite) is in scope (user decision 2026-12-05): the Azure add-on needs an Azurite container for local dev and CI e2e (step 5).

Steps run in order; each ends with build (0 warnings), unit tests, and `dotnet format --no-restore --verify-no-changes` passing. Client steps also pass `lint`, `typecheck`, `format:check`, `build`.

## 1. Remove the core project (D4)

- Delete `src/Kentico.Xperience.Labs.FileExplorer/`.
- Remove its references: Admin csproj, `examples/DancingGoat/DancingGoat.csproj`, `Kentico.Xperience.Labs.FileExplorer.slnx`; remove `builder.Services.AddFileExplorer();` from DancingGoat `Program.cs`.
- `.azuredevops/pipelines/build-and-release.yml`: drop the `Kentico-Xperience-Labs-FileExplorer` artifact (lines ~99–100).
- Check `.config/template.json` (`"name": "FileExplorer"` is the extension name, likely stays), docs, README, overlay doc for the project or `AddFileExplorer`.
- Restore with `--force-evaluate`; commit lock files.

## 2. Download tickets work on any instance (D7.1)

Today `FileDownloadTickets` (`Download/FileDownloadTickets.cs`) is an in-memory `ConcurrentDictionary`, 60 s lifetime; a ticket from instance A fails on instance B.

- Replace the store with a protected token: `IDataProtectionProvider.CreateProtector("Kentico.Xperience.Labs.FileExplorer.Download")` + `ToTimeLimitedDataProtector()`, lifetime unchanged (`Lifetime` = 60 s). Payload: user id, user name, root id, path, can-view-sensitive, container (later: storage provider id, step 3), issue time.
- `Issue` returns the token; redeem (controller) unprotects, checks expiry, and checks the redeeming admin user id matches the payload. Controller keeps repeating the file/blob checks it does today.
- Drop one-time use and the "too many downloads" cap that depended on the store; if `FileExplorerError.TooManyDownloads` becomes unused, remove it and its client handling. Note the change in the usage guide (link reusable by the same user within 60 s).
- `TimeProvider` stays injectable for tests.
- Tests: issue on one `FileDownloadTickets` instance and redeem on a second instance sharing the data protection key ring (`EphemeralDataProtectionProvider` shared, or `DataProtectionProvider.Create` with the same directory); expired token refused (fake `TimeProvider`); tampered token refused; other user refused.

## 3. Storage provider contract in the base (D3, in place)

Refactor inside the Admin project first; the Azure code moves out in step 4. Names below are working names.

- Namespace `Kentico.Xperience.Labs.FileExplorer.ExternalStorage` (rename from `StorageAccount`). Names are provider-neutral (Azure blobs, S3 objects, network share files): "container" (Azure container, S3 bucket, share top-level folder) and "item" (not "blob"). Contracts:
  - `IExternalStorageProvider`: `Id` (stable, e.g. `azure`), `DisplayName`, `PermissionName` (unique per provider, e.g. `BrowseAzureStorage`; the add-on declares it, see step 4), `IsConfigured` (no network call), `AccountName`; `ListContainers`, `ListItems(container, prefix, continuationToken, pageSizeHint)` (flat listing, returns names, size, modified, next token), `GetProperties(container, name)`, `OpenRead(container, name)`, `Delete(container, name)`; `IsValidContainer(name)` / `IsValidItemName(name)` (naming rules differ per provider). Provider-neutral result records; no SDK types cross the contract. Failures as a small error enum the base maps to fixed messages (never exception text).
  - `IExternalStorageMappingProvider` (per provider, matched by `ProviderId`): `GetMappings(CancellationToken)` → registered path, path type, container (null when the path's CMS.IO provider is not this provider), prefix, plus unresolved paths. Today's `StorageAccountMappingProvider` logic becomes the Azure implementation.
- Base keeps the rules: `ExternalStorageService` (from `StorageAccountService`) takes `IEnumerable<IExternalStorageProvider>` and mapping providers; owns `ItemLists` (from `BlobLists`), `ItemMappingClassifier` (from `BlobMappingClassifier`), limits (`MAX_CONTAINERS`, `MAX_GROUPS`, scan limits/timeouts), prefix grouping, sensitive/delete-disabled checks, kill switch, audit events. Every method takes `providerId`; unknown/unconfigured id → fixed error.
- Length limits (`MAX_CONTINUATION_LENGTH`, name/prefix length caps) stay in the base `StorageItemAddress` (from `StorageBlobAddress`); provider-specific syntax moves behind `IsValidContainer` / `IsValidItemName`.
- Page (`FileExplorerPage`): storage commands take `providerId` in their params (`StorageItemParams` (from `StorageBlobParams`), `StorageScanParams`, plus a params record for `StorageGetAccount`); command names unchanged; client/DTO "blob" names become "item" (`StorageBlobInfo` → `StorageItemInfo`, `StorageBlobRef` → `StorageItemRef`, etc.). Template properties: replace `CanBrowseStorageAccount` / `StorageAccountConfigured` with `StorageProviders: [{ id, displayName, configured }]`, each entry only when the user has that provider's `PermissionName` (and View); `IsConfigured` is read only then. Empty list = no storage tab.
- Download tickets and `FileExplorerDownloadController` carry and pass `providerId` for external storage downloads.
- Permissions: one per provider. `BROWSE_STORAGE_ACCOUNT` is removed from the base. Storage commands cannot use a fixed `[PageCommand(Permission = ...)]`, so they check in code: `EnsureStorageAccess(providerId)` resolves the provider and evaluates View + `provider.PermissionName` with `IUIPermissionEvaluator` (403 otherwise). In this step the Azure permission (`BrowseAzureStorage`, "Browse Azure storage") is still declared on `FileExplorerApplicationPage`; step 4 moves it to the add-on.
- Client (`Client/src/file-explorer`): one tab per entry in `storageProviders` (label = `displayName`); `StorageAccountView` / `StorageTree` / `StorageDetailsPanel` take a `providerId` and send it with every storage command; no storage commands when the list is empty. Update `types.ts`.
- Tests: move/adapt `StorageAccountService` tests to `ExternalStorageService` with a fake provider (in-memory containers/items) covering classification, limits, sensitive, delete-disabled, kill switch, audit, unknown provider id, two providers. Page: no providers → empty list; provider registered but no permission → not listed and its commands refused; two providers with different permissions → each listed/allowed only with its own.
- e2e: existing specs still pass (storage view e2e comes in step 5).

## 4. Azure add-on package (D3)

- New project `src/Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin` (namespace `Kentico.Xperience.Labs.FileExplorer.AzureStorage`), packable; references the Admin project (default minimum-version package dependency when packed; no exact pin, see PLAN.md slice 2 log).
- Moves here: `AzureStorageAccountClientFactory` → behind the Azure `IExternalStorageProvider`; Azure mapping provider; `Azure.Storage.Blobs` and `Kentico.Xperience.AzureStorage` package references (removed from the Admin csproj; root `Directory.Packages.props` keeps the versions).
- Own `AdminModule` (`[assembly: RegisterModule]`): registers the provider and mapping provider in `OnPreInit` with `TryAddEnumerable`. No client module (UI ships in the base).
- Permission via extender (spike-proven pattern):
  `[assembly: PageExtender(typeof(AzureStorageApplicationExtender))]` and `[UIPermission(AzureStoragePermissions.BROWSE_AZURE_STORAGE, "Browse Azure storage")]` on `AzureStorageApplicationExtender : PageExtender<FileExplorerApplicationPage>`; the Azure provider's `PermissionName` returns the same constant. Remove the declaration from `FileExplorerApplicationPage`.
- Check in this step: with the add-on, "Browse Azure storage" is listed in Role management and the base's in-code check sees it (spike check 2 covers the evaluator); with the add-on absent nothing is listed and storage commands are refused.
- `InternalsVisibleTo` the test project if needed; test project references the add-on; Azure-specific tests (mapping rules, container fallback `cmsroot`/`cmsstorage`, SDK result mapping) move with it.
- DancingGoat references the add-on (record in the overlay doc). Pipeline: add artifact `Kentico-Xperience-Labs-FileExplorer-AzureStorage-Admin`.

## 5. Azurite for local dev and CI e2e (D6)

Details: `PLAN.md` "Azurite for storage e2e".

- AppHost: Azurite container resource (`mcr.microsoft.com/azure-storage/azurite`, blob port 10000); DancingGoat waits for it. Pick plain `AddContainer` or `Aspire.Hosting.Azure.Storage` emulator; keep Aspire versions in step.
- CI `ci.yml` e2e job: Azurite as a `services:` entry with health check.
- DancingGoat Development and CI config: Azurite dev account in the `CMSAzure*` settings; map one CMS.IO test path to an Azurite container (mapped and unmapped items). Record in the overlay doc. Check that an `http` endpoint via `CMSAzureBlobEndPoint` works with `AccountInfo.CurrentAccount`.
- Seed: `FileExplorerE2ETesting.cs` endpoints create/delete test items (mapped, unmapped, sensitive, delete-disabled) with the Azure SDK.
- Specs: browse containers/prefixes, mapped vs unmapped, view text item, sensitive opens only from button, download, delete allowed/refused (server-side replay), no-permission role.
- `docs/Contributing-Setup.md` and `setup-local` skill: Azurite needs Docker (Aspire starts it).

## 6. Docs

- `docs/Usage-Guide.md`: installation (base package; add-on for the Azure storage view), permissions table (each storage add-on brings its own permission; Azure: Browse Azure storage), download link behavior (step 2), settings section `KenticoLabsFileExplorer`.
- README: packages list and features.
- `docs/Contributing-Setup.md` "Releasing" if it lists packages.
- `PLAN.md` slice log, `STATUS.md`.

## Done when

- One NuGet package for the base (`...FileExplorer.Admin`), one for Azure (`...FileExplorer.AzureStorage.Admin`); base has no Azure package references.
- Base-only: no storage tab, no storage permission, files features unchanged.
- With add-on: Azure tab and Browse Azure storage permission appear; storage commands pass `providerId`.
- Downloads work across instances sharing a key ring (unit-tested).
- Azurite runs under Aspire locally and in CI; storage e2e specs pass.
- Build 0 warnings, unit tests, format, client checks, admin e2e pass.
