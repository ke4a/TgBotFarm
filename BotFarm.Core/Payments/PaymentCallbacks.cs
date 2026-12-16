using System.Globalization;

namespace BotFarm.Core.Payments;

/// <summary>
/// Callback keys and the invoice payload of the donation flow.
/// </summary>
internal static class PaymentCallbacks
{
    /// <summary>The Donate button.</summary>
    public const string Donate = "pay-donate";

    /// <summary>The Refund button of the admin notice.</summary>
    public const string Refund = "pay-refund";

    /// <summary>The button that confirms a refund.</summary>
    public const string RefundConfirm = "pay-refund-yes";

    /// <summary>The button that cancels a refund.</summary>
    public const string RefundCancel = "pay-refund-no";

    /// <summary>The start of every donation invoice payload.</summary>
    public const string DonationPayloadPrefix = "donation:";

    /// <summary>
    /// Builds the refund data <c>&lt;donorId&gt;:&lt;amount&gt;</c> that follows a refund callback key.
    /// </summary>
    public static string BuildRefundData(long donorId, int amount) =>
        string.Create(CultureInfo.InvariantCulture, $"{donorId}:{amount}");

    /// <summary>
    /// Reads the refund data <c>&lt;donorId&gt;:&lt;amount&gt;</c>.
    /// </summary>
    /// <returns><see langword="false"/> when <paramref name="data"/> is not that form.</returns>
    public static bool TryParseRefundData(string? data, out long donorId, out int amount)
    {
        donorId = 0;
        amount = 0;

        var separatorIndex = data?.IndexOf(':') ?? -1;
        if (separatorIndex < 0)
        {
            return false;
        }

        return long.TryParse(data![..separatorIndex], NumberStyles.None, CultureInfo.InvariantCulture, out donorId)
            && int.TryParse(data[(separatorIndex + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out amount);
    }

    /// <summary>
    /// Builds the invoice payload <c>donation:&lt;chatId&gt;</c>.
    /// </summary>
    public static string BuildDonationPayload(long chatId) =>
        string.Create(CultureInfo.InvariantCulture, $"{DonationPayloadPrefix}{chatId}");

    /// <summary>
    /// Reads the invoice payload <c>donation:&lt;chatId&gt;</c>.
    /// </summary>
    /// <returns><see langword="false"/> when <paramref name="payload"/> is not that form.</returns>
    public static bool TryParseDonationPayload(string? payload, out long chatId)
    {
        chatId = 0;

        return payload is not null
            && payload.StartsWith(DonationPayloadPrefix, StringComparison.Ordinal)
            && long.TryParse(
                payload.AsSpan(DonationPayloadPrefix.Length),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out chatId);
    }
}
