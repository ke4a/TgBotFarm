using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared;
using BotFarm.TestKit;
using BotFarm.IntegrationTests.Support;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Saves an SFTP server that cannot be reached through the settings service, creates a backup that fails to copy and
/// checks the connection, then checks that neither the password, the private key text nor the key passphrase reaches
/// the status view, the health report, the exported metrics and logs, the app's own logs, the admin chat alert or the
/// Backup copies card and the Backup settings dialog rendered over the app's own services.
/// </summary>
[TestFixture]
public class SftpSecretExposureTests
{
    private const string BotName = "TestBot";
    private const string LogsPath = "/v1/logs";
    private const string MetricsPath = "/v1/metrics";

    [Test]
    public async Task SftpSecrets_AppearInNeitherStatusHealthTelemetryLogsAlertsNorPages()
    {
        var password = $"sftp-password-{Guid.NewGuid():N}";
        var passphrase = $"sftp-passphrase-{Guid.NewGuid():N}";

        await CheckSecretsStayHidden(
            new SftpSecretChanges(Password: SecretChange.Replace(password), PrivateKeyPassphrase: SecretChange.Replace(passphrase)),
            [("password", password), ("passphrase", passphrase)]);
    }

    [Test]
    public async Task SftpPrivateKeyText_AppearsInNeitherStatusHealthTelemetryLogsAlertsNorPages()
    {
        var key = TestPrivateKeys.Unencrypted();
        var keyLines = key.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(3).ToArray();

        await CheckSecretsStayHidden(
            new SftpSecretChanges(PrivateKey: SecretChange.Replace(key)),
            keyLines.Select((line, index) => ($"private key line {index + 1}", line)).ToArray());
    }

    private static async Task CheckSecretsStayHidden(SftpSecretChanges secretChanges, (string Name, string Secret)[] secrets)
    {
        await using var endpoint = await FakeOtlpEndpoint.StartAsync(HttpStatusCode.OK);
        var settings = new Dictionary<string, string?> { ["Telemetry:OtlpEndpoint"] = endpoint.BaseUrl };
        await using var app = await BotFarmAppFactory.CreateAsync(settings);
        await app.SaveSettingsAsync(
            new SftpSettingsDocument
            {
                Host = "127.0.0.1",
                Port = 1,
                UserName = "botfarm",
                HostKeyFingerprint = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
            },
            secretChanges);

        var copyQueue = app.Services.GetRequiredService<IBackupCopyQueue>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        copyQueue.CopyFinished += (_, _) => finished.TrySetResult();
        await app.Services.GetRequiredService<IBackupService>().BackupDatabase(BotName);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var statusService = app.Services.GetRequiredService<IRemoteStorageStatusService>();
        await BackupAssert.FailsWith(() => statusService.CheckConnection("exposure-admin"));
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
        var (cardMarkup, dialogMarkup) = await RenderBackupPagesAsync(app);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Setup.IsConfigured, Is.True);
            Assert.That(view.LastFailure?.Reason, Is.EqualTo(BackupOperationFailure.Network));
            Assert.That(alerts, Has.Some.Contain("copied to the SFTP server"), "No copy failure alert was sent.");
            Assert.That(dialogMarkup, Does.Contain("secret-field-stored"), "The dialog does not show the stored secrets.");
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
                Assert.That(cardMarkup, Does.Not.Contain(secret), $"The Backup copies card contains the {name}.");
                Assert.That(dialogMarkup, Does.Not.Contain(secret), $"The Backup settings dialog contains the {name}.");
            }
        }
    }

    /// <summary>
    /// Renders the Backup copies card and the Backup settings dialog over the app's own settings, status and retention
    /// services, and returns the markup of each.
    /// </summary>
    private static async Task<(string Card, string Dialog)> RenderBackupPagesAsync(BotFarmAppFactory app)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddAdminLocalizationForTests();
        context.Services.AddMudServices();
        context.AddAuthorization().SetAuthorized("exposure-admin");
        context.Services.AddSingleton(app.Services.GetRequiredService<IAppSettingsService>());
        context.Services.AddSingleton(app.Services.GetRequiredService<IRemoteStorageStatusService>());
        context.Services.AddSingleton(app.Services.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>());

        var card = context.Render<BackupCopiesCard>(parameters => parameters.AddCascadingValue(DisplayTimeZone.ServerLocal));
        card.WaitForState(() => card.FindAll(".stat-row").Count > 0, TimeSpan.FromSeconds(30));

        var dialogs = context.Render<MudDialogProvider>();
        var dialogService = context.Services.GetRequiredService<IDialogService>();
        await dialogs.InvokeAsync(() => dialogService.ShowAsync<BackupSettingsDialog>("Backup settings"));
        dialogs.WaitForState(() => dialogs.FindAll(".sftp-host-input input").Count == 1, TimeSpan.FromSeconds(30));

        return (card.Markup, dialogs.Markup);
    }

    private static bool Contains(byte[] body, byte[] value)
    {
        return body.AsSpan().IndexOf(value) >= 0;
    }
}
