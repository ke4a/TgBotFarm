using BotFarm.Logging;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using NLog;
using NLog.Extensions.Logging;

namespace BotFarm.UnitTests.Logging;

[TestFixture]
public class NLogConfigTests
{
    [Test]
    public void LogFiles_AreWrittenToLogsFolderInsideAbsoluteDataPath()
    {
        using var scope = new TempDirectoryScope();

        WriteLogEntry(scope.RootPath);

        Assert.That(File.Exists(scope.GetPath("logs", "nlog-all.log")), Is.True);
    }

    [Test]
    public void LogFiles_AreWrittenToLogsFolderInsideRelativeDataPath()
    {
        var relativeDataPath = $"nlog-test-{Guid.NewGuid():N}";
        var expectedRoot = Path.Combine(AppContext.BaseDirectory, relativeDataPath);
        try
        {
            WriteLogEntry(relativeDataPath);

            Assert.That(File.Exists(Path.Combine(expectedRoot, "logs", "nlog-all.log")), Is.True);
        }
        finally
        {
            if (Directory.Exists(expectedRoot))
            {
                Directory.Delete(expectedRoot, true);
            }
        }
    }

    [TearDown]
    public void ClearMinimumLevel() => GlobalDiagnosticsContext.Clear();

    [Test]
    public void WithoutAMinimumLevel_InformationAndAboveAreWritten()
    {
        using var scope = new TempDirectoryScope();
        using var logFactory = CreateLogFactory(scope.RootPath);

        var logger = logFactory.GetLogger("BotFarm.Tests");
        logger.Debug("debug entry");
        logger.Info("info entry");
        logFactory.Flush();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("info entry").And.Not.Contain("debug entry"));
        }
    }

    [Test]
    public void WithTheMinimumLevelAtDebug_DebugEntriesReachTheFilesAndTheConsoleRule()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Debug");
        using var logFactory = CreateLogFactory(scope.RootPath);

        logFactory.GetLogger("BotFarm.Tests").Debug("debug entry");
        logFactory.Flush();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("debug entry"));
            Assert.That(ReadLog(scope, "nlog-own.log"), Does.Contain("debug entry"));
        }
    }

    [Test]
    public void WithTheMinimumLevelAtInfo_DebugEntriesAreNotWritten()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Info");
        using var logFactory = CreateLogFactory(scope.RootPath);

        var logger = logFactory.GetLogger("BotFarm.Tests");
        logger.Debug("debug entry");
        logger.Info("info entry");
        logFactory.Flush();

        Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("info entry").And.Not.Contain("debug entry"));
    }

    [Test]
    public void FrameworkEntriesAtDebugAndBelow_NeverReachTheFiles()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Trace");
        using var logFactory = CreateLogFactory(scope.RootPath);

        foreach (var category in new[] { "Microsoft.AspNetCore", "System.Net.Http" })
        {
            logFactory.GetLogger(category).Trace("framework trace");
            logFactory.GetLogger(category).Debug("framework debug");
        }

        logFactory.GetLogger("BotFarm.Tests").Trace("own trace");
        logFactory.Flush();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("own trace").And.Not.Contain("framework"));
            Assert.That(ReadLog(scope, "nlog-own.log"), Does.Contain("own trace").And.Not.Contain("framework"));
        }
    }

    [Test]
    public void MicrosoftInformationEntries_StayOutOfTheOwnLogOnly()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Debug");
        using var logFactory = CreateLogFactory(scope.RootPath);

        logFactory.GetLogger("Microsoft.Hosting.Lifetime").Info("framework info");
        logFactory.GetLogger("System.Net.Http").Info("system info");
        logFactory.Flush();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("framework info").And.Contain("system info"));
            Assert.That(ReadLog(scope, "nlog-own.log"), Does.Not.Contain("framework info"));
            Assert.That(ReadLog(scope, "nlog-own.log"), Does.Contain("system info"));
        }
    }

    [Test]
    public void ChangingTheMinimumLevel_AppliesToExistingLoggersAfterTheyAreReconfigured()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Info");
        using var logFactory = CreateLogFactory(scope.RootPath);
        var logger = logFactory.GetLogger("BotFarm.Tests");
        logger.Debug("before");

        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Debug");
        logFactory.ReconfigExistingLoggers();
        logger.Debug("after");
        logFactory.Flush();

        Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("after").And.Not.Contain("before"));
    }

    [Test]
    public void TheMinimumLevel_SurvivesTheConfigurationFileBeingReloaded()
    {
        using var scope = new TempDirectoryScope();
        GlobalDiagnosticsContext.Set(LogLevelController.NLogVariable, "Debug");
        using var logFactory = CreateLogFactory(scope.RootPath);

        logFactory.Configuration = logFactory.Configuration!.Reload();
        logFactory.GetLogger("BotFarm.Tests").Debug("after reload");
        logFactory.Flush();

        Assert.That(ReadLog(scope, "nlog-all.log"), Does.Contain("after reload"));
    }

    private static void WriteLogEntry(string dataPath)
    {
        using var logFactory = CreateLogFactory(dataPath);
        logFactory.GetLogger("BotFarm.Tests").Info("entry");
    }

    private static LogFactory CreateLogFactory(string dataPath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataPath"] = dataPath })
            .Build();
        var logFactory = new LogFactory();
        logFactory.Setup()
            .SetupExtensions(extensions => extensions.RegisterConfigSettings(configuration))
            .LoadConfigurationFromFile(Path.Combine(AppContext.BaseDirectory, "nlog.config"));
        return logFactory;
    }

    private static string ReadLog(TempDirectoryScope scope, string fileName)
    {
        var path = scope.GetPath("logs", fileName);
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
