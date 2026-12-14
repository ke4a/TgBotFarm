using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// The input of one write-only secret in a settings dialog. It never receives the stored value, only whether one is
/// stored, and edits a <see cref="SecretChange"/> that says what to do with it.
/// </summary>
/// <remarks>
/// A dialog that reloads its settings sets <see cref="Change"/> back to <see cref="SecretChange.Keep"/> and gives the
/// field a new <c>@key</c>, so edits made before the reload are dropped.
/// </remarks>
public partial class SecretField
{
    private const int MultilineRows = 6;

    // Keep browsers and password managers from suggesting, correcting or saving the value. A password input would
    // still be offered for saving, so every secret is a text input and a hidden one is masked by its style.
    private static readonly Dictionary<string, object?> InputAttributes = new()
    {
        ["autocomplete"] = "off",
        ["spellcheck"] = "false",
        ["autocapitalize"] = "off",
        ["autocorrect"] = "off",
        ["data-1p-ignore"] = "true",
        ["data-lpignore"] = "true",
        ["data-bwignore"] = "true",
    };

    private readonly string _inputId = SettingsRow.NewInputId();
    private bool _replacing;

    /// <summary>The name of the secret.</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = string.Empty;

    /// <summary>A short hint shown under the label.</summary>
    [Parameter] public string? HelperText { get; set; }

    /// <summary>Whether a value of the secret is stored.</summary>
    [Parameter] public bool HasStoredValue { get; set; }

    /// <summary>Whether a stored value can be removed without a new one.</summary>
    [Parameter] public bool CanClear { get; set; } = true;

    /// <summary>Whether a value must be entered.</summary>
    [Parameter] public bool Required { get; set; }

    /// <summary>Whether the entered value is readable while it is typed, as for a pasted token.</summary>
    [Parameter] public bool PlainText { get; set; }

    /// <summary>Whether the input is a multi-line text area, as for a private key's text.</summary>
    [Parameter] public bool Multiline { get; set; }

    /// <summary>Whether the field is read-only.</summary>
    [Parameter] public bool Disabled { get; set; }

    /// <summary>Whether the last save rejected the secret.</summary>
    [Parameter] public bool Error { get; set; }

    /// <summary>Why the last save rejected the secret.</summary>
    [Parameter] public string? ErrorText { get; set; }

    /// <summary>Extra CSS classes of the field.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>
    /// What a save should do with the secret: keep it, replace it with the entered value, or clear it.
    /// </summary>
    [Parameter] public SecretChange Change { get; set; }

    /// <summary>Raised with the new <see cref="Change"/> after every edit and every use of the buttons.</summary>
    [Parameter] public EventCallback<SecretChange> ChangeChanged { get; set; }

    /// <summary>Further controls of the secret, shown under its input.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    [Inject] private IStringLocalizer<SecretField> L { get; set; } = default!;

    private string InputClass => PlainText ? "secret-field-input secret-field-input--plain"
        : Multiline ? "secret-field-input"
        : "secret-field-input secret-field-input--masked";

    private bool IsCleared => Change.Kind == SecretChangeKind.Clear;

    private bool AcceptsInput => !HasStoredValue || _replacing;

    private bool ShowsStored => HasStoredValue && !_replacing && !IsCleared;

    protected override void OnInitialized() => _replacing = Change.Kind == SecretChangeKind.Replace;

    private Task SetValue(string? value) =>
        ChangeChanged.InvokeAsync(string.IsNullOrWhiteSpace(value) ? SecretChange.Keep : SecretChange.Replace(value));

    private void StartReplace() => _replacing = true;

    private Task KeepStored()
    {
        _replacing = false;
        return ChangeChanged.InvokeAsync(SecretChange.Keep);
    }

    private Task MarkCleared() => ChangeChanged.InvokeAsync(SecretChange.Clear);
}
