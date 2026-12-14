using BotFarm.Shared.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Components;

/// <summary>
/// What a <see cref="SettingsField{TValue}"/> gives the input it wraps.
/// </summary>
/// <typeparam name="TValue">The nullable type of the setting.</typeparam>
/// <param name="Value">The value to show: the saved value, or the default when none is saved.</param>
/// <param name="ValueChanged">Raised by the input when the administrator edits the value.</param>
/// <param name="Disabled">Whether the input is read-only.</param>
/// <param name="InputId">The ID the input takes, so the setting's label belongs to it.</param>
public readonly record struct SettingsFieldInput<TValue>(
    TValue? Value,
    EventCallback<TValue?> ValueChanged,
    bool Disabled,
    string InputId);

/// <summary>
/// The row of one setting in a settings dialog. A <see langword="null"/> <see cref="Value"/> means the setting is not
/// saved: the input shows <see cref="DefaultValue"/>, marked "Default". A saved value of a setting with a default has
/// a Use default button that sets it back to <see langword="null"/>.
/// </summary>
/// <typeparam name="TValue">
/// The nullable type of the setting, such as <c>int?</c> or <c>string</c>.
/// </typeparam>
/// <remarks>
/// An empty or white-space text counts as no value, and a value typed into a field that started without one becomes
/// <see langword="null"/> again when it equals the default, so a save never turns an untouched default into a saved
/// value. A dialog that reloads its settings gives the field a new <c>@key</c>.
/// </remarks>
public partial class SettingsField<TValue>
{
    private readonly string _inputId = SettingsRow.NewInputId();
    private bool _startedWithoutValue;
    private int _inputGeneration;

    /// <summary>The name of the setting.</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = string.Empty;

    /// <summary>A short hint shown under the label.</summary>
    [Parameter] public string? Hint { get; set; }

    /// <summary>Whether the input takes the full width under the label, for a long value.</summary>
    [Parameter] public bool Wide { get; set; }

    /// <summary>The saved value, or <see langword="null"/> when the setting is not saved.</summary>
    [Parameter] public TValue? Value { get; set; }

    /// <summary>Raised with the new value after every edit and every use of Use default.</summary>
    [Parameter] public EventCallback<TValue?> ValueChanged { get; set; }

    /// <summary>The value that applies while the setting is not saved.</summary>
    [Parameter] public TValue? DefaultValue { get; set; }

    /// <summary>Whether the setting has a default; false for a setting that starts empty.</summary>
    [Parameter] public bool HasDefault { get; set; } = true;

    /// <summary>Whether the field is read-only.</summary>
    [Parameter] public bool Disabled { get; set; }

    /// <summary>Renders the input, which edits the value through the context.</summary>
    [Parameter, EditorRequired] public RenderFragment<SettingsFieldInput<TValue>> ChildContent { get; set; } = default!;

    [Inject] private IStringLocalizer<SettingsField<TValue>> L { get; set; } = default!;

    private SettingsFieldInput<TValue> Input =>
        new(HasDefault ? Value ?? DefaultValue : Value, EventCallback.Factory.Create<TValue?>(this, SetValue), Disabled, _inputId);

    private bool ShowsDefault => HasDefault && Value is null;

    private bool CanUseDefault => HasDefault && Value is not null;

    // A switch shows its value itself, so its button does not name the default.
    private string UseDefaultText =>
        DefaultValue is bool ? L["Settings.UseDefault"].Value : L["Settings.UseDefault.Value", DefaultValue!].Value;

    protected override void OnInitialized() => _startedWithoutValue = Value is null;

    private Task SetValue(TValue? input)
    {
        var value = input is string text && string.IsNullOrWhiteSpace(text) ? default : input;
        if (_startedWithoutValue && HasDefault && EqualityComparer<TValue?>.Default.Equals(value, DefaultValue))
        {
            value = default;
        }

        if (HasDefault && value is null && Value is null)
        {
            // The value the input gets does not change, so only a new input shows the default again.
            _inputGeneration++;
        }

        return ValueChanged.InvokeAsync(value);
    }

    private Task UseDefault() => ValueChanged.InvokeAsync(default);
}
