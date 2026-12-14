using System.Text;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores backup copies on the SFTP server configured in <see cref="SftpOptions"/>, as
/// <c>&lt;RemoteFolder&gt;/&lt;BotName&gt;/&lt;archive&gt;.zip</c> with an <c>.md5</c> file next to each.
/// </summary>
/// <remarks>
/// Every operation opens its own connection with the options current at its start. A host key that does not match
/// <see cref="SftpOptions.HostKeyFingerprint"/> is rejected before anything is sent. An upload is renamed to its final
/// name only after its size is checked and its checksum file is written, so a copy under its final name is always
/// complete.
/// </remarks>
public sealed class SftpBackupStore : IRemoteBackupStore
{
    /// <summary>Suffix of the file that holds a copy's MD5 checksum.</summary>
    internal const string ChecksumSuffix = ".md5";

    private const string NoSpaceMessage = "No space left on device";
    private const int Md5HexLength = 32;

    private readonly IOptionsMonitor<SftpOptions> _options;
    private readonly HybridCache _cache;
    private readonly ILogger<SftpBackupStore> _logger;

    public SftpBackupStore(
        IOptionsMonitor<SftpOptions> options,
        HybridCache cache,
        ILogger<SftpBackupStore> logger)
    {
        _options = options;
        _cache = cache;
        _logger = logger;
    }

    /// <inheritdoc />
    public RemoteStorageSetup Setup
    {
        get
        {
            var options = _options.CurrentValue;
            return new RemoteStorageSetup
            {
                IsConfigured = options.IsConfigured,
                Target = options.IsConfigured ? options.Target : null
            };
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RemoteBackupCopy>> List(string botName, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<RemoteBackupCopy>>(async (client, folder) =>
        {
            var botFolder = BotFolder(folder, botName);
            var archives = new List<Renci.SshNet.Sftp.ISftpFile>();
            var checksumFiles = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                await foreach (var file in client.ListDirectoryAsync(botFolder, cancellationToken))
                {
                    if (!file.IsRegularFile)
                    {
                        continue;
                    }

                    if (BackupArchiveName.HasExtension(file.Name))
                    {
                        archives.Add(file);
                    }
                    else if (file.Name.EndsWith(BackupArchiveName.Extension + ChecksumSuffix, StringComparison.Ordinal))
                    {
                        checksumFiles.Add(file.Name);
                    }
                }
            }
            catch (SftpPathNotFoundException)
            {
                return [];
            }

            var copies = new List<RemoteBackupCopy>(archives.Count);
            foreach (var archive in archives)
            {
                var md5 = checksumFiles.Contains(archive.Name + ChecksumSuffix)
                    ? await ReadChecksum(client, $"{botFolder}/{archive.Name}{ChecksumSuffix}", cancellationToken)
                    : string.Empty;
                copies.Add(new RemoteBackupCopy
                {
                    Name = archive.Name,
                    Size = archive.Length,
                    Date = BackupArchiveName.GetDate(archive.Name, archive.LastWriteTimeUtc.ToLocalTime()),
                    Md5 = md5
                });
            }

            return copies;
        }, cancellationToken);

    /// <inheritdoc />
    public Task Upload(string botName, string localPath, string md5, CancellationToken cancellationToken) =>
        Change(botName, async (client, folder) =>
        {
            var backupName = Path.GetFileName(localPath);
            var botFolder = BotFolder(folder, botName);
            var copyPath = CopyPath(botFolder, backupName);
            var partialPath = copyPath + BackupArchiveName.PartialExtension;

            await EnsureFolder(client, botFolder, cancellationToken);

            long localSize;
            await using (var input = new FileStream(
                             localPath,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             bufferSize: 81920,
                             useAsync: true))
            {
                localSize = input.Length;
                await client.UploadFileAsync(input, partialPath, true, null, cancellationToken);
            }

            var uploaded = await client.GetAttributesAsync(partialPath, cancellationToken);
            if (uploaded.Size != localSize)
            {
                await TryDelete(client, partialPath, cancellationToken);
                throw new BackupException(BackupOperationFailure.ChecksumMismatch);
            }

            await WriteChecksum(client, copyPath + ChecksumSuffix, md5, cancellationToken);
            await MoveIntoPlace(client, partialPath, copyPath, cancellationToken);
            return null;
        }, cancellationToken);

    /// <inheritdoc />
    public Task Download(string botName, string backupName, string destinationPath, CancellationToken cancellationToken) =>
        Run<object?>(async (client, folder) =>
        {
            var copyPath = CopyPath(BotFolder(folder, botName), backupName);
            await using var output = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);
            await client.DownloadFileAsync(copyPath, output, cancellationToken);
            return null;
        }, cancellationToken);

    /// <inheritdoc />
    public Task Delete(string botName, string backupName, CancellationToken cancellationToken) =>
        Change(botName, async (client, folder) =>
        {
            var copyPath = CopyPath(BotFolder(folder, botName), backupName);
            await client.DeleteFileAsync(copyPath, cancellationToken);
            try
            {
                await client.DeleteFileAsync(copyPath + ChecksumSuffix, cancellationToken);
            }
            catch (SftpPathNotFoundException)
            {
                // the copy had no checksum file
            }

            return null;
        }, cancellationToken);

    /// <inheritdoc />
    public Task CheckAccess(CancellationToken cancellationToken) =>
        Run<object?>(async (client, folder) =>
        {
            await EnsureFolder(client, folder, cancellationToken);
            var testPath = $"{JoinFolder(folder)}.botfarm-check-{Guid.NewGuid():N}";
            try
            {
                await WriteChecksum(client, testPath, "check", cancellationToken);
            }
            finally
            {
                await TryDelete(client, testPath, CancellationToken.None);
            }

            return null;
        }, cancellationToken);

    // A change that fails may still have reached the server, so the cached list is removed either way.
    private async Task Change(
        string botName,
        Func<SftpClient, string, Task<object?>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await Run(operation, cancellationToken);
        }
        finally
        {
            await _cache.RemoveAsync(BackupCatalog.CopiesCacheKey(botName, Setup.Target), CancellationToken.None);
        }
    }

