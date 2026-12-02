namespace BotFarm.Core.Services;

/// <summary>
/// The webhook setting, read from the <c>WebHookUrl</c> key at the root of configuration.
/// </summary>
public sealed class WebhookOptions
{
    /// <summary>
    /// The public base URL of the webhooks, or a keyword from <see cref="Constants.WebhookProviders"/> that names a
    /// local development tunnel; empty when not set.
    /// </summary>
    public string WebHookUrl { get; set; } = string.Empty;
}
