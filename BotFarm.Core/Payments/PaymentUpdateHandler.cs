using BotFarm.Core.Abstractions;
using Telegram.Bot.Types;

namespace BotFarm.Core.Payments;

/// <summary>
/// Handles the payment updates of every bot before the bot's own update service sees them, and passes the rest on.
/// </summary>
public class PaymentUpdateHandler
{
    /// <summary>
    /// Handles <paramref name="update"/> when it belongs to the donation flow, otherwise passes it to
    /// <paramref name="updateService"/>.
    /// </summary>
    public virtual Task HandleAsync(Update update, IUpdateService updateService)
    {
        return updateService.ProcessUpdate(update);
    }
}
