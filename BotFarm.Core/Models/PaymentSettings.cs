using BotFarm.Core.Payments;

namespace BotFarm.Core.Models;

/// <summary>
/// The donation and payment support settings of one bot. A bot without stored settings has the defaults.
/// </summary>
public sealed record PaymentSettings
{
    /// <summary>The registered bot name; one settings document per bot.</summary>
    public string BotName { get; init; } = string.Empty;

    /// <summary>Whether the bot accepts donations. Requires <see cref="PaymentSupportEnabled"/>.</summary>
    public bool DonationsEnabled { get; init; }

    /// <summary>
    /// The fixed donation amounts in Stars, ascending: one to <see cref="PaymentLimits.MaxDonationAmounts"/>
    /// distinct values within the donation limits.
    /// </summary>
    public IReadOnlyList<int> DonationAmounts { get; init; } = PaymentLimits.DefaultDonationAmounts;

    /// <summary>Whether the payment support commands are available. Requires <see cref="SupportContact"/>.</summary>
    public bool PaymentSupportEnabled { get; init; }

    /// <summary>The trimmed contact for payment questions; kept when payment support is turned off.</summary>
    public string? SupportContact { get; init; }

    /// <summary>
    /// The terms text per language. The empty key is the default entry; the others are locales the bot has a
    /// language file for.
    /// </summary>
    public IReadOnlyDictionary<string, string> Terms { get; init; } = new Dictionary<string, string>();

    /// <summary>When the last accepted save happened.</summary>
    public DateTime UpdatedAtUtc { get; init; }

    /// <summary>User name of the administrator who made the last accepted save.</summary>
    public string UpdatedBy { get; init; } = string.Empty;
}
