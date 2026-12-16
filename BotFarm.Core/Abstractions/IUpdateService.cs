using BotFarm.Core.Telemetry;
using Telegram.Bot.Types;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Processes incoming Telegram updates for a single bot.
/// </summary>
public interface IUpdateService : INamedService
{
    /// <summary>
    /// Whether authoritative enabled state has been applied and this bot may process updates.
    /// </summary>
    bool CanProcessUpdates { get; }

    /// <summary>
    /// The keys of the bot's built-in and registered commands, as <see cref="Describe"/> reports them: lower case,
    /// without <c>/</c>.
    /// </summary>
    IReadOnlyCollection<string> CommandKeys { get; }

    /// <summary>
    /// Handles one incoming <see cref="Update"/>.
    /// </summary>
    Task ProcessUpdate(Update update);

    /// <summary>
    /// Gets the language of a chat, as the bot's own handlers get it.
    /// </summary>
    Task<string> GetChatLanguage(long chatId);

    /// <summary>
    /// Tells how <paramref name="update"/> is counted in the bot's metrics: its kind and, for a command, its key or
    /// <see cref="Constants.Telemetry.UnknownCommand"/>. Does no I/O, changes no state and never throws.
    /// </summary>
    UpdateDescription Describe(Update update);
}
