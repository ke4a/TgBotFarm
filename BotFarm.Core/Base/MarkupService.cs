using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Base;

/// <summary>
/// Base class for bot-specific reply markup builders.
/// </summary>
public abstract class MarkupService : IMarkupService
{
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
        var keyboard = new InlineKeyboardMarkup()
            .AddNewRow()
            .AddButton(
                LocalizationService.GetLocalizedString(Name, "ConfigLanguageButton", language),
                Constants.Callbacks.ConfigLanguage);

        foreach (var button in buttons.Where(button => button.IsAvailable))
        {
            keyboard = keyboard.AddNewRow().AddButton(
                LocalizationService.GetLocalizedString(Name, button.LabelKey, language),
                button.CallbackKey);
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
