using System.Security.Cryptography;
using System.Text;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Renci.SshNet;

namespace BotFarm.IntegrationTests.Backups;

/// <summary>
/// Runs <see cref="SftpBackupStore"/> against a real SFTP server in a Docker container. The server's host key
/// fingerprint is read from the container during setup and pinned like an operator would.
/// </summary>
[TestFixture]
public class SftpBackupStoreTests
{
    private const string Image = "atmoz/sftp:alpine";
    private const string UserName = "botfarm";
    private const string Password = "botfarm-test-password";
    private const string BotName = "TestBot";
    private const string Archive = "20261128050000.zip";
    private const string OlderArchive = "20261127050000.zip";
    private const string Home = "/home/" + UserName;
    private const string ReadOnlyFolder = "readonly";

    private IContainer _container = null!;
    private string _fingerprint = null!;
    private TempDirectoryScope _directory = null!;
    private string _privateKey = null!;
    private string _remoteFolder = null!;
    private ArchiveChecksum _checksum = null!;

    [OneTimeSetUp]
    public async Task StartServer()
    {
        _container = new ContainerBuilder(Image)
            .WithCommand($"{UserName}:{Password}:::upload")
            .WithPortBinding(22, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server listening on"))
            .Build();
        await _container.StartAsync();

        _directory = new TempDirectoryScope("BotFarmSftpStoreTests");
        await Exec($"mkdir -p {Home}/{ReadOnlyFolder}");
        await Exec(
            $"mkdir -p {Home}/.ssh && ssh-keygen -q -t ed25519 -N '' -f /tmp/botfarm_key && "
            + $"cp /tmp/botfarm_key.pub {Home}/.ssh/authorized_keys && chown -R {UserName}:users {Home}/.ssh && "
            + $"chmod 700 {Home}/.ssh && chmod 600 {Home}/.ssh/authorized_keys");
        _privateKey = Encoding.UTF8.GetString(await _container.ReadFileAsync("/tmp/botfarm_key"));

        _fingerprint = await ReadHostKeyFingerprint();
    }

    [OneTimeTearDown]
    public async Task StopServer()
    {
        _directory.Dispose();
        await _container.DisposeAsync();
    }

    [SetUp]
    public void SetUp()
    {
        _remoteFolder = $"upload/{Guid.NewGuid():N}";
        _checksum = new ArchiveChecksum();
    }

    [Test]
    public async Task Upload_StoresTheCopyWithItsChecksumFileUnderTheBotFolder()
    {
        var path = WriteArchive(Archive, 4096);
        var md5 = await _checksum.GetMd5Async(path, CancellationToken.None);

        var store = CreateStore();

        await store.Upload(BotName, path, md5, CancellationToken.None);

        var copy = (await store.List(BotName, CancellationToken.None)).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy.Name, Is.EqualTo(Archive));
            Assert.That(copy.Size, Is.EqualTo(4096));
            Assert.That(copy.Md5, Is.EqualTo(md5));
            Assert.That(copy.Date, Is.EqualTo(BackupArchiveName.GetDate(Archive, DateTime.MinValue)));
            Assert.That(await RemoteFiles(), Is.EquivalentTo(new[] { Archive, Archive + ".md5" }));
            Assert.That(await Exec($"cat {RemoteBotFolder}/{Archive}.md5"), Is.EqualTo(md5));
            Assert.That((await Exec($"md5sum {RemoteBotFolder}/{Archive}")).Split(' ')[0], Is.EqualTo(md5));
        }
    }

    [Test]
    public async Task Upload_OverASameNameCopy_ReplacesTheCopyAndItsChecksum()
    {
        var store = CreateStore();
        var first = WriteArchive(Archive, 1000);
        await store.Upload(BotName, first, await _checksum.GetMd5Async(first, CancellationToken.None), CancellationToken.None);
        var second = WriteArchive(Archive, 2000);
        var md5 = await _checksum.GetMd5Async(second, CancellationToken.None);

        await store.Upload(BotName, second, md5, CancellationToken.None);

        var copies = await store.List(BotName, CancellationToken.None);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copies.Select(copy => (copy.Name, copy.Size, copy.Md5)), Is.EqualTo(new[] { (Archive, 2000L, md5) }));
            Assert.That(await RemoteFiles(), Is.EquivalentTo(new[] { Archive, Archive + ".md5" }));
        }
    }

    [Test]
    public async Task List_ReadsTheChecksumFilesAndIgnoresPartialAndOtherFiles()
    {
        var store = CreateStore();
        var path = WriteArchive(Archive, 512);
        var md5 = await _checksum.GetMd5Async(path, CancellationToken.None);
        await store.Upload(BotName, path, md5, CancellationToken.None);
        await Exec(
            $"cd {RemoteBotFolder} && printf 'abc' > {OlderArchive} && printf 'x' > 20261126050000.zip.partial && "
            + "printf 'notes' > notes.txt && printf 'manual' > manual.zip && touch -d '2026-11-20 10:00:00' manual.zip");

        var copies = await store.List(BotName, CancellationToken.None);

        var byName = copies.ToDictionary(copy => copy.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(byName.Keys, Is.EquivalentTo(new[] { Archive, OlderArchive, "manual.zip" }));
            Assert.That(byName[Archive].Md5, Is.EqualTo(md5));
            Assert.That(byName[Archive].Size, Is.EqualTo(512));
            Assert.That(byName[OlderArchive].Md5, Is.Empty);
            Assert.That(byName[OlderArchive].Size, Is.EqualTo(3));
            Assert.That(byName[OlderArchive].Date, Is.EqualTo(BackupArchiveName.GetDate(OlderArchive, DateTime.MinValue)));
            Assert.That(byName["manual.zip"].Date.ToUniversalTime(),
                Is.EqualTo(new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc)));
        }
    }

    [Test]
    public async Task List_WithAMissingBotFolder_ReturnsNothingAndCreatesNothing()
    {
        var copies = await CreateStore().List(BotName, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copies, Is.Empty);
            Assert.That(await Exec($"test -e {Home}/{_remoteFolder} && echo exists || echo missing"), Is.EqualTo("missing"));
        }
    }

    [Test]
    public async Task Download_WritesTheCopyToTheDestination()
    {
        var store = CreateStore();
        var path = WriteArchive(Archive, 3000);
        await store.Upload(BotName, path, await _checksum.GetMd5Async(path, CancellationToken.None), CancellationToken.None);
        var destination = Path.Combine(_directory.RootPath, "downloaded.partial");

        await store.Download(BotName, Archive, destination, CancellationToken.None);

        Assert.That(await File.ReadAllBytesAsync(destination), Is.EqualTo(await File.ReadAllBytesAsync(path)));
    }

    [Test]
    public async Task Download_OfAMissingCopy_FailsAsNotFound()
    {
        var destination = Path.Combine(_directory.RootPath, "missing.partial");

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => CreateStore().Download(BotName, Archive, destination, CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.NotFound));
    }

    [Test]
    public async Task Delete_RemovesTheCopyAndItsChecksumOnly()
    {
        var store = CreateStore();
        var path = WriteArchive(Archive, 100);
        await store.Upload(BotName, path, await _checksum.GetMd5Async(path, CancellationToken.None), CancellationToken.None);
        var older = WriteArchive(OlderArchive, 100);
        await store.Upload(BotName, older, await _checksum.GetMd5Async(older, CancellationToken.None), CancellationToken.None);
        await Exec($"printf 'notes' > {RemoteBotFolder}/notes.txt");

        await store.Delete(BotName, Archive, CancellationToken.None);

        Assert.That(await RemoteFiles(), Is.EquivalentTo(new[] { OlderArchive, OlderArchive + ".md5", "notes.txt" }));
    }

    [Test]
    public async Task Delete_OfAMissingCopy_FailsAsNotFound()
    {
        var store = CreateStore();
        var path = WriteArchive(OlderArchive, 100);
        await store.Upload(BotName, path, await _checksum.GetMd5Async(path, CancellationToken.None), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => store.Delete(BotName, Archive, CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.NotFound));
    }

    [Test]
    public async Task CheckAccess_CreatesTheMissingRemoteFolderAndLeavesNoTestFile()
    {
        _remoteFolder += "/nested";

        await CreateStore().CheckAccess(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Exec($"test -d {Home}/{_remoteFolder} && echo exists || echo missing"), Is.EqualTo("exists"));
            Assert.That(await Exec($"ls -A {Home}/{_remoteFolder} | wc -l"), Is.EqualTo("0"));
        }
    }

    [Test]
    public async Task CheckAccess_WithAPrivateKey_SignsIn()
    {
        var store = CreateStore(options =>
        {
            options.Password = null;
            options.PrivateKey = _privateKey;
        });

        await store.CheckAccess(CancellationToken.None);

        Assert.That(await Exec($"test -d {Home}/{_remoteFolder} && echo exists"), Is.EqualTo("exists"));
    }

    [Test]
    public async Task CheckAccess_WithAPrivateKeyAndAWrongPassword_SignsInWithTheKey()
    {
        var store = CreateStore(options =>
        {
            options.Password = "wrong-password";
            options.PrivateKey = _privateKey;
        });

        await store.CheckAccess(CancellationToken.None);

        Assert.That(await Exec($"test -d {Home}/{_remoteFolder} && echo exists"), Is.EqualTo("exists"));
    }

    [Test]
    public async Task CheckAccess_AfterTheOptionsChange_UsesTheNewConnection()
    {
        var monitor = new TestOptionsMonitor<SftpOptions>(CreateOptions(options => options.Password = "wrong-password"));
        var store = CreateStore(monitor);
        var rejected = await Assert.ThrowsAsync<BackupException>(() => store.CheckAccess(CancellationToken.None));

        monitor.Set(CreateOptions());
        await store.CheckAccess(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejected!.Reason, Is.EqualTo(BackupOperationFailure.AccessRejected));
            Assert.That(await Exec($"test -d {Home}/{_remoteFolder} && echo exists"), Is.EqualTo("exists"));
        }
    }

    [Test]
    public async Task Upload_WithAWrongFingerprint_FailsAsHostKeyMismatchAndSendsNothing()
    {
        var path = WriteArchive(Archive, 100);
        var signInsBefore = await PasswordSignIns();
        var store = CreateStore(options =>
            options.HostKeyFingerprint = "SHA256:" + Convert.ToBase64String(SHA256.HashData([1, 2, 3])).TrimEnd('='));

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => store.Upload(BotName, path, "00000000000000000000000000000000", CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.HostKeyMismatch));
            Assert.That(await PasswordSignIns(), Is.EqualTo(signInsBefore));
            Assert.That(await Exec($"test -e {Home}/{_remoteFolder} && echo exists || echo missing"), Is.EqualTo("missing"));
        }
    }

    [Test]
    public async Task CheckAccess_WithAWrongPassword_FailsAsAccessRejected()
    {
        var store = CreateStore(options => options.Password = "wrong-password");

        var exception = await Assert.ThrowsAsync<BackupException>(() => store.CheckAccess(CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.AccessRejected));
    }

    [Test]
    public async Task Upload_IntoAReadOnlyFolder_FailsAsAccessRejected()
    {
        _remoteFolder = ReadOnlyFolder;
        var path = WriteArchive(Archive, 100);

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => CreateStore().Upload(BotName, path, "00000000000000000000000000000000", CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.AccessRejected));
    }

    [Test]
    public async Task CheckAccess_OnAReadOnlyFolder_FailsAsAccessRejected()
    {
        _remoteFolder = ReadOnlyFolder;

        var exception = await Assert.ThrowsAsync<BackupException>(() => CreateStore().CheckAccess(CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.AccessRejected));
    }

    [Test]
    public async Task List_WhenTheServerCannotBeReached_FailsAsNetwork()
    {
        var store = CreateStore(options =>
        {
            options.Host = "127.0.0.1";
            options.Port = 1;
        });

        var exception = await Assert.ThrowsAsync<BackupException>(() => store.List(BotName, CancellationToken.None));

        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.Network));
    }

    private string RemoteBotFolder => $"{Home}/{_remoteFolder}/{BotName}";

    private IRemoteBackupStore CreateStore(Action<SftpOptions>? configure = null) =>
        CreateStore(new TestOptionsMonitor<SftpOptions>(CreateOptions(configure)));

    private static IRemoteBackupStore CreateStore(IOptionsMonitor<SftpOptions> options) => new SftpBackupStore(
        options,
        new TransientErrors([new SshTransientErrorClassifier()]),
        NullLogger<SftpBackupStore>.Instance);

    private SftpOptions CreateOptions(Action<SftpOptions>? configure = null)
    {
        var options = new SftpOptions
        {
            Host = _container.Hostname,
            Port = _container.GetMappedPublicPort(22),
            UserName = UserName,
            Password = Password,
            HostKeyFingerprint = _fingerprint,
            RemoteFolder = _remoteFolder
        };
        configure?.Invoke(options);
        return options;
    }

    private string WriteArchive(string name, int size)
    {
        var folder = Path.Combine(_directory.RootPath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(size));
        return path;
    }

    /// <summary>
    /// Reads the fingerprint of the host key the server presents, and checks it is one of the container's own keys
    /// as <c>ssh-keygen -lf</c> prints them.
    /// </summary>
    private async Task<string> ReadHostKeyFingerprint()
    {
        var known = await Exec("for key in /etc/ssh/ssh_host_*_key.pub; do ssh-keygen -lf \"$key\"; done");
        string? presented = null;
        using (var client = new SshClient(_container.Hostname, _container.GetMappedPublicPort(22), UserName, Password))
        {
            client.HostKeyReceived += (_, e) =>
            {
                presented = "SHA256:" + e.FingerPrintSHA256;
                e.CanTrust = false;
            };
            try
            {
                await client.ConnectAsync(CancellationToken.None);
            }
            catch (Renci.SshNet.Common.SshConnectionException)
            {
                // the probe refuses every key, so nothing is sent
            }
        }

        Assert.That(presented, Is.Not.Null, "The server presented no host key.");
        Assert.That(known, Does.Contain(presented!), "The presented host key is not one of the container's keys.");
        return presented!;
    }

    private async Task<string[]> RemoteFiles() =>
        (await Exec($"ls -A {RemoteBotFolder}")).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private async Task<int> PasswordSignIns()
    {
        var (stdout, stderr) = await _container.GetLogsAsync();
        return (stdout + stderr).Split('\n').Count(line => line.Contains($"password for {UserName}", StringComparison.Ordinal));
    }

    private async Task<string> Exec(string command)
    {
        var result = await _container.ExecAsync(["sh", "-c", command]);
        Assert.That(result.ExitCode, Is.Zero, $"'{command}' failed: {result.Stderr}");
        return result.Stdout.Trim();
    }
}
