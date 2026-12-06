#if !SEPARATED_ADMIN

using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using CMS.DataEngine;
using CMS.IO;
using CMS.Membership;

using Kentico.Membership;
using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.AzureStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.UIPages;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using AzureDirectory = Kentico.Xperience.AzureStorage.Directory;
using AzureStorageProvider = Kentico.Xperience.AzureStorage.AzureStorageProvider;

namespace DancingGoat;

/// <summary>
/// E2E support endpoints for File Explorer (Labs) under <c>/testing/e2e/file-explorer</c>, used by <c>tests/e2e/admin/file-explorer.spec.ts</c> and
/// <c>file-explorer-storage.spec.ts</c>.
/// Mapped only when <c>Testing:E2E:Enabled</c> is true, which is allowed in the Development and CI environments only.
/// </summary>
public static class FileExplorerE2ETesting
{
    private const string ENABLED_KEY = "Testing:E2E:Enabled";
    private const string CI_ENVIRONMENT = "CI";


    /// <summary>
    /// Registers the E2E support services when enabled.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    public static void AddDancingGoatFileExplorerE2E(this WebApplicationBuilder builder)
    {
        if (IsEnabled(builder.Configuration, builder.Environment))
        {
            builder.Services.AddScoped<FileExplorerE2EService>();

            if (FileExplorerE2EAzureStorage.IsConfigured(builder.Configuration))
            {
                builder.Services.AddScoped<FileExplorerE2EAzureStorage>();
                // Mapped to an Azurite container in MapDancingGoatFileExplorerE2E (after Xperience initialization)
                builder.Services.AddStoragePathRegistration(FileExplorerE2EAzureStorage.REGISTERED_PATH, PathType.SharedPersistent);
            }
        }
    }


    /// <summary>
    /// Maps the E2E support endpoints when enabled.
    /// </summary>
    /// <param name="app">The web application.</param>
    public static void MapDancingGoatFileExplorerE2E(this WebApplication app)
    {
        if (!IsEnabled(app.Configuration, app.Environment))
        {
            return;
        }

        var group = app.MapGroup("/testing/e2e/file-explorer").ExcludeFromDescription();

        group.MapPost("/temp-file", Results<Ok<FileExplorerE2ETempFile>, BadRequest<string>> (FileExplorerE2ETempFileRequest request, FileExplorerE2EService service) =>
        {
            var file = service.CreateTempFile(request.Name);
            return file is null ? TypedResults.BadRequest(FileExplorerE2EService.NAME_ERROR) : TypedResults.Ok(file);
        });

        group.MapGet("/temp-file", (string name, FileExplorerE2EService service) => TypedResults.Ok(service.TempFileExists(name)));

        group.MapDelete("/temp-file", Results<Ok<bool>, BadRequest<string>> (string name, FileExplorerE2EService service) =>
        {
            bool? existed = service.DeleteTempFile(name);
            return existed is null ? TypedResults.BadRequest(FileExplorerE2EService.NAME_ERROR) : TypedResults.Ok(existed.Value);
        });

        group.MapPost("/viewer-user", async Task<Results<Ok<FileExplorerE2EUser>, BadRequest<string>>> (FileExplorerE2EService service, CancellationToken cancellationToken) =>
        {
            var (user, error) = await service.EnsureViewerUser(cancellationToken);
            return user is null ? TypedResults.BadRequest(error) : TypedResults.Ok(user);
        });

        group.MapPost("/azure-viewer-user", async Task<Results<Ok<FileExplorerE2EUser>, BadRequest<string>>> (FileExplorerE2EService service, CancellationToken cancellationToken) =>
        {
            var (user, error) = await service.EnsureAzureViewerUser(cancellationToken);
            return user is null ? TypedResults.BadRequest(error) : TypedResults.Ok(user);
        });

        if (!FileExplorerE2EAzureStorage.IsConfigured(app.Configuration))
        {
            return;
        }

        FileExplorerE2EAzureStorage.MapStoragePath();

        group.MapPost("/azure-items", async Task<Results<Ok<FileExplorerE2EAzureItems>, BadRequest<string>>> (FileExplorerE2EAzureItemsRequest request, FileExplorerE2EAzureStorage storage, CancellationToken cancellationToken) =>
        {
            var items = await storage.CreateItems(request.Run, cancellationToken);
            return items is null ? TypedResults.BadRequest(FileExplorerE2EAzureStorage.RUN_ERROR) : TypedResults.Ok(items);
        });

        group.MapGet("/azure-item", async (string name, FileExplorerE2EAzureStorage storage, CancellationToken cancellationToken) =>
            TypedResults.Ok(await storage.ItemExists(name, cancellationToken)));

        group.MapDelete("/azure-items", async Task<Results<Ok<int>, BadRequest<string>>> (string run, FileExplorerE2EAzureStorage storage, CancellationToken cancellationToken) =>
        {
            int? deleted = await storage.DeleteItems(run, cancellationToken);
            return deleted is null ? TypedResults.BadRequest(FileExplorerE2EAzureStorage.RUN_ERROR) : TypedResults.Ok(deleted.Value);
        });
    }


