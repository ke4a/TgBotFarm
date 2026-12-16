using System.Globalization;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Names languages for the dashboard.
/// </summary>
public static class LanguageNames
{
    /// <summary>
    /// The name of the language <paramref name="code"/> in the current UI culture, such as <c>Russian (Russia)</c>, or
    /// the code itself when it names no culture.
    /// </summary>
    public static string Of(string code)
    {
        try
        {
            var name = CultureInfo.GetCultureInfo(code).DisplayName;
            return name.Length == 0
                ? code
                : char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }
}