    private async Task<T> Run<T>(Func<SftpClient, string, Task<T>> operation, CancellationToken cancellationToken)
    {
        var options = _options.CurrentValue;
        if (!options.IsConfigured)
        {
            throw new BackupException(
                BackupOperationFailure.Unexpected,
                new InvalidOperationException("Backup copies are not set up."));
        }

        var hostKeyRejected = false;
        try
        {
            var (connectionInfo, authentication, key) = CreateConnectionInfo(options);
            using var authenticationOwner = authentication;
            using var keyOwner = key as IDisposable;
            using var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += (_, e) =>
            {
                e.CanTrust = SftpHostKeyFingerprint.Matches(options.HostKeyFingerprint!, e.FingerPrintSHA256);
                hostKeyRejected = !e.CanTrust;
            };

            await client.ConnectAsync(cancellationToken);
            try
            {
                return await operation(client, options.RemoteFolder);
            }
            finally
            {
                client.Disconnect();
            }
        }
        catch (BackupException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reason = Translate(ex, hostKeyRejected);
            _logger.LogDebug(ex, "SFTP request to {Target} failed: {Reason}.", options.Target, reason);
            throw new BackupException(reason, ex);
        }
    }

    private static (ConnectionInfo Info, AuthenticationMethod Authentication, PrivateKeyFile? Key) CreateConnectionInfo(
        SftpOptions options)
    {
        AuthenticationMethod authentication;
        PrivateKeyFile? key = null;
        if (!string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            try
            {
                key = ReadPrivateKey(options);
            }
            catch (Exception exception)
            {
                // The reader's exception is not kept, only its type: some of its messages quote text read from inside
                // the key, and for a damaged OpenSSH key the key type runs into the private key bytes.
                throw new BackupException(
                    BackupOperationFailure.PrivateKeyUnreadable,
                    new InvalidOperationException($"The SFTP private key could not be read ({exception.GetType().Name})."));
            }

            authentication = new PrivateKeyAuthenticationMethod(options.UserName!, key);
        }
        else
        {
            authentication = new PasswordAuthenticationMethod(options.UserName!, options.Password!);
        }

        return (new ConnectionInfo(options.Host!, options.Port, options.UserName!, authentication), authentication, key);
    }

