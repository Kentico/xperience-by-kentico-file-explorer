using CMS.Base;

using Kentico.Xperience.Labs.FileExplorer.Configuration;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.FileExplorer.Audit;

/// <summary>
/// Records content views: raises <see cref="FileContentViewedEvent"/> per view, or buffers views per user and raises
/// <see cref="FileContentViewsBatchedEvent"/> when <see cref="FileExplorerAuditOptions.BatchInterval"/> is set.
/// Never throws: handler failures are logged.
/// </summary>
public interface IFileContentAuditor
{
    public Task Record(FileContentView view);

    /// <summary>
    /// Raises <see cref="FileDeletedEvent"/> right away (deletes are never batched).
    /// </summary>
    public Task RecordDelete(FileDeletion deletion);
}

/// <summary>
/// In-memory, per-instance batching. Thread-safe; memory bounded by <see cref="FileExplorerAuditOptions.MaxBatchSize"/>
/// per user and <see cref="MAX_BUFFERED_USERS"/> users. Buffered views are lost if the process crashes.
/// </summary>
public sealed class FileContentAuditor(FileContentAuditPublisher publisher, IOptionsMonitor<FileExplorerOptions> options) : IFileContentAuditor
{
    public const int MAX_BUFFERED_USERS = 1_000;
    public const int MAX_BATCH_SIZE = 10_000;

    private readonly FileContentAuditPublisher publisher = publisher;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;
    private readonly Lock sync = new();
    private readonly Dictionary<int, List<FileContentView>> buffers = [];

    public static bool IsBatching(FileExplorerAuditOptions? audit) => audit?.BatchInterval is { } interval && interval > TimeSpan.Zero;

    public async Task Record(FileContentView view)
    {
        var audit = options.CurrentValue.Audit;
        // Downloads are never buffered: a crash must not lose them.
        if (!IsBatching(audit) || view.Action == FileContentAccessActions.DOWNLOAD)
        {
            await publisher.PublishView(view);
            return;
        }

        int maxBatchSize = Math.Clamp(audit.MaxBatchSize, 1, MAX_BATCH_SIZE);
        var ready = new List<FileContentViewBatch>();
        lock (sync)
        {
            if (!buffers.TryGetValue(view.UserID, out var buffer))
            {
                if (buffers.Count >= MAX_BUFFERED_USERS)
                {
                    ready.AddRange(TakeAll(_ => true, FileContentAuditFlushReasons.OVERFLOW));
                }

                buffer = [];
                buffers[view.UserID] = buffer;
            }

            buffer.Add(view);
            if (buffer.Count >= maxBatchSize)
            {
                ready.AddRange(TakeAll(userId => userId == view.UserID, FileContentAuditFlushReasons.SIZE));
            }
        }

        await PublishAll(ready);
    }

    public Task RecordDelete(FileDeletion deletion) => publisher.PublishDelete(deletion);

    /// <summary>
    /// Raises batches whose first view is at least one interval old at <paramref name="nowUtc"/>.
    /// Raises every buffer when batching has been turned off.
    /// </summary>
    public Task FlushDue(DateTime nowUtc)
    {
        var audit = options.CurrentValue.Audit;
        bool batching = IsBatching(audit);
        var interval = audit?.BatchInterval ?? TimeSpan.Zero;

        List<FileContentViewBatch> ready;
        lock (sync)
        {
            ready = TakeAll(userId => !batching || nowUtc - buffers[userId][0].ViewedUtc >= interval, FileContentAuditFlushReasons.INTERVAL);
        }

        return PublishAll(ready);
    }

    /// <summary>
    /// Raises every buffered batch (app shutdown).
    /// </summary>
    public Task FlushAll(string reason)
    {
        List<FileContentViewBatch> ready;
        lock (sync)
        {
            ready = TakeAll(_ => true, reason);
        }

        return PublishAll(ready);
    }

    /// <summary>
    /// Views buffered now (all users). For diagnostics and tests.
    /// </summary>
    public int BufferedCount
    {
        get
        {
            lock (sync)
            {
                return buffers.Values.Sum(b => b.Count);
            }
        }
    }

