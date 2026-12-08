namespace BotFarm.Core.Models;

/// <summary>
/// A bot's current profile photo as Telegram reports it.
/// </summary>
/// <param name="Jpeg">The bytes of the photo as a JPEG image, in a size suited to an avatar.</param>
public sealed record BotProfilePhoto(byte[] Jpeg);

/// <summary>
/// Rule a submitted profile photo breaks.
/// </summary>
public enum BotProfilePhotoProblem
{
    /// <summary>The file is neither a JPEG nor a PNG image.</summary>
    UnsupportedFormat,

    /// <summary>The file is larger than the size limit.</summary>
    TooLarge
}

/// <summary>
/// Outcome of setting or removing a bot's profile photo.
/// </summary>
public abstract record BotProfilePhotoResult
{
    private BotProfilePhotoResult()
    {
    }

    /// <summary>
    /// The change was sent to Telegram.
    /// </summary>
    /// <param name="Outcome">
    /// Whether Telegram accepted the change, for <see cref="BotProfileField.Photo"/>, and why not when it did not.
    /// </param>
    public sealed record Completed(BotProfileFieldOutcome Outcome) : BotProfilePhotoResult;

    /// <summary>
    /// The bot has no usable token; nothing was sent to Telegram.
    /// </summary>
    public sealed record NotConfigured : BotProfilePhotoResult;

    /// <summary>
    /// The submitted file breaks a rule; nothing was sent to Telegram.
    /// </summary>
    /// <param name="Problem">The rule that is broken.</param>
    public sealed record Rejected(BotProfilePhotoProblem Problem) : BotProfilePhotoResult;
}
