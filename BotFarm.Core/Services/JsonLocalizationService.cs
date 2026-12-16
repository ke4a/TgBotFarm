using System.Collections.Frozen;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Localization;

namespace BotFarm.Core.Services;

/// <summary>
/// Serves localized strings from the translation files <c>Languages/&lt;bot&gt;/&lt;culture&gt;.json</c> and the shared
/// set <c>Languages/Shared/&lt;culture&gt;.json</c>, loaded once at startup.
/// </summary>
/// <remarks>
/// A bot's own file overrides the shared text of the same key.
/// </remarks>
internal sealed class JsonLocalizationService : ILocalizationService
{
    /// <summary>The name of the folder under <c>Languages</c> with the texts every bot can use.</summary>
    public const string SharedSetName = "Shared";

    private readonly Dictionary<string, Dictionary<string, FrozenDictionary<string, string>>> translations;

    /// <summary>
    /// Reads every bot language file during startup.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The <c>Languages</c> folder does not exist.</exception>
    /// <exception cref="InvalidDataException">A file is not a flat JSON object of string values.</exception>
    public JsonLocalizationService()
        : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages"))
    {
    }

    /// <summary>
    /// Reads every language file under <paramref name="languagesPath"/>.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="InvalidDataException">A file is not a flat JSON object of string values.</exception>
    public JsonLocalizationService(string languagesPath)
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
    /// Returns the localized value for <paramref name="key"/>. Looks in the bot's file for <paramref name="language"/>,
    /// then the shared file for it, then the bot's and the shared file for <see cref="Constants.DefaultLanguage"/>, and
    /// returns an empty string when none has the key.
    /// </summary>
    public string GetLocalizedString(string botName, string key, string language)
    {
        return FindString(botName, key, language)
               ?? FindString(SharedSetName, key, language)
               ?? FindString(botName, key, Constants.DefaultLanguage)
               ?? FindString(SharedSetName, key, Constants.DefaultLanguage)
               ?? string.Empty;
    }

    private string? FindString(string set, string key, string language)
    {
        return translations.TryGetValue(set, out var languages)
               && languages.TryGetValue(language, out var strings)
               && strings.TryGetValue(key, out var value)
            ? value
            : null;
    }
}
