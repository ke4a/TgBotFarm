using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Represents persistent bot storage.
/// </summary>
public interface IDatabaseService : INamedService
{
    /// <summary>
    /// Returns every chat currently known to this bot.
    /// </summary>
    Task<IEnumerable<long>> GetAllChatIds();

    /// <summary>
    /// Returns the number of chats currently known to this bot. The number may be approximate.
    /// </summary>
    Task<long> GetChatCount();

    /// <summary>
    /// Counts the bot's chats per chat language, most used language first. Chats with no language set are
    /// counted under a <see langword="null"/> language.
    /// </summary>
    /// <param name="refresh">When true, the counts must reflect the data currently in storage.</param>
    Task<IReadOnlyList<ChatLanguageCount>> GetChatCountsByLanguage(bool refresh = false);

    /// <summary>
    /// Retrieves the size statistics of the bot's database, or <see langword="null"/> when they cannot be read.
    /// </summary>
    /// <param name="refresh">When true, the statistics must reflect the database's current state.</param>
    Task<DatabaseStats?> GetDatabaseStats(bool refresh = false);

    /// <summary>
    /// Resolves the stored language for <paramref name="chatId"/>, creating a default value when needed.
    /// </summary>
    Task<string> GetChatLanguage<TSettings>(long chatId) where TSettings : ChatSettings;

    /// <summary>
    /// Persists a new language for <paramref name="chatId"/>.
    /// </summary>
    Task SetChatLanguage<TSettings>(long chatId, string language) where TSettings : ChatSettings;

    /// <summary>
    /// Returns the settings this bot stores for <paramref name="chatId"/>, including bot-specific ones, as
    /// name and value pairs in stored order, or <see langword="null"/> when the chat has no stored settings.
    /// Never creates settings for the chat.
    /// </summary>
    Task<IReadOnlyList<ChatSettingValue>?> GetChatSettingValues(long chatId);

    /// <summary>
    /// Moves all data this bot holds for <paramref name="fromChatId"/> to <paramref name="toChatId"/>.
    /// Data already stored under <paramref name="toChatId"/> wins conflicts. Safe to call repeatedly for the
    /// same pair.
    /// </summary>
    Task MigrateChat(long fromChatId, long toChatId);

    /// <summary>
    /// Deletes all data this bot holds for <paramref name="chatId"/>, including its chat settings, so the chat
    /// is no longer known to the bot. Safe to call repeatedly for the same chat.
    /// </summary>
    Task DeleteChat(long chatId);
}
