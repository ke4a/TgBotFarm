using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// The history of administrator actions. Entries are only added and read.
/// </summary>
public interface IAdminHistory
{
    /// <summary>
    /// Stores <paramref name="entry"/> with the current time. Never throws; an entry that cannot be stored is logged as
    /// an error.
    /// </summary>
    Task RecordAsync(AdminHistoryEntry entry);

    /// <summary>
    /// The entries that match <paramref name="filter"/>, newest first, and how many match in total.
    /// </summary>
    /// <param name="skip">How many of the newest matching entries to leave out.</param>
    /// <param name="limit">The most entries to return; <see langword="null"/> returns all.</param>
    /// <exception cref="PersistenceException">The history could not be read.</exception>
    Task<AdminHistoryPage> FindAsync(
        AdminHistoryFilter filter,
        int skip = 0,
        int? limit = null,
        CancellationToken cancellationToken = default);
}
