using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// A bordered group of settings in a dialog that has several, with the reset button of the group in its header.
/// </summary>
public partial class SettingsSection
{
    /// <summary>The name of the group.</summary>
    [Parameter, EditorRequired] public string Title { get; set; } = string.Empty;

    /// <summary>Who saved the group last and when; empty when it is not saved.</summary>
    [Parameter] public string? LastSaved { get; set; }

    /// <summary>Whether the group cannot be reset now.</summary>
    [Parameter] public bool Disabled { get; set; }

    /// <summary>Extra CSS classes of the section.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>Raised by the reset button.</summary>
    [Parameter] public EventCallback OnReset { get; set; }

    /// <summary>The rows of the group.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    [Inject] private IStringLocalizer<SettingsSection> L { get; set; } = default!;
}
