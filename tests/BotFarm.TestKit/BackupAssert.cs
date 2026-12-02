using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using NUnit.Framework;

namespace BotFarm.TestKit;

/// <summary>
/// Assertions for backup operations that fail with a <see cref="BackupException"/>.
/// </summary>
public static class BackupAssert
{
    /// <summary>
    /// The reason of the <see cref="BackupException"/> that <paramref name="operation"/> throws; fails the test when it
    /// throws none.
    /// </summary>
    public static async Task<BackupOperationFailure> FailsWith(Func<Task> operation) =>
        (await Assert.ThrowsAsync<BackupException>(() => operation()))!.Reason;

    /// <summary>
    /// The reason of the <see cref="BackupException"/> that <paramref name="operation"/> throws; fails the test when it
    /// throws none.
    /// </summary>
    public static BackupOperationFailure FailsWith(Action operation) =>
        Assert.Throws<BackupException>(() => operation())!.Reason;
}