    /// <exception cref="InvalidOperationException"><c>Testing:E2E:Enabled</c> is true outside Development and CI.</exception>
    private static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(ENABLED_KEY))
        {
            return false;
        }

        if (environment.IsDevelopment() || environment.IsEnvironment(CI_ENVIRONMENT))
        {
            return true;
        }

        throw new InvalidOperationException(
            $"{ENABLED_KEY} is true in the '{environment.EnvironmentName}' environment. E2E testing endpoints are only allowed in Development and {CI_ENVIRONMENT}.");
    }
}


public record FileExplorerE2ETempFileRequest(string Name);

public record FileExplorerE2ETempFile(string RootId, string Path);

public record FileExplorerE2EUser(string UserName, string Password);


/// <summary>
/// Temp files in a registered storage path (written and removed through CMS.IO, so the mapped provider is used) and limited
/// administration users: View only, and View + Browse Azure storage.
/// </summary>
public partial class FileExplorerE2EService(
    IWebHostEnvironment environment,
    AdminUserManager userManager,
    IInfoProvider<UserInfo> userProvider,
    IInfoProvider<RoleInfo> roleProvider,
    IInfoProvider<UserRoleInfo> userRoleProvider,
    IInfoProvider<ApplicationPermissionInfo> permissionProvider)
{
    /// <summary>
    /// Registered storage path the temp files go to (LocalOnly, registered by Xperience in every environment).
    /// </summary>
    public const string REGISTERED_PATH = "~/App_Data/CMSTemp";
    public const string FOLDER = "e2e-file-explorer";
    public const string VIEWER_ROLE = "E2EFileExplorerViewer";
    public const string VIEWER_USER = "e2e-file-explorer-viewer";
    public const string VIEWER_PASSWORD = "E2e-File-Explorer-1!";
    public const string AZURE_VIEWER_ROLE = "E2EFileExplorerAzureViewer";
    public const string AZURE_VIEWER_USER = "e2e-file-explorer-azure-viewer";
    public const string NAME_ERROR = "Name must match e2e-[A-Za-z0-9._-]+.";


    public FileExplorerE2ETempFile CreateTempFile(string name)
    {
        if (!IsTempName(name))
        {
            return null;
        }

        string path = System.IO.Path.Combine(Folder(), name);
        CMS.IO.DirectoryHelper.EnsureDiskPath(path, environment.ContentRootPath);
        CMS.IO.File.WriteAllText(path, $"File Explorer E2E temp file {DateTime.UtcNow:O}");

        return new FileExplorerE2ETempFile(FileExplorerRootProvider.ToRootId(REGISTERED_PATH), $"{FOLDER}/{name}");
    }


    /// <returns>Whether the file existed, or null for an invalid name.</returns>
    public bool? DeleteTempFile(string name)
    {
        if (!IsTempName(name))
        {
            return null;
        }

        string path = System.IO.Path.Combine(Folder(), name);
        bool existed = CMS.IO.File.Exists(path);
        if (existed)
        {
            CMS.IO.File.Delete(path);
        }

        return existed;
    }


    public bool TempFileExists(string name) => IsTempName(name) && CMS.IO.File.Exists(System.IO.Path.Combine(Folder(), name));


    /// <summary>
    /// Creates (or resets) the viewer user and its role: File Explorer View only, no Delete files, no View sensitive contents.
    /// </summary>
    public Task<(FileExplorerE2EUser User, string Error)> EnsureViewerUser(CancellationToken cancellationToken) =>
        EnsureUser(VIEWER_ROLE, "E2E File Explorer viewer", VIEWER_USER, [SystemPermissions.VIEW], cancellationToken);


    /// <summary>
    /// Creates (or resets) the Azure viewer user and its role: File Explorer View and Browse Azure storage only (no Delete files,
    /// no View sensitive contents).
    /// </summary>
    public Task<(FileExplorerE2EUser User, string Error)> EnsureAzureViewerUser(CancellationToken cancellationToken) =>
        EnsureUser(AZURE_VIEWER_ROLE, "E2E File Explorer Azure viewer", AZURE_VIEWER_USER,
            [SystemPermissions.VIEW, AzureStoragePermissions.BROWSE_AZURE_STORAGE], cancellationToken);


    /// <summary>
    /// Creates (or resets) a user in its own role that has exactly <paramref name="permissionNames"/> of the File Explorer application.
    /// </summary>
    private async Task<(FileExplorerE2EUser User, string Error)> EnsureUser(string roleName, string roleDisplayName, string userName,
        string[] permissionNames, CancellationToken cancellationToken)
    {
        string email = userName + "@localhost.test";
        var role = (await roleProvider.Get().WhereEquals(nameof(RoleInfo.RoleName), roleName).TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (role is null)
        {
            role = new RoleInfo { RoleName = roleName, RoleDisplayName = roleDisplayName, RoleDescription = $"E2E only: File Explorer {string.Join(", ", permissionNames)}." };
            roleProvider.Set(role);
        }

        var permissions = (await permissionProvider.Get().WhereEquals(nameof(ApplicationPermissionInfo.RoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
        foreach (var extra in permissions.Where(p => p.ApplicationName != FileExplorerApplicationPage.IDENTIFIER || !permissionNames.Contains(p.PermissionName)))
        {
            permissionProvider.Delete(extra);
        }

        foreach (string permissionName in permissionNames.Where(n =>
            !permissions.Any(p => p.ApplicationName == FileExplorerApplicationPage.IDENTIFIER && p.PermissionName == n)))
        {
            permissionProvider.Set(new ApplicationPermissionInfo
            {
                RoleID = role.RoleID,
                ApplicationName = FileExplorerApplicationPage.IDENTIFIER,
                PermissionName = permissionName,
            });
        }

        // Look up by name or email through the info provider: AdminUserManager.FindByNameAsync misses users it would still
        // clash with on create (email is unique).
        var existing = (await userProvider.Get()
            .Where(w => w.WhereEquals(nameof(UserInfo.UserName), userName).Or().WhereEquals(nameof(UserInfo.Email), email))
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        var user = existing is null ? null : await userManager.FindByIdAsync(existing.UserID.ToString());
        if (existing is not null && user is null)
        {
            return (null, $"User {existing.UserName} exists but AdminUserManager can't load it.");
        }

        if (user is null)
        {
            var created = await userManager.CreateAsync(new AdminApplicationUser
            {
                UserName = userName,
                Email = email,
                UserEnabled = true,
                UserAdministrationAccess = true,
            }, VIEWER_PASSWORD);
            if (!created.Succeeded)
            {
                return (null, string.Join(" ", created.Errors.Select(e => e.Description)));
            }

            user = await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                return (null, "Created the viewer user but can't load it.");
            }
        }

        // Always set the password through a reset: a user from CreateAsync alone could not sign in (fresh database).
        string token = await userManager.GeneratePasswordResetTokenAsync(user);
        var reset = await userManager.ResetPasswordAsync(user, token, VIEWER_PASSWORD);
        if (!reset.Succeeded)
        {
            return (null, string.Join(" ", reset.Errors.Select(e => e.Description)));
        }

        // Through AdminUserManager: UserInfoProvider.Set refuses edits of admin users from the (public) request context.
        user = await userManager.FindByIdAsync(user.UserID.ToString());
        if (user is null)
        {
            return (null, "Can't reload the viewer user.");
        }

        if (!user.UserEnabled || !user.UserAdministrationAccess || user.UserIsPendingRegistration)
        {
            user.UserEnabled = true;
            user.UserAdministrationAccess = true;
            user.UserIsPendingRegistration = false;
            var updated = await userManager.UpdateAsync(user);
            if (!updated.Succeeded)
            {
                return (null, string.Join(" ", updated.Errors.Select(e => e.Description)));
            }
        }

        bool inRole = (await userRoleProvider.Get()
            .WhereEquals(nameof(UserRoleInfo.UserID), user.UserID)
            .WhereEquals(nameof(UserRoleInfo.RoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Any();
        if (!inRole)
        {
            userRoleProvider.Set(new UserRoleInfo { UserID = user.UserID, RoleID = role.RoleID });
        }

        return (new FileExplorerE2EUser(user.UserName, VIEWER_PASSWORD), null);
    }


    private string Folder() => System.IO.Path.Combine(environment.ContentRootPath, "App_Data", "CMSTemp", FOLDER);


    private static bool IsTempName(string name) => name is not null && TempName().IsMatch(name);


    [GeneratedRegex("^e2e-[A-Za-z0-9._-]{1,80}$")]
    private static partial Regex TempName();
}



public record FileExplorerE2EAzureItemsRequest(string Run);

/// <param name="Container">Container of every item (used by <see cref="FileExplorerE2EAzureStorage.REGISTERED_PATH"/>).</param>
/// <param name="Folder">Unmapped folder prefix of the run (<c>{run}/</c>).</param>
/// <param name="Mapped">Under the registered path's prefix: counted as mapped, not listed.</param>
/// <param name="MappedRootId">Files tab root of <see cref="FileExplorerE2EAzureStorage.REGISTERED_PATH"/>.</param>
/// <param name="MappedRootPath">Path of <paramref name="Mapped"/> in that root.</param>
/// <param name="Text">Unmapped text item in a subfolder.</param>
/// <param name="Sensitive">Unmapped sensitive item (appsettings*.json; also delete-disabled).</param>
/// <param name="DeleteDisabled">Unmapped delete-disabled item (*.dll).</param>
/// <param name="Deletable">Unmapped text item that can be deleted.</param>
public record FileExplorerE2EAzureItems(string ProviderId, string Container, string MappedPrefix, string Folder, string Mapped,
    string MappedRootId, string MappedRootPath, string Text,
    string Sensitive, string DeleteDisabled, string Deletable);


/// <summary>
/// Azure storage tab test data in the Azurite container <see cref="CONTAINER"/>, written with the Azure SDK through the add-on's client
/// factory (so the <c>CMSAzure*</c> settings it reads are proven too). Active only when <c>CMSAzureAccountName</c> is set (Development
/// and CI settings point it at Azurite). <see cref="REGISTERED_PATH"/> is a storage path registered and mapped to <see cref="CONTAINER"/>
/// for these tests, so the container holds both mapped and unmapped items.
/// </summary>
public sealed partial class FileExplorerE2EAzureStorage(IAzureStorageClientFactory clientFactory, IWebHostEnvironment environment)
{
    public const string REGISTERED_PATH = "~/App_Data/FileExplorerE2EAzure";
    public const string CONTAINER = "e2e-file-explorer";
    public const string RUN_ERROR = "Run must match e2e-[a-z0-9-]+.";

    private const string ACCOUNT_SETTING = "CMSAzureAccountName";


    public static bool IsConfigured(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration[ACCOUNT_SETTING]);


    /// <summary>
    /// Maps <see cref="REGISTERED_PATH"/> to the Azure storage provider with <see cref="CONTAINER"/> as its container (CMS.IO
    /// <c>CustomRootPath</c>). Call after Xperience initialization.
    /// </summary>
    public static void MapStoragePath()
    {
        var provider = AzureStorageProvider.Create(CONTAINER, publicExternalFolderObject: false);
        StorageHelper.MapStoragePath(REGISTERED_PATH, provider);
    }


    public async Task<FileExplorerE2EAzureItems> CreateItems(string run, CancellationToken cancellationToken)
    {
        if (!IsRun(run))
        {
            return null;
        }

        var container = Container();
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        string mappedPrefix = MappedPrefix();
        var items = new FileExplorerE2EAzureItems(
            AzureBlobStorageProvider.PROVIDER_ID,
            CONTAINER,
            mappedPrefix,
            $"{run}/",
            $"{mappedPrefix}/{run}/mapped.txt",
            FileExplorerRootProvider.ToRootId(REGISTERED_PATH),
            $"{run}/mapped.txt",
            $"{run}/notes/readme.txt",
            $"{run}/notes/appsettings.e2e.json",
            $"{run}/bin/library.dll",
            $"{run}/delete-me.txt");

        string stamp = DateTime.UtcNow.ToString("O");
        foreach (var (name, content) in new[]
        {
            (items.Mapped, $"File Explorer E2E mapped item {stamp}"),
            (items.Text, $"File Explorer E2E unmapped item\nline 2\n{stamp}"),
            (items.Sensitive, $"{{ \"E2E\": \"sensitive {stamp}\" }}"),
            (items.DeleteDisabled, $"not a real assembly {stamp}"),
            (items.Deletable, $"File Explorer E2E deletable item {stamp}"),
        })
        {
            await container.GetBlobClient(name).UploadAsync(BinaryData.FromString(content), overwrite: true, cancellationToken);
        }

        return items;
    }


    public async Task<bool> ItemExists(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(name) || !(name.StartsWith("e2e-", StringComparison.Ordinal) || name.StartsWith(MappedPrefix() + "/e2e-", StringComparison.Ordinal)))
        {
            return false;
        }

        return (await Container().GetBlobClient(name).ExistsAsync(cancellationToken)).Value;
    }


    /// <returns>The number of items deleted, or null for an invalid run.</returns>
    public async Task<int?> DeleteItems(string run, CancellationToken cancellationToken)
    {
        if (!IsRun(run))
        {
            return null;
        }

        var container = Container();
        if (!(await container.ExistsAsync(cancellationToken)).Value)
        {
            return 0;
        }

        int deleted = 0;
        foreach (string prefix in new[] { $"{run}/", $"{MappedPrefix()}/{run}/" })
        {
            await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
            {
                if ((await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken)).Value)
                {
                    deleted++;
                }
            }
        }

        return deleted;
    }


    /// <summary>
    /// Blob prefix CMS.IO uses for <see cref="REGISTERED_PATH"/> (the same call the add-on's mapping provider makes).
    /// </summary>
    private string MappedPrefix() =>
        AzureDirectory.GetBlobPathFromPath(System.IO.Path.Combine(environment.ContentRootPath, "App_Data", "FileExplorerE2EAzure"), false);


    private BlobContainerClient Container() =>
        (clientFactory.GetClient() ?? throw new InvalidOperationException("No Azure storage account is configured.")).GetBlobContainerClient(CONTAINER);


    private static bool IsRun(string run) => run is not null && Run().IsMatch(run);


    [GeneratedRegex("^e2e-[a-z0-9-]{1,60}$")]
    private static partial Regex Run();
}

#endif
