using CMS.Core;

using Kentico.Xperience.Labs.FileExplorer.Audit;
using Kentico.Xperience.Labs.FileExplorer.Configuration;
using Kentico.Xperience.Labs.FileExplorer.Download;

using Microsoft.AspNetCore.DataProtection;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

public class FileDownloadTicketsTests
{
    /// <summary>
    /// Starts at the real time: the time-limited protector also checks expiry against the system clock.
    /// </summary>
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static FileDownloadTickets Create(TimeProvider? time = null, IDataProtectionProvider? keyRing = null) =>
        new(keyRing ?? new EphemeralDataProtectionProvider(), time ?? new ManualTime());

    [Test]
    public void Ticket_Is_Redeemed_By_Its_User_Until_It_Expires()
    {
        var time = new ManualTime();
        var tickets = Create(time);
        string token = tickets.Issue(5, "editor", "content", "Views/Index.cshtml", false);

        var ticket = tickets.Redeem(token, 5);

        Assert.Multiple(() =>
        {
            Assert.That(ticket?.UserID, Is.EqualTo(5));
            Assert.That(ticket?.UserName, Is.EqualTo("editor"));
            Assert.That(ticket?.RootId, Is.EqualTo("content"));
            Assert.That(ticket?.Path, Is.EqualTo("Views/Index.cshtml"));
            Assert.That(ticket?.CanViewSensitive, Is.False);
            Assert.That(ticket?.Container, Is.Null);
            Assert.That(ticket?.StorageProviderId, Is.Null);
            Assert.That(ticket?.IssuedUtc, Is.EqualTo(time.Now.UtcDateTime).Within(TimeSpan.FromMilliseconds(1)));
            Assert.That(tickets.Redeem(token, 5), Is.Not.Null, "reusable by the same user within the lifetime");
        });
    }

    [Test]
    public void Ticket_Carries_The_Container_And_Storage_Provider()
    {
        var tickets = Create();
        string token = tickets.Issue(5, "editor", "storage-azure", "folder/blob.txt", true, "cmsstorage", "azure");

        var ticket = tickets.Redeem(token, 5);

        Assert.Multiple(() =>
        {
            Assert.That(ticket?.Container, Is.EqualTo("cmsstorage"));
            Assert.That(ticket?.StorageProviderId, Is.EqualTo("azure"));
            Assert.That(ticket?.Path, Is.EqualTo("folder/blob.txt"));
            Assert.That(ticket?.CanViewSensitive, Is.True);
        });
    }

    [Test]
    public void Ticket_Issued_On_One_Instance_Is_Redeemed_On_Another_Sharing_The_Key_Ring()
    {
        var keyRing = new EphemeralDataProtectionProvider();
        var instanceA = Create(keyRing: keyRing);
        var instanceB = Create(keyRing: keyRing);

        string token = instanceA.Issue(5, "editor", "content", "a.txt", false);

        Assert.That(instanceB.Redeem(token, 5)?.Path, Is.EqualTo("a.txt"));
    }

    [Test]
    public void Ticket_From_Another_Key_Ring_Is_Refused()
    {
        string token = Create().Issue(5, "editor", "content", "a.txt", false);

        Assert.That(Create().Redeem(token, 5), Is.Null);
    }

    [Test]
    public void Ticket_From_Another_Purpose_Is_Refused()
    {
        var keyRing = new EphemeralDataProtectionProvider();
        string token = keyRing.CreateProtector("other").ToTimeLimitedDataProtector()
            .Protect("""{"u":5,"n":"editor","r":"content","p":"a.txt","s":true,"i":0}""", DateTimeOffset.UtcNow.AddMinutes(1));

        Assert.That(Create(keyRing: keyRing).Redeem(token, 5), Is.Null);
    }

    [Test]
    public void Other_User_Cannot_Redeem()
    {
        var tickets = Create();
        string token = tickets.Issue(5, "editor", "content", "a.txt", true);

        Assert.Multiple(() =>
        {
            Assert.That(tickets.Redeem(token, 6), Is.Null);
            Assert.That(tickets.Redeem(token, 5), Is.Not.Null);
        });
    }

    [Test]
    public void Anonymous_User_Cannot_Redeem()
    {
        var tickets = Create();
        string token = tickets.Issue(0, "", "content", "a.txt", false);

        Assert.That(tickets.Redeem(token, 0), Is.Null);
    }

    [Test]
    public void Expired_Ticket_Is_Refused()
    {
        var time = new ManualTime();
        var tickets = Create(time);
        string token = tickets.Issue(5, "editor", "content", "a.txt", false);

        time.Now += FileDownloadTickets.Lifetime - TimeSpan.FromSeconds(1);
        Assert.That(tickets.Redeem(token, 5), Is.Not.Null);

        time.Now += TimeSpan.FromSeconds(1);
        Assert.That(tickets.Redeem(token, 5), Is.Null);
    }

    [Test]
    public void Tampered_Ticket_Is_Refused()
    {
        var tickets = Create();
        string token = tickets.Issue(5, "editor", "content", "a.txt", false);
        int middle = token.Length / 2;
        string tampered = token[..middle] + (token[middle] == 'A' ? 'B' : 'A') + token[(middle + 1)..];

        Assert.Multiple(() =>
        {
            Assert.That(tickets.Redeem(tampered, 5), Is.Null);
            Assert.That(tickets.Redeem(token[..^4], 5), Is.Null, "truncated");
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-a-token")]
    [TestCase("!!!")]
    public void Unknown_Tokens_Are_Refused(string? token) =>
        Assert.That(Create().Redeem(token, 5), Is.Null);

    [Test]
    public void Overlong_Token_Is_Refused() =>
        Assert.That(Create().Redeem(new string('A', FileDownloadTickets.MAX_TOKEN_LENGTH + 1), 5), Is.Null);

    [Test]
    public void Tokens_Are_Url_Safe_And_Hide_The_Payload()
    {
        var tickets = Create();
        string a = tickets.Issue(5, "editor", "content", "secret-name.txt", false);
        string b = tickets.Issue(5, "editor", "content", "secret-name.txt", false);

        Assert.Multiple(() =>
        {
            Assert.That(a, Is.Not.EqualTo(b));
            Assert.That(a, Does.Match("^[A-Za-z0-9_-]+$"));
            Assert.That(a, Does.Not.Contain("secret"));
        });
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
