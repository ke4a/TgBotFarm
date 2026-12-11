using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Logging;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NLog;
using NSubstitute;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace BotFarm.UnitTests.Logging;

[TestFixture]
public class LogLevelControllerTests
{
    private TempDirectoryScope _data = default!;
    private IAppDataPaths _paths = default!;
    private IAppSettingsStore _store = default!;
    private AppSettingsProvider _provider = default!;
    private ILogger<LogLevelController> _logger = default!;
    private ILogger<AppSettingsProvider> _providerLogger = default!;
    private IReadOnlyList<StoredAppSettings> _stored = [];

    private string SettingsFolder => _data.GetPath("settings");

    private string CopyPath => Path.Combine(SettingsFolder, "log-level.json");

    [SetUp]
    public void SetUp()
    {
        _data = new TempDirectoryScope();
        _paths = Substitute.For<IAppDataPaths>();
        _paths.Settings.Returns(SettingsFolder);
        _stored = [];
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(_stored));
        var validator = Substitute.For<IAppSettingsValidator>();
        validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _providerLogger = Substitute.For<ILogger<AppSettingsProvider>>();
        _providerLogger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        _provider = new AppSettingsProvider(_store, validator, TestAppSettingsProtector.Create(), _providerLogger);
        _logger = Substitute.For<ILogger<LogLevelController>>();
        _logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
    }

    [TearDown]
    public void TearDown()
    {
        GlobalDiagnosticsContext.Clear();
        _data.Dispose();
    }

    [Test]
    public void Startup_WithAValidLocalCopy_UsesItAndMarksTheLevelSaved()
    {
        WriteCopy("""{ "minimumLevel": "Debug" }""");

        var controller = Create(defaultLevel: "Warning");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Debug));
            Assert.That(controller.IsSaved, Is.True);
            Assert.That(controller.DefaultLevel, Is.EqualTo(LogLevel.Warning));
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Debug"));
        }
    }

    [Test]
    public void Startup_WithoutALocalCopy_UsesTheSettingsFileLevel()
    {
        var controller = Create(defaultLevel: "Warning");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(controller.IsSaved, Is.False);
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Warn"));
        }
    }

    [TestCase(null)]
    [TestCase("None")]
    [TestCase("Verbose")]
    public void Startup_WithoutAUsableSettingsFileLevel_UsesInformation(string? defaultLevel)
    {
        var controller = Create(defaultLevel);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(controller.DefaultLevel, Is.EqualTo(LogLevel.Information));
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Info"));
        }
    }

    [Test]
    public void Attach_WithoutALocalCopy_LogsNothing()
    {
        Create(defaultLevel: "Warning").Attach(_provider, _logger);

        Assert.That(_logger.LoggedEntries(), Is.Empty);
    }

    [TestCase("not json at all", true)]
    [TestCase("""{ "minimumLevel": "Verbose" }""", false)]
    [TestCase("""{ "minimumLevel": "None" }""", false)]
    [TestCase("{}", false)]
    public void Startup_WithAnUnreadableOrUnknownLocalCopy_IgnoresItAndWarnsOnceWhenAttached(string content, bool hasException)
    {
        WriteCopy(content);
        var controller = Create(defaultLevel: "Warning");
        var beforeAttach = _logger.LoggedEntries();

        controller.Attach(_provider, _logger);

        var warning = _logger.LoggedEntries().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(beforeAttach, Is.Empty);
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(controller.IsSaved, Is.False);
            Assert.That(warning.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(warning.Exception is not null, Is.EqualTo(hasException));
            Assert.That(warning.Contains(CopyPath), Is.True);
        }
    }

    [Test]
    public async Task AfterTheDatabaseIsRead_ASavedLevelIsAdoptedAndTheCopyIsWritten()
    {
        var controller = Create();
        controller.Attach(_provider, _logger);
        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" });

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Debug));
            Assert.That(controller.IsSaved, Is.True);
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Debug"));
            Assert.That(File.ReadAllText(CopyPath), Does.Contain("\"minimumLevel\":\"Debug\""));
            Assert.That(Directory.GetFiles(SettingsFolder), Is.EqualTo(new[] { CopyPath }));
        }
    }

    [Test]
    public async Task ASavedChangeReplacesTheLevelAndTheCopy()
    {
        WriteCopy("""{ "minimumLevel": "Debug" }""");
        var controller = Create();
        controller.Attach(_provider, _logger);
        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" });
        await _provider.LoadAsync();

        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 2, MinimumLevel = "Error" });
        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Error"));
            Assert.That(File.ReadAllText(CopyPath), Does.Contain("\"minimumLevel\":\"Error\""));
            Assert.That(Directory.GetFiles(SettingsFolder), Is.EqualTo(new[] { CopyPath }));
        }
    }

    [Test]
    public async Task AReset_AppliesTheSettingsFileLevelAndDeletesTheCopy()
    {
        WriteCopy("""{ "minimumLevel": "Debug" }""");
        var controller = Create(defaultLevel: "Warning");
        controller.Attach(_provider, _logger);
        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" });
        await _provider.LoadAsync();

        _stored = [];
        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(controller.IsSaved, Is.False);
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Warn"));
            Assert.That(File.Exists(CopyPath), Is.False);
        }
    }

    [Test]
    public async Task ADatabaseLevelDifferentFromTheCopyReplacesTheCopy()
    {
        WriteCopy("""{ "minimumLevel": "Debug" }""");
        var controller = Create();
        controller.Attach(_provider, _logger);
        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 3, MinimumLevel = "Warning" });

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(File.ReadAllText(CopyPath), Does.Contain("\"minimumLevel\":\"Warning\""));
        }
    }

    [Test]
    public async Task WithNoLevelSavedAndNoSettingsFolder_LoadingTheDatabaseFailsNoListener()
    {
        var controller = Create();
        controller.Attach(_provider, _logger);

        var loaded = await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(_providerLogger.LoggedEntries().Where(entry => entry.Level >= LogLevel.Error), Is.Empty);
            Assert.That(Directory.Exists(SettingsFolder), Is.False);
        }
    }

    [Test]
    public async Task AnUnreadableCopy_IsRemovedWhenTheDatabaseHasNoSavedLevel()
    {
        WriteCopy("not json at all");
        var controller = Create();
        controller.Attach(_provider, _logger);

        await _provider.LoadAsync();

        Assert.That(File.Exists(CopyPath), Is.False);
    }

    [Test]
    public async Task WhileTheDatabaseCannotBeRead_TheLocalCopyStaysInEffect()
    {
        WriteCopy("""{ "minimumLevel": "Debug" }""");
        var controller = Create();
        controller.Attach(_provider, _logger);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<StoredAppSettings>>(_ => throw new InvalidOperationException("down"));

        var loaded = await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.False);
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Debug));
            Assert.That(File.ReadAllText(CopyPath), Does.Contain("Debug"));
        }
    }

    [Test]
    public async Task WhenTheCopyCannotBeWritten_TheLevelStillApplies()
    {
        File.WriteAllText(SettingsFolder, "a file where the folder should be");
        var controller = Create();
        controller.Attach(_provider, _logger);
        _stored = StoredAppSettingsFactory.Of(new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" });

        var loaded = await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(controller.Level, Is.EqualTo(LogLevel.Debug));
            Assert.That(GlobalDiagnosticsContext.Get(LogLevelController.NLogVariable), Is.EqualTo("Debug"));
        }
    }

    private LogLevelController Create(string? defaultLevel = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = defaultLevel })
            .Build();
        return new LogLevelController(configuration, _paths);
    }

    private void WriteCopy(string content)
    {
        Directory.CreateDirectory(SettingsFolder);
        File.WriteAllText(CopyPath, content);
    }
}
