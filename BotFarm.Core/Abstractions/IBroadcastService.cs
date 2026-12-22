using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Sends one message to many chats of a bot while staying within Telegram's rate limits.
/// </summary>
public interface IBroadcastService
{
    /// <summary>
    /// Sends <paramref name="message"/> as Telegram HTML to every chat in <paramref name="chatIds"/>, paced to stay
    /// under Telegram's broadcast limit. A chat that cannot receive the message is reported in the result and does not
    /// stop the broadcast.
    /// </summary>
    /// <param name="progress">Receives the number of chats handled so far after each chat.</param>
    /// <param name="cancellationToken">Stops the broadcast before the next chat.</param>
    /// <exception cref="BotFarm.Core.Exceptions.BotControlBusyException">
    /// A broadcast for the same bot is still running.
    /// </exception>
    /// <exception cref="BotFarm.Core.Exceptions.BotNotConfiguredException">
    /// The bot has no usable token; nothing was sent.
    /// </exception>
    Task<BroadcastResult> Broadcast(
        string botName,
        IReadOnlyCollection<long> chatIds,
        string message,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);
}
