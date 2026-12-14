using BotFarm.Core.Abstractions;

namespace BotFarm.Core.Services.WebhookUrlResolvers;

/// <summary>
/// Fallback resolver for a literal "WebHookUrl" base URL. Must be registered last, since it matches any value.
/// </summary>
public class StaticWebhookUrlResolver : IWebhookUrlResolver
{
    public bool CanResolve(string webHookUrl) => true;

    public Task<string> Resolve(string webHookUrl, CancellationToken cancellationToken = default)
    {
        var trimmed = webHookUrl.TrimEnd('/');

        // Telegram only accepts HTTPS webhook URLs:
        // https://core.telegram.org/bots/api#setwebhook
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"Invalid WebHookUrl '{webHookUrl}'. Expected an absolute HTTPS URL (e.g. https://yourdomain.com), " +
                $"or one of the recognized keywords: {Constants.WebhookProviders.DevTunnel}, {Constants.WebhookProviders.LocalTunnel}, {Constants.WebhookProviders.Ngrok}.");
        }

        return Task.FromResult(trimmed);
    }
}
