using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Payments;
using BotFarm.Core.Telemetry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Telegram.Bot.Types;

namespace BotFarm.Core.Controllers;

/// <summary>
/// Provides the shared webhook endpoint behavior for bot update controllers.
/// </summary>
public abstract class UpdateControllerBase : ControllerBase
{
    /// <summary>
    /// The number of times an update that keeps failing with temporary errors is attempted before it is dropped.
    /// </summary>
    public const int MaxTransientAttempts = 5;

    private readonly IUpdateService _updateService;
    private readonly IWebhookSecretProvider _webhookSecretProvider;
    private readonly IUpdateDeliveryGuard _deliveryGuard;
    private readonly INotificationService _notificationService;
    private readonly ILogger _logger;

    protected UpdateControllerBase(
        IUpdateService updateService,
        IWebhookSecretProvider webhookSecretProvider,
        IUpdateDeliveryGuard deliveryGuard,
        INotificationService notificationService,
        ILogger logger)
    {
        _updateService = updateService;
        _webhookSecretProvider = webhookSecretProvider;
        _deliveryGuard = deliveryGuard;
        _notificationService = notificationService;
        _logger = logger;
    }

    /// <summary>
    /// Processes a Telegram webhook update when the request carries the bot's webhook secret and the bot is ready. The
    /// payment handler gets the update first and passes on what is not a payment update.
    /// </summary>
    /// <remarks>
    /// Answers 503 after a temporary failure so that Telegram delivers the update again, up to
    /// <see cref="MaxTransientAttempts"/> times. Any other failure is acknowledged, because Telegram would otherwise
    /// keep resending the update and hold back the ones behind it.
    /// </remarks>
    [HttpPost]
    public async Task<IActionResult> Post(
        [FromBody] Update update,
        [FromServices] UpdateMetrics metrics,
        [FromServices] PaymentUpdateHandler paymentUpdateHandler)
    {
        bool hasValidSecretToken;
        try
        {
            hasValidSecretToken = HasValidSecretToken();
        }
        catch (BotNotConfiguredException)
        {
            // Without a token there is no secret to check, and the bot is gated like a disabled one.
            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Rejected);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!hasValidSecretToken)
        {
            // Never log the received or expected secret. While the bot is gated, for example during a webhook secret
            // change, Telegram may still send the previous secret, so that rejection is expected and not a warning.
            // The response is the same either way, so callers cannot tell whether the bot is gated.
            _logger.Log(
                _updateService.CanProcessUpdates ? LogLevel.Warning : LogLevel.Information,
                "{BotName} rejected a webhook request with a missing or invalid secret token.",
                _updateService.Name);

            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Rejected);
            return Unauthorized();
        }

        if (!_updateService.CanProcessUpdates)
        {
            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Rejected);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!_deliveryGuard.TryAcceptUpdate(_updateService.Name, update.Id))
        {
            _logger.LogInformation(
                "{BotName} skipped update {UpdateId} because it was already accepted.",
                _updateService.Name,
                update.Id);

            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Duplicate);
            return Ok();
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            try
            {
                await paymentUpdateHandler.HandleAsync(update, _updateService);
            }
            finally
            {
                metrics.RecordProcessed(
                    _updateService.Name,
                    _updateService.Describe(update),
                    Stopwatch.GetElapsedTime(startedAt));
            }
        }
        catch (Exception ex) when (TransientErrors.IsTransient(ex))
        {
            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Failed);

            // Temporary failures are likely to pass, so ask Telegram to deliver the update again,
            // but give up after a few attempts so one update cannot block the ones queued behind it.
            if (_deliveryGuard.TryReleaseForRetry(_updateService.Name, update.Id, MaxTransientAttempts, out var attempts))
            {
                _logger.LogWarning(
                    ex,
                    "{BotName} failed to process update {UpdateId} of type {UpdateType} on attempt {Attempt} of {MaxAttempts}; Telegram will deliver it again.",
                    _updateService.Name,
                    update.Id,
                    update.Type,
                    attempts,
                    MaxTransientAttempts);

                metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Retried);
                await TrySendErrorAlert(
                    update,
                    $"Failed to process update {update.Id} of type {update.Type} (attempt {attempts} of {MaxTransientAttempts}); Telegram will retry it.");

                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            _logger.LogError(
                ex,
                "{BotName} dropped update {UpdateId} of type {UpdateType} after {Attempts} failed attempts.",
                _updateService.Name,
                update.Id,
                update.Type,
                attempts);

            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Dropped);
            await TrySendErrorAlert(
                update,
                $"Dropped update {update.Id} of type {update.Type} after {attempts} failed attempts.");

            return Ok();
        }
        catch (Exception ex) when (ChatReachability.IsUnreachable(ex))
        {
            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Failed);

            // The bot was removed from the chat or blocked there, which happens in normal use, so there is nothing
            // for an administrator to act on.
            _logger.LogWarning(
                ex,
                "{BotName} could not answer update {UpdateId} of type {UpdateType}: the bot has lost access to the chat.",
                _updateService.Name,
                update.Id,
                update.Type);
        }
        catch (Exception ex)
        {
            metrics.RecordOutcome(_updateService.Name, UpdateOutcome.Failed);

            // Acknowledge the update anyway: an error that is not temporary would fail again on every
            // delivery and block the updates queued behind it.
            _logger.LogError(
                ex,
                "{BotName} failed to process update {UpdateId} of type {UpdateType}.",
                _updateService.Name,
                update.Id,
                update.Type);

            await TrySendErrorAlert(update, $"Failed to process update {update.Id} of type {update.Type}.");
        }

        _deliveryGuard.ClearFailures(_updateService.Name, update.Id);

        return Ok();
    }

    private async Task TrySendErrorAlert(Update update, string text)
    {
        if (!_deliveryGuard.TryAcquireAlertSlot(_updateService.Name))
        {
            return;
        }

        await _notificationService.SendErrorNotification(
            text,
            _updateService.Name,
            update.Message ?? update.EditedMessage ?? update.CallbackQuery?.Message);
    }

    private bool HasValidSecretToken()
    {
        if (!Request.Headers.TryGetValue(BotFarm.Core.Constants.SecretTokenHeaderName, out var headerValues)
            || headerValues.Count != 1
            || string.IsNullOrEmpty(headerValues[0]))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(_webhookSecretProvider.GetSecret(_updateService.Name));
        var actual = Encoding.UTF8.GetBytes(headerValues[0]!);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
