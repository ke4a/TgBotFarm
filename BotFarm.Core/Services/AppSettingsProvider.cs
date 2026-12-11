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
/// A group whose document cannot be read or fails validation is invalid as a whole: its values are dropped so the
/// defaults apply, and its version is kept so a save or reset can replace the document.
/// </remarks>
public sealed class AppSettingsProvider(
    IAppSettingsStore store,
    IAppSettingsValidator validator,
    AppSettingsProtector protector,
    ILogger<AppSettingsProvider> logger)
{
    private static readonly AppSettingsGroup[] Groups = Enum.GetValues<AppSettingsGroup>();

    private readonly Lock _updateLock = new();
    private readonly ConcurrentDictionary<AppSettingsGroup, ConfigurationReloadToken> _changeTokens = new();
    private volatile GroupState[] _groups = Groups.Select(group => new GroupState(AppSettingsDocument.Empty(group), SftpSecrets.None, false)).ToArray();
    private volatile bool _isLoaded;

    /// <summary>
    /// Whether the saved settings have been read since startup.
    /// </summary>
    public bool IsLoaded => _isLoaded;

    /// <summary>
    /// Reads every group from the store and puts the settings in effect, firing the tokens of the groups that changed.
    /// </summary>
    /// <returns><see langword="false"/> when the store could not be read; the settings stay as they were.</returns>
    public async Task<bool> LoadAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<StoredAppSettings> stored;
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

        var loaded = Groups.Select(group => CreateState(group, stored.FirstOrDefault(read => read.Document.Group == group))).ToArray();
        List<AppSettingsGroup> changed;
        lock (_updateLock)
        {
            var first = !_isLoaded;
            changed = Groups.Where(group => first || !_groups[(int)group].Equals(loaded[(int)group])).ToList();
            _groups = loaded;
            _isLoaded = true;
        }

        FireChangeTokens(changed);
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

    internal void Apply(AppSettingsDocument document, SftpSecrets secrets)
    {
        lock (_updateLock)
        {
            var groups = (GroupState[])_groups.Clone();
            groups[(int)document.Group] = new GroupState(document, secrets, false);
            _groups = groups;
        }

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

    private GroupState CreateState(AppSettingsGroup group, StoredAppSettings? read)
    {
        var empty = AppSettingsDocument.Empty(group);
        if (read is null)
        {
            return new GroupState(empty, SftpSecrets.None, false);
        }

        if (read.ReadFailure is not null)
        {
            logger.LogError(read.ReadFailure, "The saved app settings of group {Group} could not be read; the defaults apply until the group is saved or reset.", group);
            return new GroupState(read.Document, SftpSecrets.None, true);
        }

        var document = read.Document;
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
