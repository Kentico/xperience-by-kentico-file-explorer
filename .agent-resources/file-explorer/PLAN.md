# File Explorer port – plan

## Source

`..\..\internal\community-portal-internal` (Community Portal), commit `825f7d657`:

- Backend: `src/Kentico.Community.Portal.Admin/Labs/FileExplorer/**` (namespaces already `Kentico.Xperience.Labs.FileExplorer.*`). Its `README.md` has the feature docs and "Port notes" (steps 1–10).
- Client: `src/Kentico.Community.Portal.Admin/Client/src/labs/file-explorer/*` (exports `FileExplorerTemplate`; dep `microlighter`).
- Unit tests: `test/Kentico.Community.Portal.Web.Tests/Labs/FileExplorer/*` (NUnit, NSubstitute).
- E2E: `test/kentico-community-portal-web-e2e-tests/tests/admin/file-explorer.spec.ts`, `support/admin/pageObjects/fileExplorerPage.ts`, `support/testingTools/fileExplorerClient.ts`; server side `src/Kentico.Community.Portal.Web/Features/Testing/E2EFileExplorerTestingService.cs` + `/testing/e2e/file-explorer` endpoints in `E2ETestingEndpoints.cs`.

## Decisions

- D1: Follow the source port notes 1–9. Everything goes into `Kentico.Xperience.Labs.FileExplorer.Admin` (drop `Labs/FileExplorer` prefix). `FileExplorerHostAdapter`: org `kentico`, project `xperience-labs-file-explorer-admin`, `RegisterClientModule = true`.
- D2: Template placeholders (custom layout template, custom category, `custom-template` e2e spec) are removed.
- D3 (pending): port note 10, storage account view as an optional add-on package. Slice 1 keeps `StorageAccount/` in the Admin package.
- D4 (pending): template core project `Kentico.Xperience.Labs.FileExplorer` (only a no-op `AddFileExplorer()`). Slice 1 leaves it; decide whether to remove it or move non-admin services there.
- D5: E2E testing endpoints live in DancingGoat, gated to Development; recorded in the DancingGoat overlay.

## Slice log

- Slice 1: straight port (backend, client, unit tests, e2e). See `implementation-spec-1.md`.
