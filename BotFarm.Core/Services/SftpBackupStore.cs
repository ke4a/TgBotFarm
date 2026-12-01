using System.Text;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores backup copies on the SFTP server configured in <see cref="SftpOptions"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every operation opens its own connection and closes it when done. During the handshake the server's host key is
/// compared with <see cref="SftpOptions.HostKeyFingerprint"/>, and any other key is rejected before anything is sent.
/// The sign-in uses the key text in <see cref="SftpOptions.PrivateKey"/> when it is set, otherwise the key file at
/// <see cref="SftpOptions.PrivateKeyPath"/> when that is set, otherwise the password.
/// </para>
/// <para>
/// Copies are kept as <c>&lt;RemoteFolder&gt;/&lt;BotName&gt;/&lt;archive&gt;.zip</c>, each with
/// <c>&lt;archive&gt;.zip.md5</c> next to it holding the archive's MD5 as lowercase hex. An upload is written to
/// <c>&lt;archive&gt;.zip.partial</c>, its size is compared with the local archive's, the checksum file is written, and
/// the partial file is renamed over the copy with the OpenSSH <c>posix-rename</c> extension, or deleted-then-renamed
/// when the server lacks it. A copy therefore exists under its final name only once its checksum file exists.
/// </para>
/// <para>
/// Listing reads the <c>.zip</c> files of the bot's folder with their checksum files; a copy without a checksum file
/// is listed with an empty <see cref="CloudBackupCopy.Md5"/>, and partial and other files are ignored. A missing bot
/// folder lists as empty, and only uploads and the access check create folders. A copy's date is the time in its name,
/// or the remote file's modification time. Deleting removes the copy and its checksum file only.
/// </para>
/// <para>
/// This is the single place where SSH.NET errors are turned into <see cref="CloudStorageException"/>: a rejected host
/// key gives <see cref="BackupOperationFailure.HostKeyMismatch"/>; a rejected sign-in or denied permission
/// <see cref="BackupOperationFailure.AccessRejected"/>; a missing file or folder
/// <see cref="BackupOperationFailure.NotFound"/>; a failure <see cref="TransientErrors"/> recognizes
/// <see cref="BackupOperationFailure.Network"/>; a failure whose message contains <c>No space left on device</c>
/// <see cref="BackupOperationFailure.StorageFull"/>; anything else <see cref="BackupOperationFailure.Unexpected"/>.
/// A private key that cannot be read or decrypted gives <see cref="BackupOperationFailure.PrivateKeyUnreadable"/> before
/// anything is sent. Cancellation is never translated.
/// </para>
/// </remarks>
public sealed class SftpBackupStore : ICloudBackupStore
{
    /// <summary>Suffix of the file that holds a copy's MD5 checksum.</summary>
    internal const string ChecksumSuffix = ".md5";

    /// <summary>Suffix of an upload in progress.</summary>
    internal const string PartialSuffix = ".partial";

    private const string LogPrefix = $"[{nameof(SftpBackupStore)}]";
    private const string Sha256Prefix = "SHA256:";
    private const string NoSpaceMessage = "No space left on device";
    private const int Md5HexLength = 32;

    private readonly IOptions<SftpOptions> _options;
    private readonly TransientErrors _transientErrors;
    private readonly ILogger<SftpBackupStore> _logger;

    public SftpBackupStore(IOptions<SftpOptions> options, TransientErrors transientErrors, ILogger<SftpBackupStore> logger)
    {
        _options = options;
        _transientErrors = transientErrors;
        _logger = logger;
    }

