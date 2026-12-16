using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Payments;

/// <summary>
/// Reads a bot's payment settings for the update flows, where a failed read counts as payments being off.
/// </summary>
internal static class PaymentsServiceExtensions
{
    /// <summary>
    /// Gets the bot's payment settings.
    /// </summary>
    /// <returns>The settings, or <see langword="null"/> when they cannot be read; the service has logged the failure.</returns>
    public static async Task<PaymentSettings?> TryGetSettingsAsync(
        this IPaymentsService payments,
        string botName,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await payments.GetSettingsAsync(botName, cancellationToken);
        }
        catch (PersistenceException)
        {
            return null;
        }
    }
}
