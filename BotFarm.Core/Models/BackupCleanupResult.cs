namespace BotFarm.Core.Models;

/// <summary>
/// The outcome of removing a bot's archives beyond the server limit.
/// </summary>
/// <param name="Removed">The names of the archives that were removed; empty when none were.</param>
/// <param name="Error">
/// The error that stopped the cleanup, or <see langword="null"/> when it completed. The archives in
/// <paramref name="Removed"/> are gone even when the cleanup stopped.
/// </param>
public sealed record BackupCleanupResult(IReadOnlyList<string> Removed, Exception? Error);