    private static PrivateKeyFile ReadPrivateKey(SftpOptions options)
    {
        var passphrase = string.IsNullOrEmpty(options.PrivateKeyPassphrase) ? null : options.PrivateKeyPassphrase;
        using var text = new MemoryStream(Encoding.UTF8.GetBytes(options.PrivateKey!.Trim()));
        return new PrivateKeyFile(text, passphrase);
    }

    private BackupOperationFailure Translate(Exception exception, bool hostKeyRejected)
    {
        if (hostKeyRejected)
        {
            return BackupOperationFailure.HostKeyMismatch;
        }

        return exception switch
        {
            SshAuthenticationException or SftpPermissionDeniedException => BackupOperationFailure.AccessRejected,
            SftpPathNotFoundException => BackupOperationFailure.NotFound,
            _ when TransientErrors.IsTransient(exception) => BackupOperationFailure.Network,
            SshException when exception.Message.Contains(NoSpaceMessage, StringComparison.OrdinalIgnoreCase) =>
                BackupOperationFailure.StorageFull,
            _ => BackupOperationFailure.Unexpected
        };
    }

    private static string BotFolder(string folder, string botName)
    {
        ValidateName(botName);
        return JoinFolder(folder) + botName;
    }

    private static string CopyPath(string botFolder, string backupName)
    {
        ValidateName(backupName);
        return $"{botFolder}/{backupName}";
    }

    private static string JoinFolder(string folder) => folder == "/" ? "/" : folder + "/";

    private static void ValidateName(string name)
    {
        if (!BackupArchiveName.IsPlainName(name))
        {
            throw new BackupException(BackupOperationFailure.NotFound);
        }
    }

    private static async Task EnsureFolder(SftpClient client, string folder, CancellationToken cancellationToken)
    {
        var current = folder.StartsWith('/') ? "/" : string.Empty;
        foreach (var segment in folder.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 0 || current.EndsWith('/') ? current + segment : $"{current}/{segment}";
            if (!await client.ExistsAsync(current, cancellationToken))
            {
                await client.CreateDirectoryAsync(current, cancellationToken);
            }
        }
    }

    private static async Task WriteChecksum(
        SftpClient client,
        string path,
        string content,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.ASCII.GetBytes(content.ToLowerInvariant());
        await using var stream = await client.OpenAsync(path, FileMode.Create, FileAccess.Write, cancellationToken);
        await stream.WriteAsync(bytes, cancellationToken);
    }

    private static async Task<string> ReadChecksum(SftpClient client, string path, CancellationToken cancellationToken)
    {
        var buffer = new byte[Md5HexLength * 2];
        int length;
        try
        {
            await using var stream = await client.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellationToken);
            length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        }
        catch (SftpPathNotFoundException)
        {
            return string.Empty;
        }

        var md5 = Encoding.ASCII.GetString(buffer, 0, length).Trim().ToLowerInvariant();
        return md5.Length == Md5HexLength && md5.All(char.IsAsciiHexDigitLower) ? md5 : string.Empty;
    }

    private static async Task MoveIntoPlace(
        SftpClient client,
        string partialPath,
        string copyPath,
        CancellationToken cancellationToken)
    {
        try
        {
            client.RenameFile(partialPath, copyPath, isPosix: true);
        }
        catch (NotSupportedException)
        {
            if (await client.ExistsAsync(copyPath, cancellationToken))
            {
                await client.DeleteFileAsync(copyPath, cancellationToken);
            }

            await client.RenameFileAsync(partialPath, copyPath, cancellationToken);
        }
    }

    private static async Task TryDelete(SftpClient client, string path, CancellationToken cancellationToken)
    {
        try
        {
            await client.DeleteFileAsync(path, cancellationToken);
        }
        catch (Exception ex) when (ex is SshException or InvalidOperationException)
        {
            // best effort; a leftover partial or test file is never listed
        }
    }
}
