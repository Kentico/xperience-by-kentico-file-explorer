#if !SEPARATED_ADMIN

using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using CMS.DataEngine;
using CMS.Membership;

using Kentico.Membership;
using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;
using Kentico.Xperience.Labs.FileExplorer.UIPages;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DancingGoat;

/// <summary>
/// E2E support endpoints for File Explorer (Labs) under <c>/testing/e2e/file-explorer</c>, used by <c>tests/e2e/admin/file-explorer.spec.ts</c>.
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
/// Temp files in a registered storage path (written and removed through CMS.IO, so the mapped provider is used) and an
/// administration user whose role has only the File Explorer View permission.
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
    public const string NAME_ERROR = "Name must match e2e-[A-Za-z0-9._-]+.";

    private const string VIEWER_EMAIL = VIEWER_USER + "@localhost.test";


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
    public async Task<(FileExplorerE2EUser User, string Error)> EnsureViewerUser(CancellationToken cancellationToken)
    {
        var role = (await roleProvider.Get().WhereEquals(nameof(RoleInfo.RoleName), VIEWER_ROLE).TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (role is null)
        {
            role = new RoleInfo { RoleName = VIEWER_ROLE, RoleDisplayName = "E2E File Explorer viewer", RoleDescription = "E2E only: File Explorer View." };
            roleProvider.Set(role);
        }

        var permissions = (await permissionProvider.Get().WhereEquals(nameof(ApplicationPermissionInfo.RoleID), role.RoleID)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
        foreach (var extra in permissions.Where(p => p.ApplicationName != FileExplorerApplicationPage.IDENTIFIER || p.PermissionName != SystemPermissions.VIEW))
        {
            permissionProvider.Delete(extra);
        }

        if (!permissions.Any(p => p.ApplicationName == FileExplorerApplicationPage.IDENTIFIER && p.PermissionName == SystemPermissions.VIEW))
        {
            permissionProvider.Set(new ApplicationPermissionInfo
            {
                RoleID = role.RoleID,
                ApplicationName = FileExplorerApplicationPage.IDENTIFIER,
                PermissionName = SystemPermissions.VIEW,
            });
        }

        // Look up by name or email through the info provider: AdminUserManager.FindByNameAsync misses users it would still
        // clash with on create (email is unique).
        var existing = (await userProvider.Get()
            .Where(w => w.WhereEquals(nameof(UserInfo.UserName), VIEWER_USER).Or().WhereEquals(nameof(UserInfo.Email), VIEWER_EMAIL))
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
                UserName = VIEWER_USER,
                Email = VIEWER_EMAIL,
                UserEnabled = true,
                UserAdministrationAccess = true,
            }, VIEWER_PASSWORD);
            if (!created.Succeeded)
            {
                return (null, string.Join(" ", created.Errors.Select(e => e.Description)));
            }

            user = await userManager.FindByEmailAsync(VIEWER_EMAIL);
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

#endif
