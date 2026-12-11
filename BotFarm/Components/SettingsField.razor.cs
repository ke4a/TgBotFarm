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
public readonly record struct SettingsFieldInput<TValue>(TValue? Value, EventCallback<TValue?> ValueChanged, bool Disabled);

/// <summary>
/// Wraps the input of one setting in a settings dialog. A <see langword="null"/> <see cref="Value"/> means the setting
/// is not saved: the input shows <see cref="DefaultValue"/> with a "Default" chip. A saved value has a Use default
/// button, labelled Clear when the setting has no default, that sets it back to <see langword="null"/>.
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
    private bool _startedWithoutValue;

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
        new(HasDefault ? Value ?? DefaultValue : Value, EventCallback.Factory.Create<TValue?>(this, SetValue), Disabled);

    private bool ShowsDefault => HasDefault && Value is null;

    private bool CanUseDefault => Value is not null;

    protected override void OnInitialized() => _startedWithoutValue = Value is null;

    private Task SetValue(TValue? input)
    {
        var value = input is string text && string.IsNullOrWhiteSpace(text) ? default : input;
        if (_startedWithoutValue && HasDefault && EqualityComparer<TValue?>.Default.Equals(value, DefaultValue))
        {
            value = default;
        }

        return ValueChanged.InvokeAsync(value);
    }

    private Task UseDefault() => ValueChanged.InvokeAsync(default);
}
