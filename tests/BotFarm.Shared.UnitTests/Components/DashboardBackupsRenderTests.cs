using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardBackups"/> and checks its texts, date formatting per language, where each backup is
/// stored and the copy actions.
/// </summary>
[TestFixture]
public class DashboardBackupsRenderTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";

    private BunitContext _context = default!;
    private IBackupCatalog _catalog = default!;
    private IBackupCopyQueue _copyQueue = default!;
    private BackupList _list = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.AddAuthorization().SetAuthorized("admin");

        _list = new BackupList
        {
            RemoteStatus = RemoteListStatus.Available,
            Entries =
            [
                new BackupEntry
                {
                    Name = "backup.zip",
                    Size = 1536,
                    Date = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc),
                    Location = BackupLocation.ServerOnly
                },
            ]
        };
        _catalog = Substitute.For<IBackupCatalog>();
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => _list);
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _context.Services.AddSingleton(_catalog);
        _context.Services.AddSingleton(_copyQueue);
        _context.Services.AddSingleton<IOptionsMonitor<BackupRetentionOptions>>(new TestOptionsMonitor<BackupRetentionOptions>(new BackupRetentionOptions()));
        _context.Services.AddSingleton(Substitute.For<ILocalBackupHelperService>());
        _context.Services.AddSingleton(Substitute.For<IBackupService>());
        _context.Services.AddSingleton(Substitute.For<IAdminHistory>());
        _context.Render<MudPopoverProvider>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void Render_InRussian_ShowsRussianMonthDecimalCommaAndTexts()
    {
        // Arrange
        using var _ = new CultureScope("ru-RU");

        // Act
        var cut = RenderCard();

        // Assert
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".card-header h6").TextContent.Trim(), Is.EqualTo("Резервные копии"));
            Assert.That(cut.Find("td[data-label='Дата']").TextContent, Does.Match(@"^15 янв\S* 2026 "));
            Assert.That(cut.Find("td[data-label='Размер']").TextContent.Trim(), Is.EqualTo("1,5 КиБ"));
            Assert.That(cut.Find("td[data-label='Где хранится']").TextContent.Trim(), Is.EqualTo("Сервер"));
            Assert.That(cut.FindAll("button[aria-label='Восстановить']"), Has.Count.EqualTo(1));
            Assert.That(cut.Markup, Does.Contain("Строк на странице:"));
            Assert.That(cut.Markup, Does.Contain("1-1 из 1"));
        }
    }

    [Test]
    public void Render_InEnglish_ShowsEnglishMonthAndTexts()
    {
        // Act
        var cut = RenderCard();

        // Assert
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".card-header h6").TextContent.Trim(), Is.EqualTo("Backups"));
            Assert.That(cut.Find("td[data-label='Date']").TextContent, Does.StartWith("15 Jan 2026 "));
            Assert.That(cut.Find("td[data-label='Size']").TextContent.Trim(), Is.EqualTo("1.5 KiB"));
        }
    }

    [Test]
    public void Render_ListsTheBackupsThroughTheCatalog()
    {
        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        _ = _catalog.Received(1).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public void Render_ShowsWhereEachBackupIsStored()
    {
        _list = _list with
        {
            Entries =
            [
                Entry("1.zip", BackupLocation.ServerAndRemote),
                Entry("2.zip", BackupLocation.ServerOnly),
                Entry("3.zip", BackupLocation.Copying),
                Entry("4.zip", BackupLocation.CopyFailed) with { FailureReason = BackupOperationFailure.StorageFull },
                Entry("5.zip", BackupLocation.RemoteOnly),
            ]
        };

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(5)));
        Assert.That(cut.FindAll("td[data-label='Stored in']").Select(cell => cell.TextContent.Trim()), Is.EqualTo(new[]
        {
            "Server · SFTP",
            "Server",
            "Copying…",
            "Copy failed: The SFTP server has no space left.",
            "SFTP only"
        }));
    }

    [Test]
    public void Render_ShowsCopyNowOnlyOnBackupsThatCanBeCopied()
    {
        _list = _list with
        {
            Entries =
            [
                Entry("1.zip", BackupLocation.ServerOnly) with { CanCopyToRemote = true },
                Entry("2.zip", BackupLocation.ServerOnly),
                Entry("3.zip", BackupLocation.CopyFailed) with
                {
                    FailureReason = BackupOperationFailure.Network,
                    CanCopyToRemote = true
                },
                Entry("4.zip", BackupLocation.ServerAndRemote),
            ]
        };

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(4)));
        var rowsWithCopyNow = cut.FindAll("tbody tr")
            .Where(row => row.QuerySelector("button[aria-label='Copy now']") != null)
            .Select(row => row.QuerySelector("td.cell-mono")!.TextContent.Trim());
        Assert.That(rowsWithCopyNow, Is.EqualTo(new[] { "1.zip", "3.zip" }));
    }

    [Test]
    public async Task CopyNow_QueuesTheRowsArchive()
    {
        _list = _list with
        {
            Entries =
            [
                Entry("1.zip", BackupLocation.ServerAndRemote),
                Entry("2.zip", BackupLocation.CopyFailed) with
                {
                    FailureReason = BackupOperationFailure.Network,
                    CanCopyToRemote = true
                },
            ]
        };
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("button[aria-label='Copy now']"), Has.Count.EqualTo(1)));

        await cut.Find("button[aria-label='Copy now']").ClickAsync(new MouseEventArgs());

        _copyQueue.Received(1).QueueArchive(TestBotName, "2.zip");
    }

    [Test]
    public void Render_WhenRemoteStatusIsUnavailable_ShowsTheNote()
    {
        _list = _list with { RemoteStatus = RemoteListStatus.Unavailable };

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup,
            Does.Contain("SFTP server status is unavailable")));
    }

    [TestCase(RemoteListStatus.Available)]
    [TestCase(RemoteListStatus.NotConnected)]
    public void Render_WhenRemoteStatusIsKnown_ShowsNoNote(RemoteListStatus status)
    {
        _list = _list with { RemoteStatus = status };

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        Assert.That(cut.Markup, Does.Not.Contain("SFTP server status is unavailable"));
    }

    [Test]
    public void Render_ForARemoteOnlyBackup_EnablesDownloadDeleteAndRestore()
    {
        _list = _list with { Entries = [Entry("1.zip", BackupLocation.RemoteOnly)] };

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find("button[aria-label='Download']").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("button[aria-label='Delete']").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("button[aria-label='Restore']").HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public void Render_ForAServerBackup_EnablesDownloadDeleteAndRestore()
    {
        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find("button[aria-label='Download']").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("button[aria-label='Delete']").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("button[aria-label='Restore']").HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public void CopyFinished_ForThisBot_ReloadsTheList()
    {
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        _list = _list with { Entries = [.. _list.Entries, Entry("2.zip", BackupLocation.ServerAndRemote)] };

        _copyQueue.CopyFinished += Raise.Event<Action<string, string>>(TestBotName, "2.zip");

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(2)));
        _ = _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CopyFinished_RaisedOnAThreadWithAnotherCulture_KeepsThePagesCulture()
    {
        using var _ = new CultureScope("ru-RU");
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));
        _list = _list with { Entries = [.. _list.Entries, Entry("2.zip", BackupLocation.ServerAndRemote) with { Size = 1536 }] };

        await Task.Run(() =>
        {
            using var workerCulture = new CultureScope("en-US");
            _copyQueue.CopyFinished += Raise.Event<Action<string, string>>(TestBotName, "2.zip");
        });

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(2)));
        Assert.That(
            cut.FindAll("td[data-label='Размер']").Select(cell => cell.TextContent.Trim()),
            Is.EqualTo(new[] { "1,5 КиБ", "1,5 КиБ" }));
    }

    [Test]
    public async Task CopyFinished_ForAnotherBot_DoesNotReloadTheList()
    {
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));

        _copyQueue.CopyFinished += Raise.Event<Action<string, string>>("OtherBot", "2.zip");
        // The card reloads on its dispatcher, which runs work in the order queued: a reload would be over by now.
        await cut.InvokeAsync(() => { });

        _ = _catalog.Received(1).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Dispose_UnsubscribesFromCopyFinished()
    {
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll("td.cell-mono"), Has.Count.EqualTo(1)));

        await _context.DisposeComponentsAsync();

        _copyQueue.Received(1).CopyFinished += Arg.Any<Action<string, string>>();
        _copyQueue.Received(1).CopyFinished -= Arg.Any<Action<string, string>>();
    }

    private IRenderedComponent<DashboardBackups> RenderCard() =>
        _context.Render<DashboardBackups>(parameters => parameters.Add(x => x.BotName, TestBotName));

    private static BackupEntry Entry(string name, BackupLocation location) => new()
    {
        Name = name,
        Size = 1024,
        Date = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc),
        Location = location
    };
}
