# Remove the `.Admin` project

Only when the project extends the administration in no way: no C# UI pages, applications, or other admin items, and no React components. Most libraries keep `.Admin`, so these steps are rarely needed. `Rename-Template.ps1 -NoAdmin` does the removal; `<Admin>` is the renamed `.Admin` project.

## Done by the script

- `src/<Admin>/` folder, and its entry in the root `.slnx` and `src/*.Libs.slnx`
- `examples/DancingGoat/DancingGoat.csproj`: the `<Admin>` `ProjectReference`
- `examples/DancingGoat/appsettings.Development.json`: the `CMSAdminClientModuleSettings` section
- `.vscode/tasks.json`: every `npm` task
- `tests/e2e/admin/custom-template.spec.ts`, `tests/e2e/admin/customTemplatePage.ts`, and `tests/e2e/screenshots/admin.screenshots.ts` (the sample admin page they test and capture is gone); the rest of `tests/e2e/admin` stays – admin sign-in and shell tests still apply to libraries without admin UI pages
- README install command: the core package instead of `.Admin`
- every block marked `template:admin:start` / `template:admin:end`:
  - `.github/workflows/ci.yml`: the `build_and_test` admin client check steps (typecheck, lint, formatting) and the npm build comments
  - `.github/workflows/publish.yml` and `.azuredevops/pipelines/build-and-release.yml` (when present): the Node.js steps and the `Admin` artifact
  - `.github/dependabot.yml`: the admin client folder and its ignore rules in the `npm` entry
  - `examples/AppHost/AppHost.cs`: the `admin-client` resource
  - `.gitignore`: the `**/Client/dist/*` line
  - `.github/PULL_REQUEST_TEMPLATE.md`: the `### Admin UI / Client` section
  - `AGENTS.md`: the admin client lint and format line, the admin design components reference, and the admin client HTTPS line
  - `docs/Contributing-Setup.md`: the admin `Client/package.json` reference, the admin client HTTPS paragraph, and the admin client lint item (Node.js itself stays: `tests/e2e` needs it)
  - `tests/e2e/README.md`: the Proxy-mode `npm start` requirement

`Kentico.Xperience.Admin` stays in the root `Directory.Packages.props`: DancingGoat still references it, and `examples/Directory.Packages.props` only overrides its version.

## By hand

- `AGENTS.md` `## Repository`: drop the `.Admin` project from the layout list
- `README.md` and `docs/`: any remaining admin client wording (`docs/Contributing-Setup.md`: the admin client `.npmrc` paragraph, "admin client dev server" in "Run with Aspire"; README: the `.Admin` reason in the Node.js requirement)
- `.claude/skills/setup-local/SKILL.md` and `.claude/skills/update-xperience/SKILL.md`: the `src/*/Client` steps and admin client mentions (npm install, typecheck, `npm start`)
- `.claude/skills/update-xperience/references/dancinggoat-overlay.md`: the `.Admin` `ProjectReference` and `CMSAdminClientModuleSettings` entries
- `.github/dependabot.yml`: comments that mention the admin client

Done when `git grep --untracked -n -i -E "<.NET name>\.Admin|<admin module key>|src/\*/Client|admin client|CMSAdminClientModuleSettings" -- ":!.claude/skills/setup-repo" ":!*packages.lock.json"` finds nothing, apart from `update-xperience` script lines that already handle a repository without the admin project.
