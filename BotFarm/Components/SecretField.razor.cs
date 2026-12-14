using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Components;

/// <summary>
/// The input of one write-only secret in a settings dialog. It never receives the stored value, only whether one is
/// stored, and reports what to do with it as a <see cref="SecretChange"/>.
/// </summary>
/// <remarks>
/// A dialog that reloads its settings gives the field a new <c>@key</c> so edits made before the reload are dropped.
/// </remarks>
public partial class SecretField
{
    private const int MultilineRows = 6;

    private readonly string _inputId = SettingsRow.NewInputId();
    private string? _value;
    private bool _replacing;
    private bool _cleared;
    private bool _hadStoredValue;
    private bool _hasLoaded;

    /// <summary>The name of the secret.</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = string.Empty;

    /// <summary>A short hint shown under the label.</summary>
    [Parameter] public string? HelperText { get; set; }

    /// <summary>Whether a value of the secret is stored.</summary>
    [Parameter] public bool HasStoredValue { get; set; }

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

    /// <summary>Raised with the new <see cref="Change"/> after every edit and every use of the buttons.</summary>
    [Parameter] public EventCallback<SecretChange> ChangeChanged { get; set; }

    [Inject] private IStringLocalizer<SecretField> L { get; set; } = default!;

    /// <summary>
    /// What a save should do with the secret: keep it, replace it with the entered value, or clear it.
    /// </summary>
    public SecretChange Change
    {
        get
        {
            if (_cleared)
            {
                return SecretChange.Clear;
            }

            return AcceptsInput && !string.IsNullOrWhiteSpace(_value) ? SecretChange.Replace(_value) : SecretChange.Keep;
        }
    }

    private bool AcceptsInput => !HasStoredValue || _replacing;

    private bool ShowsStored => HasStoredValue && !_replacing && !_cleared;

    protected override void OnParametersSet()
    {
        if (_hasLoaded && _hadStoredValue == HasStoredValue)
        {
            return;
        }

        _hasLoaded = true;
        _hadStoredValue = HasStoredValue;
        _value = null;
        _replacing = false;
        _cleared = false;
    }

    private Task SetValue(string? value)
    {
        _value = value;
        return ChangeChanged.InvokeAsync(Change);
    }

    private Task StartReplace()
    {
        _replacing = true;
        _cleared = false;
        _value = null;
        return ChangeChanged.InvokeAsync(Change);
    }

    private Task KeepStored()
    {
        _replacing = false;
        _value = null;
        return ChangeChanged.InvokeAsync(Change);
    }

    private Task MarkCleared()
    {
        _cleared = true;
        _replacing = false;
        _value = null;
        return ChangeChanged.InvokeAsync(Change);
    }

    private Task Undo()
    {
        _cleared = false;
        return ChangeChanged.InvokeAsync(Change);
    }
}
