namespace BotFarm.Core.Models;

/// <summary>
/// Outcome of reading a bot's Telegram Star balance.
/// </summary>
public abstract record StarBalanceResult
{
    private StarBalanceResult()
    {
    }

    /// <summary>
    /// Telegram reported the balance.
    /// </summary>
    public sealed record Loaded(long Amount) : StarBalanceResult;

    /// <summary>
    /// The bot has no usable token, so its balance cannot be read.
    /// </summary>
    public sealed record NotConfigured : StarBalanceResult;

    /// <summary>
    /// Telegram could not be reached or refused the request.
    /// </summary>
    public sealed record Failed : StarBalanceResult;
}
