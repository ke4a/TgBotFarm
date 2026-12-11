using BotFarm.Core.Models;

namespace BotFarm.TestKit;

/// <summary>
/// Builds what an app settings store returns, for tests that substitute the store.
/// </summary>
public static class StoredAppSettingsFactory
{
    /// <summary>
    /// The given documents, each read without problems.
    /// </summary>
    public static IReadOnlyList<StoredAppSettings> Of(params AppSettingsDocument[] documents) =>
        documents.Select(document => new StoredAppSettings(document)).ToList();
}
