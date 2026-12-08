using System.Globalization;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// Menu that lists the entries a bot's profile texts can be set for, the default entry and the bot's languages,
/// marks the selected one and reports the entry the administrator chooses. It shows nothing for a bot that has
/// only the default entry.
/// </summary>
/// <remarks>
/// The menu does not change the selection itself: the owner decides whether to follow a choice and passes the
/// selected entry back in <see cref="Code"/>.
/// </remarks>
public partial class BotProfileLanguagePicker : ComponentBase
{
    /// <summary>
    /// The entries to choose from, in the order they are listed.
    /// </summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<BotProfileLanguage> Languages { get; set; } = [];

    /// <summary>
    /// The <see cref="BotProfileLanguage.Code"/> of the selected entry; empty for the default entry.
    /// </summary>
    [Parameter]
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Called with the code of an entry other than the selected one when the administrator chooses it.
    /// </summary>
    [Parameter]
    public EventCallback<string> CodeChanged { get; set; }

    /// <summary>
    /// Whether the menu cannot be opened.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    [Inject] private IStringLocalizer<BotProfileLanguagePicker> L { get; set; } = default!;

    private BotProfileLanguage Selected =>
        Languages.FirstOrDefault(IsSelected) ?? new BotProfileLanguage(Code);

    private bool IsSelected(BotProfileLanguage language) =>
        string.Equals(language.Code, Code, StringComparison.Ordinal);

    /// <summary>
    /// The name an entry is listed under: the localized "Default" for the default entry, otherwise the name of
    /// the entry's language in the current UI language, starting with a capital letter and without a region, or
    /// its code when the language is not a known culture.
    /// </summary>
    private string Name(BotProfileLanguage language)
    {
        if (language.Code.Length == 0)
        {
            return L["BotProfile.Language.Default"];
        }

        try
        {
            var name = CultureInfo.GetCultureInfo(language.Code).DisplayName;
            return name.Length == 0
                ? language.Code
                : char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
        }
        catch (CultureNotFoundException)
        {
            return language.Code;
        }
    }

    private Task Choose(string code) =>
        string.Equals(code, Code, StringComparison.Ordinal) ? Task.CompletedTask : CodeChanged.InvokeAsync(code);
}
