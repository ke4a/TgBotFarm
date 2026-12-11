using System.Text;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Renci.SshNet;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="IAppSettingsValidator"/>
internal sealed class AppSettingsValidator : IAppSettingsValidator
{
    private const int MinimumPort = 1;
    private const int MaximumPort = 65535;
    private const long MinimumMemoryThresholdMb = 1;
    private const long MaximumMemoryThresholdMb = 1_048_576;
    private const int MaximumRestartEveryHours = 720;

    public IReadOnlyList<AppSettingsFieldFailure> Validate(AppSettingsDocument document, SftpSecrets plainSecrets)
    {
        ArgumentNullException.ThrowIfNull(document);

        var failures = new List<AppSettingsFieldFailure>();
        switch (document)
        {
            case BackupSettingsDocument backups:
                ValidateBackups(backups, failures);
                break;
            case SftpSettingsDocument sftp:
                ValidateSftp(sftp, plainSecrets, failures);
                break;
            case AppGroupSettingsDocument app:
                ValidateApp(app, failures);
                break;
            case LoggingSettingsDocument logging:
                ValidateLogging(logging, failures);
                break;
            default:
                throw new ArgumentException("The settings group is not known.", nameof(document));
        }

        return failures;
    }

    private static void ValidateBackups(BackupSettingsDocument document, List<AppSettingsFieldFailure> failures)
    {
        if (document.BackupTime is not null && !BackupSchedule.TryParseTime(document.BackupTime, out _))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(BackupSettingsDocument.BackupTime),
                $"Backup time must be a 24-hour time in {BackupSchedule.TimeFormat} form, for example {AppSettingsDefaults.BackupTime}."));
        }

        if (document.TimeZone is not null && !BackupSchedule.TryFindTimeZone(document.TimeZone, out _))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(BackupSettingsDocument.TimeZone),
                "Time zone must be an IANA time zone ID known to this system, for example Europe/Berlin or UTC."));
        }

        if (document.KeepOnServer is { } keepOnServer && !IsValidKeep(keepOnServer))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(BackupSettingsDocument.KeepOnServer),
                $"Archives kept on the server must be a whole number from {BackupRetentionOptions.MinimumKeep} to {BackupRetentionOptions.MaximumKeep}."));
        }

        if (document.KeepRemote is { } keepRemote && !IsValidKeep(keepRemote))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(BackupSettingsDocument.KeepRemote),
                $"Copies kept on the SFTP server must be a whole number from {BackupRetentionOptions.MinimumKeep} to {BackupRetentionOptions.MaximumKeep}."));
        }
    }

    private static bool IsValidKeep(int keep) =>
        keep is >= BackupRetentionOptions.MinimumKeep and <= BackupRetentionOptions.MaximumKeep;

    private static void ValidateSftp(SftpSettingsDocument document, SftpSecrets plainSecrets, List<AppSettingsFieldFailure> failures)
    {
        if (document.Port is { } port && port is < MinimumPort or > MaximumPort)
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(SftpSettingsDocument.Port),
                $"SFTP port must be a whole number from {MinimumPort} to {MaximumPort}."));
        }

        if (!string.IsNullOrWhiteSpace(document.Host))
        {
            if (string.IsNullOrWhiteSpace(document.UserName))
            {
                failures.Add(new AppSettingsFieldFailure(
                    nameof(SftpSettingsDocument.UserName),
                    "The SFTP user name is required when a host is set."));
            }

            if (string.IsNullOrWhiteSpace(document.HostKeyFingerprint))
            {
                failures.Add(new AppSettingsFieldFailure(
                    nameof(SftpSettingsDocument.HostKeyFingerprint),
                    "The SFTP host key fingerprint is required when a host is set."));
            }

            if (string.IsNullOrWhiteSpace(plainSecrets.Password) && string.IsNullOrWhiteSpace(plainSecrets.PrivateKey))
            {
                failures.Add(new AppSettingsFieldFailure(
                    nameof(SftpSecretChanges.Password),
                    "A password or a private key is required when a host is set."));
            }
        }

        if (!string.IsNullOrWhiteSpace(document.HostKeyFingerprint)
            && !SftpHostKeyFingerprint.TryParse(document.HostKeyFingerprint, out _))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(SftpSettingsDocument.HostKeyFingerprint),
                "The SFTP host key fingerprint must be the SHA256 fingerprint of the server's host key."));
        }

        if (!string.IsNullOrWhiteSpace(plainSecrets.PrivateKey)
            && !CanReadPrivateKey(plainSecrets.PrivateKey, plainSecrets.PrivateKeyPassphrase))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(SftpSecretChanges.PrivateKey),
                "The private key could not be read. Check the key text and, when it is encrypted, its passphrase."));
        }
    }

    /// <summary>
    /// Whether SSH.NET can read <paramref name="privateKey"/> with <paramref name="passphrase"/>. The reason it cannot
    /// is not reported, since the exception messages may quote the key.
    /// </summary>
    private static bool CanReadPrivateKey(string privateKey, string? passphrase)
    {
        try
        {
            using var text = new MemoryStream(Encoding.UTF8.GetBytes(privateKey.Trim()));
            using var key = new PrivateKeyFile(text, string.IsNullOrEmpty(passphrase) ? null : passphrase);
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static void ValidateApp(AppGroupSettingsDocument document, List<AppSettingsFieldFailure> failures)
    {
        if (document.MemoryThresholdMb is { } threshold
            && threshold is < MinimumMemoryThresholdMb or > MaximumMemoryThresholdMb)
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(AppGroupSettingsDocument.MemoryThresholdMb),
                $"Memory threshold must be a whole number of megabytes from {MinimumMemoryThresholdMb} to {MaximumMemoryThresholdMb}."));
        }

        if (document.RestartEveryHours is { } hours && hours is < 0 or > MaximumRestartEveryHours)
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(AppGroupSettingsDocument.RestartEveryHours),
                $"Restart interval must be 0 (off) or a whole number of hours from 1 to {MaximumRestartEveryHours}."));
        }
    }

    private static void ValidateLogging(LoggingSettingsDocument document, List<AppSettingsFieldFailure> failures)
    {
        if (document.MinimumLevel is not null && !LoggingSettingsDocument.TryParseLevel(document.MinimumLevel, out _))
        {
            failures.Add(new AppSettingsFieldFailure(
                nameof(LoggingSettingsDocument.MinimumLevel),
                $"Minimum level must be one of {string.Join(", ", LoggingSettingsDocument.Levels.Take(LoggingSettingsDocument.Levels.Count - 1))} or {LoggingSettingsDocument.Levels[^1]}."));
        }
    }
}
