using BotFarm.Core.Models;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace BotFarm.Core.Services;

/// <summary>
/// Fills <see cref="BackupRetentionOptions"/> from the backup settings the <see cref="AppSettingsProvider"/> holds,
/// with the defaults for settings that are not saved.
/// </summary>
internal sealed class BackupRetentionOptionsSetup : IConfigureOptions<BackupRetentionOptions>
{
    private readonly AppSettingsProvider _provider;

    public BackupRetentionOptionsSetup(AppSettingsProvider provider)
    {
        _provider = provider;
    }

    public void Configure(BackupRetentionOptions options)
    {
        var settings = (BackupSettingsDocument)_provider.Get(AppSettingsGroup.Backups).Document;
        options.KeepOnServer = settings.KeepOnServer ?? AppSettingsDefaults.KeepOnServer;
        options.KeepRemote = settings.KeepRemote ?? AppSettingsDefaults.KeepRemote;
    }
}

/// <summary>
/// Fills <see cref="SftpOptions"/> from the SFTP settings the <see cref="AppSettingsProvider"/> holds, secrets
/// included, with the defaults for settings that are not saved.
/// </summary>
internal sealed class SftpOptionsSetup : IConfigureOptions<SftpOptions>
{
    private readonly AppSettingsProvider _provider;

    public SftpOptionsSetup(AppSettingsProvider provider)
    {
        _provider = provider;
    }

    public void Configure(SftpOptions options)
    {
        var (document, secrets, _) = _provider.Get(AppSettingsGroup.Sftp);
        var settings = (SftpSettingsDocument)document;
        options.Host = settings.Host;
        options.Port = settings.Port ?? AppSettingsDefaults.SftpPort;
        options.UserName = settings.UserName;
        options.RemoteFolder = NormalizeFolder(settings.RemoteFolder);
        options.HostKeyFingerprint = settings.HostKeyFingerprint;
        options.Password = secrets.Password;
        options.PrivateKey = secrets.PrivateKey;
        options.PrivateKeyPassphrase = secrets.PrivateKeyPassphrase;
    }

    // The default folder when none is saved; otherwise the folder without surrounding white space or a trailing slash.
    private static string NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return AppSettingsDefaults.SftpRemoteFolder;
        }

        var trimmed = folder.Trim().TrimEnd('/');
        return trimmed.Length == 0 ? "/" : trimmed;
    }
}

/// <summary>
/// Tells <see cref="IOptionsMonitor{TOptions}"/> that options filled from the <see cref="AppSettingsProvider"/> changed.
/// </summary>
/// <typeparam name="TOptions">The options type.</typeparam>
public sealed class AppSettingsChangeTokenSource<TOptions> : IOptionsChangeTokenSource<TOptions>
{
    private readonly AppSettingsProvider _provider;
    private readonly AppSettingsGroup[] _groups;

    /// <param name="provider">The provider the options are filled from.</param>
    /// <param name="name">The name of the options instance that changes.</param>
    /// <param name="groups">The settings groups the options read.</param>
    public AppSettingsChangeTokenSource(AppSettingsProvider provider, string? name, params AppSettingsGroup[] groups)
    {
        _provider = provider;
        Name = name;
        _groups = groups;
    }

    /// <inheritdoc />
    public string? Name { get; }

    /// <inheritdoc />
    public IChangeToken GetChangeToken() => _provider.GetChangeToken(_groups);
}
