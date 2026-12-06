# Spike: page extenders from another assembly (permissions, commands, template properties)

Date: 2026-12-05. Xperience Admin 31.6.0, DancingGoat run with Aspire. Spike code lived in `examples/DancingGoat/SpikeExtenders.cs` (a different assembly from `Kentico.Xperience.Labs.FileExplorer.Admin`), plus a temporary probe in `FileExplorerPage`. All removed afterwards.

Test roles/users (left in the local database; excluded from the CI repository by prefix): `E2ESpikeWith` (File Explorer: View, Spike.CloudStorage, Spike.OnFilesPage) / `e2e-spike-with@localhost.test`, `E2ESpikeWithout` (View only) / `e2e-spike-without@localhost.test`. CI repository: unchanged (`git status` clean there).

## Results

| # | Check | Result | Evidence |
| --- | --- | --- | --- |
| 1 | Extender `[UIPermission]` shows in Role management | PASS (both targets) | Role > Permissions > "File Explorer (Labs)" dropdown lists: View, View sensitive contents, Delete files, Browse storage account, **Spike cloud storage**, **Spike on files page**. Assigned ones render with their display names. "Spike cloud storage" came from `PageExtender<FileExplorerApplicationPage>`, "Spike on files page" from `PageExtender<FileExplorerPage>`: both attach to the application. |
| 2 | Base page's `IUIPermissionEvaluator.Evaluate("Spike.CloudStorage")` | PASS | Probe property in `FileExplorerPage.ConfigureTemplateProperties`: `spikeProbeCloud: true` for the With user, `false` for Without. |
| 3 | `[PageCommand(Permission = "Spike.CloudStorage")]` on extender | PASS | Replayed `/admin/api/cmd` (path `file-explorer-labs/files`): With → 200 `{"from":"A","canCloud":true}`; Without → 403, empty body. |
| 4 | Extender command callable by name from our template's command endpoint | PASS | `SpikeOpen` (no Permission) → 200 for both users; `SpikeB` (`CommandName = "SpikeB"`) → 200. Control: unknown name → 500 "Command 'NoSuchCommand' was not found on the 'Files' page". |
| 5 | Two extenders on same page both apply | PASS | Two `PageExtender<FileExplorerPage>`: both permissions listed, both commands callable, both `ConfigureTemplateProperties` ran (`spikeOrder: "page,A,B"`). |
| 6 | `ConfigureTemplateProperties` in extender | PASS | Runs after the page's own (`"page"` first). Receives the page's `FileExplorerClientProperties` instance (cast works). Mutating an existing property reached the client (`isSaaS: true`). Returning a **subclass** instance with an extra property also reached the client (`spikeExtra: "hello-from-B"`): serialization uses the runtime type. |

## Extender code that worked

```csharp
[assembly: PageExtender(typeof(SpikeAppExtender))]
[assembly: PageExtender(typeof(SpikeFilesExtenderA))]

[UIPermission("Spike.CloudStorage", "Spike cloud storage")]
public class SpikeAppExtender : PageExtender<FileExplorerApplicationPage> { }

public class SpikeFilesExtenderA(IUIPermissionEvaluator evaluator) : PageExtender<FileExplorerPage>
{
    public override async Task<TemplateClientProperties> ConfigureTemplateProperties(TemplateClientProperties properties)
    {
        properties = await base.ConfigureTemplateProperties(properties);
        if (properties is FileExplorerClientProperties fe)
        {
            fe.IsSaaS = true; // reaches client JSON
        }
        return properties;
    }

    [PageCommand(Permission = "Spike.CloudStorage")]
    public async Task<ICommandResponse> SpikeCloud() =>
        ResponseFrom(new { canCloud = (await evaluator.Evaluate("Spike.CloudStorage")).Succeeded });
}
```

Extenders take constructor DI (`IUIPermissionEvaluator`, `ILogger<T>` worked).

## Gotchas

- Target page: `[UIPermission]` on an extender of either the application page or the child page adds to the application's permission list. Prefer the application page extender for permissions (matches where the base declares them); put commands and template properties on the `FileExplorerPage` extender.
- Ordering: page's `ConfigureTemplateProperties` first, then extenders in `[assembly: PageExtender]` registration order (swapping the two attributes gave `"page,B,A"`). Across assemblies the order is not documented: don't depend on it.
- Extra client properties: the base `FileExplorerClientProperties` must stay non-sealed if an add-on wants to return a subclass. A later extender still sees the subclass as `FileExplorerClientProperties`. Simpler and safer: the base declares an extension slot (e.g. a nullable property or a dictionary) that add-ons fill, so extenders don't have to copy every property into a new instance.
- Missing command name → HTTP 500 (`InvalidOperationException`), not 404: the client must only call add-on commands when the add-on signalled it is present (e.g. via a template property).
- Permission refused → 403, empty body.
- Spike user creation: admin `UserName` was stored as the email (`e2e-...@localhost.test`); look users up by name or email.

## Recommendation

Do it: the Azure add-on declares its own permission with `[UIPermission]` on a `PageExtender<FileExplorerApplicationPage>` and its commands/properties on a `PageExtender<FileExplorerPage>`; the base package drops `BrowseStorageAccount` and exposes a client-properties slot for add-ons.
