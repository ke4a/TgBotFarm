namespace BotFarm.Core.Abstractions;

/// <summary>
/// Applies enable and disable transitions to a registered bot.
/// </summary>
public interface IBotWebhookInitializer
{
    Task EnableAsync(IBotService botService, CancellationToken cancellationToken = default);

    Task<bool> DisableAsync(IBotService botService, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the bot's command menus with Telegram, listing payment commands as the current payment settings
    /// allow. Failures other than cancellation are reported to the bot's admin chat.
    /// </summary>
    Task RegisterCommandMenusAsync(IBotService botService, CancellationToken cancellationToken = default);
}