    /// <inheritdoc />
    /// <remarks>Read from <see cref="SftpOptions.MissingSetting"/> and <see cref="SftpOptions.Target"/>.</remarks>
    public CloudStorageSetup Setup
    {
        get
        {
            var options = _options.Value;
            var missingSetting = options.MissingSetting;
            return new CloudStorageSetup
            {
                IsConfigured = missingSetting == null,
                Target = missingSetting == null ? options.Target : null,
                MissingSetting = missingSetting
            };
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CloudBackupCopy>> List(string botName, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<CloudBackupCopy>>(async (client, folder) =>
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

                    if (file.Name.EndsWith(BackupArchiveName.Extension, StringComparison.Ordinal))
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

            var copies = new List<CloudBackupCopy>(archives.Count);
            foreach (var archive in archives)
            {
                var md5 = checksumFiles.Contains(archive.Name + ChecksumSuffix)
                    ? await ReadChecksum(client, $"{botFolder}/{archive.Name}{ChecksumSuffix}", cancellationToken)
                    : string.Empty;
                copies.Add(new CloudBackupCopy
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
    public Task<CloudBackupCopy> Upload(string botName, string localPath, string md5, CancellationToken cancellationToken) =>
        Run(async (client, folder) =>
        {
            var backupName = Path.GetFileName(localPath);
            var botFolder = BotFolder(folder, botName);
            var copyPath = CopyPath(botFolder, backupName);
            var partialPath = copyPath + PartialSuffix;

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
                throw new CloudStorageException(BackupOperationFailure.ChecksumMismatch);
            }

            await WriteChecksum(client, copyPath + ChecksumSuffix, md5, cancellationToken);
            await MoveIntoPlace(client, partialPath, copyPath, cancellationToken);

            var stored = await client.GetAttributesAsync(copyPath, cancellationToken);
            return new CloudBackupCopy
            {
                Name = backupName,
                Size = stored.Size,
                Date = BackupArchiveName.GetDate(backupName, stored.LastWriteTimeUtc.ToLocalTime()),
                Md5 = md5.ToLowerInvariant()
            };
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
        Run<object?>(async (client, folder) =>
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

    /// <summary>
    /// Connects, runs <paramref name="operation"/> with the configured folder, and translates any SSH.NET error.
    /// </summary>
    private async Task<T> Run<T>(Func<SftpClient, string, Task<T>> operation, CancellationToken cancellationToken)
    {
        var options = _options.Value;
        if (!options.IsConfigured)
        {
            throw new CloudStorageException(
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
                e.CanTrust = FingerprintMatches(options.HostKeyFingerprint!, e.FingerPrintSHA256);
                hostKeyRejected = !e.CanTrust;
            };

            await client.ConnectAsync(cancellationToken);
            try
            {
                return await operation(client, options.EffectiveRemoteFolder);
            }
            finally
            {
                client.Disconnect();
            }
        }
        catch (CloudStorageException)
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
            _logger.LogDebug(ex, "{LogPrefix} SFTP request to {Target} failed: {Reason}.", LogPrefix, options.Target, reason);
            throw new CloudStorageException(reason, ex);
        }
    }

    private static (ConnectionInfo Info, AuthenticationMethod Authentication, PrivateKeyFile? Key) CreateConnectionInfo(
        SftpOptions options)
    {
        AuthenticationMethod authentication;
        PrivateKeyFile? key = null;
        if (!string.IsNullOrWhiteSpace(options.PrivateKey) || !string.IsNullOrWhiteSpace(options.PrivateKeyPath))
        {
            try
            {
                key = ReadPrivateKey(options);
            }
            catch (Exception ex)
            {
                throw new CloudStorageException(
                    BackupOperationFailure.PrivateKeyUnreadable,
                    new InvalidOperationException("The SFTP private key could not be read.", ex));
            }

            authentication = new PrivateKeyAuthenticationMethod(options.UserName!, key);
        }
        else
        {
            authentication = new PasswordAuthenticationMethod(options.UserName!, options.Password!);
        }

        return (new ConnectionInfo(options.Host!, options.EffectivePort, options.UserName!, authentication), authentication, key);
    }

    private static PrivateKeyFile ReadPrivateKey(SftpOptions options)
    {
        var passphrase = string.IsNullOrEmpty(options.PrivateKeyPassphrase) ? null : options.PrivateKeyPassphrase;
        if (string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            return new PrivateKeyFile(options.PrivateKeyPath!, passphrase);
        }

        using var text = new MemoryStream(Encoding.UTF8.GetBytes(options.PrivateKey.Trim()));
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
            _ when _transientErrors.IsTransient(exception) => BackupOperationFailure.Network,
            SshException when exception.Message.Contains(NoSpaceMessage, StringComparison.OrdinalIgnoreCase) =>
                BackupOperationFailure.StorageFull,
            _ => BackupOperationFailure.Unexpected
        };
    }

    /// <summary>
    /// Whether the server's SHA256 fingerprint, unpadded base64 without prefix, equals the configured one.
    /// </summary>
    internal static bool FingerprintMatches(string configured, string presented)
    {
        var expected = configured.Trim();
        if (expected.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase))
        {
            expected = expected[Sha256Prefix.Length..];
        }

        return expected.Length > 0
               && string.Equals(expected.TrimEnd('='), presented.TrimEnd('='), StringComparison.Ordinal);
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
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new CloudStorageException(BackupOperationFailure.NotFound);
        }
    }

    /// <summary>
    /// Creates <paramref name="folder"/> and each missing folder above it.
    /// </summary>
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

    /// <summary>
    /// Reads a checksum file, or returns <see cref="string.Empty"/> when it does not hold an MD5 checksum.
    /// </summary>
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
