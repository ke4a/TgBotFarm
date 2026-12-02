using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reports whether backup copies are set up and how they went, and checks the connection to remote storage on request.
/// </summary>
public interface IRemoteStorageStatusService
{
    /// <summary>
    /// Whether backup copies are set up, where they are stored or the first missing setting, and the latest copy
    /// outcomes. Never contains a secret.
    /// </summary>
    /// <exception cref="PersistenceException">The stored copy outcomes could not be read.</exception>
    Task<RemoteStorageView> GetView(CancellationToken cancellationToken = default);

    /// <summary>
    /// Signs in to remote storage, creates the folder that holds the copies if it is missing, and confirms it can be
    /// written.
    /// </summary>
    /// <param name="userName">The administrator who requested the check.</param>
    /// <exception cref="BackupException">
    /// The check failed; <see cref="BackupException.Reason"/> says why, and is
    /// <see cref="BackupOperationFailure.NotConfigured"/> when backup copies are not set up.
    /// </exception>
    Task CheckConnection(string userName, CancellationToken cancellationToken = default);
}
