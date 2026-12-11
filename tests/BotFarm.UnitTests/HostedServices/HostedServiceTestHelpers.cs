using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Extensions;
using BotFarm.HostedServices;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BotFarm.UnitTests.HostedServices;

/// <summary>
/// Helpers for observing background services whose work continues on other threads.
/// </summary>
internal static class HostedServiceTestHelpers
{
    /// <summary>
    /// Polls <paramref name="condition"/> until it is true, failing the test after five seconds.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting until {description}.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    /// An <see cref="AppSettingsProvider"/> over <paramref name="store"/> that accepts every saved value.
    /// </summary>
    public static AppSettingsProvider CreateSettingsProvider(IAppSettingsStore? store = null)
    {
        if (store is null)
        {
            store = Substitute.For<IAppSettingsStore>();
            store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        }

        var validator = Substitute.For<IAppSettingsValidator>();
        validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        return new AppSettingsProvider(store, validator, TestAppSettingsProtector.Create(), NullLogger<AppSettingsProvider>.Instance);
    }

    /// <summary>
    /// The services the app registers for its scheduled jobs, over <paramref name="provider"/>, next to
    /// <paramref name="configuration"/> when given.
    /// </summary>
    public static ServiceProvider ScheduledJobsServices(AppSettingsProvider? provider = null, IConfiguration? configuration = null)
    {
        var services = new ServiceCollection();
        if (configuration is not null)
        {
            services.AddSingleton(configuration);
        }

        services.AddSingleton(provider ?? CreateSettingsProvider());
        services.AddScheduledJobs();
        return services.BuildServiceProvider();
    }
}
