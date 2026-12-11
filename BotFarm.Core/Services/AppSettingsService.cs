using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="IAppSettingsService"/>
/// <remarks>
/// Saves and resets run one at a time, and change the settings in memory only after the store accepted the write. Each
/// stored change is one information entry, plus one per SFTP secret that was replaced or cleared, never with its value.
/// </remarks>
internal sealed class AppSettingsService(
    AppSettingsProvider provider,
    IAppSettingsStore store,
    IAppSettingsValidator validator,
    AppSettingsProtector protector,
    TimeProvider timeProvider,
    ILogger<AppSettingsService> logger) : IAppSettingsService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsLoaded => provider.IsLoaded;

    public AppSettingsDocument GetSettings(AppSettingsGroup group) => Visible(provider.Get(group).Document);

    public bool IsInvalid(AppSettingsGroup group) => provider.Get(group).IsInvalid;

    public Task<AppSettingsSaveResult> SaveAsync(
        AppSettingsDocument settings,
        string userName,
        SftpSecretChanges? secrets = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ChangeAsync(settings.Group, settings, settings.Version, userName, secrets, cancellationToken);
    }

    public Task<AppSettingsSaveResult> ResetAsync(
        AppSettingsGroup group,
        long expectedVersion,
        string userName,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(group, null, expectedVersion, userName, null, cancellationToken);

    /// <summary>Saves <paramref name="settings"/>, or resets the group when it is <see langword="null"/>.</summary>
    private async Task<AppSettingsSaveResult> ChangeAsync(
        AppSettingsGroup group,
        AppSettingsDocument? settings,
        long expectedVersion,
        string userName,
        SftpSecretChanges? secrets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userName);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var current = provider.Get(group);
            if (!provider.IsLoaded)
            {
                return new AppSettingsSaveResult.NotLoaded();
            }

            if (expectedVersion != current.Document.Version)
            {
                return new AppSettingsSaveResult.Conflict(Visible(current.Document));
            }

            var document = AppSettingsDocument.Empty(group);
            var plain = SftpSecrets.None;
            if (settings is not null)
            {
                (document, plain) = ApplySecrets(settings, current, secrets ?? new SftpSecretChanges());
                if (!current.IsInvalid && document.HasSameSettingsAs(current.Document))
                {
                    return new AppSettingsSaveResult.Saved(Visible(current.Document));
                }

                var now = timeProvider.GetUtcNow().UtcDateTime;
                document = document with
                {
                    Version = expectedVersion + 1,
                    UpdatedAtUtc = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc),
                    UpdatedBy = userName
                };
                var failures = validator.Validate(document, plain);
                if (failures.Count > 0)
                {
                    return new AppSettingsSaveResult.Invalid(failures);
                }
            }

            var action = settings is null ? "reset" : "saved";
            try
            {
                var stored = settings is null
                    ? await store.DeleteAsync(group, expectedVersion, cancellationToken)
                    : await store.ReplaceAsync(document, expectedVersion, cancellationToken);
                if (!stored)
                {
                    return await provider.LoadAsync(cancellationToken)
                        ? new AppSettingsSaveResult.Conflict(Visible(provider.Get(group).Document))
                        : new AppSettingsSaveResult.Failed("The settings could not be read.");
                }
            }
            catch (Exception exception) when (PersistenceFailures.Is(exception))
            {
                logger.LogWarning(exception, "Settings of group {Group} could not be {Action}.", group, action);
                return new AppSettingsSaveResult.Failed($"The settings could not be {action}.");
            }

            provider.Apply(document, plain);
            if (settings is null)
            {
                logger.LogInformation("Settings of group {Group} were reset to the defaults by {Administrator}.", group, userName);
            }
            else
            {
                logger.LogInformation("Settings of group {Group} were saved by {Administrator}: {Settings}", group, userName, document);
            }

            if (current.Document is SftpSettingsDocument before && document is SftpSettingsDocument after)
            {
                LogSecret(userName, "Password", before.ProtectedPassword, after.ProtectedPassword);
                LogSecret(userName, "PrivateKey", before.ProtectedPrivateKey, after.ProtectedPrivateKey);
                LogSecret(userName, "PrivateKeyPassphrase", before.ProtectedPrivateKeyPassphrase, after.ProtectedPrivateKeyPassphrase);
            }

            return new AppSettingsSaveResult.Saved(Visible(document));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// <paramref name="settings"/> with its SFTP secrets after <paramref name="changes"/>, protected, and their plain
    /// values. A kept secret comes from the stored settings, never from <paramref name="settings"/>.
    /// </summary>
    private (AppSettingsDocument Document, SftpSecrets Plain) ApplySecrets(
        AppSettingsDocument settings,
        AppSettingsProvider.GroupState current,
        SftpSecretChanges changes)
    {
        if (settings is not SftpSettingsDocument sftp)
        {
            return (settings, SftpSecrets.None);
        }

        var stored = (SftpSettingsDocument)current.Document;
        var password = Merge(changes.Password, stored.ProtectedPassword, current.Secrets.Password);
        var key = Merge(changes.PrivateKey, stored.ProtectedPrivateKey, current.Secrets.PrivateKey);
        var passphrase = Merge(
            changes.PrivateKeyPassphrase,
            stored.ProtectedPrivateKeyPassphrase,
            current.Secrets.PrivateKeyPassphrase);
        var document = sftp with
        {
            ProtectedPassword = password.Protected,
            ProtectedPrivateKey = key.Protected,
            ProtectedPrivateKeyPassphrase = passphrase.Protected
        };
        return (document, new SftpSecrets(password.Plain, key.Plain, passphrase.Plain));
    }

    private (string? Protected, string? Plain) Merge(SecretChange change, string? storedProtected, string? storedPlain) =>
        change is { Kind: SecretChangeKind.Replace, Value: { } value } && !string.IsNullOrWhiteSpace(value)
            ? (protector.ProtectSftpSecret(value), value)
            : change.Kind == SecretChangeKind.Clear ? (null, null)
            : (storedProtected, storedPlain);

    private void LogSecret(string userName, string secret, string? before, string? after)
    {
        var action = after is null ? (before is null ? null : "cleared") : (after == before ? null : "replaced");
        if (action is not null)
        {
            logger.LogInformation(
                "Secret {Secret} of group {Group} was {Action} by {Administrator}.",
                secret,
                AppSettingsGroup.Sftp,
                action,
                userName);
        }
    }

    private static AppSettingsDocument Visible(AppSettingsDocument document) =>
        document is SftpSettingsDocument sftp ? sftp.WithoutSecrets() : document;
}
