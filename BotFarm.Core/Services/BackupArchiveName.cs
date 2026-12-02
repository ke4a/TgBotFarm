using System.Globalization;

namespace BotFarm.Core.Services;

/// <summary>
/// The naming rules of backup archives, such as <c>20261128050000.zip</c>: makes new names, checks that a name is a
/// plain file name, reads the time a backup was made from its name, orders backups by it, and chooses which backups
/// retention removes.
/// </summary>
/// <remarks>
/// The name holds the server's local time when the archive was created. Names without that time count as older than
/// every name with one. The <see cref="Extension"/> is matched in lower case only, as the app writes it.
/// </remarks>
public static class BackupArchiveName
{
    /// <summary>The format of the time in an archive name.</summary>
    public const string DateFormat = "yyyyMMddHHmmss";

    /// <summary>The extension of every backup archive.</summary>
    public const string Extension = ".zip";

    /// <summary>
    /// The extension added to an archive's name while it is being transferred, as in
    /// <c>20261128050000.zip.partial</c>. A file with it is never listed as a backup.
    /// </summary>
    public const string PartialExtension = ".partial";

    /// <summary>
    /// Orders archive names newest first by the time in the name. Names without a time come last, in descending
    /// ordinal order.
    /// </summary>
    public static IComparer<string> NewestFirst { get; } = new NewestFirstComparer();

    /// <summary>
    /// The name of an archive created at <paramref name="localTime"/>, the server's local time.
    /// </summary>
    public static string Create(DateTime localTime) =>
        localTime.ToString(DateFormat, CultureInfo.InvariantCulture) + Extension;

    /// <summary>
    /// Whether <paramref name="name"/> names a file directly in a folder, without any folder part.
    /// </summary>
    public static bool IsPlainName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\']) < 0
        && Path.GetFileName(name) == name;

    /// <summary>
    /// Whether <paramref name="name"/> ends with <see cref="Extension"/>.
    /// </summary>
    public static bool HasExtension(string name) => name.EndsWith(Extension, StringComparison.Ordinal);

    /// <summary>
    /// Reads the time in <paramref name="name"/> as server local time.
    /// </summary>
    /// <returns><see langword="true"/> when the name is a time in <see cref="DateFormat"/> followed by <c>.zip</c>.</returns>
    public static bool TryParseDate(string name, out DateTime date)
    {
        date = default;
        if (!HasExtension(name))
        {
            return false;
        }

        var stem = name[..^Extension.Length];
        if (!DateTime.TryParseExact(stem, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        date = DateTime.SpecifyKind(parsed, DateTimeKind.Local);
        return true;
    }

    /// <summary>
    /// The time in <paramref name="name"/>, or <paramref name="fallback"/> when the name holds none.
    /// </summary>
    public static DateTime GetDate(string name, DateTime fallback) =>
        TryParseDate(name, out var date) ? date : fallback;

    /// <summary>
    /// Chooses the backups to remove so that only the newest <paramref name="keep"/> remain, ordered by
    /// <see cref="NewestFirst"/>.
    /// </summary>
    /// <returns>The names after the newest <paramref name="keep"/>; empty when there are no more than that.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="keep"/> is negative.</exception>
    public static IReadOnlyList<string> SelectExpired(IEnumerable<string> names, int keep)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keep);
        return names.Order(NewestFirst).Skip(keep).ToList();
    }

    private sealed class NewestFirstComparer : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            var xParsed = TryParseDate(x ?? string.Empty, out var xDate);
            var yParsed = TryParseDate(y ?? string.Empty, out var yDate);

            return (xParsed, yParsed) switch
            {
                (true, true) when xDate != yDate => yDate.CompareTo(xDate),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(y, x)
            };
        }
    }
}
