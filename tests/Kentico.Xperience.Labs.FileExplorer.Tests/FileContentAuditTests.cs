using CMS.Base;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;

using Microsoft.Extensions.Logging.Abstractions;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileContentAuditTests
{
    private sealed class Recorder : IAsyncEventHandler<FileContentViewedEvent>, IAsyncEventHandler<FileContentViewsBatchedEvent>
    {
        public List<FileContentView> Views { get; } = [];
        public List<FileContentViewBatch> Batches { get; } = [];

        public Task HandleAsync(FileContentViewedEvent asyncEvent, CancellationToken cancellationToken)
        {
            Views.Add(asyncEvent.Data);
            return Task.CompletedTask;
        }

        public Task HandleAsync(FileContentViewsBatchedEvent asyncEvent, CancellationToken cancellationToken)
        {
            Batches.Add(asyncEvent.Data);
            return Task.CompletedTask;
        }
    }

    private sealed class Thrower : IAsyncEventHandler<FileContentViewedEvent>, IAsyncEventHandler<FileContentViewsBatchedEvent>
    {
        public Task HandleAsync(FileContentViewedEvent asyncEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("view handler failed");

        public Task HandleAsync(FileContentViewsBatchedEvent asyncEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("batch handler failed");
    }

    private static readonly DateTime start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private Recorder recorder = null!;
    private FileExplorerOptions options = null!;

    [SetUp]
    public void SetUp()
    {
        recorder = new Recorder();
        options = new FileExplorerOptions();
    }

    private FileContentAuditor CreateAuditor(bool withThrower = false)
    {
        var viewHandlers = new List<IAsyncEventHandler<FileContentViewedEvent>>();
        var batchHandlers = new List<IAsyncEventHandler<FileContentViewsBatchedEvent>>();
        if (withThrower)
        {
            viewHandlers.Add(new Thrower());
            batchHandlers.Add(new Thrower());
        }

        viewHandlers.Add(recorder);
        batchHandlers.Add(recorder);

        var publisher = new FileContentAuditPublisher(viewHandlers, batchHandlers, [], NullLogger<FileContentAuditPublisher>.Instance);
        return new FileContentAuditor(publisher, new TestOptionsMonitor<FileExplorerOptions>(options));
    }

    private static FileContentView View(int userId, string path, int minute = 0) => new()
    {
        UserID = userId,
        UserName = $"user{userId}",
        RootId = "content",
        Path = path,
        ViewedUtc = start.AddMinutes(minute),
        Kind = "text",
        BytesReturned = 10,
    };

    [Test]
    public async Task Per_View_Mode_Raises_One_Event_Per_View()
    {
        var auditor = CreateAuditor();

        await auditor.Record(View(1, "a.json"));
        await auditor.Record(View(1, "b.json"));

        Assert.Multiple(() =>
        {
            Assert.That(recorder.Views.Select(v => v.Path), Is.EqualTo(new[] { "a.json", "b.json" }));
            Assert.That(recorder.Batches, Is.Empty);
            Assert.That(auditor.BufferedCount, Is.Zero);
        });
    }

    [Test]
    public async Task Downloads_Are_Never_Buffered()
    {
        options.Audit.BatchInterval = TimeSpan.FromMinutes(5);
        var auditor = CreateAuditor();

        await auditor.Record(View(1, "a.json") with { Action = FileContentAccessActions.DOWNLOAD });

        Assert.Multiple(() =>
        {
            Assert.That(recorder.Views.Single().Action, Is.EqualTo(FileContentAccessActions.DOWNLOAD));
            Assert.That(auditor.BufferedCount, Is.Zero);
        });
    }

    [Test]
    public async Task Batching_Buffers_Until_Interval_Elapsed()
    {
        options.Audit.BatchInterval = TimeSpan.FromMinutes(5);
        var auditor = CreateAuditor();

        await auditor.Record(View(1, "a.json", 0));
        await auditor.Record(View(1, "b.json", 1));
        await auditor.Record(View(2, "c.json", 3));

        await auditor.FlushDue(start.AddMinutes(4));
        Assert.That(recorder.Batches, Is.Empty);

        await auditor.FlushDue(start.AddMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(recorder.Views, Is.Empty);
            Assert.That(recorder.Batches, Has.Count.EqualTo(1));
            Assert.That(recorder.Batches[0].UserID, Is.EqualTo(1));
            Assert.That(recorder.Batches[0].Views.Select(v => v.Path), Is.EqualTo(new[] { "a.json", "b.json" }));
            Assert.That(recorder.Batches[0].FlushReason, Is.EqualTo(FileContentAuditFlushReasons.INTERVAL));
            Assert.That(auditor.BufferedCount, Is.EqualTo(1));
        });

        await auditor.FlushDue(start.AddMinutes(8));
        Assert.That(recorder.Batches.Select(b => b.UserID), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task Batch_Is_Raised_Early_At_Size_Cap()
    {
        options.Audit.BatchInterval = TimeSpan.FromHours(1);
        options.Audit.MaxBatchSize = 3;
        var auditor = CreateAuditor();

        await auditor.Record(View(1, "a"));
        await auditor.Record(View(1, "b"));
        await auditor.Record(View(2, "x"));
        Assert.That(recorder.Batches, Is.Empty);

        await auditor.Record(View(1, "c"));

        Assert.Multiple(() =>
        {
            Assert.That(recorder.Batches, Has.Count.EqualTo(1));
            Assert.That(recorder.Batches[0].Views, Has.Count.EqualTo(3));
            Assert.That(recorder.Batches[0].FlushReason, Is.EqualTo(FileContentAuditFlushReasons.SIZE));
            Assert.That(auditor.BufferedCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Shutdown_Flushes_All_Buffers()
    {
        options.Audit.BatchInterval = TimeSpan.FromHours(1);
        var auditor = CreateAuditor();
        await auditor.Record(View(1, "a"));
        await auditor.Record(View(2, "b"));

        var service = new FileContentAuditFlushService(auditor, new TestOptionsMonitor<FileExplorerOptions>(options));
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(recorder.Batches, Has.Count.EqualTo(2));
            Assert.That(recorder.Batches.Select(b => b.FlushReason), Is.All.EqualTo(FileContentAuditFlushReasons.SHUTDOWN));
            Assert.That(auditor.BufferedCount, Is.Zero);
        });
    }

    [Test]
    public async Task Turning_Batching_Off_Flushes_Buffered_Views_On_Next_Tick()
    {
        options.Audit.BatchInterval = TimeSpan.FromHours(1);
        var auditor = CreateAuditor();
        await auditor.Record(View(1, "a"));

        options.Audit.BatchInterval = null;
        await auditor.FlushDue(start);

        Assert.That(recorder.Batches, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Handler_Exceptions_Are_Isolated()
    {
        var auditor = CreateAuditor(withThrower: true);

        await auditor.Record(View(1, "a"));
        Assert.That(recorder.Views, Has.Count.EqualTo(1));

        options.Audit.BatchInterval = TimeSpan.FromMinutes(1);
        await auditor.Record(View(1, "b"));
        await auditor.FlushAll(FileContentAuditFlushReasons.SHUTDOWN);
        Assert.That(recorder.Batches, Has.Count.EqualTo(1));
    }

    [TestCase(null, 30)]
    [TestCase(2, 1)]
    [TestCase(60, 15)]
    [TestCase(3600, 30)]
    public void Tick_Is_A_Quarter_Of_The_Interval_Within_Bounds(int? intervalSeconds, int expectedSeconds) =>
        Assert.That(FileContentAuditFlushService.TickFor(new FileExplorerAuditOptions
        {
            BatchInterval = intervalSeconds is { } s ? TimeSpan.FromSeconds(s) : null,
        }), Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
}
