namespace BotFarm.Core.Payments;

/// <summary>
/// Limits of donation amounts, the support contact and the terms.
/// </summary>
public static class PaymentLimits
{
    /// <summary>The smallest donation in Stars.</summary>
    public const int MinDonationStars = 1;

    /// <summary>The largest donation in Stars.</summary>
    public const int MaxDonationStars = 10_000;

    /// <summary>The most fixed donation amounts a bot can offer.</summary>
    public const int MaxDonationAmounts = 6;

    /// <summary>The most characters the support contact may have.</summary>
    public const int MaxSupportContactLength = 256;

    /// <summary>The most characters one terms text may have.</summary>
    public const int MaxTermsLength = 4096;

    /// <summary>The fixed donation amounts of a bot that has none stored.</summary>
    public static IReadOnlyList<int> DefaultDonationAmounts { get; } = [10, 50, 100];
}
