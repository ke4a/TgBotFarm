using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor;
using MudBlazor.Services;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Opens <see cref="DeleteBackupDialog"/> in a dialog provider, as the backup card does, and checks the places it
/// offers and the choice it returns.
/// </summary>
[TestFixture]
public class DeleteBackupDialogTests : AdminUiTestFixture
{
    private const string BackupName = "20261128050000.zip";

    private BunitContext _context = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task ForBothPlaces_ShowsBothPlacesTicked()
    {
        var (provider, _) = await OpenAsync(BackupLocations.Server | BackupLocations.Remote);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".delete-from-server").TextContent, Does.Contain("From the server"));
            Assert.That(provider.Find(".delete-from-remote").TextContent, Does.Contain("From the SFTP server"));
            Assert.That(IsChecked(ServerBox(provider)), Is.True);
            Assert.That(IsChecked(RemoteBox(provider)), Is.True);
            Assert.That(DeleteButton(provider).HasAttribute("disabled"), Is.False);
        }
    }

    [TestCase("en-US", "From the server", "From the SFTP server")]
    [TestCase("ru-RU", null, null)]
    public async Task ForBothPlaces_NamesEachCheckboxByItsLabel(string culture, string? server, string? remote)
    {
        using var _ = new CultureScope(culture);
        var localizer = _context.Services.GetRequiredService<IStringLocalizer<DeleteBackupDialog>>();
        server ??= localizer["Backups.Delete.FromServer"];
        remote ??= localizer["Backups.Delete.FromRemote"];

        var (provider, _) = await OpenAsync(BackupLocations.Server | BackupLocations.Remote);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AccessibleName(ServerBox(provider)), Is.EqualTo(server));
            Assert.That(AccessibleName(RemoteBox(provider)), Is.EqualTo(remote));
        }
    }

    [Test]
    public async Task ForBothPlaces_WithNeitherTicked_CannotBeConfirmed()
    {
        var (provider, dialog) = await OpenAsync(BackupLocations.Server | BackupLocations.Remote);

        ServerBox(provider).Change(false);
        RemoteBox(provider).Change(false);

        provider.WaitForNUnitAssertion(() =>
            Assert.That(DeleteButton(provider).HasAttribute("disabled"), Is.True));
        // The disabled button swallows a click, so the confirmation goes to the handler the click would reach.
        await provider.InvokeAsync(() => provider.FindComponent<DeleteBackupDialog>().Instance.Confirm());
        Assert.That(dialog.Result.IsCompleted, Is.False);
    }

    [TestCase(false, true, BackupLocations.Remote)]
    [TestCase(true, false, BackupLocations.Server)]
    [TestCase(true, true, BackupLocations.Server | BackupLocations.Remote)]
    public async Task ForBothPlaces_ReturnsThePlacesLeftTicked(bool server, bool remote, BackupLocations expected)
    {
        var (provider, dialog) = await OpenAsync(BackupLocations.Server | BackupLocations.Remote);

        ServerBox(provider).Change(server);
        RemoteBox(provider).Change(remote);
        DeleteButton(provider).Click();

        var result = await dialog.Result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.Canceled, Is.False);
            Assert.That(result.Data, Is.EqualTo(expected));
        }
    }

    [TestCase(BackupLocations.Server, "from the server")]
    [TestCase(BackupLocations.Remote, "from the SFTP server")]
    public async Task ForOnePlace_AsksAPlainConfirmationNamingThePlace(BackupLocations stored, string place)
    {
        var (provider, _) = await OpenAsync(stored);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll("input[type='checkbox']"), Is.Empty);
            Assert.That(provider.Find(".delete-confirm").TextContent,
                Does.Contain(BackupName).And.Contain(place));
        }
    }

    [TestCase(BackupLocations.Server)]
    [TestCase(BackupLocations.Remote)]
    public async Task ForOnePlace_ReturnsThatPlace(BackupLocations stored)
    {
        var (provider, dialog) = await OpenAsync(stored);

        DeleteButton(provider).Click();

        var result = await dialog.Result;
        Assert.That(result!.Data, Is.EqualTo(stored));
    }

    [Test]
    public async Task Cancel_ClosesWithoutAChoice()
    {
        var (provider, dialog) = await OpenAsync(BackupLocations.Server | BackupLocations.Remote);

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        var result = await dialog.Result;
        Assert.That(result!.Canceled, Is.True);
    }

    [Test]
    public async Task ShowAsync_ReturnsTheChosenPlaces()
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = _context.Services.GetRequiredService<IStringLocalizer<DeleteBackupDialog>>();

        var choice = provider.InvokeAsync(() => DeleteBackupDialog.ShowAsync(
            dialogService, localizer, BackupName, BackupLocations.Server | BackupLocations.Remote));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".delete-from-remote input"), Has.Count.EqualTo(1)));
        RemoteBox(provider).Change(false);
        DeleteButton(provider).Click();

        Assert.That(await choice, Is.EqualTo(BackupLocations.Server));
    }

    [Test]
    public async Task ShowAsync_WhenCancelled_ReturnsNone()
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = _context.Services.GetRequiredService<IStringLocalizer<DeleteBackupDialog>>();

        var choice = provider.InvokeAsync(() => DeleteBackupDialog.ShowAsync(
            dialogService, localizer, BackupName, BackupLocations.Server));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".delete-confirm"), Has.Count.EqualTo(1)));
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        Assert.That(await choice, Is.EqualTo(BackupLocations.None));
    }

    private async Task<(IRenderedComponent<MudDialogProvider> Provider, IDialogReference Dialog)> OpenAsync(
        BackupLocations stored)
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<DeleteBackupDialog>
        {
            { x => x.BackupName, BackupName },
            { x => x.Stored, stored },
        };
        var dialog = await provider.InvokeAsync(() => dialogService.ShowAsync<DeleteBackupDialog>("Delete backup", parameters));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".mud-dialog-content"), Has.Count.EqualTo(1)));

        return (provider, dialog);
    }

    private static IElement ServerBox(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".delete-from-server input");

    private static IElement RemoteBox(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".delete-from-remote input");

    /// <summary>
    /// The accessible name of <paramref name="input"/>: its <c>aria-label</c>, the text of the elements named by its
    /// <c>aria-labelledby</c>, or the text of the <c>label</c> that is associated with it, in that order.
    /// </summary>
    private static string? AccessibleName(IElement input)
    {
        if (input.GetAttribute("aria-label") is { Length: > 0 } ariaLabel)
        {
            return ariaLabel.Trim();
        }

        if (input.GetAttribute("aria-labelledby") is { Length: > 0 } labelledBy)
        {
            var root = input.Ancestors<IElement>().Last();
            return string.Join(" ", labelledBy.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => root.QuerySelector($"[id='{id}']")?.TextContent.Trim()));
        }

        return ((IHtmlInputElement)input).Labels.FirstOrDefault()?.TextContent.Trim();
    }

    private static bool IsChecked(IElement checkbox) => ((IHtmlInputElement)checkbox).IsChecked;

    private static IElement DeleteButton(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Delete");
}
