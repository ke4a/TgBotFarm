using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="IAppSettingsService"/>
/// <remarks>
/// Settings in memory change only after the store accepted the write. Log entries never contain a secret's value.
/// </remarks>
internal sealed class AppSettingsService(
    AppSettingsProvider provider,
    IAppSettingsStore store,
    IAppSettingsValidator validator,
    AppSettingsProtector protector,
    TimeProvider timeProvider,
    IAdminHistory history,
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
            if (!provider.IsLoaded)
            {
                return new AppSettingsSaveResult.NotLoaded();
            }

            var current = provider.Get(group);
            if (expectedVersion != current.Document.Version)
            {
                return new AppSettingsSaveResult.Conflict(Visible(current.Document));
            }

            var document = AppSettingsDocument.Empty(group) with { Version = expectedVersion + 1 };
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

            // Null for a reset that changes nothing, which is not part of the history.
            var entry = current.IsInvalid || !document.HasSameSettingsAs(current.Document)
                ? new AdminHistoryEntry
                {
                    Administrator = userName,
                    Action = settings is null ? AdminActions.SettingsReset : AdminActions.SettingsSave,
                    Target = group.ToString(),
                    Result = AdminHistoryResult.Done,
                    Details = DescribeChanges(current.Document, document)
                }
                : null;

            var action = settings is null ? "reset" : "saved";
            try
            {
                await (settings is null
                    ? store.DeleteAsync(group, cancellationToken)
                    : store.ReplaceAsync(document, cancellationToken));
            }
            catch (Exception exception) when (PersistenceFailures.Is(exception))
            {
                logger.LogWarning(exception, "Settings of group {Group} could not be {Action}.", group, action);
                if (entry is not null)
                {
                    await history.RecordAsync(entry with
                    {
                        Result = AdminHistoryResult.Failed,
                        Reason = AdminActions.Reasons.StoreUnavailable
                    });
                }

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

            foreach (var (secret, change) in SecretChanges(current.Document, document))
            {
                logger.LogInformation(
                    "Secret {Secret} of group {Group} was {Action} by {Administrator}.",
                    secret,
                    AppSettingsGroup.Sftp,
                    change,
                    userName);
            }

            if (entry is not null)
            {
                await history.RecordAsync(entry);
            }

            return new AppSettingsSaveResult.Saved(Visible(document));
        }
        finally
        {
            _gate.Release();
        }
    }

    // A kept secret comes from the stored settings, never from the submitted ones.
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

    private static IReadOnlyList<AdminHistoryDetail> DescribeChanges(
        AppSettingsDocument before,
        AppSettingsDocument after) =>
    [
        .. after.NamesOfSettingsDifferingFrom(before)
            .Select(name => new AdminHistoryDetail(AdminActions.Details.Changed, name)),
        .. SecretChanges(before, after).Select(secret => new AdminHistoryDetail(secret.Change, secret.Name))
    ];

    // The change of each secret that was replaced or cleared, as a detail code of the history.
    private static IEnumerable<(string Name, string Change)> SecretChanges(
        AppSettingsDocument before,
        AppSettingsDocument after)
    {
        if (before is not SftpSettingsDocument old || after is not SftpSettingsDocument updated)
        {
            return [];
        }

        return new[]
            {
                (Name: "Password", Old: old.ProtectedPassword, New: updated.ProtectedPassword),
                (Name: "PrivateKey", Old: old.ProtectedPrivateKey, New: updated.ProtectedPrivateKey),
                (Name: "PrivateKeyPassphrase", Old: old.ProtectedPrivateKeyPassphrase, New: updated.ProtectedPrivateKeyPassphrase)
            }
            .Where(secret => secret.Old != secret.New)
            .Select(secret => (
                secret.Name,
                secret.New is null ? AdminActions.Details.Cleared : AdminActions.Details.Replaced));
    }

    private static AppSettingsDocument Visible(AppSettingsDocument document) =>
        document is SftpSettingsDocument sftp ? sftp.WithoutSecrets() : document;
}
