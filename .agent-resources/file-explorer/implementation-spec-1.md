# Slice 1 – straight port

1. Backend: copy source `Labs/FileExplorer/**` to `src/Kentico.Xperience.Labs.FileExplorer.Admin/`; set host adapter values; add packages (`Azure.Storage.Blobs`, `Kentico.Xperience.AzureStorage`, any others the build needs) to root `Directory.Packages.props`; `InternalsVisibleTo` the test project; remove template placeholder page/category. Builds with no warnings.
2. Client: copy `labs/file-explorer/*` to `Client/src/file-explorer/`; `entry.tsx` exports it; add `microlighter` (exact version); pass template `lint`, `typecheck`, `format:check`, `build`.
3. Unit tests: copy to `tests/Kentico.Xperience.Labs.FileExplorer.Tests/`; reference the Admin project; add test packages; all pass.
4. E2E: port spec + page object + client into `tests/e2e/admin/`, using the template's admin auth; port testing endpoints into DancingGoat (Development only); DancingGoat config (`FileExplorer:Delete:Enabled`); remove `custom-template` spec; pass lint/typecheck/format and the run.
5. Docs: `docs/Usage-Guide.md` from the source README; README screenshots capture.
