using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.TestKit;

/// <summary>
/// Keeps bot control states in memory, records the writes it receives and fails or pauses on request.
/// </summary>
/// <param name="calls">When set, receives <c>state:{botName}</c> for every read.</param>
public sealed class InMemoryBotControlStateStore(List<string>? calls = null) : IBotControlStateStore
{
    public Dictionary<string, BotControlState> States { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The writes received so far, including failed ones, as <c>insert:{botName}</c> or <c>upsert:{botName}</c>.
    /// </summary>
    public List<string> Writes { get; } = [];

    public int ReadCount { get; private set; }

    public bool FailReads { get; set; }

    public bool FailWrites { get; set; }

    /// <summary>
    /// When set, runs after an upsert has stored its state and before the store answers.
    /// </summary>
    public Func<CancellationToken, Task>? AfterUpsert { get; set; }

    public void Seed(BotControlState state) => States[state.BotName] = state;

    public Task<BotControlState?> GetAsync(string botName, CancellationToken cancellationToken = default)
    {
        ReadCount++;
        calls?.Add($"state:{botName}");
        return FailReads
            ? throw new PersistenceException("Simulated state-store read failure.")
            : Task.FromResult(States.GetValueOrDefault(botName));
    }

    public Task InsertAsync(BotControlState state, CancellationToken cancellationToken = default)
    {
        RecordWrite($"insert:{state.BotName}");
        return States.TryAdd(state.BotName, state)
            ? Task.CompletedTask
            : throw new DuplicateKeyException("The bot already has a stored state.");
    }

    public async Task UpsertAsync(BotControlState state, CancellationToken cancellationToken = default)
    {
        RecordWrite($"upsert:{state.BotName}");
        States[state.BotName] = state;
        if (AfterUpsert is { } afterUpsert)
        {
            await afterUpsert(cancellationToken);
        }
    }

    private void RecordWrite(string write)
    {
        Writes.Add(write);
        if (FailWrites)
        {
            throw new PersistenceException("Simulated state-store write failure.");
        }
    }
}
