using System.Text;

namespace BotFarm.Core.Models;

/// <summary>
/// What a save does to one stored secret.
/// </summary>
public enum SecretChangeKind
{
    /// <summary>The stored secret, if any, stays.</summary>
    Keep,

    /// <summary>The secret is stored with the given value; an empty value keeps the stored secret.</summary>
    Replace,

    /// <summary>The stored secret is removed.</summary>
    Clear
}

/// <summary>
/// A change to one stored secret. The default value keeps the secret as it is.
/// </summary>
/// <param name="Kind">What the change does.</param>
/// <param name="Value">The new secret; only meaningful when <paramref name="Kind"/> is <see cref="SecretChangeKind.Replace"/>.</param>
public readonly record struct SecretChange(SecretChangeKind Kind, string? Value = null)
{
    /// <summary>Leaves the stored secret as it is.</summary>
    public static SecretChange Keep => default;

    /// <summary>Stores <paramref name="value"/> as the secret.</summary>
    public static SecretChange Replace(string value) => new(SecretChangeKind.Replace, value);

    /// <summary>Removes the stored secret.</summary>
    public static SecretChange Clear => new(SecretChangeKind.Clear);

    // The generated ToString prints only the kind, so the secret value never reaches a log or a message.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Kind = ").Append(Kind);
        return true;
    }
}
