using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists authoritative desired bot states.
/// </summary>
public interface IBotControlStateStore
{
    /// <summary>
    /// Reads the bot's stored state, or <see langword="null"/> when none is stored.
    /// </summary>
    /// <exception cref="PersistenceException">The state could not be read.</exception>
    Task<BotControlState?> GetAsync(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="state"/> unless the bot already has a stored state.
    /// </summary>
    /// <returns><see langword="false"/> when a state was already stored; it is left unchanged.</returns>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task<bool> TryInsertAsync(BotControlState state, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the bot's desired state and the command that set it.
    /// </summary>
    /// <returns>The updated state, or <see langword="null"/> when the bot has no stored state.</returns>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task<BotControlState?> TrySetDesiredStateAsync(
        string botName,
        bool desiredEnabled,
        string commandId,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken = default);
}