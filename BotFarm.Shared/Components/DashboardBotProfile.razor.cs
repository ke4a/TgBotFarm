using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace BotFarm.Shared.Components;

/// <summary>
/// Shows the selected bot's Telegram profile as Telegram reports it: its photo, ID, username, name, short
/// description and description. A language menu chooses the entry the
/// texts are shown for, the default one or one of the bot's languages, and a text a language does not have of its
/// own is shown as the default text with a mark. Opens <see cref="BotProfileDialog"/> to change the photo and the
/// texts of the selected entry.
/// </summary>
/// <remarks>
/// <para>
/// The texts are read from Telegram when the card is created, when another entry is chosen, on refresh, on retry
/// and after the edit dialog closes. While they are being read the card shows no texts but placeholders of the
/// size the loaded profile usually takes, so the cards below it stay where they are. Starting a load cancels the
/// one in progress, and disposing the card cancels its requests. The language menu is shown only for a configured
/// bot that has at least one language besides the default entry.
/// </para>
/// <para>
/// The photo is read apart from the texts, when the card is created, on refresh, on retry and after the edit
/// dialog closes, and not when another entry is chosen, because it is the same for every entry. The texts are
/// shown as soon as they arrive. While the photo is being read the avatar shows the photo the service already
/// knows for the bot, and the one Telegram reports once it arrives; when there is none to show, it shows the
/// first letter of the name.
/// </para>
/// </remarks>
public partial class DashboardBotProfile : DashboardComponentBase, IDisposable
{
    /// <summary>
    /// The description length above which the card shortens it and offers to show all of it.
    /// </summary>
    internal const int DescriptionPreviewLength = 140;

    /// <summary>
    /// The number of lines the shortened description shows.
    /// </summary>
    private const int DescriptionPreviewLines = 3;

    private readonly CancellationTokenSource _disposal = new();
    private CancellationTokenSource? _load;
    private CancellationTokenSource? _photoLoad;
    private BotProfileLoadResult? _result;
    private bool _disposed;

    [Inject] protected IBotProfileService ProfileService { get; set; } = default!;
    [Inject] protected ILogger<DashboardBotProfile> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardBotProfile> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    /// <summary>
    /// The entries the bot's texts can be shown for: the default entry followed by the bot's languages.
    /// </summary>
    protected IReadOnlyList<BotProfileLanguage> Languages { get; private set; } = [];

    /// <summary>
    /// The <see cref="BotProfileLanguage.Code"/> of the entry the card shows; empty for the default entry.
    /// </summary>
    protected string LanguageCode { get; private set; } = string.Empty;

    /// <summary>
    /// The loaded profile, or <see langword="null"/> while there is none to show.
    /// </summary>
    protected BotProfileView? View => (_result as BotProfileLoadResult.Loaded)?.View;

    /// <summary>
    /// Whether the profile is being read from Telegram.
    /// </summary>
    protected bool Loading => _load is not null;

    /// <summary>
    /// Whether the bot has no usable token, so it has no profile to read.
    /// </summary>
    protected bool NotConfigured => _result is BotProfileLoadResult.NotConfigured;

    /// <summary>
    /// Whether the card offers its header actions; a bot that is not configured has none.
    /// </summary>
    protected bool HasActions => !NotConfigured;

    /// <summary>
    /// The message shown while the profile could not be loaded: that it could not be loaded and, when Telegram
    /// was asked, the kind of failure with its error code and wait.
    /// </summary>
    protected string UnavailableMessage => _result is BotProfileLoadResult.Unavailable unavailable
        ? $"{L["BotProfile.LoadError"]} {L.FailureText(unavailable.Failure)}"
        : L["BotProfile.LoadError"];

    /// <summary>
    /// The bot ID known from the stored token, shown while the profile could not be loaded.
    /// </summary>
    protected long? UnavailableBotId => (_result as BotProfileLoadResult.Unavailable)?.TelegramBotId;

    /// <summary>
    /// Whether the whole description is shown instead of its first lines.
    /// </summary>
    protected bool DescriptionExpanded { get; private set; }

    /// <summary>
    /// Whether the description is long enough to be shortened.
    /// </summary>
    protected bool IsDescriptionLong =>
        View is { } view
        && (view.Description.Value.Length > DescriptionPreviewLength
            || view.Description.Value.Count(character => character == '\n') >= DescriptionPreviewLines);

    protected string DescriptionClass => IsDescriptionLong && !DescriptionExpanded
        ? "profile-value profile-description profile-description--clamped"
        : "profile-value profile-description";

    /// <summary>
    /// The first letter of the bot's name, shown in the avatar while there is no photo to show.
    /// </summary>
    protected string Initial => InitialOf(View?.Name.Value);

