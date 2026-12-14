namespace BotFarm.Core.Models;

/// <summary>
/// The outcome of removing a bot's archives beyond the server limit.
/// </summary>
/// <param name="Error">The error that stopped the cleanup, or <see langword="null"/> when it completed. The archives in
/// <paramref name="Removed"/> are gone either way.</param>
public sealed record BackupCleanupResult(IReadOnlyList<string> Removed, Exception? Error);
