using System.Reflection;
using BotFarm.Core.Localization;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace BotFarm.UnitTests.Localization;

/// <summary>
/// Checks that every language of the host set has a text for every code and setting name a history entry can hold.
/// </summary>
/// <remarks>
/// The keys are built at run time, which <see cref="AdminLanguageKeyUsageTests"/> does not check.
/// </remarks>
[TestFixture]
public class AdminHistoryTextTests
{
    private const string HostSet = "BotFarm";

    private static readonly string[] Cultures = ["en-US", "ru-RU", "uk-UA"];

    [Test]
    public void EveryActionAndTypeConstant_IsListed()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(AdminActions.All, Is.EquivalentTo(Constants(typeof(AdminActions))));
            Assert.That(AdminActions.Types.All, Is.EquivalentTo(Constants(typeof(AdminActions.Types))));
            Assert.That(
                AdminActions.All.Select(action => action.Split('.')[0]).Distinct(),
                Is.EquivalentTo(AdminActions.Types.All));
        }
    }

    [TestCaseSource(nameof(Cultures))]
    public void EveryCode_HasAText(string culture)
    {
        var factory = new JsonAdminStringLocalizerFactory(NullLoggerFactory.Instance);
        var keys = Keys().ToList();

        var missing = keys.Where(key => factory.GetValue(HostSet, culture, key) is null).ToList();

        Assert.That(missing, Is.Empty, $"{culture} has no text for: {string.Join(", ", missing)}");
    }

    private static IEnumerable<string> Keys() =>
    [
        .. AdminActions.All.Select(code => $"History.Action.{code}"),
        .. AdminActions.Types.All.Select(type => $"History.Type.{type}"),
        .. SettingsGroups().Select(group => $"History.Target.{group}"),
        .. Enum.GetNames<AdminHistoryResult>().Select(result => $"History.Result.{result}"),
        .. Reasons().Distinct().Select(reason => $"History.Reason.{reason}"),
        .. Constants(typeof(AdminActions.Details)).Select(code => $"History.Detail.{code}"),
        .. SettingNames().Distinct().Select(name => $"History.Setting.{name}")
    ];

    // Bot and payment settings are stored outside the app settings documents, so they have no group of their own.
    private static IEnumerable<string> SettingsGroups() => [.. Enum.GetNames<AppSettingsGroup>(), "Bot", "Payments"];

    private static IEnumerable<string> Reasons() =>
    [
        .. Constants(typeof(AdminActions.Reasons)),
        .. Enum.GetNames<BotProfileFailureKind>(),
        .. Enum.GetNames<BackupOperationFailure>()
    ];

    private static IEnumerable<string> SettingNames() =>
    [
        .. typeof(AppSettingsDocument).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(AppSettingsDocument)))
            .SelectMany(type => SettableProperties(type))
            .Where(name => !name.StartsWith("Protected", StringComparison.Ordinal)),
        .. SettableProperties(typeof(SftpSecretChanges)),
        .. SettableProperties(typeof(PaymentSettings)).Except(
        [
            nameof(PaymentSettings.BotName), nameof(PaymentSettings.UpdatedAtUtc), nameof(PaymentSettings.UpdatedBy)
        ]),
        nameof(BotConfig.Token),
        nameof(BotConfig.AdminChatId),
        nameof(BotConfig.WebhookSecret),
        nameof(BotConfig.Emoji),
        nameof(BotProfileField.Name),
        nameof(BotProfileField.ShortDescription),
        nameof(BotProfileField.Description),
        .. SettableProperties(typeof(BotProfileSettingsChange))
            .Except([nameof(BotProfileSettingsChange.ChangedBy)]),
        // The places of a backup.
        "Server",
        "Sftp"
    ];

    private static IEnumerable<string> SettableProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.CanWrite)
            .Select(property => property.Name);

    private static IEnumerable<string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!);
}
