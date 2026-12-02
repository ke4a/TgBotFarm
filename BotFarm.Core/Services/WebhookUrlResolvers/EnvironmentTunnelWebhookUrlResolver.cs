using BotFarm.Core.Abstractions;

namespace BotFarm.Core.Services.WebhookUrlResolvers;

/// <summary>
/// Resolves the webhook base URL of a local development tunnel whose public URL is published in an environment
/// variable, such as Visual Studio Dev Tunnels (<c>VS_TUNNEL_URL</c>) or the docker-compose localtunnel service
/// (<c>LOCALTUNNEL_URL</c>).
/// </summary>
/// <param name="keyword">The "WebHookUrl" value this resolver handles.</param>
/// <param name="variable">The environment variable that holds the tunnel's public URL.</param>
public class EnvironmentTunnelWebhookUrlResolver(string keyword, string variable) : IWebhookUrlResolver
{
    public bool CanResolve(string webHookUrl) => webHookUrl == keyword;

    public Task<string> Resolve(string webHookUrl, CancellationToken cancellationToken = default)
    {
        var url = Environment.GetEnvironmentVariable(variable)?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException(
                $"Could not get the {keyword} URL. Ensure the {variable} environment variable is set.");
        }

        return Task.FromResult(url);
    }
}
