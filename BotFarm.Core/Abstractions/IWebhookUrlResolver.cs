namespace BotFarm.Core.Abstractions;

/// <summary>
/// Resolves the public base URL for Telegram webhooks from a "WebHookUrl" configuration value: a literal URL or a
/// keyword such as "ngrok".
/// </summary>
public interface IWebhookUrlResolver
{
    /// <summary>
    /// Whether this resolver knows how to handle the given "WebHookUrl" configuration value.
    /// </summary>
    bool CanResolve(string webHookUrl);

    /// <summary>
    /// Resolves the public base URL for the given "WebHookUrl" value.
    /// </summary>
    Task<string> Resolve(string webHookUrl, CancellationToken cancellationToken = default);
}
