using BotFarm.Core.Services;

/// <summary>
/// Registers the core MongoDB class maps before any test in this assembly runs, as the host does at startup, so tests
/// that serialize models directly see the same documents as the stores.
/// </summary>
[SetUpFixture]
public sealed class MongoClassMapsSetup
{
    [OneTimeSetUp]
    public void Register() => MongoClassMaps.Register();
}
