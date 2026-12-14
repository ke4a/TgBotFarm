using BotFarm.Core.Abstractions;
using Telegram.Bot;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="ITelegramBotClientFactory"/>
/// <remarks>
/// All clients share one <see cref="SocketsHttpHandler"/>, so a client that is dropped leaves no handler behind. They
/// do not come from <see cref="IHttpClientFactory"/>, because its request logging writes the full URL, and Bot API URLs
/// contain the token.
/// </remarks>
internal sealed class TelegramBotClientFactory : ITelegramBotClientFactory, IDisposable
{
    /// <summary>
    /// How long a Bot API request may take by default. Kept well under <see cref="Constants.TelegramWebhookTimeout"/>,
    /// so the webhook answers before Telegram gives up.
    /// </summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(25);

    /// <summary>
    /// The handler every client sends through. Cookies are off, so no state passes between bots.
    /// </summary>
    internal SocketsHttpHandler Handler { get; } = new()
    {
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        UseCookies = false
    };

    public TelegramBotClient Create(string token)
    {
        var httpClient = new HttpClient(Handler, disposeHandler: false) { Timeout = DefaultTimeout };

        return new TelegramBotClient(new TelegramBotClientOptions(token), httpClient);
    }

    public void Dispose() => Handler.Dispose();
}
