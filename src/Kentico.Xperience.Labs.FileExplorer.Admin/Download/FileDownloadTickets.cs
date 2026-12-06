using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.DataProtection;

namespace Kentico.Xperience.Labs.FileExplorer.Download;

/// <summary>
/// A download the page command allowed: who, which file, and whether the user had View sensitive contents at that moment.
/// </summary>
/// <param name="UserID">User the ticket was issued to; only that user can redeem it.</param>
/// <param name="UserName">User name of <paramref name="UserID"/>, for the audit event.</param>
/// <param name="RootId">Root of a Files tab file.</param>
/// <param name="Path">Root-relative path of a Files tab file, or the external storage item name.</param>
/// <param name="CanViewSensitive">Whether the user had View sensitive contents when the ticket was issued.</param>
/// <param name="IssuedUtc">When the ticket was issued (UTC); it expires <see cref="FileDownloadTickets.Lifetime"/> later.</param>
/// <param name="Container">Set for an external storage item (<paramref name="Path"/> is then the item name); null for a Files tab file.</param>
/// <param name="StorageProviderId">External storage provider of the item (with <paramref name="Container"/>); null for a Files tab file.</param>
public sealed record FileDownloadTicket(int UserID, string UserName, string RootId, string Path, bool CanViewSensitive, DateTime IssuedUtc,
    string? Container = null, string? StorageProviderId = null);

/// <summary>
/// Short-lived download tickets. Page commands return JSON, so a download is two steps: the <c>PrepareDownload</c>
/// page command checks the permissions (the admin permission API only works inside page commands) and issues a ticket;
/// <see cref="FileExplorerDownloadController"/> redeems it for the same signed-in user and streams the file.
/// The ticket is the ticket data protected with ASP.NET Core Data Protection (time-limited), so any instance that shares
/// the data protection key ring (already needed for admin sign-in across instances) can redeem it. Nothing is stored:
/// the same user can reuse a ticket until it expires.
/// </summary>
public sealed class FileDownloadTickets
{
    /// <summary>
    /// Data protection purpose; tokens protected for another purpose do not unprotect here.
    /// </summary>
    public const string PURPOSE = "Kentico.Xperience.Labs.FileExplorer.Download";

    /// <summary>
    /// Longer tokens are refused without unprotecting them.
    /// </summary>
    public const int MAX_TOKEN_LENGTH = 16_384;

    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private readonly ITimeLimitedDataProtector protector;
    private readonly TimeProvider time;

    public FileDownloadTickets(IDataProtectionProvider dataProtection, TimeProvider time)
    {
        protector = dataProtection.CreateProtector(PURPOSE).ToTimeLimitedDataProtector();
        this.time = time;
    }

    /// <summary>
    /// A new ticket token (protected payload, base64url).
    /// </summary>
    public string Issue(int userId, string userName, string rootId, string path, bool canViewSensitive, string? container = null,
        string? storageProviderId = null)
    {
        var now = time.GetUtcNow();
        var payload = new DownloadTicketPayload(userId, userName, rootId, path, canViewSensitive, container, storageProviderId,
            now.ToUnixTimeMilliseconds());
        return protector.Protect(JsonSerializer.Serialize(payload, DownloadTicketPayloadContext.Default.DownloadTicketPayload), now + Lifetime);
    }

    /// <summary>
    /// The ticket when the token unprotects (same key ring and purpose, not tampered), has not expired and belongs to
    /// <paramref name="userId"/>; otherwise null.
    /// </summary>
    public FileDownloadTicket? Redeem(string? token, int userId)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MAX_TOKEN_LENGTH || userId <= 0)
        {
            return null;
        }

        DownloadTicketPayload? payload;
        DateTimeOffset expiration;
        try
        {
            payload = JsonSerializer.Deserialize(protector.Unprotect(token, out expiration), DownloadTicketPayloadContext.Default.DownloadTicketPayload);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }

        // The protector checks expiry with the system clock; this check uses the injected clock.
        if (payload is null || payload.UserID != userId || expiration <= time.GetUtcNow()
            || payload.RootId is null || payload.Path is null)
        {
            return null;
        }

        return new FileDownloadTicket(payload.UserID, payload.UserName ?? "", payload.RootId, payload.Path, payload.CanViewSensitive,
            DateTimeOffset.FromUnixTimeMilliseconds(payload.IssuedUnixMs).UtcDateTime, payload.Container, payload.StorageProviderId);
    }

}

/// <summary>
/// Ticket data inside the protected token (short names keep the URL short).
/// </summary>
internal sealed record DownloadTicketPayload(
    [property: JsonPropertyName("u")] int UserID,
    [property: JsonPropertyName("n")] string? UserName,
    [property: JsonPropertyName("r")] string? RootId,
    [property: JsonPropertyName("p")] string? Path,
    [property: JsonPropertyName("s")] bool CanViewSensitive,
    [property: JsonPropertyName("c")] string? Container,
    [property: JsonPropertyName("x")] string? StorageProviderId,
    [property: JsonPropertyName("i")] long IssuedUnixMs);

[JsonSerializable(typeof(DownloadTicketPayload))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class DownloadTicketPayloadContext : JsonSerializerContext;

/// <summary>
/// Read-only stream wrapper that throws once more than <c>maxBytes</c> are read, so a file that grew after the size check
/// is cut off (the response is aborted, not completed with a partial file).
/// </summary>
public sealed class BoundedReadStream(Stream inner, long maxBytes) : Stream
{
    private readonly Stream inner = inner;
    private readonly long maxBytes = maxBytes;
    private long read;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => read; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Count(await inner.ReadAsync(buffer, cancellationToken));

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Count(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken));

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync();
        await base.DisposeAsync();
    }

    private int Count(int n)
    {
        read += n;
        if (read > maxBytes)
        {
            throw new IOException("The file is larger than the download limit.");
        }

        return n;
    }
}
