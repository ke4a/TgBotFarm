using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Base;

/// <summary>
/// Base class for bot-specific reply markup builders.
/// </summary>
public abstract class MarkupService : IMarkupService
{
    /// <summary>The longest config label that still fits in half a row on a phone screen.</summary>
    private const int MaxPairedLabelLength = 15;

    protected readonly ILocalizationService LocalizationService;
    protected readonly BotIdentity Identity;

    public string Name => Identity.Name;

    /// <summary>
    /// Initializes the shared localization dependencies for a bot-specific markup service.
    /// </summary>
    protected MarkupService(BotIdentity identity, ILocalizationService localizationService)
    {
        Identity = identity;
        LocalizationService = localizationService;
    }

    /// <inheritdoc />
    public InlineKeyboardMarkup GenerateLanguageMarkup(string language)
    {
        var keyboard = new InlineKeyboardMarkup();
        var languages = LocalizationService.GetAvailableLanguages(Name).ToList();

        for (int i = 0; i < languages.Count; i++)
        {
            if (i % 2 == 0)
            {
                keyboard = keyboard.AddNewRow();
            }

            keyboard = keyboard.AddButton(
                                    LocalizationService.GetLocalizedString(Name, "Language", languages[i]),
                                    $"{Constants.Callbacks.LanguageSet}:{languages[i]}");
        }

        return AddConfigBackButton(keyboard, language);
    }

    /// <inheritdoc />
    public InlineKeyboardMarkup GenerateConfigMarkup(string language, IEnumerable<IConfigButton> buttons)
    {
        var settings = buttons
            .Where(button => button.IsAvailable)
            .Select(button => InlineKeyboardButton.WithCallbackData(
                LocalizationService.GetLocalizedString(Name, button.LabelKey, language),
                button.CallbackKey))
            .Prepend(InlineKeyboardButton.WithCallbackData(
                LocalizationService.GetLocalizedString(Name, "ConfigLanguageButton", language),
                Constants.Callbacks.ConfigLanguage));

        var keyboard = new InlineKeyboardMarkup();
        InlineKeyboardButton? unpaired = null;
        foreach (var button in settings)
        {
            if (new StringInfo(button.Text).LengthInTextElements > MaxPairedLabelLength)
            {
                if (unpaired is not null)
                {
                    keyboard = keyboard.AddNewRow(unpaired);
                    unpaired = null;
                }

                keyboard = keyboard.AddNewRow(button);
            }
            else if (unpaired is null)
            {
                unpaired = button;
            }
            else
            {
                keyboard = keyboard.AddNewRow(unpaired, button);
                unpaired = null;
            }
        }

        if (unpaired is not null)
        {
            keyboard = keyboard.AddNewRow(unpaired);
        }

        return keyboard.AddNewRow().AddButton(
            LocalizationService.GetLocalizedString(Name, "ConfigCloseButton", language),
            Constants.Callbacks.ConfigClose);
    }

    /// <inheritdoc />
    public InlineKeyboardMarkup AddConfigBackButton(
        InlineKeyboardMarkup keyboard, string language, string? backCallbackData = null)
    {
        return keyboard.AddNewRow().AddButton(
            LocalizationService.GetLocalizedString(Name, "ConfigBackButton", language),
            backCallbackData ?? Constants.Callbacks.Config);
    }
}
