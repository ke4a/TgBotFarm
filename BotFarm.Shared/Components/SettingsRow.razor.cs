using Microsoft.AspNetCore.Components;

namespace BotFarm.Shared.Components;

/// <summary>
/// One setting in a settings dialog: its label and hint, its input, and beside the input its state.
/// </summary>
public partial class SettingsRow
{
    /// <summary>The name of the setting.</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = string.Empty;

    /// <summary>A short hint shown under the label.</summary>
    [Parameter] public string? Hint { get; set; }

    /// <summary>The ID of the input the label belongs to; <see langword="null"/> for a setting without an input.</summary>
    [Parameter] public string? InputId { get; set; }

    /// <summary>Whether the input takes the full width under the label, for a long value.</summary>
    [Parameter] public bool Wide { get; set; }

    /// <summary>Extra CSS classes of the row.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>The input.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <summary>What is shown beside the input, such as the mark of a default value.</summary>
    [Parameter] public RenderFragment? State { get; set; }

    /// <summary>A new ID for an input of a row.</summary>
    public static string NewInputId() => $"setting-{Guid.NewGuid():N}";
}
