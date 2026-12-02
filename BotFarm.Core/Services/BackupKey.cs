namespace BotFarm.Core.Services;

/// <summary>
/// Identifies one backup by its bot name and archive name, both compared exactly.
/// </summary>
internal readonly record struct BackupKey(string BotName, string BackupName);
