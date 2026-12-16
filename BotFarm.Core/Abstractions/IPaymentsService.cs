using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reads and changes a bot's donation and payment support settings, and offers its Donate button and Star balance.
/// </summary>
public interface IPaymentsService
{
    /// <summary>
    /// Gets the bot's payment settings.
    /// </summary>
    /// <returns>The stored settings, or the defaults for a bot without stored settings.</returns>
    /// <exception cref="PersistenceException">The settings could not be read.</exception>
    Task<PaymentSettings> GetSettingsAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the bot's payment settings as last read, without reading them again.
    /// </summary>
    /// <returns>The cached settings; everything off while none are cached.</returns>
    PaymentSettings GetCachedSettings(string botName);

    /// <summary>
    /// Validates and stores a change to the bot's payment settings.
    /// </summary>
    /// <param name="administrator">User name of the administrator making the change.</param>
    /// <returns>
    /// The new settings, or why the change was not stored. A change the store could not confirm may have been stored.
    /// </returns>
    Task<PaymentSettingsSaveResult> SaveAsync(
        string botName,
        PaymentSettingsChange change,
        string administrator,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the bot's Star balance from Telegram.
    /// </summary>
    /// <returns>The balance, or why it could not be read. A failed request does not throw.</returns>
    Task<StarBalanceResult> GetStarBalanceAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the Donate button in the given language.
    /// </summary>
    /// <returns>The button, or <see langword="null"/> while donations are off or the settings cannot be read.</returns>
    Task<InlineKeyboardButton?> CreateDonateButtonAsync(string botName, string language);
}
