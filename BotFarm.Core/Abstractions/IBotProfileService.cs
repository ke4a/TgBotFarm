using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reads and changes the Telegram profile of registered bots: its texts, its photo and its behaviour settings.
/// </summary>
public interface IBotProfileService
{
    /// <summary>
    /// The entries the bot's profile can be read and changed for: the default entry followed by the bot's languages.
    /// </summary>
    IReadOnlyList<BotProfileLanguage> GetLanguages(string botName);

    /// <summary>
    /// Reads the bot's profile from Telegram for one entry.
    /// </summary>
    /// <param name="languageCode">The <see cref="BotProfileLanguage.Code"/> of an entry from
    /// <see cref="GetLanguages"/>; empty for the default entry.</param>
    /// <returns>The profile, or why it could not be read. A failed request to Telegram does not throw.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="languageCode"/> is not an entry of <see cref="GetLanguages"/>.
    /// </exception>
    Task<BotProfileLoadResult> LoadAsync(
        string botName,
        string languageCode,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the texts of one entry of the bot's profile and reads the profile again. Texts that are not set are left
    /// as they are.
    /// </summary>
    /// <returns>
    /// <see cref="BotProfileSaveResult.Completed"/> with one outcome per text set in the change; with any other result
    /// nothing was sent to Telegram.
    /// </returns>
    /// <remarks>
    /// A text Telegram refuses does not stop the others. A language's text that is empty or equal to the default
    /// entry's text removes the language's own text, so the language uses the default one.
    /// </remarks>
    Task<BotProfileSaveResult> SaveTextsAsync(
        string botName,
        BotProfileTextChange change,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the bot's current profile photo from Telegram. A failed request does not throw.
    /// </summary>
    /// <returns>
    /// The photo, or <see langword="null"/> when the bot has no photo or no usable token. When the photo could not be
    /// loaded, the result is what <see cref="GetKnownPhoto"/> gives.
    /// </returns>
    Task<BotProfilePhoto?> LoadPhotoAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// The bot's profile photo as <see cref="LoadPhotoAsync"/> last read it, without a Telegram request.
    /// </summary>
    /// <returns>
    /// The photo, which Telegram may have replaced since, or <see langword="null"/> when none is known.
    /// </returns>
    BotProfilePhoto? GetKnownPhoto(string botName);

    /// <summary>
    /// Makes an image file the bot's profile photo.
    /// </summary>
    /// <param name="photo">The bytes of a JPEG or PNG file of at most 10 MB; anything else is
    /// <see cref="BotProfileChangeResult.Rejected"/>.</param>
    Task<BotProfileChangeResult> SetPhotoAsync(
        string botName,
        byte[] photo,
        string changedBy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the bot's profile photo. The removed photo cannot be read again.
    /// </summary>
    Task<BotProfileChangeResult> RemovePhotoAsync(
        string botName,
        string changedBy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the bot's behaviour settings. Settings that are not set are left as they are; the others are accepted or
    /// refused together.
    /// </summary>
    Task<BotProfileChangeResult> SaveSettingsAsync(
        string botName,
        BotProfileSettingsChange change,
        CancellationToken cancellationToken = default);
}
