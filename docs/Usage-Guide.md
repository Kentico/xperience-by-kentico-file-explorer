# Usage Guide

File Explorer (Labs) is an administration app that shows the current environment's files as a searchable tree with
file and folder attributes (including the `IStoragePathRegistry` registered path and path type for registered roots),
a content viewer (text and images), file download, single-file delete (off by default), loaded assembly versions, and,
with a storage add-on, an external storage view of every container and the items the tree can't show (see
[External storage](#external-storage); Azure Blob Storage: [Azure storage](#azure-storage-add-on)). Delete is the only
write; everything else is read-only.

Administration: **Development > File Explorer (Labs)** (`/admin/file-explorer-labs`).

## Installation

1. Add the base package:

   ```powershell
   dotnet add package Kentico.Xperience.Labs.FileExplorer.Admin
   ```

2. Optional: for the **Azure storage** tab, add the Azure add-on too, at the same version as the base:

   ```powershell
   dotnet add package Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin
   ```

   Keep both packages on the same version when you update. The add-on brings the Azure SDK
   and `Kentico.Xperience.AzureStorage`; the base has no Azure dependencies.
3. Each package registers itself (an `AdminModule`); no setup code is needed.
   Configure File Explorer with the `KenticoLabsFileExplorer` configuration section (see [Configuration](#configuration)).
4. The download endpoint is an attribute-routed controller: the host must map controllers (`app.MapControllers()`, or
   any `MapControllerRoute` call).
5. Grant roles the File Explorer (Labs) application permissions they need (see [Permissions](#permissions)).

## Permissions

| Permission | Grants |
| --- | --- |
| **View** | Tree, attributes, search, folder size, assemblies, contents of regular files (viewing not audited), and download of regular files (audited). |
| **View sensitive contents** (`ViewSensitiveContents`) | Contents and download of sensitive files (`SensitivePaths`); needs **View** too. Checked by the server on every read, not only in the UI. Every sensitive view is audited. |
| **Delete files** (`DeleteFiles`) | Delete one file at a time; needs **View** too, and **View sensitive contents** for sensitive files. Only when `Delete:Enabled` is on. Every delete is audited. |
| **Browse Azure storage** (`BrowseAzureStorage`) | Azure add-on only. The **Azure storage** tab: every container and blob of the Azure storage account, including blobs outside the mapped roots. Needs **View** too. Viewing, downloading and deleting those blobs need the same permissions as files (above). Checked by the server on every storage command. |

Each storage add-on brings its own permission (the Azure add-on: **Browse
Azure storage**) and its tab shows only to roles that have it. With the base
package alone, no storage permission is listed and there is no storage tab.

Administrators have all permissions implicitly; other roles need them granted
on the app. Every check runs on the server (page command attribute, or an
in-code check for storage commands, + service), not only in the UI.

## Configuration

```json
"KenticoLabsFileExplorer": {
  "Enabled": true,
  "InstanceLocalFiles": true,
  "Roots": { "Remove": ["MappedPaths"], "Add": ["~/assets/media"] },
  "HiddenPaths": { "Add": ["App_Data/Private"], "Remove": ["*.key"] },
  "SensitivePaths": { "Add": ["^App_Data/Exports/"], "Remove": ["(^|/)web\\.config$"] },
  "DeleteDisabledPaths": { "Add": ["*.lic", "App_Data/Locked"], "Remove": ["*.pdb"] },
  "Delete": { "Enabled": true },
  "Download": { "MaxBytes": 104857600 },
  "Search": { "MaxResults": 200, "MaxDepth": 12, "MaxEntriesScanned": 50000, "TimeoutSeconds": 20, "MaxPatternLength": 128, "PageSize": 200, "MaxFolderEntries": 20000 },
  "Content": { "MaxTextBytes": 1048576, "MaxTextLines": 5000, "MaxImageBytes": 5242880 },
  "Audit": { "BatchInterval": "00:05:00", "MaxBatchSize": 100, "WriteToEventLog": false }
}
```

`Replace` replaces a whole list. Root tokens: `ContentRoot`, `WebRoot`,
`MappedPaths` (all registered paths), or a registered path. Hidden
entry without `/` = any file/folder name (`*`, `?`); with `/` = root-relative
path and below. Sensitive entries are .NET regular expressions (case-insensitive)
on the root-relative path with `/` separators; `Remove` takes the pattern text. Leave `Audit:BatchInterval` out for per-view events (the
default); the example turns batching on.

The section covers the base and every add-on. The lists, limits, `Delete` and
`Download` options apply to external storage items too. The Azure add-on has
no options of its own: its account comes from the Xperience `CMSAzure*`
settings (see [Azure storage](#azure-storage-add-on)).


### Nested roots and mounts

Some roots sit inside another root (the web root and most registered paths
inside the content root). The hidden, sensitive and delete-disabled lists match
the root-relative path **and** the path from every enclosing root, so
`App_Data/CMSTemp/x` is matched as `x` in the CMSTemp root and as
`App_Data/CMSTemp/x` from the content root. A root inside a hidden folder is not
offered at all. From the outer root, a mount shows as a link; contents,
download and delete at or below it are refused there (open it from its own root,
so its provider, such as blob storage, is used).

Limitation: on Windows, 8.3 short names (`PROGRA~1`) are rejected outright
rather than expanded, so a real folder named like that can't be opened.

### Hidden vs sensitive

- **Hidden** (`HiddenPaths`): never listed, never scanned, reported as not found.
- **Sensitive** (`SensitivePaths`): listed with attributes; contents need **View
  sensitive contents**, and only these views are audited. The attributes panel
  shows the matching pattern. Sensitive files don't open on selection: the
  **View sensitive contents** button opens them, so a stray click is not an
  audited view. Defaults (`FileExplorerDefaults.SensitivePaths`) cover
  `appsettings*.json`, `web.config`, `secrets.json`, `.env`, `.env.*`, `.pfx`,
  `.p12`, `.pem`, `.key`, `.snk`, `.pubxml(.user)`, `.publishsettings`. Some are
  hidden by default too; they stay sensitive if a host un-hides them. An invalid
  pattern (or a match timeout) counts as a match, so a typo never lets a file
  through unaudited.

### Content viewer

Opens when a viewable file is selected (tree or search result): a supported
kind and not sensitive. Sensitive files open from the **View sensitive
contents** button, which is disabled without that permission. It takes the search column
(search stays mounted, so its results survive), so the attributes panel keeps
its width. Selecting a folder or a non-viewable file closes it.

| Kind | Extensions | Shown as |
| --- | --- | --- |
| Text | `.json .cs .cshtml .razor .js .ts .css .xml .config .md .txt .log .csv .yml .yaml .html` | Text with line numbers; syntax highlighting where microlighter has a grammar (Razor, XML, `.config` use its HTML grammar; `.txt .log .csv` stay plain). |
| Image | `.png .jpg .jpeg .gif .svg .webp` | `<img>` with a `data:` URL. SVG is never inserted as markup, so its scripts never run. |
| Other | everything else | Metadata only. |

Reads go through `IFileExplorerService.ReadContent`: path guard (root,
hidden list, links), sensitive list (permission), then limits. Same for `System.IO` and
`CMS.IO` (blob) roots. Text is decoded as UTF-8 (UTF-8 / UTF-16 BOMs detected);
a NUL byte in the first 8 KB means binary (not shown). Text over
`MaxTextBytes` or `MaxTextLines` is truncated (the viewer says so); images over
`MaxImageBytes` are not previewed. Errors are fixed messages, never exception
text.

Highlighting uses the CSS Custom Highlight API: the file text is rendered by
React as one escaped text node and microlighter only adds highlight ranges.
Browsers without the API (and text over 300,000 chars) show plain text.

### Download

The **Download** button (files only, not links) runs the `PrepareDownload`
page command: View (and View sensitive contents for sensitive files), path
guard, hidden list, mount and size are checked, and a ticket is issued: the
user, file and permission result, protected with ASP.NET Core Data Protection
(encrypted and signed, expires after 60 s). The browser then gets
`/kentico-labs/file-explorer/download?t=<ticket>` from
`FileExplorerDownloadController` (`[Authorize]` with the admin application and
external schemes). It unprotects the ticket, refuses it when it expired, was
changed, or belongs to another user, re-runs every
check (permissions are taken from the ticket, captured from the admin page
context), audits, and streams the file as `application/octet-stream`
(`Content-Disposition: attachment`, `no-store`, `nosniff`, sandbox CSP), no
range requests. Files over `Download:MaxBytes` (default 100 MB, 1 KB–2 GB) are
refused; a file that grows past it while streaming is cut off. Errors are fixed
plain-text messages, never exception text. Works for `System.IO` and `CMS.IO`
(blob) roots.

Why a ticket instead of a direct controller check: `IUIPermissionEvaluator`
only evaluates in the current admin application (resolved for UI pages and
page commands), and the public API has no way to evaluate an application
permission from a plain controller (`RequiresAppPermissionAttribute` is
internal). The page command checks with the admin's own rules and the ticket
carries the result.

Download links are not one-time: the same user can reuse a link until it
expires; another user cannot. The lifetime is fixed at 60 s from issue (not
configurable). Permissions are captured when the link is issued: removing a
permission (for example View sensitive contents or a storage add-on's
permission) does not revoke a link issued before, which stays usable until it
expires. The file checks (hidden, sensitive list, mapped, size) run again on
every redeem. Nothing is stored, so any instance can
redeem a link when instances share the Data Protection key ring (the same
setup admin sign-in needs across instances). Without a shared key ring, a
link issued on one instance fails on another and the user retries.

### Delete

Single files only: no folders, no bulk. The **Delete** button opens a confirm
dialog; after a delete the parent folder is selected and reloaded. Off unless
`Delete:Enabled = true` (kill switch, default off: the package must never
write unless a host opts in). Checks, in order: switch, **Delete files**,
path guard (hidden = not found), mount, delete-disabled list, sensitive list
(needs **View sensitive contents** too), then the entry is re-read and must be
a file and not a link.

`DeleteDisabledPaths` uses the hidden-list syntax (name wildcards, or a
root-relative path with `/` or `\`, any case). Matching files can never be
deleted, by anyone. The attributes panel shows the matching entry. Defaults
(`FileExplorerDefaults.DeleteDisabledPaths`): `*.dll *.pdb *.exe *.so *.dylib
*.deps.json *.runtimeconfig.json *.staticwebassets.*.json appsettings*.json
web.config CIRepository`. An invalid entry (`..`, `:`, `|`, control chars,
empty segments, trailing dot/space, short-name shapes) or a match timeout blocks
**every** delete, and the panel shows the bad entry.

The defaults are a proposal; a host replaces them in appsettings:

```json
"KenticoLabsFileExplorer": { "DeleteDisabledPaths": { "Replace": ["*.dll", "*.pdb", "appsettings*.json", "App_Data/Locked"] } }
```

`Add` / `Remove` adjust the defaults instead.

Why a kill switch on top of the permission and the list: the package is
installed into hosts that may grant broad admin roles; delete is its only
write, so it stays off until the host opts in by config (for example on in
development and test environments, off in production). Turning it off needs no role change and works during an
incident.

Known race: the checks and the delete are separate file system calls, so a
file swapped for a link between them could be followed. It needs write
access to the folder, which already allows the same harm.

### External storage

Answers: are there items in external storage (Azure Blob Storage today) that
the tree can't show, because no registered path maps them any more, or
because code wrote them with the storage SDK directly (e.g. a dead-letter
container)? The base package has the view and its rules, but no storage of its
own: each installed storage add-on registers a provider, and each provider the
user may browse gets a tab labeled with its name (Azure add-on:
**Azure storage**, needs **Browse Azure storage**). No add-on, no tab.

Terms: a **container** is an Azure container (an S3 bucket, a share's
top-level folder), an **item** is a blob (object, file) in it, addressed by a
`/`-separated name.

Same layout as the Files tab: a tree (account → containers → folders → items;
folders load by scanning), the scan results (or the viewer) in middle,
attributes and actions on the right.

1. Lists every container in the account, flags containers no registered path
   uses ("Unused by mappings") and mapped containers that don't exist yet, and
   shows each registered path's container + item prefix.
2. Scans one container (or a prefix in it): totals of mapped and unmapped
   items (count, bytes), the next folder level grouped (unmapped / mapped count
   and size, drill down by clicking), and the unmapped items at this level.
   Mapped items are only counted: they are in the Files tab.
3. Unmapped items: attributes, **View contents**, **Download**, **Delete**.

Without a configured account (for example, local development) the tab says so
and no command touches storage.

#### Mapped or unmapped

The provider's add-on reports, for every `IStoragePathRegistry` registration,
the container and item name prefix CMS.IO uses for it (for Azure, see
[Azure storage](#azure-storage-add-on)). An item is classified by the longest
registered prefix covering its lower-cased name:

| Reason | Meaning |
| --- | --- |
| `mapped` | That prefix's container is this container and the name is one CMS.IO builds. In the Files tab. |
| `unusedContainer` | No registered path uses this container. |
| `noMapping` | The container is used, but no registered prefix covers the item. |
| `shadowed` | A registered prefix in this container covers it, but a longer registered path is served elsewhere (another container, local disk), so CMS.IO never reads it. |
| `notAddressable` | Under a mapped prefix, but CMS.IO can't build the name (upper case, `\`, empty, `.` or `..` segments). |

Limits: paths mapped with `StorageHelper.MapStoragePath` without an
`IStoragePathRegistry` registration are unknown, so their items count as
unmapped. Mapped means "registered", even when the host removed that root from
the tree with `Roots`.

#### Lists, limits, actions

- **Lists** (`HiddenPaths`, `SensitivePaths`, `DeleteDisabledPaths`) are
  matched against two paths, a match in either counts: the item name as a
  content-root-relative path (that is the path CMS.IO maps to it, so
  `App_Data/...`, `appsettings*.json` mean the same as in the tree), and
  `container/item name` (so an entry can name a container, e.g.
  `"^support-dead-letters/"` or `"support-messages/raw"`). `\` counts as a
  separator and empty segments are dropped. Hidden items are not listed, only
  counted ("N hidden"), and are reported as not found.
- **Scans** use the search limits (`Search:MaxEntriesScanned`,
  `Search:TimeoutSeconds`) per request, one provider page (≤ 5,000 items) at a
  time, and stop on a page boundary. A stopped scan returns the provider's
  continuation token; **Continue scan** resumes from it and adds to the
  totals. At most 1,000 containers, 1,000 folder groups and `Search:PageSize`
  items per level are returned (the rest are counted).
- **Actions** run only on unmapped items (a mapped item is refused: open it
  from the Files tab, where that root's rules apply). Same checks and order as
  files: View contents (sensitive needs **View sensitive contents**, audited),
  Download (ticket that carries the provider and container; the controller
  repeats every check; `Download:MaxBytes`), Delete (`Delete:Enabled`,
  **Delete files**, delete-disabled list, sensitive). Reads and deletes are
  conditional on the item version (Azure: ETag) read by the checks, so an item
  replaced in between is refused ("changed").
- **Addresses**: single-item commands refuse names over the length limits or
  with control characters, plus names the provider can't address exactly
  (Azure: see below). Such items are listed by scans but can't be opened here.
- **Fail closed**: if any registered path's full path or provider can't be
  resolved, its items may look unmapped, so deletes are refused until it
  resolves (view and download still apply the lists). The account overview
  lists unresolved paths and says item delete is off.
- **Permission**: every storage command checks View and the provider's own
  permission on the server; a provider the user can't browse is not listed
  and its commands are refused.
- Errors are fixed messages; storage exceptions are only logged.

### Azure storage (add-on)

Package `Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin` (see
[Installation](#installation)): provider id `azure`, tab **Azure storage**,
permission **Browse Azure storage** (`BrowseAzureStorage`).

Account: `Kentico.Xperience.AzureStorage`'s `AccountInfo.CurrentAccount` (the
Xperience settings `CMSAzureAccountName`, `CMSAzureSharedKey`,
`CMSAzureBlobEndPoint`), shared key credential. Without an account name and key
the tab says no account is configured. Hosts that use
`AddAzureStorageCredential` (token auth, no shared key) show the same message.

Mappings, from decompiling `Kentico.Xperience.AzureStorage` and
`Kentico.Xperience.Cloud` 31.11:

- `AddXperienceCloudStoragePathMapping` maps every `SharedPersistent`
  registration (cloud environments only) with
  `StorageHelper.MapStoragePath(path, AzureStorageProvider.Create(container))`.
  The container is `CloudStoragePathMappingOptions.ContainerName` (default
  `default`) or the per-path `ConfigureContainerForPath` override; it becomes the
  provider's `CustomRootPath`. `SharedTemp` paths get a local file system
  provider; `LocalOnly` paths are not mapped (the parent's provider applies).
- For a path, CMS.IO uses the provider of the longest mapped path. The Azure
  provider reads container `CustomRootPath` (lower case; without one:
  `CMSAzureRootContainer`, else `cmsroot` if it exists, else `cmsstorage`) and
  blob name `Directory.GetBlobPathFromPath(path)`: the path lower-cased, relative
  to the application root, `/` separators, trimmed of `/`. So
  `~/assets/media/a.png` is container `default`, blob `assets/media/a.png`.

The add-on takes each registration's full path from CMS.IO
(`PathRegistration.MappedPath`: `~/`, relative and absolute registrations
resolved against the application root; e.g. content item assets register the
relative path `assets\contentitems`), its container (from
`StorageHelper.GetStorageProvider`) and prefix (from `GetBlobPathFromPath`).

Azure specifics:

- Only current blobs are listed: no snapshots, versions or soft-deleted blobs.
- Single-blob commands refuse names with `\`, empty, `.` or `..` segments, or a
  leading/trailing `/` (the SDK builds a URI, which would collapse them into
  another blob, even in another container), and check that the SDK client
  addresses exactly the checked container and name.
- Delete never deletes snapshots: a blob with snapshots fails. With soft
  delete or versioning on the account, Azure keeps a recoverable copy.
- Read-only apart from that delete: no container is created (no
  `CreateIfNotExists`), only listing, `GetProperties`, `Exists` (to pick
  `cmsroot` / `cmsstorage`) and reads.


## Multiple instances

With several instances behind a load balancer (scale-out, SaaS autoscale), the
admin app browses the files of the instance that serves each request: that is
how Xperience works, and a library cannot pick the instance.

- Same on every instance: blob-mapped paths, shared storage (a file system
  provider with a `CustomRootPath`, such as a network share, or created with
  `StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true)`), the
  external storage view, and the deployed assemblies.
- Can differ per instance ("instance-local" roots): the content root, the web
  root, and mapped paths served by the local file system provider without a
  `CustomRootPath` or the shared flag. Mostly `App_Data/AzureTemp`, plus
  anything written locally after scale-out; `App_Data/AzureCache` converges.
- Azure App Service (SaaS and private cloud): every instance sees the same
  `%HOME%` share (`D:\home`, `/home` on Linux), so the content root, web root
  and local paths below it count as shared; `App_Data/AzureTemp` and
  `App_Data/AzureCache` included. Per-instance storage
  (`%SystemDrive%\local`, Linux container disk outside `/home`) does not.
  Detected from `WEBSITE_SITE_NAME` and `HOME`, on Windows and Linux. Counts
  unless `WEBSITES_ENABLE_APP_SERVICE_STORAGE` is `false` (a custom container
  without the share; Xperience needs a shared writable file system there).
  Windows Local Cache (`WEBSITE_LOCAL_CACHE_OPTION=Always`) gives each instance
  its own copy of the site, so nothing counts as shared then.

Shared or not comes from CMS.IO `IsSharedStorage` and `CustomRootPath`, not
`IsExternalStorage`: that one is false for every file system provider, UNC
shares included. A UNC mapping without a `CustomRootPath` needs
`isSharedStorage: true` to count as shared. Outside App Service, the content
root and web root count as instance-local, even when the application runs from
a network share; map a folder to shared storage for it to count as shared.

What the page shows (from the Xperience web farm, polled every 10 s while the
browser tab is visible):

- One active web farm server: nothing extra.
- More than one, with an instance-local root: a banner "You are viewing local
  files on web farm server X (1 of N)" and the server list. Labels only; roots
  are never hidden by count. On App Service no root is usually instance-local,
  so the banner does not show.
- When a request lands on another server, the page reloads the instance-local
  folders it had loaded and says it switched.
- Delete under an instance-local root says it deletes the file on this
  server only.

Active servers are the Xperience web farm servers with status healthy or
transitioning. A scaled-in server counts for a few minutes (Xperience marks a
server not responding after 3 minutes without a ping). Server names come from
`CMSWebFarmServerName` (or the machine / App Service instance).

When every root is shared (usual on App Service, SaaS included), nothing needs
configuring: sticky sessions do not matter, because every instance shows the
same files. With several servers active, the web farm banner shows only when
a root is instance-local.

When any root stays instance-local (on-premises farms, containers without
shared volumes, and on App Service: Local Cache on, the share turned off, or a
root outside `HOME`): recommended is session affinity for `/admin` (sticky
sessions), so an admin stays on one instance. Without affinity, hide the
instance-local roots in that environment:

```json
// appsettings.Production.json
"KenticoLabsFileExplorer": { "InstanceLocalFiles": false }
```

or in code, gated with the environment helpers:

```csharp
using Kentico.Xperience.Labs.FileExplorer.Configuration;

if (builder.Environment.IsProduction())
{
    builder.Services.Configure<FileExplorerOptions>(o => o.InstanceLocalFiles = false);
}
```

With `InstanceLocalFiles: false` the tree shows only shared roots, every
command refuses the hidden root ids, and the page says local files are hidden
by configuration. Typical setup: off in a scaled-out production environment
without affinity, on in single-instance test environments. Downloads work on
any instance that shares the Data Protection key ring (see
[Download](#download)).


## Audit

Viewing a sensitive file's contents, downloading any file and deleting any file
raise events; viewing regular files, tree browsing, details and search raise
none. Like `AfterExportStatsEvent` in Kentico Simple Stats: handlers implement
`IAsyncEventHandler<TEvent>` (`CMS.Base`), are registered with
`services.AddEventHandler<TEvent, THandler>()`, can't change or cancel the
view, and a handler exception is logged (never breaks the view). Each handler
runs even if an earlier one fails. Handlers get `CancellationToken.None`, so an
aborted request does not drop the audit.

| `Audit:BatchInterval` | Event | Data |
| --- | --- | --- |
| empty (default) | `FileContentViewedEvent` per view or download | `FileContentView`: `UserID`, `UserName`, `RootId`, `Path`, `ViewedUtc`, `Kind`, `BytesReturned`, `Truncated`, `Action` (`view` / `download`), `Sensitive`, `Container` |
| e.g. `"00:05:00"` | `FileContentViewsBatchedEvent` per user per interval (views only) | `FileContentViewBatch`: `UserID`, `UserName`, `Views`, `FlushReason` (`interval` / `size` / `shutdown` / `overflow`), `FirstViewUtc`, `LastViewUtc` |
| any | `FileDeletedEvent` per delete | `FileDeletion`: `UserID`, `UserName`, `RootId`, `Path`, `DeletedUtc`, `Size`, `Sensitive`, `Container` |

Downloads and deletes are never batched. For a download, `BytesReturned` is the
file size when it was opened (a client can abort the stream early). Refused
deletes and refused sensitive downloads are logged (warning) by the service.

External storage items: `RootId` is `storage-{provider id}` (Azure:
`storage-azure`), `Container` is the container and `Path` the item name as
stored (`Container` is null for tree files). The event log entry shows
`storage-azure:container/item-name`.

Batching: views are buffered in memory per user. A batch is raised when its
first view is one interval old (checked every interval / 4, 1–30 s), when the
user's buffer reaches `MaxBatchSize`, when more than 1,000 users have buffers
(all raised), and on app shutdown (hosted service `StopAsync`). Turning
batching off raises leftover buffers on the next tick. Trade-offs:

- A crash (or a killed process) loses buffered views.
- Each scaled-out instance batches its own views separately.
- Handlers see views up to one interval (+ tick) late.

Built-in handler `FileExplorerEventLogAuditHandler` (always registered, off by
default): with `Audit:WriteToEventLog = true` it writes one event log entry
(source `FileExplorer`, user set) per event: `VIEW_CONTENT`, `DOWNLOAD_FILE`,
`VIEW_CONTENT_BATCH` (first 200 views listed) as information, `DELETE_FILE` as
a warning.

