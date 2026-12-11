namespace BotFarm.Core.Models;

/// <summary>
/// One group's stored document as read from the store.
/// </summary>
/// <param name="Document">
/// The stored document. When <paramref name="ReadFailure"/> is set it saves no setting and carries the stored version,
/// or 0 when that cannot be read either.
/// </param>
/// <param name="ReadFailure">The error that made the document unreadable, or <see langword="null"/> when it was read.</param>
public sealed record StoredAppSettings(AppSettingsDocument Document, Exception? ReadFailure = null);
