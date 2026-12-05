using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Kentico.Xperience.Labs.FileExplorer.Download;

/// <summary>
/// A download the page command allowed: who, which file, and whether the user had View sensitive contents at that moment.
/// </summary>
/// <param name="UserID">User the ticket was issued to; only that user can redeem it.</param>
/// <param name="UserName">User name of <paramref name="UserID"/>, for the audit event.</param>
/// <param name="RootId">Root of a Files tab file.</param>
/// <param name="Path">Root-relative path of a Files tab file, or the blob name.</param>
/// <param name="CanViewSensitive">Whether the user had View sensitive contents when the ticket was issued.</param>
/// <param name="ExpiresUtc">When the ticket expires (UTC).</param>
/// <param name="Container">Set for a storage account blob (<paramref name="Path"/> is then the blob name); null for a Files tab file.</param>
public sealed record FileDownloadTicket(int UserID, string UserName, string RootId, string Path, bool CanViewSensitive, DateTime ExpiresUtc, string? Container = null);

/// <summary>
/// One-time, short-lived download tickets. Page commands return JSON, so a download is two steps: the <c>PrepareDownload</c>
/// page command checks the permissions (the admin permission API only works inside page commands) and issues a ticket;
/// <see cref="FileExplorerDownloadController"/> redeems it once, for the same signed-in user, and streams the file.
/// In memory, per instance (scaled-out instances need sticky sessions, which the admin uses anyway).
/// </summary>
public sealed class FileDownloadTickets(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Outstanding tickets per instance. New tickets are refused above it until old ones expire.
    /// </summary>
    public const int MAX_OUTSTANDING = 10_000;

    /// <summary>
    /// Outstanding tickets per user, so one user can't use up <see cref="MAX_OUTSTANDING"/> for everyone.
    /// </summary>
    public const int MAX_OUTSTANDING_PER_USER = 20;

    private readonly ConcurrentDictionary<string, FileDownloadTicket> tickets = new(StringComparer.Ordinal);
    private readonly TimeProvider time = time;

    /// <summary>
    /// A new ticket token (256 random bits, base64url), or null when too many are outstanding (for this user or in all).
    /// </summary>
    public string? Issue(int userId, string userName, string rootId, string path, bool canViewSensitive, string? container = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        PurgeExpired(now);
        if (tickets.Count >= MAX_OUTSTANDING || tickets.Values.Count(t => t.UserID == userId) >= MAX_OUTSTANDING_PER_USER)
        {
            return null;
        }

        string token = Base64Url(RandomNumberGenerator.GetBytes(32));
        tickets[token] = new FileDownloadTicket(userId, userName, rootId, path, canViewSensitive, now + Lifetime, container);
        return token;
    }

    /// <summary>
    /// Removes and returns the ticket when it exists, has not expired and belongs to <paramref name="userId"/>.
    /// A ticket is gone after the first redeem attempt, even a failed one.
    /// </summary>
    public FileDownloadTicket? Redeem(string? token, int userId)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 128 || !tickets.TryRemove(token, out var ticket))
        {
            return null;
        }

        return ticket.UserID == userId && userId > 0 && ticket.ExpiresUtc > time.GetUtcNow().UtcDateTime ? ticket : null;
    }

    public int Count => tickets.Count;

    private void PurgeExpired(DateTime now)
    {
        foreach (var pair in tickets)
        {
            if (pair.Value.ExpiresUtc <= now)
            {
                _ = tickets.TryRemove(pair.Key, out _);
            }
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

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
