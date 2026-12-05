using System.Text;

using CMS.Base;
using CMS.Core;

using Kentico.Xperience.Labs.FileExplorer.Configuration;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.Audit;

/// <summary>
/// Built-in handler: writes content views and downloads (one entry each, or one per batch) and deletes (one entry each)
/// to the Xperience event log. Registered always; does nothing unless <see cref="FileExplorerAuditOptions.WriteToEventLog"/> is true.
/// </summary>
public sealed class FileExplorerEventLogAuditHandler(IEventLogService eventLog, IOptionsMonitor<FileExplorerOptions> options)
    : IAsyncEventHandler<FileContentViewedEvent>, IAsyncEventHandler<FileContentViewsBatchedEvent>, IAsyncEventHandler<FileDeletedEvent>
{
    public const string EVENT_SOURCE = "FileExplorer";
    public const string EVENT_CODE_VIEW = "VIEW_CONTENT";
    public const string EVENT_CODE_DOWNLOAD = "DOWNLOAD_FILE";
    public const string EVENT_CODE_BATCH = "VIEW_CONTENT_BATCH";
    public const string EVENT_CODE_DELETE = "DELETE_FILE";

    /// <summary>
    /// Views listed in one batch entry; the rest are counted.
    /// </summary>
    public const int MAX_LISTED_VIEWS = 200;

    private readonly IEventLogService eventLog = eventLog;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;

    public Task HandleAsync(FileContentViewedEvent asyncEvent, CancellationToken cancellationToken)
    {
        if (options.CurrentValue.Audit.WriteToEventLog && asyncEvent.Data is { } view)
        {
            bool download = view.Action == FileContentAccessActions.DOWNLOAD;
            Log(download ? EVENT_CODE_DOWNLOAD : EVENT_CODE_VIEW, EventTypeEnum.Information, view.UserID, view.UserName,
                $"{(download ? "Downloaded" : "Viewed contents of")} {Describe(view)}.");
        }

        return Task.CompletedTask;
    }

    public Task HandleAsync(FileContentViewsBatchedEvent asyncEvent, CancellationToken cancellationToken)
    {
        if (options.CurrentValue.Audit.WriteToEventLog && asyncEvent.Data is { Views.Count: > 0 } batch)
        {
            var text = new StringBuilder()
                .Append($"Viewed or downloaded {batch.Views.Count} file(s) between {batch.FirstViewUtc:u} and {batch.LastViewUtc:u} (batch, {batch.FlushReason}):");
            foreach (var view in batch.Views.Take(MAX_LISTED_VIEWS))
            {
                _ = text.AppendLine().Append("- ").Append(view.Action).Append(' ').Append(Describe(view));
            }

            if (batch.Views.Count > MAX_LISTED_VIEWS)
            {
                _ = text.AppendLine().Append($"- … and {batch.Views.Count - MAX_LISTED_VIEWS} more.");
            }

            Log(EVENT_CODE_BATCH, EventTypeEnum.Information, batch.UserID, batch.UserName, text.ToString());
        }

        return Task.CompletedTask;
    }

    public Task HandleAsync(FileDeletedEvent asyncEvent, CancellationToken cancellationToken)
    {
        if (options.CurrentValue.Audit.WriteToEventLog && asyncEvent.Data is { } deletion)
        {
            Log(EVENT_CODE_DELETE, EventTypeEnum.Warning, deletion.UserID, deletion.UserName,
                $"Deleted {Location(deletion.RootId, deletion.Container, deletion.Path)} at {deletion.DeletedUtc:u} ({(deletion.Size is { } size ? $"{size} bytes" : "size unknown")}{(deletion.Sensitive ? ", sensitive" : "")}).");
        }

        return Task.CompletedTask;
    }

    private static string Describe(FileContentView view) =>
        $"{Location(view.RootId, view.Container, view.Path)} at {view.ViewedUtc:u} ({view.Kind}, {view.BytesReturned} bytes{(view.Truncated ? ", truncated" : "")}{(view.Sensitive ? ", sensitive" : "")})";

    /// <summary>
    /// <c>content:/Views/x.cshtml</c>, or <c>storage-account:container/blob-name</c> for storage account blobs.
    /// </summary>
    private static string Location(string rootId, string? container, string path) =>
        container is null ? $"{rootId}:/{path}" : $"{rootId}:{container}/{path}";

    private void Log(string code, EventTypeEnum type, int userId, string userName, string description) =>
        eventLog.LogEvent(new EventLogData(type, EVENT_SOURCE, code)
        {
            EventDescription = description,
            UserID = userId,
            UserName = userName,
        });
}
