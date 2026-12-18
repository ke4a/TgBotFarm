using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Builds bot-specific Telegram reply markup.
/// </summary>
public interface IMarkupService : INamedService
{
    /// <summary>
    /// Creates the keyboard of the config dialog's language screen: a button for each language available to this bot,
    /// followed by a Back button.
    /// </summary>
    InlineKeyboardMarkup GenerateLanguageMarkup(string language);

    /// <summary>
    /// Creates the keyboard of the config dialog's main screen: Language and the available <paramref name="buttons"/>
    /// in the given order, two per row except that a long label gets a row of its own, then Close on a row of its own.
    /// A toggle's label starts with its state from <paramref name="toggleStates"/>, keyed by callback key, which must
    /// hold the state of every available toggle in <paramref name="buttons"/>.
    /// </summary>
    InlineKeyboardMarkup GenerateConfigMarkup(
        string language, IEnumerable<IConfigButton> buttons, IReadOnlyDictionary<string, bool> toggleStates);

    /// <summary>Adds a localized Back button as the keyboard's last row.</summary>
    /// <param name="backCallbackData">Where Back leads; the config main screen when null.</param>
    InlineKeyboardMarkup AddConfigBackButton(
        InlineKeyboardMarkup keyboard, string language, string? backCallbackData = null);
}
