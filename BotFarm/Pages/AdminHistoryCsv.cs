using System.Buffers;
using System.Globalization;
using System.Text;
using BotFarm.Core.Models;

namespace BotFarm.Pages;

/// <summary>
/// Writes history entries as a CSV file whose content, apart from the separator, is the same for every administrator.
/// </summary>
internal static class AdminHistoryCsv
{
    // Both separators, so a value is quoted the same way whichever one the file uses.
    private static readonly SearchValues<char> QuotedCharacters = SearchValues.Create(",;\"\r\n");

    /// <summary>
    /// The file's bytes: UTF-8 with a byte order mark, a header row and one row per entry, in the given order.
    /// </summary>
    public static byte[] Write(IEnumerable<AdminHistoryEntry> entries, char separator)
    {
        var csv = new StringBuilder();
        AppendRow(csv, separator, ["time", "admin", "bot", "action", "target", "result", "details"]);
        foreach (var entry in entries)
        {
            AppendRow(csv, separator,
            [
                entry.AtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                AdministratorText(entry),
                entry.BotName,
                entry.Action,
                TargetText(entry),
                entry.Result.ToString(),
                DetailsText(entry)
            ]);
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private static void AppendRow(StringBuilder csv, char separator, IEnumerable<string?> values) =>
        csv.AppendJoin(separator, values.Select(Field)).Append("\r\n");

    private static string AdministratorText(AdminHistoryEntry entry) => entry switch
    {
        { Administrator: null } => "Unknown",
        { TelegramUserId: { } userId } =>
            string.Create(CultureInfo.InvariantCulture, $"{entry.Administrator} (Telegram {userId})"),
        _ => entry.Administrator
    };

    // A chat without a name is stored with an empty one.
    private static string? TargetText(AdminHistoryEntry entry) =>
        string.IsNullOrEmpty(entry.TargetName) ? entry.Target : $"{entry.TargetName} ({entry.Target})";

    private static string DetailsText(AdminHistoryEntry entry)
    {
        var pairs = entry.Details.Select(detail => $"{detail.Code}={detail.Value}");
        if (entry.Reason is { } reason)
        {
            pairs = pairs.Append($"reason={reason}");
        }

        return string.Join(", ", pairs);
    }

    private static string Field(string? value)
    {
        var text = value ?? string.Empty;
        // A spreadsheet application runs such a text as a formula; a number, such as a chat ID, is only a number.
        if (text is ['=' or '+' or '-' or '@' or '\t' or '\r', ..]
            && !decimal.TryParse(
                text,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out _))
        {
            text = $"'{text}";
        }

        return text.AsSpan().ContainsAny(QuotedCharacters) ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
