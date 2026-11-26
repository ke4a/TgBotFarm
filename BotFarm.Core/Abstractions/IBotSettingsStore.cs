using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists bot settings documents.
/// </summary>
public interface IBotSettingsStore
{
    /// <summary>
    /// Reads the bot's settings, or <see langword="null"/> when none are stored.
    /// </summary>
    /// <exception cref="PersistenceException">The settings could not be read.</exception>
    Task<BotSettings?> GetAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="settings"/>, replacing any settings of the same bot.
    /// </summary>
    /// <exception cref="DuplicateKeyException">
    /// Another bot's settings have the same <see cref="BotSettings.TelegramBotId"/>; nothing is stored.
    /// </exception>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task UpsertAsync(BotSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the bot whose stored token has <paramref name="telegramBotId"/>, or <see langword="null"/>
    /// when no bot has it.
    /// </summary>
    /// <exception cref="PersistenceException">The settings could not be read.</exception>
    Task<string?> FindBotNameByTelegramBotIdAsync(
        long telegramBotId,
        CancellationToken cancellationToken = default);
}
