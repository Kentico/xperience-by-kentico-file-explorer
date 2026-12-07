# Xperience by Kentico Labs: File Explorer

[![Kentico Labs](https://img.shields.io/badge/Kentico_Labs-grey?labelColor=orange&logo=data:image/svg+xml;base64,PHN2ZyBjbGFzcz0ic3ZnLWljb24iIHN0eWxlPSJ3aWR0aDogMWVtOyBoZWlnaHQ6IDFlbTt2ZXJ0aWNhbC1hbGlnbjogbWlkZGxlO2ZpbGw6IGN1cnJlbnRDb2xvcjtvdmVyZmxvdzogaGlkZGVuOyIgdmlld0JveD0iMCAwIDEwMjQgMTAyNCIgdmVyc2lvbj0iMS4xIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciPjxwYXRoIGQ9Ik05NTYuMjg4IDgwNC40OEw2NDAgMjc3LjQ0VjY0aDMyYzE3LjYgMCAzMi0xNC40IDMyLTMycy0xNC40LTMyLTMyLTMyaC0zMjBjLTE3LjYgMC0zMiAxNC40LTMyIDMyczE0LjQgMzIgMzIgMzJIMzg0djIxMy40NEw2Ny43MTIgODA0LjQ4Qy00LjczNiA5MjUuMTg0IDUxLjIgMTAyNCAxOTIgMTAyNGg2NDBjMTQwLjggMCAxOTYuNzM2LTk4Ljc1MiAxMjQuMjg4LTIxOS41MnpNMjQxLjAyNCA2NDBMNDQ4IDI5NS4wNFY2NGgxMjh2MjMxLjA0TDc4Mi45NzYgNjQwSDI0MS4wMjR6IiAgLz48L3N2Zz4=)](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support)
[![CI: Build and Test](https://github.com/Kentico/xperience-by-kentico-file-explorer/actions/workflows/ci.yml/badge.svg)](https://github.com/Kentico/xperience-by-kentico-file-explorer/actions/workflows/ci.yml)

| Package                                                 | NuGet                                                                                                                                                                                                                                                                   |
| ------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Kentico.Xperience.Labs.FileExplorer.Admin               | [![Kentico.Xperience.Labs.FileExplorer.Admin - NuGet Package](https://img.shields.io/nuget/v/Kentico.Xperience.Labs.FileExplorer.Admin.svg)](https://www.nuget.org/packages/Kentico.Xperience.Labs.FileExplorer.Admin)                                                   |
| Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin  | [![Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin - NuGet Package](https://img.shields.io/nuget/v/Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin.svg)](https://www.nuget.org/packages/Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin)          |

## Description

Xperience by Kentico admin app for browsing the server file system and Azure Blob Storage: view, download, and delete files with permissions and audit logging.

![File Explorer](./images/screenshots/admin-file-explorer.png)

Features:

- Searchable tree of the content root, web root and every registered storage path (local disk or Azure Blob through CMS.IO)
- File and folder attributes, folder size, loaded assembly versions
- Text (with syntax highlighting) and image viewer
- Download through short-lived, user-bound links
- Single-file delete, off by default
- External storage view through add-ons: Azure Blob containers and blobs no registered path maps (Azure storage add-on)
- Permissions per action (View, View sensitive contents, Delete files; Browse Azure storage with the add-on), checked on the server
- Audit events for sensitive views, downloads and deletes, with an optional event log handler

Azure storage tab (Azure storage add-on): containers and blobs, with blobs no registered path maps marked "unmapped".

![File Explorer Azure storage tab](./images/screenshots/admin-file-explorer-azure-storage.png)

Assemblies tab: Xperience and .NET versions, and the versions of loaded assemblies matching a name filter.

![File Explorer Assemblies tab](./images/screenshots/admin-file-explorer-assemblies.png)

Limitations:

- With several instances, download links work across instances only when they share the ASP.NET Core Data Protection key ring.
- On Windows, 8.3 short names (`PROGRA~1`) are rejected rather than expanded.
- The Azure storage view needs a shared key account (`CMSAzureAccountName`, `CMSAzureSharedKey`); token credentials are not supported.
- File Explorer uses an internal Xperience API for SaaS detection, which can change in a hotfix.

## Requirements

### Library Version Matrix

| Xperience Version | Library Version |
| ----------------- | --------------- |
| >= 31.11.0        | 1.0.0           |

### Dependencies

- [ASP.NET Core 10.0](https://dotnet.microsoft.com/en-us/download)
- [Xperience by Kentico](https://docs.kentico.com)

## Package Installation

Add the package to your application using the .NET CLI

```powershell
dotnet add package Kentico.Xperience.Labs.FileExplorer.Admin
```

Optional: for the Azure storage tab, add the Azure add-on at the same version as the base:

```powershell
dotnet add package Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin
```

| Package | Contents |
| --- | --- |
| `Kentico.Xperience.Labs.FileExplorer.Admin` | The admin app: files tree, viewer, download, delete, audit, and the external storage view (no storage of its own, no Azure dependencies) |
| `Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin` | Azure Blob Storage provider: **Azure storage** tab and **Browse Azure storage** permission; use the same version as the base |

## Quick Start

1. Install the package (and the Azure add-on, if wanted). Each registers itself; no setup code is needed.
2. Make sure the application maps controllers (`app.MapControllers()` or any `MapControllerRoute`), for downloads.
3. Open **Development > File Explorer (Labs)** in the administration. Administrators have every permission; grant other roles the application's permissions.
4. Optional: turn on delete and event log auditing in `appsettings.json`:

   ```json
   "KenticoLabsFileExplorer": {
     "Delete": { "Enabled": true },
     "Audit": { "WriteToEventLog": true }
   }
   ```

See the [Usage Guide](./docs/Usage-Guide.md#configuration) for every option.

## Full Instructions

View the [Usage Guide](./docs/Usage-Guide.md) for more detailed instructions.

## Contributing

To see the guidelines for Contributing to Kentico open source software, please see [Kentico's `CONTRIBUTING.md`](https://github.com/Kentico/.github/blob/main/CONTRIBUTING.md) for more information and follow the [Kentico's `CODE_OF_CONDUCT`](https://github.com/Kentico/.github/blob/main/CODE_OF_CONDUCT.md).

Instructions and technical details for contributing to **this** project can be found in [Contributing Setup](./docs/Contributing-Setup.md).

## License

Distributed under the MIT License. See [`LICENSE.md`](./LICENSE.md) for more information.

## Support

[![Kentico Labs](https://img.shields.io/badge/Kentico_Labs-grey?labelColor=orange&logo=data:image/svg+xml;base64,PHN2ZyBjbGFzcz0ic3ZnLWljb24iIHN0eWxlPSJ3aWR0aDogMWVtOyBoZWlnaHQ6IDFlbTt2ZXJ0aWNhbC1hbGlnbjogbWlkZGxlO2ZpbGw6IGN1cnJlbnRDb2xvcjtvdmVyZmxvdzogaGlkZGVuOyIgdmlld0JveD0iMCAwIDEwMjQgMTAyNCIgdmVyc2lvbj0iMS4xIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciPjxwYXRoIGQ9Ik05NTYuMjg4IDgwNC40OEw2NDAgMjc3LjQ0VjY0aDMyYzE3LjYgMCAzMi0xNC40IDMyLTMycy0xNC40LTMyLTMyLTMyaC0zMjBjLTE3LjYgMC0zMiAxNC40LTMyIDMyczE0LjQgMzIgMzIgMzJIMzg0djIxMy40NEw2Ny43MTIgODA0LjQ4Qy00LjczNiA5MjUuMTg0IDUxLjIgMTAyNCAxOTIgMTAyNGg2NDBjMTQwLjggMCAxOTYuNzM2LTk4Ljc1MiAxMjQuMjg4LTIxOS41MnpNMjQxLjAyNCA2NDBMNDQ4IDI5NS4wNFY2NGgxMjh2MjMxLjA0TDc4Mi45NzYgNjQwSDI0MS4wMjR6IiAgLz48L3N2Zz4=)](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support)

This project has **Kentico Labs limited support**.

See [`SUPPORT.md`](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support) for more information.

For any security issues see [`SECURITY.md`](https://github.com/Kentico/.github/blob/main/SECURITY.md).
