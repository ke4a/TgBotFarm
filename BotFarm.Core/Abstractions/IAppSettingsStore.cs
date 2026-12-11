using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists app settings documents, one per <see cref="AppSettingsGroup"/>.
/// </summary>
public interface IAppSettingsStore
{
    /// <summary>
    /// Reads every stored group document; a group with no saved settings has none. A document that cannot be read is
    /// returned without settings, see <see cref="StoredAppSettings"/>, and does not stop the other groups from being
    /// read.
    /// </summary>
    /// <exception cref="PersistenceException">The store could not be read.</exception>
    Task<IReadOnlyList<StoredAppSettings>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="document"/> as its group's document when the stored version is
    /// <paramref name="expectedVersion"/> (0 when none is stored or its version cannot be read). The stored document
    /// then has version <c><paramref name="expectedVersion"/> + 1</c>, whatever <see cref="AppSettingsDocument.Version"/>
    /// holds.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when stored; <see langword="false"/> on a conflict, when the stored version is not
    /// <paramref name="expectedVersion"/>, in which case nothing changed.
    /// </returns>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task<bool> ReplaceAsync(
        AppSettingsDocument document,
        long expectedVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the group's document when its stored version is <paramref name="expectedVersion"/> (0 when its version
    /// cannot be read).
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the document was deleted, or when <paramref name="expectedVersion"/> is 0 and no
    /// document with a readable version is stored; <see langword="false"/> on a conflict, when the stored version is not
    /// <paramref name="expectedVersion"/>, in which case nothing changed.
    /// </returns>
    /// <exception cref="PersistenceException">The delete failed or could not be confirmed.</exception>
    Task<bool> DeleteAsync(
        AppSettingsGroup group,
        long expectedVersion,
        CancellationToken cancellationToken = default);
}
