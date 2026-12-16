namespace BotFarm.Core.Models;

/// <summary>
/// Outcome of saving a bot's payment settings.
/// </summary>
public abstract record PaymentSettingsSaveResult
{
    private PaymentSettingsSaveResult()
    {
    }

    /// <summary>
    /// The settings were stored.
    /// </summary>
    public sealed record Saved(PaymentSettings Settings) : PaymentSettingsSaveResult;

    /// <summary>
    /// The change was not stored; one problem is listed per reason.
    /// </summary>
    public sealed record Rejected(IReadOnlyList<PaymentSettingsProblem> Problems) : PaymentSettingsSaveResult;
}

/// <summary>
/// Reason a payment settings change was not stored.
/// </summary>
public enum PaymentSettingsProblemKind
{
    /// <summary>A donation amount is outside the donation limits.</summary>
    AmountOutOfRange,

    /// <summary>A donation amount is listed twice.</summary>
    DuplicateAmount,

    /// <summary>No donation amount is listed.</summary>
    NoAmounts,

    /// <summary>More donation amounts are listed than a bot can offer.</summary>
    TooManyAmounts,

    /// <summary>Payment support is on and the support contact is empty.</summary>
    ContactRequired,

    /// <summary>The support contact is longer than its limit.</summary>
    ContactTooLong,

    /// <summary>A terms text is longer than its limit.</summary>
    TermsTooLong,

    /// <summary>The write could not be confirmed, so the change may or may not have been stored.</summary>
    StoreUnavailable
}

/// <summary>
/// One reason a submitted payment settings change was not stored.
/// </summary>
/// <param name="Language">The terms entry for <see cref="PaymentSettingsProblemKind.TermsTooLong"/>, empty for the
/// default entry; otherwise <see langword="null"/>.</param>
public sealed record PaymentSettingsProblem(PaymentSettingsProblemKind Kind, string? Language = null);
