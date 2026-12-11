using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace BotFarm.Core.Services;

/// <summary>
/// The text forms of the nightly backup's time of day and time zone.
/// </summary>
public static class BackupSchedule
{
    /// <summary>The format of the backup time: 24-hour hours and minutes.</summary>
    public const string TimeFormat = "HH:mm";

    /// <summary>Reads a time of day written in <see cref="TimeFormat"/>.</summary>
    /// <returns>Whether <paramref name="text"/> is a valid time in <see cref="TimeFormat"/>.</returns>
    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Finds the time zone with the ID <paramref name="id"/>.</summary>
    /// <returns>Whether this system knows the time zone.</returns>
    public static bool TryFindTimeZone(string? id, [NotNullWhen(true)] out TimeZoneInfo? timeZone)
    {
        timeZone = null;
        return !string.IsNullOrEmpty(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out timeZone);
    }
}