    // Caller holds the lock.
    private List<FileContentViewBatch> TakeAll(Func<int, bool> include, string reason)
    {
        var result = new List<FileContentViewBatch>();
        foreach (int userId in buffers.Keys.Where(include).ToList())
        {
            var views = buffers[userId];
            _ = buffers.Remove(userId);
            if (views.Count > 0)
            {
                result.Add(new FileContentViewBatch { UserID = userId, UserName = views[^1].UserName, Views = views, FlushReason = reason });
            }
        }

        return result;
    }

    private async Task PublishAll(List<FileContentViewBatch> batches)
    {
        foreach (var batch in batches)
        {
            await publisher.PublishBatch(batch);
        }
    }
}

/// <summary>
/// Invokes the registered handlers. Each handler runs even if an earlier one fails; failures are logged, never thrown.
/// Handlers get <see cref="CancellationToken.None"/>: an aborted request must not drop the audit.
/// </summary>
public sealed class FileContentAuditPublisher(
    IEnumerable<IAsyncEventHandler<FileContentViewedEvent>> viewHandlers,
    IEnumerable<IAsyncEventHandler<FileContentViewsBatchedEvent>> batchHandlers,
    IEnumerable<IAsyncEventHandler<FileDeletedEvent>> deleteHandlers,
    ILogger<FileContentAuditPublisher> logger)
{
    private static readonly EventId auditEventId = new(0, "FILE_EXPLORER_AUDIT");

    private readonly IReadOnlyList<IAsyncEventHandler<FileContentViewedEvent>> viewHandlers = [.. viewHandlers];
    private readonly IReadOnlyList<IAsyncEventHandler<FileContentViewsBatchedEvent>> batchHandlers = [.. batchHandlers];
    private readonly IReadOnlyList<IAsyncEventHandler<FileDeletedEvent>> deleteHandlers = [.. deleteHandlers];
    private readonly ILogger<FileContentAuditPublisher> logger = logger;

    public Task PublishView(FileContentView view) => Invoke(viewHandlers, new FileContentViewedEvent(view));

    public Task PublishBatch(FileContentViewBatch batch) => Invoke(batchHandlers, new FileContentViewsBatchedEvent(batch));

    public Task PublishDelete(FileDeletion deletion) => Invoke(deleteHandlers, new FileDeletedEvent(deletion));

    private async Task Invoke<TEvent>(IReadOnlyList<IAsyncEventHandler<TEvent>> handlers, TEvent asyncEvent)
        where TEvent : IAsyncEvent
    {
        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(asyncEvent, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(auditEventId, ex, "File Explorer audit handler '{Handler}' failed for {Event}.",
                    handler.GetType().FullName, typeof(TEvent).Name);
            }
        }
    }
}

/// <summary>
/// Raises due batches on a timer and every buffered batch when the app stops. Idle when batching is off and nothing is buffered.
/// </summary>
public sealed class FileContentAuditFlushService(FileContentAuditor auditor, IOptionsMonitor<FileExplorerOptions> options) : BackgroundService
{
    private static readonly TimeSpan minTick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan maxTick = TimeSpan.FromSeconds(30);

    private readonly FileContentAuditor auditor = auditor;
    private readonly IOptionsMonitor<FileExplorerOptions> options = options;

    /// <summary>
    /// Timer period: a quarter of the interval, between 1 and 30 seconds, so batches are raised at most ~interval + tick late.
    /// </summary>
    public static TimeSpan TickFor(FileExplorerAuditOptions? audit) =>
        FileContentAuditor.IsBatching(audit)
            ? TimeSpan.FromTicks(Math.Clamp(audit!.BatchInterval!.Value.Ticks / 4, minTick.Ticks, maxTick.Ticks))
            : maxTick;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TickFor(options.CurrentValue.Audit), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await auditor.FlushDue(DateTime.UtcNow);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await auditor.FlushAll(FileContentAuditFlushReasons.SHUTDOWN);
    }
}
