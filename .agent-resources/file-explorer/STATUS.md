# File Explorer port – status

Slice 1 (straight port) done, not committed. Source: Community Portal commit `825f7d657`.

| Part | State |
| --- | --- |
| Backend | Ported to `src/Kentico.Xperience.Labs.FileExplorer.Admin`; builds with 0 warnings |
| Client | Ported to `Client/src/file-explorer`; lint, typecheck, format, build pass. Lint fixes: 5 `react-hooks/set-state-in-effect` inline disables, latest-ref assignments moved to `useLayoutEffect` |
| Unit tests | 299 pass, 1 skipped (symlink test needs symlink rights) |
| E2E | 12 pass locally (`npm test` in `tests/e2e`); endpoints in `examples/DancingGoat/FileExplorerE2ETesting.cs`; viewer user/role excluded from the CI repository |
| Docs | `docs/Usage-Guide.md` (from source README), README filled, screenshot generated |

Open checks:

- CI workflow run not checked (only local).
- Screenshot `images/screenshots/admin-file-explorer.png` shows the local full path of the content root.
- Storage account view checked only by unit tests (no Azurite).

Pending decisions: D3 (storage account add-on package), D4 (template core project). See `PLAN.md`.
