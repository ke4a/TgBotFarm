using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists app settings documents, one per <see cref="AppSettingsGroup"/>.
/// </summary>
public interface IAppSettingsStore
{
    /// <summary>
    /// Reads every stored group document; a group with no saved settings has none.
    /// </summary>
    /// <exception cref="PersistenceException">The store could not be read.</exception>
    Task<IReadOnlyList<AppSettingsDocument>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="document"/> as its group's document, replacing the one stored before.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task ReplaceAsync(AppSettingsDocument document, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the group's document, if one is stored.
    /// </summary>
    /// <exception cref="PersistenceException">The delete failed or could not be confirmed.</exception>
    Task DeleteAsync(AppSettingsGroup group, CancellationToken cancellationToken = default);
}
