using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Configures an SFTP server that cannot be reached, creates a backup that fails to copy and checks the connection,
/// then checks that neither the password, the private key text nor the key passphrase reaches the status view, the
/// health report, the exported metrics and logs, the app's own logs or the admin chat alert.
/// </summary>
[TestFixture]
public class SftpSecretExposureTests
{
    private const string BotName = "TestBot";
    private const string LogsPath = "/v1/logs";
    private const string MetricsPath = "/v1/metrics";

    [Test]
    public async Task SftpSecrets_AppearInNeitherStatusHealthTelemetryLogsNorAlerts()
    {
        var password = $"sftp-password-{Guid.NewGuid():N}";
        var passphrase = $"sftp-passphrase-{Guid.NewGuid():N}";

        await CheckSecretsStayHidden(
            new Dictionary<string, string?>
            {
                ["Sftp:Password"] = password,
                ["Sftp:PrivateKeyPassphrase"] = passphrase
            },
            [("password", password), ("passphrase", passphrase)],
            BackupOperationFailure.Network);
    }

    [Test]
    public async Task SftpPrivateKeyText_AppearsInNeitherStatusHealthTelemetryLogsNorAlerts()
    {
        var keyBody = $"sftp-private-key-{Guid.NewGuid():N}";

        await CheckSecretsStayHidden(
            new Dictionary<string, string?>
            {
                ["Sftp:PrivateKey"] = $"-----BEGIN OPENSSH PRIVATE KEY-----\n{keyBody}\n-----END OPENSSH PRIVATE KEY-----"
            },
            [("private key", keyBody)],
            BackupOperationFailure.PrivateKeyUnreadable);
    }

    private static async Task CheckSecretsStayHidden(
        Dictionary<string, string?> signInSettings,
        (string Name, string Secret)[] secrets,
        BackupOperationFailure expectedReason)
    {
        await using var endpoint = await FakeOtlpEndpoint.StartAsync(HttpStatusCode.OK);
        var settings = new Dictionary<string, string?>(signInSettings)
        {
            ["Telemetry:OtlpEndpoint"] = endpoint.BaseUrl,
            ["Sftp:Host"] = "127.0.0.1",
            ["Sftp:Port"] = "1",
            ["Sftp:UserName"] = "botfarm",
            ["Sftp:HostKeyFingerprint"] = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        };
        await using var app = await BotFarmAppFactory.CreateAsync(settings);

        var copyQueue = app.Services.GetRequiredService<IBackupCopyQueue>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        copyQueue.CopyFinished += (_, _) => finished.TrySetResult();
        var backup = await app.Services.GetRequiredService<IBackupService>().BackupDatabase(BotName);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var statusService = app.Services.GetRequiredService<ICloudStorageStatusService>();
        var check = await statusService.CheckConnection("exposure-admin");
        var view = await statusService.GetView();

        using var client = app.CreateClient();
        using var healthRequest = new HttpRequestMessage(HttpMethod.Get, "/health");
        healthRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BotFarmAppFactory.HealthApiKey);
        using var health = await client.SendAsync(healthRequest);
        var healthReport = await health.Content.ReadAsStringAsync();

        Assert.That(app.Services.GetRequiredService<MeterProvider>().ForceFlush(), Is.True);
        Assert.That(app.Services.GetRequiredService<LoggerProvider>().ForceFlush(), Is.True);
        var exports = endpoint.Requests;
        var appLogs = app.Logs.GetSnapshot();
        var alerts = app.Telegram.Calls.Where(call => call.Method == "sendMessage").Select(call => call.Parameters.ToJsonString()).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(backup.IsSuccess, Is.True);
            Assert.That(check.IsFailed, Is.True);
            Assert.That(view.Availability, Is.EqualTo(CloudStorageAvailability.Configured));
            Assert.That(view.LastFailure?.Reason, Is.EqualTo(expectedReason));
            Assert.That(alerts, Has.Some.Contain("copied to the SFTP server"), "No copy failure alert was sent.");
            foreach (var (name, secret) in secrets)
            {
                var bytes = Encoding.UTF8.GetBytes(secret);
                Assert.That(view.ToString(), Does.Not.Contain(secret), $"The status view contains the {name}.");
                Assert.That(healthReport, Does.Not.Contain(secret), $"The health report contains the {name}.");
                Assert.That(
                    exports.Any(request => request.Path is MetricsPath or LogsPath && Contains(request.Body, bytes)),
                    Is.False,
                    $"The exported telemetry contains the {name}.");
                Assert.That(
                    appLogs.Any(record => record.Message.Contains(secret, StringComparison.Ordinal)
                                          || record.Exception?.ToString().Contains(secret, StringComparison.Ordinal) == true),
                    Is.False,
                    $"An app log entry contains the {name}.");
                Assert.That(alerts, Has.None.Contain(secret), $"An admin chat alert contains the {name}.");
            }
        }
    }

    private static bool Contains(byte[] body, byte[] value)
    {
        return body.AsSpan().IndexOf(value) >= 0;
    }
}
