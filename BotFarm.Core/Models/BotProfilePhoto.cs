namespace BotFarm.Core.Models;

/// <summary>
/// A bot's current profile photo as Telegram reports it.
/// </summary>
/// <param name="Jpeg">The bytes of the photo as a JPEG image, in a size suited to an avatar.</param>
public sealed record BotProfilePhoto(byte[] Jpeg);
