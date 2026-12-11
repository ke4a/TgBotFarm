using BotFarm.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Renders the field wrapper of the settings dialogs and checks the default marker, the Use default button and the
/// values it reports. The test stands in for the dialog: it hands the reported value back as the field's value.
/// </summary>
[TestFixture]
public class SettingsFieldTests : AdminUiTestFixture
{
    private const int Default = 7;

    private BunitContext _context = default!;
    private SettingsFieldInput<int?> _input;
    private List<int?> _reported = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _reported = [];
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void ANotSavedValue_ShowsTheDefaultWithTheDefaultMarkerAndNoUseDefaultButton()
    {
        var cut = Render(value: null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".settings-field-default").TextContent, Is.EqualTo("Default"));
            Assert.That(cut.FindAll(".settings-field-use-default"), Is.Empty);
            Assert.That(Probe(cut), Is.EqualTo("7"));
        }
    }

    [Test]
    public void ASavedValue_ShowsItWithAUseDefaultButtonAndWithoutTheDefaultMarker()
    {
        var cut = Render(value: 12);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(cut.Find(".settings-field-use-default").TextContent.Trim(), Is.EqualTo("Use default"));
            Assert.That(Probe(cut), Is.EqualTo("12"));
        }
    }

    [Test]
    public async Task EditingANotSavedValue_ReportsTheValueAndDropsTheDefaultMarker()
    {
        var cut = Render(value: null);

        await Edit(cut, 10);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reported, Is.EqualTo(new int?[] { 10 }));
            Assert.That(cut.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(Probe(cut), Is.EqualTo("10"));
        }
    }

    [Test]
    public async Task TypingTheDefaultBackIntoAFieldThatWasNotSaved_ReportsNullAndShowsTheDefaultMarker()
    {
        var cut = Render(value: null);
        await Edit(cut, 10);

        await Edit(cut, Default);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reported, Is.EqualTo(new int?[] { 10, null }));
            Assert.That(cut.FindAll(".settings-field-default"), Has.Count.EqualTo(1));
            Assert.That(Probe(cut), Is.EqualTo("7"));
        }
    }

    [Test]
    public async Task TypingTheDefaultIntoAFieldThatWasSaved_ReportsItAsASavedValue()
    {
        var cut = Render(value: 12);

        await Edit(cut, Default);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reported, Is.EqualTo(new int?[] { Default }));
            Assert.That(cut.FindAll(".settings-field-default"), Is.Empty);
        }
    }

    [Test]
    public async Task UseDefault_ReportsNullShowsTheDefaultAndSwapsTheButtonForTheMarker()
    {
        var cut = Render(value: 12);

        await cut.Find(".settings-field-use-default").ClickAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reported, Is.EqualTo(new int?[] { null }));
            Assert.That(Probe(cut), Is.EqualTo("7"));
            Assert.That(cut.FindAll(".settings-field-default"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".settings-field-use-default"), Is.Empty);
        }
    }

    [Test]
    public async Task EditingAfterUseDefault_ReportsTheEnteredValue()
    {
        var cut = Render(value: 12);
        await cut.Find(".settings-field-use-default").ClickAsync();

        await Edit(cut, 30);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reported, Is.EqualTo(new int?[] { null, 30 }));
            Assert.That(cut.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(cut.FindAll(".settings-field-use-default"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void AFieldWithoutADefault_ShowsNoDefaultMarkerAndLabelsTheButtonClear()
    {
        var notSaved = RenderText(value: null, out _);
        var saved = RenderText(value: "sftp.example.test", out _);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notSaved.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(notSaved.FindAll(".settings-field-use-default"), Is.Empty);
            Assert.That(notSaved.Find(".probe").TextContent, Is.Empty);
            Assert.That(saved.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(saved.Find(".settings-field-use-default").TextContent.Trim(), Is.EqualTo("Clear"));
        }
    }

    [Test]
    public async Task ClearingAFieldWithoutADefault_ReportsNullAndEmptiesTheInput()
    {
        var cut = RenderText(value: "sftp.example.test", out var reported);

        await cut.Find(".settings-field-use-default").ClickAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reported, Is.EqualTo(new string?[] { null }));
            Assert.That(cut.Find(".probe").TextContent, Is.Empty);
            Assert.That(cut.FindAll(".settings-field-default"), Is.Empty);
        }
    }

    [Test]
    public async Task TypingAValueIntoAFieldWithoutADefault_SetsIt()
    {
        var cut = RenderText(value: null, out var reported);

        await cut.InvokeAsync(() => TextInput(cut).ValueChanged.InvokeAsync("sftp.example.test"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reported, Is.EqualTo(new[] { "sftp.example.test" }));
            Assert.That(cut.Find(".settings-field-use-default").TextContent.Trim(), Is.EqualTo("Clear"));
        }
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task AnEmptiedTextField_ReportsNull(string emptied)
    {
        var cut = RenderText(value: "sftp.example.test", out var reported);

        await cut.InvokeAsync(() => TextInput(cut).ValueChanged.InvokeAsync(emptied));

        Assert.That(reported, Is.EqualTo(new string?[] { null }));
    }

    [Test]
    public void WhenDisabled_TheUseDefaultButtonIsDisabledAndTheInputIsToldSo()
    {
        var cut = Render(value: 12, disabled: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".settings-field-use-default").HasAttribute("disabled"), Is.True);
            Assert.That(_input.Disabled, Is.True);
        }
    }

    [Test]
    public void TheMarkerAndButtonFollowTheUiLanguage()
    {
        using var language = new CultureScope("ru-RU");

        var saved = Render(value: 12);
        var unsaved = Render(value: null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Find(".settings-field-use-default").TextContent.Trim(), Is.EqualTo("Вернуть значение по умолчанию"));
            Assert.That(unsaved.Find(".settings-field-default").TextContent, Is.EqualTo("По умолчанию"));
        }
    }

    private IRenderedComponent<SettingsField<int?>> Render(int? value, bool disabled = false)
    {
        IRenderedComponent<SettingsField<int?>>? cut = null;
        cut = _context.Render<SettingsField<int?>>(parameters => parameters
            .Add(field => field.Value, value)
            .Add(field => field.DefaultValue, Default)
            .Add(field => field.Disabled, disabled)
            .Add(field => field.ValueChanged, EventCallback.Factory.Create<int?>(this, changed =>
            {
                _reported.Add(changed);
                cut!.Render(update => update.Add(field => field.Value, changed));
            }))
            .Add(field => field.ChildContent, (SettingsFieldInput<int?> input) => builder =>
            {
                _input = input;
                builder.AddMarkupContent(0, $"<span class=\"probe\">{input.Value}</span>");
            }));
        return cut;
    }

    private IRenderedComponent<SettingsField<string>> RenderText(string? value, out List<string?> reported)
    {
        var changes = new List<string?>();
        reported = changes;
        IRenderedComponent<SettingsField<string>>? cut = null;
        cut = _context.Render<SettingsField<string>>(parameters => parameters
            .Add(field => field.Value, value)
            .Add(field => field.HasDefault, false)
            .Add(field => field.ValueChanged, EventCallback.Factory.Create<string?>(this, changed =>
            {
                changes.Add(changed);
                cut!.Render(update => update.Add(field => field.Value, changed));
            }))
            .Add(field => field.ChildContent, (SettingsFieldInput<string> input) => builder =>
            {
                _textInput = input;
                builder.AddMarkupContent(0, $"<span class=\"probe\">{input.Value}</span>");
            }));
        return cut;
    }

    private SettingsFieldInput<string> _textInput;

    private SettingsFieldInput<string> TextInput(IRenderedComponent<SettingsField<string>> cut) => _textInput;

    private Task Edit(IRenderedComponent<SettingsField<int?>> cut, int value) =>
        cut.InvokeAsync(() => _input.ValueChanged.InvokeAsync(value));

    private static string Probe(IRenderedComponent<SettingsField<int?>> cut) => cut.Find(".probe").TextContent;
}
