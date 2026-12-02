using System.Collections.Frozen;
using System.Text.Json;

namespace BotFarm.Core.Localization;

/// <summary>
/// Reads JSON translation files laid out as <c>&lt;root&gt;/&lt;set&gt;/&lt;culture&gt;.json</c>, where each file is
/// a flat JSON object of string values.
/// </summary>
internal static class TranslationFiles
{
    /// <summary>
    /// Reads every set under <paramref name="rootPath"/>. Sets and cultures are matched ignoring case and listed in
    /// the order their folders and files are found; keys are matched exactly. A missing folder gives no sets.
    /// </summary>
    /// <returns>The strings of each culture, by set and culture name.</returns>
    /// <exception cref="InvalidDataException">A file is not a flat JSON object of string values.</exception>
    public static Dictionary<string, Dictionary<string, FrozenDictionary<string, string>>> Load(string rootPath)
    {
        var sets = new Dictionary<string, Dictionary<string, FrozenDictionary<string, string>>>(
            StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(rootPath))
        {
            return sets;
        }

        foreach (var setDirectory in Directory.EnumerateDirectories(rootPath))
        {
            var cultures = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(setDirectory, "*.json"))
            {
                cultures[Path.GetFileNameWithoutExtension(file)] = ReadFile(file);
            }

            sets[Path.GetFileName(setDirectory)] = cultures;
        }

        return sets;
    }

    private static FrozenDictionary<string, string> ReadFile(string path)
    {
        JsonDocument document;
        try
        {
            // StreamReader detects and skips a UTF-8 BOM.
            using var reader = new StreamReader(path);
            document = JsonDocument.Parse(reader.ReadToEnd());
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Translation file '{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"Translation file '{path}' must contain a JSON object.");
            }

            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidDataException(
                        $"Translation file '{path}' has a non-string value for key '{property.Name}'.");
                }

                strings[property.Name] = property.Value.GetString()!;
            }

            return strings.ToFrozenDictionary(StringComparer.Ordinal);
        }
    }
}
