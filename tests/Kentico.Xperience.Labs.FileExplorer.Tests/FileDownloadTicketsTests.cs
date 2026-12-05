using CMS.Core;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Download;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileDownloadTicketsTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public void Ticket_Is_Redeemed_Once_By_Its_User()
    {
        var tickets = new FileDownloadTickets(new ManualTime());
        string token = tickets.Issue(5, "editor", "content", "Views/Index.cshtml", false)!;

        var ticket = tickets.Redeem(token, 5);

        Assert.Multiple(() =>
        {
            Assert.That(ticket?.Path, Is.EqualTo("Views/Index.cshtml"));
            Assert.That(ticket?.CanViewSensitive, Is.False);
            Assert.That(tickets.Redeem(token, 5), Is.Null, "replay");
        });
    }

    [Test]
    public void Other_User_Cannot_Redeem_And_Burns_The_Ticket()
    {
        var tickets = new FileDownloadTickets(new ManualTime());
        string token = tickets.Issue(5, "editor", "content", "a.txt", true)!;

        Assert.Multiple(() =>
        {
            Assert.That(tickets.Redeem(token, 6), Is.Null);
            Assert.That(tickets.Redeem(token, 5), Is.Null);
        });
    }

    [Test]
    public void Anonymous_User_Cannot_Redeem()
    {
        var tickets = new FileDownloadTickets(new ManualTime());
        string token = tickets.Issue(0, "", "content", "a.txt", false)!;

        Assert.That(tickets.Redeem(token, 0), Is.Null);
    }

    [Test]
    public void Expired_Ticket_Is_Refused()
    {
        var time = new ManualTime();
        var tickets = new FileDownloadTickets(time);
        string token = tickets.Issue(5, "editor", "content", "a.txt", false)!;

        time.Now += FileDownloadTickets.Lifetime;

        Assert.That(tickets.Redeem(token, 5), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-a-token")]
    public void Unknown_Tokens_Are_Refused(string? token) =>
        Assert.That(new FileDownloadTickets(new ManualTime()).Redeem(token, 5), Is.Null);

    [Test]
    public void Tokens_Are_Random_And_Url_Safe()
    {
        var tickets = new FileDownloadTickets(new ManualTime());
        string a = tickets.Issue(5, "e", "content", "a.txt", false)!;
        string b = tickets.Issue(5, "e", "content", "a.txt", false)!;

        Assert.Multiple(() =>
        {
            Assert.That(a, Is.Not.EqualTo(b));
            Assert.That(a, Has.Length.GreaterThanOrEqualTo(43));
            Assert.That(a, Does.Match("^[A-Za-z0-9_-]+$"));
        });
    }

    [Test]
    public void One_User_Cannot_Exhaust_Tickets_For_Others()
    {
        var tickets = new FileDownloadTickets(new ManualTime());
        for (int i = 0; i < FileDownloadTickets.MAX_OUTSTANDING_PER_USER; i++)
        {
            Assert.That(tickets.Issue(5, "e", "content", "a.txt", false), Is.Not.Null);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tickets.Issue(5, "e", "content", "a.txt", false), Is.Null);
            Assert.That(tickets.Issue(6, "f", "content", "a.txt", false), Is.Not.Null);
        });
    }

    [Test]
    public void Expired_Tickets_Are_Purged_On_Issue()
    {
        var time = new ManualTime();
        var tickets = new FileDownloadTickets(time);
        _ = tickets.Issue(5, "e", "content", "a.txt", false);
        time.Now += FileDownloadTickets.Lifetime + TimeSpan.FromSeconds(1);

        _ = tickets.Issue(5, "e", "content", "b.txt", false);

        Assert.That(tickets.Count, Is.EqualTo(1));
    }

    [Test]
    public void Bounded_Stream_Throws_Past_The_Limit()
    {
        using var ok = new BoundedReadStream(new MemoryStream(new byte[100]), 100);
        Assert.That(() => ok.CopyTo(Stream.Null), Throws.Nothing);

        using var grown = new BoundedReadStream(new MemoryStream(new byte[101]), 100);
        Assert.That(() => grown.CopyTo(Stream.Null), Throws.InstanceOf<IOException>());
    }

    [Test]
    public async Task Event_Log_Handler_Logs_Downloads_And_Deletes()
    {
        var eventLog = Substitute.For<IEventLogService>();
        var options = new FileExplorerOptions();
        options.Audit.WriteToEventLog = true;
        var handler = new FileExplorerEventLogAuditHandler(eventLog, new TestOptionsMonitor<FileExplorerOptions>(options));

        await handler.HandleAsync(new FileContentViewedEvent(new FileContentView
        {
            Action = FileContentAccessActions.DOWNLOAD,
            UserID = 5,
            UserName = "editor",
            RootId = "content",
            Path = "Views/Index.cshtml",
            Kind = "file",
            BytesReturned = 10,
        }), CancellationToken.None);
        await handler.HandleAsync(new FileDeletedEvent(new FileDeletion
        {
            UserID = 5,
            UserName = "editor",
            RootId = "mapped-x",
            Path = "temp.txt",
            Size = 3,
        }), CancellationToken.None);

        eventLog.Received(1).LogEvent(Arg.Is<EventLogData>(e =>
            e.EventCode == FileExplorerEventLogAuditHandler.EVENT_CODE_DOWNLOAD && e.UserID == 5
            && e.EventDescription.Contains("content:/Views/Index.cshtml")));
        eventLog.Received(1).LogEvent(Arg.Is<EventLogData>(e =>
            e.EventCode == FileExplorerEventLogAuditHandler.EVENT_CODE_DELETE && e.EventType == EventTypeEnum.Warning
            && e.EventDescription.Contains("mapped-x:/temp.txt")));
    }

    [Test]
    public async Task Event_Log_Handler_Is_Off_By_Default()
    {
        var eventLog = Substitute.For<IEventLogService>();
        var handler = new FileExplorerEventLogAuditHandler(eventLog, new TestOptionsMonitor<FileExplorerOptions>(new FileExplorerOptions()));

        await handler.HandleAsync(new FileDeletedEvent(new FileDeletion { Path = "a.txt" }), CancellationToken.None);

        eventLog.DidNotReceiveWithAnyArgs().LogEvent(default!);
    }
}
