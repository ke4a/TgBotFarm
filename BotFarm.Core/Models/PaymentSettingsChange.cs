namespace BotFarm.Core.Models;

/// <summary>
/// The editable payment settings of one bot, submitted together by an administrator.
/// </summary>
public sealed record PaymentSettingsChange
{
    /// <summary>Whether donations are on. Turning them on also turns payment support on.</summary>
    public bool DonationsEnabled { get; init; }

    /// <summary>The fixed donation amounts in Stars, in any order.</summary>
    public IReadOnlyList<int> DonationAmounts { get; init; } = [];

    /// <summary>Whether the payment support commands are on.</summary>
    public bool PaymentSupportEnabled { get; init; }

    /// <summary>The contact for payment questions; required while payment support is on.</summary>
    public string? SupportContact { get; init; }

    /// <summary>The terms text per language; the empty key is the default entry and an empty value removes an entry.</summary>
    public IReadOnlyDictionary<string, string> Terms { get; init; } = new Dictionary<string, string>();
}
