using System.Collections.Concurrent;
using System.Security.Cryptography;
using BotFarm.Core.Models;

namespace BotFarm.Core.Services;

/// <summary>
/// Computes the MD5 checksum of local backup archives and compares archives with their remote copies.
/// </summary>
/// <remarks>
/// Checksums are cached by full path, size and last write time, so an unchanged archive is read only once. The cache
/// is safe to use from several threads.
/// </remarks>
public sealed class ArchiveChecksum
{
    private readonly ConcurrentDictionary<string, CachedChecksum> _cache = new(StringComparer.Ordinal);

    /// <summary>
    /// The MD5 checksum of the file at <paramref name="path"/>, as lowercase hex.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    public async Task<string> GetMd5Async(string path, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path);
        var file = new FileInfo(fullPath);
        if (!file.Exists)
        {
            throw new FileNotFoundException("The archive does not exist.", fullPath);
        }

        var size = file.Length;
        var lastWriteUtc = file.LastWriteTimeUtc;
        if (_cache.TryGetValue(fullPath, out var cached) && cached.Size == size && cached.LastWriteUtc == lastWriteUtc)
        {
            return cached.Md5;
        }

        string md5;
        await using (var stream = new FileStream(
                         fullPath,
                         FileMode.Open,
                         FileAccess.Read,
                         FileShare.Read,
                         bufferSize: 81920,
                         useAsync: true))
        {
            md5 = Convert.ToHexStringLower(await MD5.HashDataAsync(stream, cancellationToken));
        }

        _cache[fullPath] = new CachedChecksum(size, lastWriteUtc, md5);
        return md5;
    }

    /// <summary>
    /// Whether <paramref name="copy"/> has the local archive's file name, size and MD5 checksum, ignoring the case of
    /// the hex digits.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> also when the local archive does not exist or <paramref name="copy"/> has no checksum.
    /// </returns>
    /// <exception cref="IOException">The local archive could not be read.</exception>
    public Task<bool> Matches(string localPath, RemoteBackupCopy copy, CancellationToken cancellationToken) =>
        string.Equals(Path.GetFileName(localPath), copy.Name, StringComparison.Ordinal)
            ? HasContentOf(localPath, copy, cancellationToken)
            : Task.FromResult(false);

    /// <summary>
    /// Whether the file at <paramref name="localPath"/> has the size and MD5 checksum of <paramref name="copy"/>,
    /// ignoring the case of the hex digits and whatever the file is named.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> also when the file does not exist or <paramref name="copy"/> has no checksum.
    /// </returns>
    /// <exception cref="IOException">The file could not be read.</exception>
    public async Task<bool> HasContentOf(string localPath, RemoteBackupCopy copy, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(copy.Md5))
        {
            return false;
        }

        var file = new FileInfo(localPath);
        if (!file.Exists || file.Length != copy.Size)
        {
            return false;
        }

        var md5 = await GetMd5Async(localPath, cancellationToken);
        return string.Equals(md5, copy.Md5, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record CachedChecksum(long Size, DateTime LastWriteUtc, string Md5);
}
