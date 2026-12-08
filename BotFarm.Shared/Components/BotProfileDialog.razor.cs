using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// Edits a bot's Telegram profile: its photo, the name, short description and description of one entry, the
/// default entry or one of the bot's languages, chosen in a language menu, and three behaviour settings: whether the
/// bot can be added to groups, group privacy mode and inline mode. Each text shows its length against its limit, and
/// only the texts and settings the administrator changed are sent, the texts first. After a save every changed text
/// and the settings are reported as saved or not saved: a text Telegram did not accept keeps the administrator's
/// input with the reason, the other texts show what Telegram reports, and settings Telegram did not accept keep the
/// administrator's ticks with the reason. The dialog closes when every changed text and the changed settings were
/// saved, and asks before it is closed with changes that were not saved or switched to another entry with texts
/// that were not saved. The photo is changed apart from the texts and settings: a chosen JPEG or PNG file of up to
/// 10 MB is uploaded, or the current photo is removed after a confirmation, and the dialog stays open and shows the
/// photo Telegram reports afterwards.
/// </summary>
/// <remarks>
/// <para>
/// The dialog draws its own title with a close button. That button and Cancel are the only ways to close it without
/// saving, and both ask first; neither the Escape key nor a click outside closes it.
/// </para>
/// <para>
/// An input holds the entry's own text. For a language, a text that falls back to the default one has an empty
/// input with the default text as its placeholder, and leaving it empty changes nothing. Choosing another entry
/// reads it from Telegram; when that fails the dialog stays on the entry it shows and says why.
/// </para>
/// <para>
/// The behaviour settings are the same for every entry. Their checkboxes start from the profile the dialog opens
/// for and keep what the administrator ticked when another entry is chosen. The settings that changed are sent
/// together, so they are saved or not saved as one item.
/// </para>
/// <para>
/// The photo is the same for every entry. It is read when the dialog opens and after each accepted change of it,
/// and not when another entry is chosen; until it is read, and when the bot has none, the first letter of the name
/// stands in for it. A chosen file is checked by its content type and size before it is read, and read into memory
/// only when the administrator uploads it. Removing is offered only while a photo is shown.
/// </para>
/// </remarks>
public partial class BotProfileDialog : DashboardComponentBase, IDisposable
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = false,
        CloseOnEscapeKey = false,
        BackdropClick = false,
    };

    private static readonly DialogOptions ConfirmationOptions = new()
    {
        MaxWidth = MaxWidth.ExtraSmall,
        BackdropClick = false,
    };

    /// <summary>
    /// The content types of the files that can be uploaded as the photo.
    /// </summary>
    private static readonly string[] PhotoContentTypes = ["image/jpeg", "image/png"];

    private readonly CancellationTokenSource _disposal = new();
    private readonly CancellationToken _cancellation;
    private bool _disposed;

    public BotProfileDialog()
    {
        _cancellation = _disposal.Token;
    }

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The profile entry the dialog opens for, as last read from Telegram; its texts prefill the inputs and its
    /// behaviour settings the checkboxes.
    /// </summary>
    [Parameter, EditorRequired]
    public BotProfileView InitialProfile { get; set; } = default!;

    /// <summary>
    /// The profile entry the dialog edits, as last read from Telegram.
    /// </summary>
    protected BotProfileView Profile { get; private set; } = default!;

    /// <summary>
    /// The entries the dialog can be switched to: the default entry followed by the bot's languages.
    /// </summary>
    protected IReadOnlyList<BotProfileLanguage> Languages { get; private set; } = [];

    [Inject] protected IBotProfileService ProfileService { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<BotProfileDialog> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<BotProfileDialog> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    /// <summary>
    /// The three texts in the order they are shown and sent.
    /// </summary>
    protected IReadOnlyList<TextField> Fields { get; private set; } = [];

    /// <summary>
    /// The behaviour settings in the order they are shown.
    /// </summary>
    protected IReadOnlyList<SettingToggle> Toggles { get; private set; } = [];

    /// <summary>
    /// Whether the last save changed the behaviour settings.
    /// </summary>
    protected bool SettingsSaved { get; private set; }

    /// <summary>
    /// Why the last save did not change the behaviour settings, or <see langword="null"/> when it did or did not
    /// try.
    /// </summary>
    protected BotProfileFailure? SettingsFailure { get; private set; }

    /// <summary>
    /// Whether a save is in progress.
    /// </summary>
    protected bool Saving { get; private set; }

    /// <summary>
    /// Whether another entry is being read from Telegram.
    /// </summary>
    protected bool Switching { get; private set; }

    /// <summary>
    /// Whether the photo is being uploaded or removed.
    /// </summary>
    protected bool ChangingPhoto { get; private set; }

    /// <summary>
    /// Whether the dialog is waiting for Telegram, so its inputs and actions are disabled.
    /// </summary>
    protected bool Busy => Saving || Switching || ChangingPhoto;

    /// <summary>
    /// The bot's current photo as a data URL, or <see langword="null"/> while the dialog has none to show.
    /// </summary>
    protected string? PhotoUrl { get; private set; }

    /// <summary>
    /// Whether the dialog shows a current photo, so it can be removed.
    /// </summary>
    protected bool HasPhoto => PhotoUrl is not null;

    /// <summary>
    /// The first letter of the name of the entry the dialog edits, shown while there is no photo to show.
    /// </summary>
    protected string Initial => DashboardBotProfile.InitialOf(Profile.Name.Value);

    /// <summary>
    /// The file chosen to become the photo, or <see langword="null"/> when none is chosen or the chosen one was
    /// not accepted.
    /// </summary>
    protected IBrowserFile? ChosenPhoto { get; private set; }

    /// <summary>
    /// Why the chosen file was not accepted or the last change of the photo was not made, or
    /// <see langword="null"/> when there is nothing to report.
    /// </summary>
    protected string? PhotoError { get; private set; }

    /// <summary>
    /// Identifies the file input. It changes after an upload, which gives the dialog an empty input, so the same
    /// file can be chosen again.
    /// </summary>
    protected int PhotoInputKey { get; private set; }

    /// <summary>
    /// Whether a file is chosen and can be uploaded now.
    /// </summary>
    protected bool CanUploadPhoto => !Busy && ChosenPhoto is not null;

    /// <summary>
    /// The classes that draw the file input's label as a button.
    /// </summary>
    protected string ChooseClass =>
        "mud-button-root mud-button mud-button-outlined mud-button-outlined-primary mud-button-outlined-size-small "
        + (Busy ? "profile-photo-choose profile-photo-choose--disabled" : "profile-photo-choose");

    /// <summary>
    /// The names of the texts the last save changed, with the behaviour settings as one name when it changed them,
    /// or <see langword="null"/> when it changed nothing or the dialog has nothing to report.
    /// </summary>
    protected string? SavedTexts { get; private set; }

    /// <summary>
    /// The names of the texts the last save could not change, with the behaviour settings as one name when it could
    /// not change them, or <see langword="null"/> when there are none.
    /// </summary>
    protected string? NotSavedTexts { get; private set; }

    /// <summary>
    /// Why the last save was not carried out at all, or why the chosen entry could not be opened.
    /// </summary>
    protected IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>
    /// Whether an input differs from the entry's own text as Telegram has it.
    /// </summary>
    protected bool HasTextChanges => Fields.Any(IsChanged);

    /// <summary>
    /// Whether a checkbox differs from the behaviour setting as Telegram has it.
    /// </summary>
    protected bool HasSettingChanges => Toggles.Any(toggle => toggle.IsChanged);

    /// <summary>
    /// Whether the dialog can be saved: a text or a behaviour setting changed, every text fits its limit and the
    /// default entry has a name.
    /// </summary>
    protected bool CanSave =>
        !Busy
        && (HasTextChanges || HasSettingChanges)
        && !Fields.Any(text => IsTooLong(text) || IsNameMissing(text));

    /// <summary>
    /// Opens the dialog for one entry of a bot's profile.
    /// </summary>
    /// <param name="dialogService">Shows the dialog.</param>
    /// <param name="localizer">A localizer of the BotFarm.Shared texts, for the dialog title.</param>
    /// <param name="botName">The bot whose profile is edited.</param>
    /// <param name="profile">
    /// The entry the dialog opens for, as last read from Telegram. The administrator can switch to another entry
    /// of the bot inside the dialog.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the dialog closed because every changed text and the changed behaviour settings
    /// were saved; <see langword="false"/> when the administrator closed it, which can be after some of them were
    /// saved.
    /// </returns>
    public static async Task<bool> ShowAsync(
        IDialogService dialogService,
        IStringLocalizer localizer,
        string botName,
        BotProfileView profile)
    {
        var parameters = new DialogParameters<BotProfileDialog>
        {
            { x => x.BotName, botName },
            { x => x.InitialProfile, profile },
        };

        var dialog = await dialogService.ShowAsync<BotProfileDialog>(
            localizer["BotProfileDialog.Title", botName],
            parameters,
            DialogOptions);
        var result = await dialog.Result;
        return result is { Canceled: false };
    }

    protected override Task OnInitializedAsync()
    {
        Languages = ProfileService.GetLanguages(BotName);
        Show(InitialProfile);
        Toggles =
        [
            new SettingToggle(
                "profile-setting-groups",
                "BotProfileDialog.Settings.Groups",
                InitialProfile.Settings.CanJoinGroups),
            new SettingToggle(
                "profile-setting-privacy",
                "BotProfileDialog.Settings.Privacy",
                SettingToggle.PrivacyMode(InitialProfile.Settings.CanReadAllGroupMessages)),
            new SettingToggle(
                "profile-setting-inline",
                "BotProfileDialog.Settings.Inline",
                InitialProfile.Settings.SupportsInlineQueries),
        ];
        PhotoUrl = ProfileService.GetKnownPhoto(BotName) is { } known ? DashboardBotProfile.PhotoUrlOf(known) : null;
        return LoadPhoto();
    }

    /// <summary>
    /// Makes <paramref name="profile"/> the entry the dialog edits and fills the inputs with its own texts.
    /// </summary>
    private void Show(BotProfileView profile)
    {
        Profile = profile;
        Fields =
        [
            new TextField(BotProfileField.Name, BotProfileRules.MaxNameLength, 1, "profile-field-name", profile.Name),
            new TextField(
                BotProfileField.ShortDescription,
                BotProfileRules.MaxShortDescriptionLength,
                2,
                "profile-field-short-description",
                profile.ShortDescription),
            new TextField(
                BotProfileField.Description,
                BotProfileRules.MaxDescriptionLength,
                6,
                "profile-field-description",
                profile.Description),
        ];
    }

    /// <summary>
    /// The localized name of a text, or of the behaviour settings as one item.
    /// </summary>
    protected string Label(BotProfileField field) => field switch
    {
        BotProfileField.Name => L["BotProfile.Name"],
        BotProfileField.ShortDescription => L["BotProfile.ShortDescription"],
        BotProfileField.Settings => L["BotProfileDialog.Settings"],
        _ => L["BotProfile.Description"],
    };

    /// <summary>
    /// The localized note on where users see a text.
    /// </summary>
    protected string Note(BotProfileField field) => field switch
    {
        BotProfileField.Name => L["BotProfile.Name.Note"],
        BotProfileField.ShortDescription => L["BotProfile.ShortDescription.Note"],
        _ => L["BotProfile.Description.Note"],
    };

    /// <summary>
    /// The length of the input as it would be sent, without leading and trailing white space.
    /// </summary>
    protected static int Length(TextField field) => BotProfileRules.Normalize(field.Input).Length;

    protected static bool IsTooLong(TextField field) => Length(field) > field.MaxLength;

    /// <summary>
    /// What is wrong with a text: it is too long, it is the default entry's empty name, or Telegram did not accept
    /// it in the last save. <see langword="null"/> when nothing is.
    /// </summary>
    protected string? ErrorText(TextField field)
    {
        if (IsTooLong(field))
        {
            return L["BotProfileDialog.TooLong", field.MaxLength];
        }

        if (IsNameMissing(field))
        {
            return L["BotProfileDialog.NameRequired"];
        }

        return field.Failure is { } failure
            ? L["BotProfileDialog.Field.NotSaved", L.FailureText(failure)].Value
            : null;
    }

    /// <summary>
    /// Takes what the administrator typed and drops the text's result of the last save, which was about another
    /// input.
    /// </summary>
    protected void SetInput(TextField field, string? value)
    {
        field.Input = value ?? string.Empty;
        field.Failure = null;
        field.Saved = false;
    }

    private static bool IsChanged(TextField field) =>
        !string.Equals(BotProfileRules.Normalize(field.Input), field.Current, StringComparison.Ordinal);

    private bool IsNameMissing(TextField field) =>
        field.Field == BotProfileField.Name && Profile.Language.Code.Length == 0 && Length(field) == 0;

    private static string? Changed(TextField field) => IsChanged(field) ? field.Input : null;

    /// <summary>
    /// Takes what the administrator ticked and drops the settings' result of the last save, which was about other
    /// ticks.
    /// </summary>
    protected void SetChecked(SettingToggle toggle, bool value)
    {
        toggle.Checked = value;
        SettingsSaved = false;
        SettingsFailure = null;
    }

    /// <summary>
    /// What is wrong with the behaviour settings: Telegram did not accept them in the last save.
    /// <see langword="null"/> when nothing is.
    /// </summary>
    protected string? SettingsErrorText => SettingsFailure is { } failure
        ? L["BotProfileDialog.Field.NotSaved", L.FailureText(failure)].Value
        : null;

    /// <summary>
    /// Whether an input is left empty for a text that falls back, so the language keeps using the default text.
    /// </summary>
    protected static bool UsesDefault(TextField field) => field.DefaultText is not null && Length(field) == 0;

    /// <summary>
    /// Sends the changed texts and then the changed behaviour settings, and shows the result of each. The settings
    /// are not sent when the texts were not handled at all.
    /// </summary>
    protected async Task Save()
    {
        if (!CanSave)
        {
            return;
        }

        Saving = true;
        Problems = [];
        SavedTexts = null;
        NotSavedTexts = null;
        var outcomes = new List<BotProfileFieldOutcome>();
        try
        {
            var changedBy = await AuthenticationStateProvider.GetUserNameAsync();
            if ((!HasTextChanges || await SaveTexts(changedBy, outcomes)) && HasSettingChanges)
            {
                await SaveSettings(changedBy, outcomes);
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The dialog is gone, so there is nothing to report to.
            return;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Saving the Telegram profile of {BotName} failed.", BotName);
            Problems = [L["BotProfileDialog.Error"]];
        }
        finally
        {
            Saving = false;
        }

        ShowSummary(outcomes);
    }

    /// <summary>
    /// Sends the changed texts and shows what Telegram has afterwards.
    /// </summary>
    /// <param name="changedBy">The administrator making the change.</param>
    /// <param name="outcomes">Takes the outcome of each text that was sent.</param>
    /// <returns>Whether the texts were handled; otherwise the reason is in <see cref="Problems"/>.</returns>
    private async Task<bool> SaveTexts(string changedBy, List<BotProfileFieldOutcome> outcomes)
    {
        var change = new BotProfileTextChange
        {
            LanguageCode = Profile.Language.Code,
            Name = Changed(Fields[0]),
            ShortDescription = Changed(Fields[1]),
            Description = Changed(Fields[2]),
            ChangedBy = changedBy
        };

        switch (await ProfileService.SaveTextsAsync(BotName, change, _disposal.Token))
        {
            case BotProfileSaveResult.Completed completed:
                ShowOutcomes(completed);
                outcomes.AddRange(completed.Outcomes);
                return true;
            case BotProfileSaveResult.Rejected rejected:
                Problems = rejected.Problems.Select(ProblemText).ToList();
                return false;
            default:
                Problems = [L["Common.NotConfigured"]];
                return false;
        }
    }

    /// <summary>
    /// Sends the behaviour settings whose checkboxes changed, in one change. Accepted settings become what the
    /// checkboxes are compared with; refused ones leave the ticks and get their reason.
    /// </summary>
    /// <param name="changedBy">The administrator making the change.</param>
    /// <param name="outcomes">Takes the outcome of the settings when they were sent.</param>
    private async Task SaveSettings(string changedBy, List<BotProfileFieldOutcome> outcomes)
    {
        SettingsSaved = false;
        SettingsFailure = null;
        var change = new BotProfileSettingsChange
        {
            CanJoinGroups = Toggles[0].Changed,
            CanReadAllGroupMessages = Toggles[1].Changed is { } privacyMode
                ? SettingToggle.PrivacyMode(privacyMode)
                : null,
            SupportsInlineQueries = Toggles[2].Changed,
            ChangedBy = changedBy
        };

        switch (await ProfileService.SaveSettingsAsync(BotName, change, _disposal.Token))
        {
            case BotProfileSettingsResult.Completed { Outcome: var outcome }:
                outcomes.Add(outcome);
                SettingsSaved = outcome.Saved;
                SettingsFailure = outcome.Saved ? null : outcome.Failure;
                if (outcome.Saved)
                {
                    foreach (var toggle in Toggles)
                    {
                        toggle.Current = toggle.Checked;
                    }
                }

                break;
            default:
                Problems = [L["Common.NotConfigured"]];
                break;
        }
    }

    /// <summary>
    /// Shows what Telegram has after a save of the texts. A text that was not saved keeps its input and gets its
    /// reason; every other input becomes the entry's own text as Telegram reports it.
    /// </summary>
    private void ShowOutcomes(BotProfileSaveResult.Completed completed)
    {
        var reported = (completed.Profile as BotProfileLoadResult.Loaded)?.View;
        foreach (var field in Fields)
        {
            var outcome = completed.Outcomes.FirstOrDefault(candidate => candidate.Field == field.Field);
            var submitted = BotProfileRules.Normalize(field.Input);
            field.Saved = outcome is { Saved: true };
            field.Failure = outcome is { Saved: false } ? outcome.Failure : null;
            if (reported is not null)
            {
                field.Take(TextOf(reported, field.Field));
            }
            else if (field.Saved)
            {
                field.Current = submitted;
            }

            if (outcome is not { Saved: false })
            {
                field.Input = field.Current;
            }
        }
    }

    /// <summary>
    /// Ends a save. Closes the dialog with a confirmation that names what was saved when every changed text and the
    /// changed settings were saved; otherwise names what was saved and what was not and leaves the dialog open.
    /// </summary>
    /// <param name="outcomes">The outcomes of the texts and the settings that were sent.</param>
    private void ShowSummary(List<BotProfileFieldOutcome> outcomes)
    {
        var saved = Names(outcomes.Where(outcome => outcome.Saved));
        var notSaved = Names(outcomes.Where(outcome => !outcome.Saved));
        if (Problems.Count == 0 && saved is not null && notSaved is null)
        {
            Snackbar.Add(L["BotProfileDialog.Saved", BotName, saved], Severity.Success);
            MudDialog.Close(DialogResult.Ok(true));
            return;
        }

        SavedTexts = saved;
        NotSavedTexts = notSaved;
    }

    /// <summary>
    /// The localized names of the texts of <paramref name="outcomes"/>, and of the behaviour settings as one name,
    /// or <see langword="null"/> when there are none.
    /// </summary>
    private string? Names(IEnumerable<BotProfileFieldOutcome> outcomes)
    {
        var names = outcomes.Select(outcome => Label(outcome.Field)).ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    private static BotProfileText TextOf(BotProfileView view, BotProfileField field) => field switch
    {
        BotProfileField.Name => view.Name,
        BotProfileField.ShortDescription => view.ShortDescription,
        _ => view.Description,
    };

    private string ProblemText(BotProfileProblem problem) => problem switch
    {
        { Kind: BotProfileProblemKind.NameRequired } => L["BotProfileDialog.NameRequired"],
        { Kind: BotProfileProblemKind.TooLong, Field: { } field } =>
            $"{Label(field)}: {L["BotProfileDialog.TooLong", Fields.First(candidate => candidate.Field == field).MaxLength]}",
        _ => L["BotProfileDialog.UnknownLanguage"],
    };

    /// <summary>
    /// Switches the dialog to another entry, after asking when it holds texts that were not saved, and reads
    /// that entry from Telegram. The dialog keeps the entry and the inputs it shows when the administrator
    /// declines or the entry cannot be read. The checkboxes of the behaviour settings stay as they are.
    /// </summary>
    /// <param name="languageCode">The code of the chosen entry; empty for the default entry.</param>
    protected async Task SelectLanguage(string languageCode)
    {
        if (Busy
            || string.Equals(languageCode, Profile.Language.Code, StringComparison.Ordinal)
            || !await ConfirmDiscard(HasTextChanges, "BotProfileDialog.Discard.SwitchMessage"))
        {
            return;
        }

        Switching = true;
        Problems = [];
        try
        {
            switch (await ProfileService.LoadAsync(BotName, languageCode, _disposal.Token))
            {
                case BotProfileLoadResult.Loaded loaded:
                    SavedTexts = null;
                    NotSavedTexts = null;
                    Show(loaded.View);
                    break;
                case BotProfileLoadResult.Unavailable unavailable:
                    Problems = [$"{L["BotProfile.LoadError"]} {L.FailureText(unavailable.Failure)}"];
                    break;
                case BotProfileLoadResult.NotConfigured:
                    Problems = [L["Common.NotConfigured"]];
                    break;
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The dialog is gone, so there is nothing to show the entry in.
        }
        catch (Exception exception)
        {
            Logger.LogError(
                exception,
                "The Telegram profile of {BotName} could not be loaded for language code '{LanguageCode}'.",
                BotName,
                languageCode);
            Problems = [L["BotProfile.LoadError"]];
        }
        finally
        {
            Switching = false;
        }
    }

    /// <summary>
    /// Closes the dialog, after asking when it holds texts or behaviour settings that were not saved.
    /// </summary>
    protected async Task RequestClose()
    {
        if (Busy || !await ConfirmDiscard(HasTextChanges || HasSettingChanges, "BotProfileDialog.Discard.Message"))
        {
            return;
        }

        MudDialog.Cancel();
    }

    /// <summary>
    /// Asks whether to discard the changes that were not saved.
    /// </summary>
    /// <param name="hasChanges">Whether there are changes the administrator would lose.</param>
    /// <param name="messageKey">The key of the question to ask.</param>
    /// <returns>
    /// <see langword="true"/> when there are no such changes or the administrator agreed to discard them.
    /// </returns>
    private async Task<bool> ConfirmDiscard(bool hasChanges, string messageKey)
    {
        if (!hasChanges)
        {
            return true;
        }

        var discard = await DialogService.ShowMessageBoxAsync(
            L["BotProfileDialog.Discard.Title"],
            L[messageKey],
            yesText: L["BotProfileDialog.Discard.Yes"],
            noText: L["BotProfileDialog.Discard.No"],
            options: ConfirmationOptions);
        return discard == true;
    }

    /// <summary>
    /// Reads the bot's current photo from Telegram and shows it, or the placeholder when there is none or it
    /// could not be read.
    /// </summary>
    private async Task LoadPhoto()
    {
        try
        {
            var photo = await ProfileService.LoadPhotoAsync(BotName, _cancellation);
            PhotoUrl = photo is null ? null : DashboardBotProfile.PhotoUrlOf(photo);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The dialog is gone, so there is nothing to show the photo in.
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "The profile photo of {BotName} could not be loaded.", BotName);
            PhotoUrl = null;
        }
    }

    /// <summary>
    /// Takes the file the administrator chose. A file that is not a JPEG or PNG image by its content type, or is
    /// larger than the size limit, is not taken and the accepted formats and size are shown instead.
    /// </summary>
    protected void ChoosePhoto(InputFileChangeEventArgs args)
    {
        PhotoError = null;
        ChosenPhoto = null;
        if (args.FileCount == 0)
        {
            return;
        }

        var file = args.GetMultipleFiles(args.FileCount)[0];
        if (file.Size > BotProfileRules.MaxPhotoBytes
            || !PhotoContentTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
        {
            PhotoError = L["BotProfileDialog.Photo.Unsupported"];
            return;
        }

        ChosenPhoto = file;
    }

    /// <summary>
    /// Reads the chosen file into memory, sends it as the bot's new photo and shows the result. After an accepted
    /// upload the dialog shows the photo Telegram reports and has no chosen file.
    /// </summary>
    protected async Task UploadPhoto()
    {
        if (!CanUploadPhoto || ChosenPhoto is not { } file)
        {
            return;
        }

        ChangingPhoto = true;
        PhotoError = null;
        try
        {
            using var content = new MemoryStream();
            await using (var stream = file.OpenReadStream(BotProfileRules.MaxPhotoBytes, _cancellation))
            {
                await stream.CopyToAsync(content, _cancellation);
            }

            var result = await ProfileService.SetPhotoAsync(
                BotName,
                content.ToArray(),
                await AuthenticationStateProvider.GetUserNameAsync(),
                _cancellation);
            if (await ShowPhotoResult(result, "BotProfileDialog.Photo.Saved", "BotProfileDialog.Photo.NotSaved"))
            {
                ChosenPhoto = null;
                PhotoInputKey++;
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The dialog is gone, so there is nothing to report to.
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Uploading the profile photo of {BotName} failed.", BotName);
            PhotoError = L["BotProfileDialog.Photo.Error"];
        }
        finally
        {
            ChangingPhoto = false;
        }
    }

    /// <summary>
    /// Removes the bot's photo after the administrator confirms, having been told that the dashboard cannot bring
    /// it back, and shows the result.
    /// </summary>
    protected async Task RemovePhoto()
    {
        if (Busy || !HasPhoto)
        {
            return;
        }

        var remove = await DialogService.ShowMessageBoxAsync(
            L["BotProfileDialog.Photo.Remove.Title"],
            L["BotProfileDialog.Photo.Remove.Message", BotName],
            yesText: L["BotProfileDialog.Photo.Remove.Yes"],
            noText: L["BotProfileDialog.Photo.Remove.No"],
            options: ConfirmationOptions);
        if (remove != true || Busy || _disposed)
        {
            return;
        }

        ChangingPhoto = true;
        PhotoError = null;
        try
        {
            var result = await ProfileService.RemovePhotoAsync(
                BotName,
                await AuthenticationStateProvider.GetUserNameAsync(),
                _cancellation);
            await ShowPhotoResult(result, "BotProfileDialog.Photo.Removed", "BotProfileDialog.Photo.NotRemoved");
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The dialog is gone, so there is nothing to report to.
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Removing the profile photo of {BotName} failed.", BotName);
            PhotoError = L["BotProfileDialog.Photo.Error"];
        }
        finally
        {
            ChangingPhoto = false;
        }
    }

    /// <summary>
    /// Shows the result of a change of the photo: a confirmation and the photo Telegram reports now when Telegram
    /// accepted it, and otherwise why it was not made.
    /// </summary>
    /// <param name="result">The result of the change.</param>
    /// <param name="doneKey">The key of the confirmation, which takes the bot name.</param>
    /// <param name="notDoneKey">The key of the message for a failed change, which takes the reason.</param>
    /// <returns>Whether Telegram accepted the change.</returns>
    private async Task<bool> ShowPhotoResult(BotProfilePhotoResult result, string doneKey, string notDoneKey)
    {
        switch (result)
        {
            case BotProfilePhotoResult.Completed { Outcome.Saved: true }:
                Snackbar.Add(L[doneKey, BotName], Severity.Success);
                await LoadPhoto();
                return true;
            case BotProfilePhotoResult.Completed { Outcome.Failure: { } failure }:
                PhotoError = L[notDoneKey, L.FailureText(failure)];
                break;
            case BotProfilePhotoResult.Rejected:
                PhotoError = L["BotProfileDialog.Photo.Unsupported"];
                break;
            case BotProfilePhotoResult.NotConfigured:
                PhotoError = L["Common.NotConfigured"];
                break;
            default:
                PhotoError = L["BotProfileDialog.Photo.Error"];
                break;
        }

        return false;
    }

    /// <summary>
    /// Stops the requests that are still in progress when the dialog is removed.
    /// </summary>
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _disposed = true;
        _disposal.Cancel();
        _disposal.Dispose();
    }

    /// <summary>
    /// One behaviour setting while it is edited, as its checkbox shows it.
    /// </summary>
    /// <param name="cssClass">The class that marks its checkbox in the dialog.</param>
    /// <param name="labelKey">The key of its label; the key of its note is the same with <c>.Note</c> added.</param>
    /// <param name="current">The setting as Telegram reports it.</param>
    protected sealed class SettingToggle(string cssClass, string labelKey, bool current)
    {
        public string CssClass { get; } = cssClass;

        public string LabelKey { get; } = labelKey;

        public string NoteKey { get; } = labelKey + ".Note";

        /// <summary>
        /// The setting as Telegram has it, which the checkbox is compared with.
        /// </summary>
        public bool Current { get; set; } = current;

        /// <summary>
        /// What the administrator ticked.
        /// </summary>
        public bool Checked { get; set; } = current;

        public bool IsChanged => Checked != Current;

        /// <summary>
        /// What the administrator ticked when it differs from what Telegram has; otherwise <see langword="null"/>.
        /// </summary>
        public bool? Changed => IsChanged ? Checked : null;

        /// <summary>
        /// Turns Telegram's "the bot receives every message of its groups" into "group privacy mode is on", and
        /// back: each is the opposite of the other.
        /// </summary>
        public static bool PrivacyMode(bool value) => !value;
    }

    /// <summary>
    /// One text of the profile while it is edited.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="maxLength">The longest value Telegram accepts for it.</param>
    /// <param name="lines">The number of lines its input shows.</param>
    /// <param name="cssClass">The class that marks its input in the dialog.</param>
    /// <param name="current">The text as Telegram reports it for the entry.</param>
    protected sealed class TextField(BotProfileField text, int maxLength, int lines, string cssClass, BotProfileText current)
    {
        public BotProfileField Field { get; } = text;

        public int MaxLength { get; } = maxLength;

        public int Lines { get; } = lines;

        public string CssClass { get; } = cssClass;

        /// <summary>
        /// The entry's own text as Telegram has it, which the input is compared with; empty for a text that
        /// falls back to the default one.
        /// </summary>
        public string Current { get; set; } = Own(current);

        /// <summary>
        /// The default text a language's text falls back to, shown while the input is empty; <see langword="null"/>
        /// when the entry has its own text.
        /// </summary>
        public string? DefaultText { get; private set; } = current.IsFallback ? current.Value : null;

        /// <summary>
        /// What the administrator typed.
        /// </summary>
        public string Input { get; set; } = Own(current);

        /// <summary>
        /// Why the last save did not change the text, or <see langword="null"/> when it did or did not try.
        /// </summary>
        public BotProfileFailure? Failure { get; set; }

        /// <summary>
        /// Whether the last save changed the text.
        /// </summary>
        public bool Saved { get; set; }

        /// <summary>
        /// Takes the text as Telegram reports it now, leaving the input as it is.
        /// </summary>
        public void Take(BotProfileText reported)
        {
            Current = Own(reported);
            DefaultText = reported.IsFallback ? reported.Value : null;
        }

        private static string Own(BotProfileText text) => text.IsFallback ? string.Empty : text.Value;
    }
}
