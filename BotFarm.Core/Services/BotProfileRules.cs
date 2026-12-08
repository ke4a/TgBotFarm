using BotFarm.Core.Models;
using Telegram.Bot.Types;

namespace BotFarm.Core.Services;

/// <summary>
/// The rules of a bot's profile: the limits its texts must meet before they are sent to Telegram, the entries
/// the texts can be set for, how a language's text falls back to the default text, which files can become the
/// profile photo, and which size of the current photo is shown.
/// </summary>
public static class BotProfileRules
{
    /// <summary>The longest name Telegram accepts.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest short description Telegram accepts.</summary>
    public const int MaxShortDescriptionLength = 120;

    /// <summary>The longest description Telegram accepts.</summary>
    public const int MaxDescriptionLength = 512;

    /// <summary>The largest file, in bytes, that can be uploaded as the profile photo.</summary>
    public const int MaxPhotoBytes = 10 * 1024 * 1024;

    /// <summary>The width, in pixels, the shown size of the current photo should at least have.</summary>
    public const int PreferredPhotoWidth = 160;

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Returns <paramref name="text"/> as it is checked and sent: without leading and trailing white space.
    /// </summary>
    public static string Normalize(string text)
    {
        return text.Trim();
    }

    /// <summary>
    /// The entries a bot with the language files <paramref name="locales"/> has: the default entry, then one
    /// entry per distinct two-letter language code in the order of <paramref name="locales"/>.
    /// </summary>
    /// <param name="locales">The locales of the bot's language files, such as <c>uk-UA</c>.</param>
    public static IReadOnlyList<BotProfileLanguage> GetLanguages(IEnumerable<string> locales)
    {
        return locales
            .Select(BotCommandMenu.ToLanguageCode)
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Select(code => new BotProfileLanguage(code))
            .Prepend(new BotProfileLanguage(string.Empty))
            .ToList();
    }

    /// <summary>
    /// A language's text as its users see it. The text is the language's own only when it is not empty and
    /// differs from the default text; otherwise the result is the default text, marked as a fallback.
    /// </summary>
    /// <param name="own">The text Telegram reports for the language.</param>
    /// <param name="defaultText">The text Telegram reports for the default entry.</param>
    public static BotProfileText ToText(string? own, string? defaultText)
    {
        defaultText ??= string.Empty;
        return string.IsNullOrEmpty(own) || string.Equals(own, defaultText, StringComparison.Ordinal)
            ? new BotProfileText(defaultText, true)
            : new BotProfileText(own, false);
    }

    /// <summary>
    /// The value sent to Telegram for a language's text: <paramref name="text"/> after <see cref="Normalize"/>,
    /// or an empty string, which removes the language's own text, when that is empty or equal to the default
    /// text.
    /// </summary>
    /// <param name="text">The text submitted for the language.</param>
    /// <param name="defaultText">The text Telegram reports for the default entry.</param>
    public static string ToStoredValue(string text, string? defaultText)
    {
        var value = Normalize(text);
        return string.Equals(value, defaultText ?? string.Empty, StringComparison.Ordinal) ? string.Empty : value;
    }

    /// <summary>
    /// Whether <paramref name="bytes"/> are a file that can be uploaded as the profile photo: they start with the
    /// signature of a JPEG or of a PNG image. The size is not checked.
    /// </summary>
    public static bool IsSupportedPhoto(ReadOnlySpan<byte> bytes)
    {
        return bytes.StartsWith(JpegSignature) || bytes.StartsWith(PngSignature);
    }

    /// <summary>
    /// The size of a profile photo to show: the smallest one that is at least <see cref="PreferredPhotoWidth"/>
    /// pixels wide, or the largest one when none is that wide.
    /// </summary>
    /// <param name="sizes">The sizes Telegram offers for one photo.</param>
    /// <returns>The chosen size, or <see langword="null"/> when <paramref name="sizes"/> is empty.</returns>
    public static PhotoSize? PickPhotoSize(IEnumerable<PhotoSize> sizes)
    {
        var byWidth = sizes.OrderBy(size => size.Width).ToList();
        return byWidth.FirstOrDefault(size => size.Width >= PreferredPhotoWidth) ?? byWidth.LastOrDefault();
    }

    /// <summary>
    /// Checks <paramref name="change"/> against the limits and the entries of <paramref name="languages"/>.
    /// </summary>
    /// <param name="change">The submitted texts. Texts that are not set are not checked.</param>
    /// <param name="languages">The entries the bot's profile can be changed for.</param>
    /// <returns>
    /// One problem per broken rule, texts first in the order name, short description, description; empty when
    /// the change can be sent. Lengths are measured after <see cref="Normalize"/>.
    /// </returns>
    public static IReadOnlyList<BotProfileProblem> Validate(
        BotProfileTextChange change,
        IEnumerable<BotProfileLanguage> languages)
    {
        var problems = new List<BotProfileProblem>();

        if (change.Name is not null)
        {
            var name = Normalize(change.Name);
            if (name.Length > MaxNameLength)
            {
                problems.Add(new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.TooLong));
            }
            else if (name.Length == 0 && change.LanguageCode.Length == 0)
            {
                problems.Add(new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.NameRequired));
            }
        }

        AddIfTooLong(problems, BotProfileField.ShortDescription, change.ShortDescription, MaxShortDescriptionLength);
        AddIfTooLong(problems, BotProfileField.Description, change.Description, MaxDescriptionLength);

        if (!languages.Any(language => string.Equals(language.Code, change.LanguageCode, StringComparison.Ordinal)))
        {
            problems.Add(new BotProfileProblem(null, BotProfileProblemKind.UnknownLanguage));
        }

        return problems;
    }

    private static void AddIfTooLong(
        List<BotProfileProblem> problems,
        BotProfileField field,
        string? text,
        int maxLength)
    {
        if (text is not null && Normalize(text).Length > maxLength)
        {
            problems.Add(new BotProfileProblem(field, BotProfileProblemKind.TooLong));
        }
    }
}
