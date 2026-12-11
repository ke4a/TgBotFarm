using BotFarm.Core.Abstractions;
using BotFarm.TestKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Targets;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Starts the app against a database that cannot be reached, with and without a local copy of the saved log level in
/// its data folder, and checks which entries the log files hold.
/// </summary>
[TestFixture]
public class LogLevelStartupTests
{
    private TempDirectoryScope _data = null!;
    private string _run = null!;

    private string InformationLine => $"startup-information-line-{_run}";

    private string DebugLine => $"startup-debug-line-{_run}";

    [SetUp]
    public void SetUp()
    {
        // Closes the log files an earlier app left open; NLog opens them again on the next entry.
        LogManager.Shutdown();
        _data = new TempDirectoryScope("BotFarmLogLevelTests");
        _run = Guid.NewGuid().ToString("N");
    }

    [TearDown]
    public void TearDown()
    {
        LogManager.Shutdown();
        _data.Dispose();
    }

    [Test]
    public async Task WithALocalCopyAtDebug_DebugEntriesAreWrittenFromTheFirstLogLines()
    {
        Directory.CreateDirectory(_data.GetPath("settings"));
        File.WriteAllText(_data.GetPath("settings", "log-level.json"), """{ "minimumLevel": "Debug" }""");

        await using var app = new UnreachableDatabaseApp(_data.RootPath, InformationLine, DebugLine);
        var settingsLoaded = app.Services.GetRequiredService<IAppSettingsService>().IsLoaded;
        var log = await ReadLogOnceAsync(InformationLine);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settingsLoaded, Is.False, "The database was reachable.");
            Assert.That(log, Does.Contain(DebugLine));
        }
    }

    [Test]
    public async Task WithoutALocalCopy_DebugEntriesAreNotWritten()
    {
        await using var app = new UnreachableDatabaseApp(_data.RootPath, InformationLine, DebugLine);
        _ = app.Services;

        var log = await ReadLogOnceAsync(InformationLine);

        Assert.That(log, Does.Not.Contain(DebugLine));
    }

    /// <summary>
    /// Reads the log file until it holds <paramref name="expectedLine"/>. NLog is shared by every app a test run starts and
    /// keeps the log folder of the first one, so the file is found through NLog's target.
    /// </summary>
    private static async Task<string> ReadLogOnceAsync(string expectedLine)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            var target = LogManager.Configuration?.FindTargetByName<FileTarget>("allfile");
            var path = target?.FileName.Render(LogEventInfo.CreateNullEvent());
            if (path is not null && File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var log = await reader.ReadToEndAsync(timeout.Token);
                if (log.Contains(expectedLine, StringComparison.Ordinal))
                {
                    return log;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
        }
    }

    /// <summary>
    /// The app with a data folder of its own and a MongoDB address that refuses connections, whose first hosted service
    /// logs one Information and one Debug entry.
    /// </summary>
    private sealed class UnreachableDatabaseApp(string dataPath, string informationLine, string debugLine) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("IntegrationTest");
            builder.UseSetting("ConnectionStrings:MongoDb", "mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=500&connectTimeoutMS=500");
            builder.UseSetting("DataPath", dataPath);
            builder.UseSetting("WebHookUrl", "https://botfarm.test");
            builder.ConfigureTestServices(services => services.AddHostedService(serviceProvider =>
                new StartupLines(serviceProvider.GetRequiredService<ILogger<StartupLines>>(), informationLine, debugLine)));
        }
    }

    private sealed class StartupLines(ILogger<StartupLines> logger, string informationLine, string debugLine) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation("{Line}", informationLine);
            logger.LogDebug("{Line}", debugLine);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
