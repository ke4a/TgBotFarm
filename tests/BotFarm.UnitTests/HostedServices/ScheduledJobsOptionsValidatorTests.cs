using BotFarm.Core.Abstractions;
using BotFarm.Core.Services;
using BotFarm.Extensions;
using BotFarm.HostedServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BotFarm.UnitTests.HostedServices;

[TestFixture]
public class ScheduledJobsOptionsValidatorTests
{
    private readonly ScheduledJobsOptionsValidator _validator = new();

    [Test]
    public void Validate_Defaults_Succeeds()
    {
        var result = _validator.Validate(null, new ScheduledJobsOptions());

        Assert.That(result.Succeeded, Is.True);
    }

    [TestCase("00:00", "UTC")]
    [TestCase("23:59", "Europe/Berlin")]
    public void Validate_ValidSettings_Succeeds(string backupTime, string timeZone)
    {
        var result = _validator.Validate(null, new ScheduledJobsOptions { BackupTime = backupTime, TimeZone = timeZone });

        Assert.That(result.Succeeded, Is.True);
    }

    [TestCase("25:00")]
    [TestCase("5:00")]
    [TestCase("05:00:00")]
    [TestCase("")]
    public void Validate_InvalidBackupTime_NamesTheSettingAndValue(string value)
    {
        var result = _validator.Validate(null, new ScheduledJobsOptions { BackupTime = value });

        Assert.That(result.Failures, Is.EqualTo(new[]
        {
            $"Setting 'ScheduledJobs:BackupTime' has invalid value '{value}'. Use 24-hour HH:mm format, for example 05:00."
        }));
    }

    [Test]
    public void Validate_InvalidTimeZone_NamesTheSettingAndValue()
    {
        var result = _validator.Validate(null, new ScheduledJobsOptions { TimeZone = "Mars/Olympus_Mons" });

        Assert.That(result.Failures, Is.EqualTo(new[]
        {
            "Setting 'ScheduledJobs:TimeZone' has invalid value 'Mars/Olympus_Mons'. Use an IANA time zone ID, for example Europe/Berlin or UTC."
        }));
    }

    [Test]
    public void Validate_BothInvalid_ReportsBoth()
    {
        var result = _validator.Validate(null, new ScheduledJobsOptions { BackupTime = "five", TimeZone = "Nowhere" });

        Assert.That(result.Failures, Has.Count.EqualTo(2));
    }

    [Test]
    public void AddScheduledJobs_BindsTheScheduledJobsSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ScheduledJobs:BackupTime"] = "03:30",
                ["ScheduledJobs:TimeZone"] = "Europe/Berlin",
                ["ScheduledJobs:ShutdownEveryHours"] = "12"
            })
            .Build();

        var options = HostedServiceTestHelpers.ScheduledJobsFrom(configuration).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.BackupTime, Is.EqualTo("03:30"));
            Assert.That(options.TimeZone, Is.EqualTo("Europe/Berlin"));
            Assert.That(options.ShutdownEveryHours, Is.EqualTo(12));
        }
    }

    [Test]
    public async Task AddScheduledJobs_WithAnInvalidSetting_StopsStartupWithoutBackingUp()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ScheduledJobs:BackupTime"] = "25:00"
        });
        var backupService = Substitute.For<IBackupService>();
        builder.Services.AddSingleton(backupService);
        builder.Services.AddSingleton(Substitute.For<INotificationService>());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(new BackupRetention(builder.Configuration, NullLogger<BackupRetention>.Instance));
        builder.Services.AddScheduledJobs(builder.Configuration);
        using var host = builder.Build();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());

        Assert.That(exception!.Message, Is.EqualTo(
            "Setting 'ScheduledJobs:BackupTime' has invalid value '25:00'. Use 24-hour HH:mm format, for example 05:00."));
        await backupService.DidNotReceiveWithAnyArgs().BackupDatabase(default!, default);
    }
}
