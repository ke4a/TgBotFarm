using System.Globalization;
using BotFarm.Core.Abstractions;
using Telegram.Bot.Types;

namespace BotFarm.Core.Payments;

/// <summary>
/// Answers <c>/support</c> or <c>/paysupport</c> with the bot's support contact, shown only to the user who sent the
/// command.
/// </summary>
internal sealed class SupportCommandHandler : ICommandHandler
{
    /// <summary>The command that points to general help.</summary>
    public const string Support = "/support";

    /// <summary>The command that points to help with payments and refunds.</summary>
    public const string PaySupport = "/paysupport";

    private readonly IBotService _botService;
    private readonly IPaymentsService _payments;
    private readonly ILocalizationService _localization;
    private readonly string _answerKey;

    public SupportCommandHandler(
        string command,
        IBotService botService,
        IPaymentsService payments,
        ILocalizationService localization)
    {
        Command = command;
        DescriptionKey = command == PaySupport ? "PaySupportCommandDescription" : "SupportCommandDescription";
        _answerKey = command == PaySupport ? "PaySupportAnswer" : "SupportAnswer";
        _botService = botService;
        _payments = payments;
        _localization = localization;
    }

    /// <inheritdoc />
    public string Command { get; }

    /// <inheritdoc />
    public string DescriptionKey { get; }

    /// <inheritdoc />
    public bool IsAvailable => _payments.GetCachedSettings(_botService.Name).PaymentSupportEnabled;

    /// <inheritdoc />
    public bool IsEphemeral => true;

    /// <inheritdoc />
    public Task Handle(Message message, string language)
    {
        var botName = _botService.Name;
        var text = string.Format(
            CultureInfo.InvariantCulture,
            _localization.GetLocalizedString(botName, _answerKey, language),
            _payments.GetCachedSettings(botName).SupportContact);

        return PaymentReplies.SendToSenderAsync(_botService.Client, message, text);
    }
}
