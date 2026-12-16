using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// Menu of the entries a bot's texts can be set for. Shows nothing for a bot that has only the default entry.
/// </summary>
/// <remarks>
/// The menu does not change the selection itself: the owner decides whether to follow a choice and passes the selected
/// entry back in <see cref="Code"/>.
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

    /// <summary>
    /// What the entries are for, read out with the selected entry; the profile language when null.
    /// </summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>
    /// The codes of the entries to mark in the menu, such as the ones that have a text.
    /// </summary>
    [Parameter]
    public IReadOnlySet<string>? Marked { get; set; }

    /// <summary>
    /// What the mark of an entry in <see cref="Marked"/> means, read out with it.
    /// </summary>
    [Parameter]
    public string? MarkLabel { get; set; }

    [Inject] private IStringLocalizer<BotProfileLanguagePicker> L { get; set; } = default!;

    private BotProfileLanguage Selected =>
        Languages.FirstOrDefault(IsSelected) ?? new BotProfileLanguage(Code);

    private bool IsMarked(string code) => Marked?.Contains(code) == true;

    private bool IsSelected(BotProfileLanguage language) =>
        string.Equals(language.Code, Code, StringComparison.Ordinal);

    private string Name(BotProfileLanguage language)
    {
        if (language.Code.Length == 0)
        {
            return L["BotProfile.Language.Default"];
        }

        return LanguageNames.Of(language.Code);
    }

    private Task Choose(string code) =>
        string.Equals(code, Code, StringComparison.Ordinal) ? Task.CompletedTask : CodeChanged.InvokeAsync(code);
}
