using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Payments;

/// <summary>
/// Handles one button of a donation notice in the admin chat: asking to refund, confirming or cancelling.
/// </summary>
/// <remarks>
/// One instance serves one callback key, so the host registers it once for each of the three refund keys.
/// </remarks>
internal sealed class RefundCallbackHandler : ICallbackHandler
{
    private const string AlreadyRefundedError = "CHARGE_ALREADY_REFUNDED";

    private readonly IBotService _botService;
    private readonly IOptionsMonitor<BotConfig> _botConfigs;
    private readonly ILocalizationService _localization;
    private readonly IAdminHistory _history;
    private readonly ILogger<RefundCallbackHandler> _logger;

    public RefundCallbackHandler(
        string callbackKey,
        IBotService botService,
        IOptionsMonitor<BotConfig> botConfigs,
        ILocalizationService localization,
        IAdminHistory history,
        ILogger<RefundCallbackHandler> logger)
    {
        CallbackKey = callbackKey;
        _botService = botService;
        _botConfigs = botConfigs;
        _localization = localization;
        _history = history;
        _logger = logger;
    }

    /// <inheritdoc />
    public string CallbackKey { get; }

    /// <summary>
    /// The keyboard of a donation notice that has not been refunded.
    /// </summary>
    public static InlineKeyboardMarkup CreateRefundKeyboard(
        ILocalizationService localization,
        string botName,
        string language,
        long donorId,
        int amount)
    {
        return new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData(
            localization.GetLocalizedString(botName, "RefundButton", language),
            $"{PaymentCallbacks.Refund}:{PaymentCallbacks.BuildRefundData(donorId, amount)}"));
    }

    /// <inheritdoc />
    public async Task Handle(string callbackId, Message message, User user, string parameter, string language)
    {
        var client = _botService.Client;
        try
        {
            var botName = _botService.Name;
            if (message.Chat.Id != _botConfigs.Get(botName).AdminChatId
                || !PaymentCallbacks.TryParseRefundData(parameter, out var donorId, out var amount))
            {
                return;
            }

            switch (CallbackKey)
            {
                case PaymentCallbacks.Refund:
                    await client.EditMessageReplyMarkup(message.Chat.Id, message.Id, CreateConfirmKeyboard(language, parameter));
                    break;
                case PaymentCallbacks.RefundCancel:
                    await client.EditMessageReplyMarkup(
                        message.Chat.Id,
                        message.Id,
                        CreateRefundKeyboard(_localization, botName, language, donorId, amount));
                    break;
                default:
                    await RefundAsync(client, message, user, donorId, amount, language);
                    break;
            }
        }
        finally
        {
            await client.TryAnswerCallbackQuery(callbackId, _logger);
        }
    }

    private InlineKeyboardMarkup CreateConfirmKeyboard(string language, string parameter)
    {
        var botName = _botService.Name;
        return new InlineKeyboardMarkup(
            InlineKeyboardButton.WithCallbackData(
                _localization.GetLocalizedString(botName, "RefundConfirmButton", language),
                $"{PaymentCallbacks.RefundConfirm}:{parameter}"),
            InlineKeyboardButton.WithCallbackData(
                _localization.GetLocalizedString(botName, "RefundCancelButton", language),
                $"{PaymentCallbacks.RefundCancel}:{parameter}"));
    }

    private async Task RefundAsync(
        ITelegramBotClient client,
        Message notice,
        User administrator,
        long donorId,
        int amount,
        string language)
    {
        var botName = _botService.Name;
        var chargeId = GetChargeId(notice);

        try
        {
            await client.RefundStarPayment(donorId, chargeId);
        }
        catch (ApiRequestException exception)
        {
            _logger.LogWarning(
                exception,
                "Bot {BotName} could not refund a donation of {Amount} Stars to user {DonorId} for administrator {Administrator}. Payment ID: {ChargeId}. Telegram: {Error}",
                botName,
                amount,
                donorId,
                administrator.Describe(),
                chargeId,
                exception.Message);

            var alreadyRefunded = exception.Message.Contains(AlreadyRefundedError, StringComparison.Ordinal);
            await RecordRefundAsync(
                administrator,
                donorId,
                amount,
                AdminHistoryResult.Failed,
                alreadyRefunded ? AdminActions.Reasons.AlreadyRefunded : AdminActions.Reasons.RefusedByTelegram,
                exception.ErrorCode);

            if (alreadyRefunded)
            {
                await MarkNoticeAsync(client, notice, _localization.GetLocalizedString(botName, "DonationAlreadyRefunded", language));
            }
            else
            {
                await client.SendMessage(
                    notice.Chat.Id,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        _localization.GetLocalizedString(botName, "RefundFailed", language),
                        exception.Message),
                    replyParameters: notice.Id);
                await client.EditMessageReplyMarkup(
                    notice.Chat.Id,
                    notice.Id,
                    CreateRefundKeyboard(_localization, botName, language, donorId, amount));
            }

            return;
        }

        _logger.LogInformation(
            "Bot {BotName} refunded a donation of {Amount} Stars to user {DonorId} for administrator {Administrator}. Payment ID: {ChargeId}.",
            botName,
            amount,
            donorId,
            administrator.Describe(),
            chargeId);
        await RecordRefundAsync(administrator, donorId, amount, AdminHistoryResult.Done);

        await MarkNoticeAsync(
            client,
            notice,
            string.Format(
                CultureInfo.InvariantCulture,
                _localization.GetLocalizedString(botName, "DonationRefundedBy", language),
                PaymentUpdateHandler.DisplayName(administrator)));
    }

    private Task RecordRefundAsync(
        User administrator,
        long donorId,
        int amount,
        AdminHistoryResult result,
        string? reason = null,
        int? telegramError = null)
    {
        List<AdminHistoryDetail> details =
            [new(AdminActions.Details.Stars, amount.ToString(CultureInfo.InvariantCulture))];
        if (telegramError is { } errorCode)
        {
            details.Add(new AdminHistoryDetail(
                AdminActions.Details.TelegramError,
                errorCode.ToString(CultureInfo.InvariantCulture)));
        }

        return _history.RecordAsync(new AdminHistoryEntry
        {
            Administrator = PaymentUpdateHandler.DisplayName(administrator),
            TelegramUserId = administrator.Id,
            BotName = _botService.Name,
            Action = AdminActions.RefundDonation,
            Target = donorId.ToString(CultureInfo.InvariantCulture),
            Result = result,
            Reason = reason,
            Details = details
        });
    }

    // Adding a line at the end leaves the entities of the notice where they are; omitting the keyboard removes it.
    private static Task MarkNoticeAsync(ITelegramBotClient client, Message notice, string line)
    {
        return client.EditMessageText(
            notice.Chat.Id,
            notice.Id,
            $"{notice.Text}\n{line}",
            entities: notice.Entities);
    }

    private static string GetChargeId(Message notice)
    {
        var code = notice.Entities!.Single(entity => entity.Type == MessageEntityType.Code);
        return notice.Text!.Substring(code.Offset, code.Length);
    }
}
