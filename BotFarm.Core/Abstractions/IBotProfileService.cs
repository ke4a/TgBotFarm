using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reads and changes the Telegram profile of registered bots: its texts, its photo and its behaviour settings. No
/// call changes whether a bot is enabled, its webhook or any stored data.
/// </summary>
public interface IBotProfileService
{
    /// <summary>
    /// The entries the registered bot's profile can be read and changed for: the default entry followed by
    /// the bot's languages. Makes no Telegram request.
    /// </summary>
    IReadOnlyList<BotProfileLanguage> GetLanguages(string botName);

    /// <summary>
    /// Reads the registered bot's profile from Telegram for one entry.
    /// </summary>
    /// <param name="botName">The bot whose profile is read.</param>
    /// <param name="languageCode">
    /// The <see cref="BotProfileLanguage.Code"/> of an entry from <see cref="GetLanguages"/>; empty for
    /// the default entry.
    /// </param>
    /// <param name="cancellationToken">Stops the requests to Telegram.</param>
    /// <returns>
    /// <see cref="BotProfileLoadResult.Loaded"/> with the view for that entry,
    /// <see cref="BotProfileLoadResult.NotConfigured"/> when the bot has no usable token, or
    /// <see cref="BotProfileLoadResult.Unavailable"/> with the stored bot ID and the failure when Telegram
    /// could not be reached or refused a request.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="languageCode"/> is not an entry of <see cref="GetLanguages"/>.
    /// </exception>
    Task<BotProfileLoadResult> LoadAsync(
        string botName,
        string languageCode,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the texts of one entry of the registered bot's profile and reads the profile again.
    /// </summary>
    /// <param name="botName">The bot whose profile is changed.</param>
    /// <param name="change">
    /// The texts to change, the entry they belong to and the administrator making the change. Texts that are
    /// not set are left as they are.
    /// </param>
    /// <param name="cancellationToken">Stops the requests to Telegram.</param>
    /// <returns>
    /// <see cref="BotProfileSaveResult.NotConfigured"/> when the bot has no usable token,
    /// <see cref="BotProfileSaveResult.Rejected"/> with the problems when the change breaks a rule, or
    /// <see cref="BotProfileSaveResult.Completed"/> with one outcome per text set in the change and the profile
    /// read from Telegram after the last request. Nothing is sent in the first two cases.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The texts are sent without leading and trailing white space, in the order name, short description,
    /// description. A text Telegram refuses does not stop the texts after it.
    /// </para>
    /// <para>
    /// A text of a language that is empty or equal to the default entry's text removes the language's own
    /// text, so the language uses the default one. When the default entry's texts cannot be read, nothing is sent
    /// and every text set in the change is reported as not saved with that failure.
    /// </para>
    /// <para>
    /// One deadline covers all the requests that change a text. A text that was not sent or not answered
    /// before it passes is reported as <see cref="BotProfileFailureKind.TimedOut"/>. Reading the profile
    /// afterwards is not under that deadline.
    /// </para>
    /// </remarks>
    Task<BotProfileSaveResult> SaveTextsAsync(
        string botName,
        BotProfileTextChange change,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the registered bot's current profile photo from Telegram.
    /// </summary>
    /// <param name="botName">The bot whose photo is read.</param>
    /// <param name="cancellationToken">Stops the requests to Telegram.</param>
    /// <returns>
    /// The photo, or <see langword="null"/> when the bot has no photo or has no usable token. When the photo
    /// could not be loaded, the result is what <see cref="GetKnownPhoto"/> gives. A failed request to Telegram
    /// does not throw.
    /// </returns>
    Task<BotProfilePhoto?> LoadPhotoAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives the registered bot's profile photo as <see cref="LoadPhotoAsync"/> last read it. Makes no Telegram
    /// request.
    /// </summary>
    /// <param name="botName">The bot whose photo is wanted.</param>
    /// <returns>
    /// The photo, which Telegram may have replaced since, or <see langword="null"/> when none is known: no photo
    /// was read for the bot's Telegram account yet, the last read found none, the photo was set or removed
    /// through this service since the last read, or the bot has no usable token.
    /// </returns>
    BotProfilePhoto? GetKnownPhoto(string botName);

    /// <summary>
    /// Makes an image file the registered bot's profile photo.
    /// </summary>
    /// <param name="botName">The bot whose photo is changed.</param>
    /// <param name="photo">The bytes of a JPEG or PNG file of at most 10 MB. They are sent as they are.</param>
    /// <param name="changedBy">User name of the authenticated administrator making the change.</param>
    /// <param name="cancellationToken">Stops the request to Telegram.</param>
    /// <returns>
    /// <see cref="BotProfileChangeResult.NotConfigured"/> when the bot has no usable token,
    /// <see cref="BotProfileChangeResult.Rejected"/> when <paramref name="photo"/> is not a JPEG or PNG file or is
    /// larger than 10 MB, or <see cref="BotProfileChangeResult.Completed"/> with the outcome for
    /// <see cref="BotProfileField.Photo"/>. Nothing is sent in the first two cases.
    /// </returns>
    Task<BotProfileChangeResult> SetPhotoAsync(
        string botName,
        byte[] photo,
        string changedBy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the registered bot's profile photo. The removed photo cannot be read again.
    /// </summary>
    /// <param name="botName">The bot whose photo is removed.</param>
    /// <param name="changedBy">User name of the authenticated administrator making the change.</param>
    /// <param name="cancellationToken">Stops the request to Telegram.</param>
    /// <returns>
    /// <see cref="BotProfileChangeResult.NotConfigured"/> when the bot has no usable token; otherwise
    /// <see cref="BotProfileChangeResult.Completed"/> with the outcome for <see cref="BotProfileField.Photo"/>.
    /// </returns>
    Task<BotProfileChangeResult> RemovePhotoAsync(
        string botName,
        string changedBy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the registered bot's behaviour settings: whether it can be added to groups, whether it receives
    /// every message of its groups, and whether it can be called from any chat.
    /// </summary>
    /// <param name="botName">The bot whose settings are changed.</param>
    /// <param name="change">
    /// The settings to change and the administrator making the change. Settings that are not set are left as
    /// they are.
    /// </param>
    /// <param name="cancellationToken">Stops the request to Telegram.</param>
    /// <returns>
    /// <see cref="BotProfileChangeResult.NotConfigured"/> when the bot has no usable token; otherwise
    /// <see cref="BotProfileChangeResult.Completed"/> with the outcome for <see cref="BotProfileField.Settings"/>.
    /// The settings in the change are accepted or refused together. A change with no setting set is reported as
    /// saved and nothing is sent.
    /// </returns>
    Task<BotProfileChangeResult> SaveSettingsAsync(
        string botName,
        BotProfileSettingsChange change,
        CancellationToken cancellationToken = default);
}
