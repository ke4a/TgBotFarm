using System.Security.Cryptography;
using System.Text;
using BotFarm.Core.Models;
using BotFarm.Core.Services;

namespace BotFarm.TestKit;

/// <summary>
/// Builds the remote backup copies that backup tests list, compare and download.
/// </summary>
public static class BackupTestData
{
    /// <summary>
    /// A copy of the archive file at <paramref name="path"/>, with its name, size and MD5 checksum, so it matches
    /// that file.
    /// </summary>
    public static RemoteBackupCopy CopyOf(string path) => Describe(Path.GetFileName(path), File.ReadAllBytes(path));

    /// <summary>
    /// A copy named <paramref name="name"/> that holds <paramref name="content"/> as UTF-8, with its size and MD5
    /// checksum.
    /// </summary>
    public static RemoteBackupCopy CopyOf(string name, string content) => Describe(name, Encoding.UTF8.GetBytes(content));

    /// <summary>
    /// A copy named <paramref name="name"/> of 10 bytes whose checksum is the MD5 of its name, so it matches no
    /// archive file and no copy of another name.
    /// </summary>
    public static RemoteBackupCopy Copy(string name) => new()
    {
        Name = name,
        Size = 10,
        Date = BackupArchiveName.GetDate(name, DateTime.Now),
        Md5 = Md5Of(Encoding.UTF8.GetBytes(name))
    };

    private static RemoteBackupCopy Describe(string name, byte[] content) => new()
    {
        Name = name,
        Size = content.Length,
        Date = BackupArchiveName.GetDate(name, DateTime.Now),
        Md5 = Md5Of(content)
    };

    private static string Md5Of(byte[] content) => Convert.ToHexStringLower(MD5.HashData(content));
}
