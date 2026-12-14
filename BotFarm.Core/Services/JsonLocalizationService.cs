using System.Collections.Frozen;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Localization;

namespace BotFarm.Core.Services;

/// <summary>
/// Serves localized strings from the translation files <c>Languages/&lt;bot&gt;/&lt;culture&gt;.json</c>, loaded once
/// at startup.
/// </summary>
internal sealed class JsonLocalizationService : ILocalizationService
{
    private readonly string languagesPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages");
    private readonly Dictionary<string, Dictionary<string, FrozenDictionary<string, string>>> translations;

    /// <summary>
    /// Reads every bot language file during startup.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The <c>Languages</c> folder does not exist.</exception>
    /// <exception cref="InvalidDataException">A file is not a flat JSON object of string values.</exception>
    public JsonLocalizationService()
    {
        if (!Directory.Exists(languagesPath))
        {
            throw new DirectoryNotFoundException($"Bot translation folder '{languagesPath}' does not exist.");
        }

        translations = TranslationFiles.Load(languagesPath);
    }

    /// <summary>
    /// Lists the language codes available for the named bot.
    /// </summary>
    /// <exception cref="InvalidOperationException">The bot has no translation folder.</exception>
    public IEnumerable<string> GetAvailableLanguages(string botName)
    {
        return translations.TryGetValue(botName, out var languages)
            ? languages.Keys
            : throw new InvalidOperationException($"Bot '{botName}' has no translation folder.");
    }

    /// <summary>
    /// Returns the localized value for <paramref name="key"/>, falling back to <see cref="Constants.DefaultLanguage"/>
    /// and then to an empty string.
    /// </summary>
    public string GetLocalizedString(string botName, string key, string language)
    {
        return FindString(botName, key, language)
               ?? FindString(botName, key, Constants.DefaultLanguage)
               ?? string.Empty;
    }

    private string? FindString(string botName, string key, string language)
    {
        return translations.TryGetValue(botName, out var languages)
               && languages.TryGetValue(language, out var strings)
               && strings.TryGetValue(key, out var value)
            ? value
            : null;
    }
}
