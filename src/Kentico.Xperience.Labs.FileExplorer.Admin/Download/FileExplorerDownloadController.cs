using Kentico.Membership;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;
using Kentico.Xperience.Labs.FileExplorer.FileSystem;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.Download;

/// <summary>
/// Streams one file for a ticket issued by the <c>PrepareDownload</c> page command. Only signed-in administration users
/// (admin cookie schemes) reach it; the ticket expires after <see cref="FileDownloadTickets.Lifetime"/> and must belong
/// to the signed-in user. Every check of the page command (path guard, hidden list, mounts, sensitive list with the permission
/// captured in the ticket, plain file, size) runs again here, and the download is audited before the first byte.
/// Needs the host to map controllers (<c>app.MapControllers()</c>).
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = $"{AdminIdentityConstants.APPLICATION_SCHEME},{AdminIdentityConstants.EXTERNAL_SCHEME}")]
[ApiExplorerSettings(IgnoreApi = true)]
[Route(ROUTE)]
public sealed class FileExplorerDownloadController(
    FileDownloadTickets tickets,
    IFileExplorerService fileExplorer,
    IExternalStorageService externalStorage,
    IAuthenticatedUserAccessor userAccessor,
    IOptionsMonitor<FileExplorerOptions> options) : ControllerBase
{
    /// <summary>
    /// Route without the path base. The client gets the full URL from the page command.
    /// </summary>
    public const string ROUTE = "kentico-labs/file-explorer/download";

    private readonly FileDownloadTickets tickets = tickets;
    private readonly IFileExplorerService fileExplorer = fileExplorer;
    private readonly IExternalStorageService externalStorage = externalStorage;
    private readonly IAuthenticatedUserAccessor userAccessor = userAccessor;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;

    [HttpGet]
    public async Task<IActionResult> Download([FromQuery(Name = "t")] string? token)
    {
        // No caching anywhere, no sniffing, nothing rendered: errors are fixed plain-text messages.
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";

        if (!options.CurrentValue.Enabled)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var user = await userAccessor.Get();
        var ticket = tickets.Redeem(token, user?.UserID ?? 0);
        if (user is null || ticket is null)
        {
            return Problem(FileExplorerError.DownloadExpired, StatusCodes.Status404NotFound);
        }

        var viewer = new FileExplorerUser(user.UserID, user.UserName ?? "", ticket.CanViewSensitive);
        // Storage item tickets are issued only by the storage download command, after its check of the provider's permission.
        var opened = ticket.Container is { } container
            ? await externalStorage.OpenDownload(ticket.StorageProviderId, container, ticket.Path, viewer, HttpContext.RequestAborted)
            : await fileExplorer.OpenDownload(ticket.RootId, ticket.Path, viewer);
        if (opened.Stream is not { } stream || opened.File is not { } file)
        {
            return Problem(opened.Error ?? FileExplorerError.From(PathErrorCode.NotFound), StatusCodes.Status404NotFound);
        }

        return File(new BoundedReadStream(stream, opened.MaxBytes), "application/octet-stream", file.Name, enableRangeProcessing: false);
    }

    private ContentResult Problem(FileExplorerError error, int status) =>
        new() { StatusCode = status, ContentType = "text/plain; charset=utf-8", Content = error.Message };
}
