using System.Security.Cryptography;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Saves the SFTP settings through the settings service with a real data protection key ring and a real MongoDB server,
/// and inspects the stored document.
/// </summary>
[TestFixture]
public class AppSettingsEncryptionTests
{
    private const string Password = "stored-password-marker";
    private const string Passphrase = "stored-passphrase-marker";

    private string _databaseName = null!;
    private IMongoDatabase _database = null!;
    private TempDirectoryScope _keys = null!;
    private TempDirectoryScope _otherKeys = null!;
    private string _privateKey = null!;

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"appsettingskeys_{Guid.NewGuid():N}";
        _database = MongoServer.Client.GetDatabase(_databaseName);
        _keys = new TempDirectoryScope("appsettings-keys");
        _otherKeys = new TempDirectoryScope("appsettings-other-keys");
        _privateKey = TestPrivateKeys.Encrypted(Passphrase);
    }

    [TearDown]
    public async Task TearDown()
    {
        await MongoServer.Client.DropDatabaseAsync(_databaseName);
        _keys.Dispose();
        _otherKeys.Dispose();
    }

    [Test]
    public async Task SavedSecrets_AreStoredOnlyProtectedAndTheOtherSettingsAsTheyAre()
    {
        await SaveConnectionAsync();

        var raw = await ReadSftpDocumentAsync();
        var json = raw.ToJson();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Does.Not.Contain(Password), "The stored document contains the password.");
            Assert.That(json, Does.Not.Contain(Passphrase), "The stored document contains the passphrase.");
            foreach (var line in KeyLines())
            {
                Assert.That(json, Does.Not.Contain(line), "The stored document contains private key text.");
            }

            Assert.That(raw["protectedPassword"].AsString, Is.Not.Empty.And.Not.EqualTo(Password));
            Assert.That(raw["protectedPrivateKey"].AsString, Is.Not.Empty);
            Assert.That(raw["protectedPrivateKeyPassphrase"].AsString, Is.Not.Empty);
            Assert.That(raw.Names, Has.None.EqualTo("password").And.None.EqualTo("privateKey").And.None.EqualTo("privateKeyPassphrase").And.None.EqualTo("hasPassword"));
            Assert.That(raw["host"].AsString, Is.EqualTo("sftp.example.com"));
            Assert.That(raw["userName"].AsString, Is.EqualTo("botfarm"));
        }
    }

    [Test]
    public async Task StoredSecrets_CannotBeReadByTheDefaultProtectorWithoutThePurpose()
    {
        await SaveConnectionAsync();
        var raw = await ReadSftpDocumentAsync();
        var keyRing = DataProtectionProvider.Create(new DirectoryInfo(_keys.RootPath));

        var protectedValues = new[]
        {
            raw["protectedPassword"].AsString,
            raw["protectedPrivateKey"].AsString,
            raw["protectedPrivateKeyPassphrase"].AsString
        };
        var withoutPurpose = keyRing.CreateProtector("BotFarm");
        var withOnlyThePurpose = keyRing.CreateProtector(AppSettingsProtector.Purpose);
        var withTheSubPurposeOnly = keyRing.CreateProtector(AppSettingsProtector.SftpSubPurpose);
        var withTheBotSettingsPurpose = keyRing.CreateProtector("BotFarm.BotSettings.v1", AppSettingsProtector.SftpSubPurpose);
        var withThePurpose = keyRing.CreateProtector(AppSettingsProtector.Purpose, AppSettingsProtector.SftpSubPurpose);
        using (Assert.EnterMultipleScope())
        {
            foreach (var value in protectedValues)
            {
                Assert.That(() => withoutPurpose.Unprotect(value), Throws.InstanceOf<CryptographicException>());
                Assert.That(() => withOnlyThePurpose.Unprotect(value), Throws.InstanceOf<CryptographicException>());
                Assert.That(() => withTheSubPurposeOnly.Unprotect(value), Throws.InstanceOf<CryptographicException>());
                Assert.That(() => withTheBotSettingsPurpose.Unprotect(value), Throws.InstanceOf<CryptographicException>());
            }

            Assert.That(withThePurpose.Unprotect(protectedValues[0]), Is.EqualTo(Password));
            Assert.That(withThePurpose.Unprotect(protectedValues[1]), Is.EqualTo(_privateKey));
            Assert.That(withThePurpose.Unprotect(protectedValues[2]), Is.EqualTo(Passphrase));
        }
    }

    [Test]
    public async Task StoredSecrets_AreReadBackWithTheSameKeyRing()
    {
        await SaveConnectionAsync();
        var reloaded = CreateProvider(_keys);

        await reloaded.LoadAsync();

        var state = reloaded.Get(AppSettingsGroup.Sftp);
        var settings = (SftpSettingsDocument)state.Document;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(state.IsInvalid, Is.False);
            Assert.That(settings.HasPassword && settings.HasPrivateKey && settings.HasPrivateKeyPassphrase, Is.True);
            Assert.That(state.Secrets, Is.EqualTo(new SftpSecrets(Password, _privateKey, Passphrase)));
        }
    }

    [Test]
    public async Task StoredSecrets_WithAnotherKeyRing_AreTreatedAsNotStoredSoTheGroupIsInvalid()
    {
        await SaveConnectionAsync();
        var otherRing = CreateProvider(_otherKeys);

        await otherRing.LoadAsync();

        var state = otherRing.Get(AppSettingsGroup.Sftp);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(state.IsInvalid, Is.True);
            Assert.That(state.Document, Is.EqualTo(new SftpSettingsDocument { Version = 1, UpdatedBy = "alice", UpdatedAtUtc = state.Document.UpdatedAtUtc }));
            Assert.That(state.Document.UpdatedAtUtc, Is.Not.EqualTo(default(DateTime)));
            Assert.That(state.Secrets, Is.EqualTo(SftpSecrets.None));
        }
    }

    [Test]
    public async Task AResetOfTheGroup_RemovesTheStoredDocumentWithItsSecrets()
    {
        var service = await SaveConnectionAsync();

        var result = await service.ResetAsync(AppSettingsGroup.Sftp, 1, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
        var documents = await _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName)
            .Find(Builders<BsonDocument>.Filter.Empty)
            .ToListAsync();
        Assert.That(documents, Is.Empty);
    }

    private async Task<AppSettingsService> SaveConnectionAsync()
    {
        var (provider, service) = CreateService(_keys);
        await provider.LoadAsync();

        var result = await service.SaveAsync(
            new SftpSettingsDocument
            {
                Host = "sftp.example.com",
                UserName = "botfarm",
                HostKeyFingerprint = TestHostKeyFingerprints.Prefixed
            },
            "alice",
            new SftpSecretChanges(
                SecretChange.Replace(Password),
                SecretChange.Replace(_privateKey),
                SecretChange.Replace(Passphrase)));

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
        return service;
    }

    private Task<BsonDocument> ReadSftpDocumentAsync() =>
        _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName)
            .Find(Builders<BsonDocument>.Filter.Eq("_id", "sftp"))
            .SingleAsync();

    private string[] KeyLines() =>
        _privateKey.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(3).Take(3).ToArray();

    private AppSettingsProvider CreateProvider(TempDirectoryScope keys) => CreateService(keys).Provider;

    private (AppSettingsProvider Provider, AppSettingsService Service) CreateService(TempDirectoryScope keys)
    {
        var store = new MongoAppSettingsStore(new ControlDatabase(() => _database));
        var protector = new AppSettingsProtector(DataProtectionProvider.Create(new DirectoryInfo(keys.RootPath)));
        var validator = new AppSettingsValidator();
        var provider = new AppSettingsProvider(store, validator, protector, NullLogger<AppSettingsProvider>.Instance);
        var service = new AppSettingsService(
            provider,
            store,
            validator,
            protector,
            TimeProvider.System,
            Substitute.For<IAdminHistory>(),
            NullLogger<AppSettingsService>.Instance);
        return (provider, service);
    }
}
