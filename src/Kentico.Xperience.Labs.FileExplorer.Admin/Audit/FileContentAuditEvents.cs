using CMS.Base;

namespace Kentico.Xperience.Labs.FileExplorer.Audit;

/// <summary>
/// What a <see cref="FileContentView"/> records.
/// </summary>
public static class FileContentAccessActions
{
    /// <summary>
    /// Contents shown in the viewer (sensitive files only are audited).
    /// </summary>
    public const string VIEW = "view";

    /// <summary>
    /// File downloaded (every download is audited).
    /// </summary>
    public const string DOWNLOAD = "download";
}

/// <summary>
/// One access to a file's contents: a view in the File Explorer viewer (sensitive files) or a download (every file).
/// </summary>
public sealed record FileContentView
{
    /// <summary>
    /// <see cref="FileContentAccessActions.VIEW"/> or <see cref="FileContentAccessActions.DOWNLOAD"/>.
    /// </summary>
    public string Action { get; init; } = FileContentAccessActions.VIEW;

    /// <summary>
    /// True when the file matched the sensitive list.
    /// </summary>
    public bool Sensitive { get; init; }

    /// <summary>
    /// Administration user who viewed the contents, or 0 when unknown.
    /// </summary>
    public int UserID { get; init; }

    /// <summary>
    /// User name, or empty when unknown.
    /// </summary>
    public string UserName { get; init; } = "";

    /// <summary>
    /// Root id, e.g. <c>content</c>, <c>web</c>, <c>mapped-assets-media</c>; <c>storage-{provider id}</c> (e.g. <c>storage-azure</c>) for an item read from an external storage tab.
    /// </summary>
    public string RootId { get; init; } = "";

    /// <summary>
    /// Root-relative path with <c>/</c> separators; the item name (as stored) when <see cref="Container"/> is set.
    /// </summary>
    public string Path { get; init; } = "";

    /// <summary>
    /// External storage container, set only for items read from an external storage tab (<see cref="RootId"/> <c>storage-{provider id}</c>).
    /// </summary>
    public string? Container { get; init; }

    /// <summary>
    /// Time of the view (UTC).
    /// </summary>
    public DateTime ViewedUtc { get; init; }

    /// <summary>
    /// <c>text</c> or <c>image</c> for views, <c>file</c> for downloads.
    /// </summary>
    public string Kind { get; init; } = "";

    /// <summary>
    /// Bytes of the file sent to the browser.
    /// </summary>
    public long BytesReturned { get; init; }

    /// <summary>
    /// True when only part of the file was sent.
    /// </summary>
    public bool Truncated { get; init; }
}

/// <summary>
/// Views of one user, raised together when batching is on (<c>KenticoLabsFileExplorer:Audit:BatchInterval</c>).
/// </summary>
public sealed record FileContentViewBatch
{
    /// <summary>
    /// Administration user, or 0 when unknown.
    /// </summary>
    public int UserID { get; init; }

    /// <summary>
    /// User name, or empty when unknown.
    /// </summary>
    public string UserName { get; init; } = "";

    /// <summary>
    /// Views in the order they happened.
    /// </summary>
    public IReadOnlyList<FileContentView> Views { get; init; } = [];

    /// <summary>
    /// Why the batch was raised: see <see cref="FileContentAuditFlushReasons"/>.
    /// </summary>
    public string FlushReason { get; init; } = "";

    public DateTime FirstViewUtc => Views.Count == 0 ? default : Views[0].ViewedUtc;

    public DateTime LastViewUtc => Views.Count == 0 ? default : Views[^1].ViewedUtc;
}

public static class FileContentAuditFlushReasons
{
    /// <summary>
    /// The batch interval elapsed (or batching was turned off while views were buffered).
    /// </summary>
    public const string INTERVAL = "interval";

    /// <summary>
    /// The user's buffer reached <c>MaxBatchSize</c>.
    /// </summary>
    public const string SIZE = "size";

    /// <summary>
    /// The application is stopping.
    /// </summary>
    public const string SHUTDOWN = "shutdown";

    /// <summary>
    /// Too many users had buffered views; all buffers were raised to bound memory.
    /// </summary>
    public const string OVERFLOW = "overflow";
}

/// <summary>
/// Raised after a user viewed a file's contents (batching off, the default).
/// Handlers implement <c>IAsyncEventHandler&lt;FileContentViewedEvent&gt;</c> and are registered with
/// <c>services.AddEventHandler&lt;FileContentViewedEvent, THandler&gt;()</c>. They can't change or cancel the view;
/// a handler exception is logged and does not fail the view.
/// </summary>
public sealed class FileContentViewedEvent : AsyncEvent<FileContentView>
{
    /// <summary>
    /// Creates an event with empty data. Use it only in tests.
    /// </summary>
    public FileContentViewedEvent()
    {
    }

    public FileContentViewedEvent(FileContentView data)
        : base(data)
    {
    }
}

/// <summary>
/// One deleted file.
/// </summary>
public sealed record FileDeletion
{
    /// <summary>
    /// Administration user who deleted the file, or 0 when unknown.
    /// </summary>
    public int UserID { get; init; }

    /// <summary>
    /// User name, or empty when unknown.
    /// </summary>
    public string UserName { get; init; } = "";

    /// <summary>
    /// Root id, e.g. <c>content</c>, <c>mapped-assets-media</c>; <c>storage-{provider id}</c> (e.g. <c>storage-azure</c>) for an item deleted from an external storage tab.
    /// </summary>
    public string RootId { get; init; } = "";

    /// <summary>
    /// Root-relative path with <c>/</c> separators; the item name (as stored) when <see cref="Container"/> is set.
    /// </summary>
    public string Path { get; init; } = "";

    /// <summary>
    /// External storage container, set only for items deleted from an external storage tab (<see cref="RootId"/> <c>storage-{provider id}</c>).
    /// </summary>
    public string? Container { get; init; }

    /// <summary>
    /// Time of the delete (UTC).
    /// </summary>
    public DateTime DeletedUtc { get; init; }

    /// <summary>
    /// File size before the delete, when known.
    /// </summary>
    public long? Size { get; init; }

    /// <summary>
    /// True when the file matched the sensitive list.
    /// </summary>
    public bool Sensitive { get; init; }
}

/// <summary>
/// Raised after a file was deleted. Never batched. Same handler rules as <see cref="FileContentViewedEvent"/>.
/// </summary>
public sealed class FileDeletedEvent : AsyncEvent<FileDeletion>
{
    /// <summary>
    /// Creates an event with empty data. Use it only in tests.
    /// </summary>
    public FileDeletedEvent()
    {
    }

    public FileDeletedEvent(FileDeletion data)
        : base(data)
    {
    }
}

/// <summary>
/// Raised with all views of one user since the last batch (batching on). Same handler rules as <see cref="FileContentViewedEvent"/>.
/// </summary>
public sealed class FileContentViewsBatchedEvent : AsyncEvent<FileContentViewBatch>
{
    /// <summary>
    /// Creates an event with empty data. Use it only in tests.
    /// </summary>
    public FileContentViewsBatchedEvent()
    {
    }

    public FileContentViewsBatchedEvent(FileContentViewBatch data)
        : base(data)
    {
    }
}
