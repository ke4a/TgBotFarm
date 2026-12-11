using BotFarm.Core.Services;
using BotFarm.Extensions;
using BotFarm.Logging;
using NLog.Web;

namespace BotFarm;

public class Program
{
    public static DateTime StartTime { get; private set; }

    public static async Task Main(string[] args)
    {
        StartTime = DateTime.UtcNow;

        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.UseStaticWebAssets();
        // The level must be known before the first log line, so it is read from the local copy here, before the host exists.
        var logLevel = new LogLevelController(builder.Configuration, new AppDataPaths(builder.Configuration));
        builder.Services.AddSingleton(logLevel);
        builder.Logging.ClearProviders();
        // NLog's rules decide what the console and files get; this filter decides what the log export gets.
        builder.Logging.AddFilter((_, _, level) => level >= logLevel.Level);
        builder.Host.UseNLog();
        builder.Services.Configure<HostOptions>(options => { options.ShutdownTimeout = TimeSpan.FromSeconds(25); });
        builder.AddBotFarm();

        var app = builder.Build();
        logLevel.Attach(app.Services.GetRequiredService<AppSettingsProvider>(), app.Services.GetRequiredService<ILogger<LogLevelController>>());
        app.UseBotFarm();
        await app.RunAsync();
    }
}
