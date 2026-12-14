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
    /// Stores the first state of a bot that has none.
    /// </summary>
    /// <exception cref="DuplicateKeyException">The bot already has a stored state; it is left unchanged.</exception>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task InsertAsync(BotControlState state, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="state"/>, replacing the bot's stored state if it has one.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task UpsertAsync(BotControlState state, CancellationToken cancellationToken = default);
}