    /// <summary>
    /// The bot's photo as a data URL, or <see langword="null"/> while the card has none to show: the bot has no
    /// photo, or none is known while it is being read or after it could not be read.
    /// </summary>
    protected string? PhotoUrl { get; private set; }

    /// <summary>
    /// The text an avatar shows in place of a photo: the first letter of <paramref name="name"/> in upper case,
    /// or a question mark when there is no name.
    /// </summary>
    internal static string InitialOf(string? name)
    {
        return string.IsNullOrWhiteSpace(name)
            ? "?"
            : new StringInfo(name.Trim()).SubstringByTextElements(0, 1).ToUpper(CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// <paramref name="photo"/> as a data URL an image can show, so the browser needs no address at Telegram and
    /// never sees the bot token.
    /// </summary>
    internal static string PhotoUrlOf(BotProfilePhoto photo)
    {
        return "data:image/jpeg;base64," + Convert.ToBase64String(photo.Jpeg);
    }

    protected override Task OnInitializedAsync()
    {
        Languages = ProfileService.GetLanguages(BotName);
        return RefreshAsync();
    }

    /// <summary>
    /// Reads the selected entry's texts and the photo from Telegram, each on its own, so neither waits for the
    /// other.
    /// </summary>
    protected Task RefreshAsync()
    {
        return Task.WhenAll(LoadAsync(), LoadPhotoAsync());
    }

    /// <summary>
    /// Shows the texts of another entry: reads them from Telegram in place of a load that is still in progress.
    /// </summary>
    /// <param name="languageCode">The code of the chosen entry; empty for the default entry.</param>
    protected Task SelectLanguage(string languageCode)
    {
        LanguageCode = languageCode;
        return LoadAsync();
    }

    /// <summary>
    /// Reads the selected entry of the profile from Telegram, replacing a load that is still in progress. An
    /// answer to a replaced load is ignored. The card is drawn again as soon as the load ends.
    /// </summary>
    protected async Task LoadAsync()
    {
        if (_disposed)
        {
            return;
        }

        _load?.Cancel();
        var load = CancellationTokenSource.CreateLinkedTokenSource(_disposal.Token);
        _load = load;
        _result = null;
        DescriptionExpanded = false;
        try
        {
            var result = await ProfileService.LoadAsync(BotName, LanguageCode, load.Token);
            if (_load == load)
            {
                _result = result;
            }
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            // A newer load replaced this one, or the card was removed.
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "The Telegram profile of {BotName} could not be loaded.", BotName);
        }
        finally
        {
            if (_load == load)
            {
                _load = null;
            }

            load.Dispose();
            Redraw();
        }
    }

    /// <summary>
    /// Reads the bot's photo from Telegram, replacing a load of it that is still in progress. An answer to a
    /// replaced load is ignored. Until the photo arrives the card shows the one the service already knows for
    /// the bot, if any, and it is drawn again as soon as the load ends.
    /// </summary>
    protected async Task LoadPhotoAsync()
    {
        if (_disposed)
        {
            return;
        }

        _photoLoad?.Cancel();
        var load = CancellationTokenSource.CreateLinkedTokenSource(_disposal.Token);
        _photoLoad = load;
        PhotoUrl = ProfileService.GetKnownPhoto(BotName) is { } known ? PhotoUrlOf(known) : null;
        try
        {
            var photo = await ProfileService.LoadPhotoAsync(BotName, load.Token);
            if (_photoLoad == load)
            {
                PhotoUrl = photo is null ? null : PhotoUrlOf(photo);
            }
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            // A newer load replaced this one, or the card was removed.
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "The profile photo of {BotName} could not be loaded.", BotName);
        }
        finally
        {
            if (_photoLoad == load)
            {
                _photoLoad = null;
            }

            load.Dispose();
            Redraw();
        }
    }

    private void Redraw()
    {
        if (!_disposed)
        {
            StateHasChanged();
        }
    }

    /// <summary>
    /// Opens the edit dialog for the loaded entry and reads the selected entry and the photo again once it closes.
    /// </summary>
    protected async Task OpenDialog()
    {
        if (View is not { } view)
        {
            return;
        }

        await BotProfileDialog.ShowAsync(DialogService, L, BotName, view);
        await RefreshAsync();
    }

    protected void ToggleDescription() => DescriptionExpanded = !DescriptionExpanded;

    private Task CopyUsername(string username) =>
        CopyToClipboard("@" + username, L["BotProfile.Username"], Logger);

    private Task CopyId(long botId) =>
        CopyToClipboard(botId.ToString(CultureInfo.InvariantCulture), L["BotProfile.BotId"], Logger);

    /// <summary>
    /// Cancels the requests still in flight, so a removed card stops loading.
    /// </summary>
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _disposed = true;
        _disposal.Cancel();
        _disposal.Dispose();
    }
}
