using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists payment settings documents.
/// </summary>
public interface IPaymentSettingsStore
{
    /// <summary>
    /// Reads the bot's payment settings, or <see langword="null"/> when none are stored.
    /// </summary>
    /// <exception cref="PersistenceException">The settings could not be read.</exception>
    Task<PaymentSettings?> GetAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="settings"/>, replacing any settings of the same bot.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task UpsertAsync(PaymentSettings settings, CancellationToken cancellationToken = default);
}
