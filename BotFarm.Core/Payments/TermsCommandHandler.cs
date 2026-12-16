using System.Globalization;
using BotFarm.Core.Abstractions;
using Telegram.Bot.Types;

namespace BotFarm.Core.Payments;

/// <summary>
/// Answers <c>/terms</c> with the bot's terms, shown only to the user who sent the command.
/// </summary>
internal sealed class TermsCommandHandler : ICommandHandler
{
    private readonly IBotService _botService;
    private readonly IPaymentsService _payments;
    private readonly ILocalizationService _localization;

    public TermsCommandHandler(IBotService botService, IPaymentsService payments, ILocalizationService localization)
    {
        _botService = botService;
        _payments = payments;
        _localization = localization;
    }

    /// <inheritdoc />
    public string Command => "/terms";

    /// <inheritdoc />
    public string DescriptionKey => "TermsCommandDescription";

    /// <inheritdoc />
    public bool IsAvailable => _payments.GetCachedSettings(_botService.Name).PaymentSupportEnabled;

    /// <inheritdoc />
    public bool IsEphemeral => true;

    /// <inheritdoc />
    public Task Handle(Message message, string language)
    {
        var botName = _botService.Name;
        var settings = _payments.GetCachedSettings(botName);
        var text = settings.Terms.TryGetValue(language, out var terms) || settings.Terms.TryGetValue(string.Empty, out terms)
            ? terms
            : string.Format(
                CultureInfo.InvariantCulture,
                _localization.GetLocalizedString(botName, "TermsDefault", language),
                settings.SupportContact);

        return PaymentReplies.SendToSenderAsync(_botService.Client, message, text);
    }
}
