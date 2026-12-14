using Telegram.Bot;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Creates <see cref="TelegramBotClient"/> instances.
/// </summary>
public interface ITelegramBotClientFactory
{
    /// <summary>
    /// Creates a Telegram client authenticated with <paramref name="token"/> whose requests give up after a
    /// timeout that stays under Telegram's webhook timeout.
    /// </summary>
    TelegramBotClient Create(string token);
}
