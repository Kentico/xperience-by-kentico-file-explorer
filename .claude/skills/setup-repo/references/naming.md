# Naming

`<Name>` is one PascalCase identifier (`CoolThing`). `<name>` is its kebab-case form (`cool-thing`; acronyms stay together: `MCPTools` → `mcp-tools`, `E2ETesting` → `e2e-testing`). `Rename-Template.ps1 -Preview` prints every derived name.

## Families

| Family | .NET name | Repository | Admin module key | Product name |
| --- | --- | --- | --- | --- |
| Kentico (fully supported) | `Kentico.Xperience.<Name>` | `Kentico/xperience-by-kentico-<name>` | `kentico-xperience-<name>-admin` | `Xperience by Kentico: <Display Name>` |
| Labs | `Kentico.Xperience.Labs.<Name>` | `Kentico/xperience-by-kentico-<name>` | `kentico-xperience-labs-<name>-admin` | `Xperience by Kentico Labs: <Display Name>` |
| Community | `XperienceCommunity.<Name>` | `<owner>/<any slug>` (default `xperience-community-<name>`) | `xperience-community-<name>-admin` | `Xperience Community: <Display Name>` |

The family sets the support policy. **Example** is a separate choice (`-Example`): the repository is example source code, not a published library, under any family. Example naming is the family's, except Labs examples put `labs` in the repository: `Kentico/xperience-by-kentico-labs-<name>`.

`<Display Name>` is the human-readable name with spaces (`Cool Thing`). The product name is the README `#` heading and the `<Product>` of each packable project (`.Admin` appends ` administration`). `Rename-Template.ps1 -DisplayName` writes both.

Admin application names (`UIApplication` `name`): Kentico and Community use `<Display Name>`; Labs appends ` (Labs)` (`Cool Thing (Labs)`). Every Labs admin application follows this, including ones added after setup. `Rename-Template.ps1` sets it on the sample application.

## Object type modules

Libraries with custom object types put them in a module whose code name starts with `CMS.`, so the code generator skips them in sites that install the library. Per family: module `CMS.Integration.<Name>` (Kentico), `CMS.Labs.<Name>` (Labs), `CMS.XperienceCommunity.<Name>` (Community); class code names `Kentico<Name>.<Entity>`, `KenticoLabs<Name>.<Entity>`, `XperienceCommunity<Name>.<Entity>`. Full rules and the generator command: "Custom object types" in `docs/Contributing-Setup.md`.

## Projects

| Project | Name | Purpose |
| --- | --- | --- |
| Core | `<.NET name>` | services, APIs, no admin UI |
| Admin | `<.NET name>.Admin` | every admin extension: C# UI pages, applications, and other admin items, and the React client module for custom components; references core |
| Tests | `<.NET name>.Tests` | NUnit; references core |
| Sample | `DancingGoat` | always keeps this name |

Admin extensions go in the `.Admin` project, whether they are C# only or add React components; its client module key ends in `-admin`.

## Admin client module

The module key is `<org>-<project>`. Four places must agree on `<org>` and `<project>`:

- `.Admin` csproj: `<AdminOrgName>` and `AdminClientPath` `<ProjectName>`
- admin module class: `RegisterClientModule("<org>", "<project>")`
- `Client/webpack.config.js`: `orgName`, `projectName`
- `UIApplication` template paths: `@<org>/<project>/<TemplateName>`

The full key appears in `Client/package.json` `name` and in `CMSAdminClientModuleSettings` in `examples/DancingGoat/appsettings.Development.json`.

## Template tokens

`Rename-Template.ps1` replaces these, most specific first. Any leftover `repotemplate`, `repo-template`, or `repo template` (any case) is a setup failure.

| Token | Becomes |
| --- | --- |
| `Kentico/xperience-by-kentico-repotemplate` | `<owner>/<slug>` |
| `xperience-by-kentico-repotemplate` | `<slug>` (also the local database name) |
| `kentico-xperience-repotemplate-admin` | admin module key |
| `kentico` + `xperience-repotemplate-admin` | admin `<org>` + `<project>` |
| `Kentico.Xperience.RepoTemplate` | .NET name (`Kentico-Xperience-RepoTemplate` dashed form in Azure DevOps artifacts; lowercase in lock files) |
| `Xperience by Kentico: Repo Template` | product name |
| `name: "Repo Template"`, `const applicationName = "Repo Template";` | admin application name (Labs: `<Display Name> (Labs)`) |
| `Repo Template` | `<Display Name>` |
| `KenticoRepoTemplate` | object type class namespace: `Kentico<Name>`, `KenticoLabs<Name>`, `XperienceCommunity<Name>` |
| `RepoTemplate` | `<Name>` |
| `repotemplate` | `<name>` |
