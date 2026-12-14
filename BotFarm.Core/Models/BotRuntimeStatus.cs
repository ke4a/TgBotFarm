namespace BotFarm.Core.Models;

/// <summary>
/// Process-local status of applying a bot's durable desired state.
/// </summary>
/// <param name="DesiredEnabled">
/// The saved desired state, or <see langword="null"/> when it is not known. For a bot that is
/// <see cref="BotRuntimeState.Unknown"/>, the state an administrator requested that was not confirmed as saved.
/// </param>
public sealed record BotRuntimeStatus(
    string BotName,
    bool? DesiredEnabled,
    bool? AppliedEnabled,
    BotRuntimeState Status,
    DateTime? LastAttemptAtUtc,
    string? LastError);

/// <summary>
/// Runtime application state for a bot control command.
/// </summary>
public enum BotRuntimeState
{
    Unknown,
    Pending,
    Applied,
    Error,

    /// <summary>
    /// The bot's settings are incomplete or cannot be read, so it stays gated and cannot be enabled. The status
    /// carries the saved desired state with applied enabled false.
    /// </summary>
    NotConfigured
}