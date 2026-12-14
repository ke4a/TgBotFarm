using System.Collections.Concurrent;
using System.Security.Cryptography;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

namespace BotFarm.Core.Services;

/// <summary>
/// Holds the app settings that administrators manage from the dashboard and tells readers when they change.
/// </summary>
/// <remarks>
/// A group whose document fails validation is invalid as a whole: its values are dropped so the defaults apply, and its
/// version and last save are kept.
/// </remarks>
public sealed class AppSettingsProvider(
    IAppSettingsStore store,
    IAppSettingsValidator validator,
    AppSettingsProtector protector,
    ILogger<AppSettingsProvider> logger)
{
    private static readonly AppSettingsGroup[] Groups = Enum.GetValues<AppSettingsGroup>();

    private readonly ConcurrentDictionary<AppSettingsGroup, ConfigurationReloadToken> _changeTokens = new();
    private volatile GroupState[] _groups = Groups.Select(group => new GroupState(AppSettingsDocument.Empty(group), SftpSecrets.None, false)).ToArray();
    private volatile bool _isLoaded;

    /// <summary>
    /// Whether the saved settings have been read since startup.
    /// </summary>
    public bool IsLoaded => _isLoaded;

    /// <summary>
    /// Reads every group from the store and puts the settings in effect, firing every group's change token.
    /// </summary>
    /// <returns><see langword="false"/> when the store could not be read; the settings stay as they were.</returns>
    public async Task<bool> LoadAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AppSettingsDocument> stored;
        try
        {
            stored = await store.GetAllAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException
                                          || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The saved app settings could not be read.");
            return false;
        }

        var loaded = Groups.Select(group => CreateState(group, stored.FirstOrDefault(document => document.Group == group))).ToArray();

        // In this order, so a caller that sees IsLoaded also sees the loaded settings.
        _groups = loaded;
        _isLoaded = true;

        FireChangeTokens(Groups);
        return true;
    }

    /// <summary>
    /// Returns a token that fires the next time any of <paramref name="groups"/> changes.
    /// </summary>
    public IChangeToken GetChangeToken(params AppSettingsGroup[] groups)
    {
        var tokens = groups
            .Distinct()
            .Select(group => (IChangeToken)_changeTokens.GetOrAdd(group, _ => new ConfigurationReloadToken()))
            .ToList();
        return tokens.Count == 1 ? tokens[0] : new CompositeChangeToken(tokens);
    }

    /// <summary>
    /// The group's saved settings; a <see langword="null"/> field is not saved.
    /// </summary>
    public AppSettingsDocument GetSettings(AppSettingsGroup group) => Get(group).Document;

    internal GroupState Get(AppSettingsGroup group) => _groups[(int)group];

    /// <summary>
    /// Puts <paramref name="document"/> in effect for its group and fires the group's change token. Calls must not
    /// overlap, and the settings must have been loaded.
    /// </summary>
    internal void Apply(AppSettingsDocument document, SftpSecrets secrets)
    {
        var groups = (GroupState[])_groups.Clone();
        groups[(int)document.Group] = new GroupState(document, secrets, false);
        _groups = groups;

        FireChangeTokens([document.Group]);
    }

    private void FireChangeTokens(IEnumerable<AppSettingsGroup> groups)
    {
        foreach (var group in groups)
        {
            _changeTokens.TryRemove(group, out var previous);
            try
            {
                previous?.OnReload();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "A listener of the app settings of group {Group} failed.", group);
            }
        }
    }

    private GroupState CreateState(AppSettingsGroup group, AppSettingsDocument? document)
    {
        var empty = AppSettingsDocument.Empty(group);
        if (document is null)
        {
            return new GroupState(empty, SftpSecrets.None, false);
        }

        var secrets = SftpSecrets.None;
        if (document is SftpSettingsDocument sftp)
        {
            secrets = new SftpSecrets(
                Unprotect(nameof(SftpSecretChanges.Password), sftp.ProtectedPassword),
                Unprotect(nameof(SftpSecretChanges.PrivateKey), sftp.ProtectedPrivateKey),
                Unprotect(nameof(SftpSecretChanges.PrivateKeyPassphrase), sftp.ProtectedPrivateKeyPassphrase));
            document = sftp with
            {
                ProtectedPassword = secrets.Password is null ? null : sftp.ProtectedPassword,
                ProtectedPrivateKey = secrets.PrivateKey is null ? null : sftp.ProtectedPrivateKey,
                ProtectedPrivateKeyPassphrase = secrets.PrivateKeyPassphrase is null ? null : sftp.ProtectedPrivateKeyPassphrase
            };
        }

        var failures = validator.Validate(document, secrets);
        if (failures.Count == 0)
        {
            return new GroupState(document, secrets, false);
        }

        logger.LogError(
            "The saved app settings of group {Group} are invalid ({Problems}); the defaults apply until the group is saved or reset.",
            group,
            string.Join(" ", failures.Select(failure => failure.Message)));
        return new GroupState(
            empty with { Version = document.Version, UpdatedAtUtc = document.UpdatedAtUtc, UpdatedBy = document.UpdatedBy },
            SftpSecrets.None,
            true);
    }

    private string? Unprotect(string secret, string? protectedValue)
    {
        try
        {
            return protectedValue is null ? null : protector.UnprotectSftpSecret(protectedValue);
        }
        catch (CryptographicException exception)
        {
            logger.LogError(
                exception,
                "Saved secret {Secret} of group {Group} could not be unprotected, so it is treated as not stored; enter it again on the dashboard.",
                secret,
                AppSettingsGroup.Sftp);
            return null;
        }
    }

    internal sealed record GroupState(AppSettingsDocument Document, SftpSecrets Secrets, bool IsInvalid);
}
