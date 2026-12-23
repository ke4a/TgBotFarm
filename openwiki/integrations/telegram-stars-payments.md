---
type: integration
title: Telegram Star Payments
description: How bots accept Telegram Star donations, answer payment support commands, notify administrators and refund donations, and how operators configure payments per bot from the dashboard.
tags: [payments, telegram-stars, donations, refunds, dashboard, integration]
sources:
  - id: openwiki-source-97e8c28339d027a055eb5bf6
    resource: repo://BotFarm.Core/Controllers/UpdateControllerBase.cs
  - id: openwiki-source-4f8eb3642edddaf7956b6d05
    resource: repo://BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-d12cdd147328a23a9b9bb615
    resource: repo://BotFarm.Core/Payments/DonationMessages.cs
  - id: openwiki-source-93eebf12577a790dea7862bb
    resource: repo://BotFarm.Core/Payments/DonationReplies.cs
  - id: openwiki-source-ed8b789a3eaf8c283cc5369e
    resource: repo://BotFarm.Core/Payments/PaymentsServiceExtensions.cs
  - id: openwiki-source-b8e49d48cefda4c9343ba6b5
    resource: repo://BotFarm.Core/Payments/PaymentUpdateHandler.cs
  - id: openwiki-source-f6732e3e113c4c59afa61541
    resource: repo://BotFarm.Core/Payments/RefundCallbackHandler.cs
  - id: openwiki-source-f09fa3b2de8ab03f3ccf85d8
    resource: repo://BotFarm.Core/Payments/SupportCommandHandler.cs
  - id: openwiki-source-d3fb580a1371cf77b42614e3
    resource: repo://BotFarm.Core/Payments/TermsCommandHandler.cs
  - id: openwiki-source-521b7ec6533b55f968fffc9c
    resource: repo://BotFarm.Core/Services/PaymentsService.cs
  - id: openwiki-source-5936765c99e3156515d8fb38
    resource: repo://BotFarm.Shared/Components/PaymentSettingsDialog.razor.cs
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
---

# Telegram Star Payments

Every bot can accept donations in Telegram Stars (currency `XTR`) and answer the payment support commands Telegram requires from bots that take payments. Payments are configured per bot on the dashboard and stored in the control database. Stars go to the bot's own Telegram balance; the farm does not store donations.

## Components

| Piece | Location | Role |
| --- | --- | --- |
| `IPaymentsService` / `PaymentsService` | `BotFarm.Core/Abstractions`, `BotFarm.Core/Services` | Reads, caches, validates and saves payment settings; reads the Star balance; builds the Donate button. |
| `MongoPaymentSettingsStore` | `BotFarm.Core/Services` | Stores one document per bot in the `BotPaymentSettings` collection. |
| `PaymentUpdateHandler` | `BotFarm.Core/Payments` | Runs before the bot's update service: answers pre-checkout queries, announces successful donations and answers typed donation amounts. |
| `DonationMessages` | `BotFarm.Core/Payments` | Creates invoice links and the donation message with its amount keyboard. |
| Command and callback handlers | `BotFarm.Core/Payments` | `/donate`, `/terms`, `/support`, `/paysupport`, the Donate button and the refund buttons. |
| `DashboardPayments`, `PaymentSettingsDialog` | `BotFarm.Shared/Components` | The Payments card (Star balance) and the settings dialog. |

`AddBotPayments(botName)` registers the payment handlers for a bot as keyed services: `DonateCallbackHandler`, one `RefundCallbackHandler` per refund callback key (`pay-refund`, `pay-refund-yes`, `pay-refund-no`), and the command handlers `DonateCommandHandler`, `TermsCommandHandler` and two `SupportCommandHandler` instances for `/support` and `/paysupport`. See [Bot Runtime](../architecture/bot-runtime.md) for how commands and callbacks are dispatched.

## Settings

`PaymentSettings` holds, per bot:

- `DonationsEnabled` and `DonationAmounts` (the preset amounts, stored ascending);
- `PaymentSupportEnabled` and `SupportContact`;
- `Terms`, a map from language code to terms text, where the empty key is the default entry;
- `UpdatedAtUtc` and `UpdatedBy`.

A bot with no stored document has defaults: everything off. `PaymentLimits` sets the bounds:

| Limit | Value |
| --- | --- |
| Donation amount | 1 to 10,000 Stars |
| Preset amounts | 1 to 6, distinct |
| Default preset amounts | 10, 50, 100 |
| Support contact | up to 256 characters |
| Terms text, per language | up to 4,096 characters |

### Saving

`PaymentsService.SaveAsync` builds the new settings from a `PaymentSettingsChange`: amounts are sorted, the contact and terms texts are trimmed, empty terms entries are dropped, and payment support is forced on while donations are on. It then validates and returns `PaymentSettingsSaveResult.Rejected` with a list of problems (`NoAmounts`, `TooManyAmounts`, `AmountOutOfRange`, `DuplicateAmount`, `ContactRequired`, `ContactTooLong`, `TermsTooLong` per language, or `StoreUnavailable` when the write fails), or `Saved` after the upsert. The log line for a save names the administrator and the fields that changed. A save that changes a field, or fails to store one, is also recorded in the [Admin Action History](../architecture/admin-history.md) by field name.

After a successful save the dialog re-registers the bot's command menus when the bot can process updates, so `/donate`, `/terms`, `/support` and `/paysupport` appear or disappear without a restart.

### Caching and read failures

`PaymentsService` keeps each bot's settings in memory after the first read until a save replaces them; a failed read is not cached. `GetSettingsAsync` throws `PersistenceException` when the store cannot be read. The update flows use `TryGetSettingsAsync`, which turns that failure into `null`, so an unreadable store means payments are treated as off. Command availability uses `GetCachedSettings`, which returns defaults (everything off) for a bot whose settings were never read.

## Donation flow

1. **Start.** `/donate` (available only while donations are on) or the Donate button (`pay-donate`) asks `DonationMessages` for a reply. `CreateDonateButtonAsync` lets a bot add the Donate button to its own messages; it returns `null` while donations are off or the settings cannot be read.
2. **Invoice links.** `DonationMessages` creates one invoice link per preset amount at the same time, with the payload `donation:<chatId>`, and lays the buttons out three to a row. If any link cannot be created, the user gets a "link failed" text instead of a partial keyboard.
3. **Typed amounts.** A user can reply to the donation message with a whole number of Stars. `DonationReplies` treats a text message as a candidate when it is ephemeral or in a private chat and is not a command. In groups it answers replies to a bot message that carries an invoice button, and ephemeral messages with no replied-to message when the text is a valid amount. A valid amount gets a single button for that amount; text that is not an amount gets a range hint. Everything else goes to the bot's normal update handling.
4. **Pre-checkout.** For a pre-checkout query with a donation payload, the handler approves the payment while donations are on and refuses it with the "donations unavailable" text otherwise.
5. **Successful payment.** The handler logs the donation and, when the bot has an admin chat, posts a silent HTML notice there with the amount, a link to the donor, the chat name and the Telegram payment ID, plus a Refund button.

Replies go only to the sender: `PaymentReplies` answers an ephemeral message with an ephemeral reply, uses an ordinary message in private chats, and falls back to an ordinary group message for a sender posting as a chat (anonymous administrator or channel), which cannot receive an ephemeral message.

## Refunds

Refund buttons work only in the bot's admin chat. Pressing Refund swaps the keyboard for Confirm and Cancel; Cancel restores the Refund button. Confirm calls `RefundStarPayment` with the donor ID from the callback data (`<donorId>:<amount>`) and the payment ID read from the notice's code entity. On success the notice gets a line naming the administrator who refunded it and loses its keyboard. If Telegram reports the payment as already refunded, the notice is marked so; any other error is posted as a reply to the notice and the Refund button is restored.

Both outcomes of a confirmed refund go to the [Admin Action History](../architecture/admin-history.md) under the Telegram name and ID of the administrator who pressed Confirm, with the donor ID and amount; a refusal carries `AlreadyRefunded` or `RefusedByTelegram` and Telegram's error code. Only an answer from Telegram counts: when the request itself fails, the exception propagates and nothing is recorded. The refund is recorded before the notice is edited, so a failed edit does not lose the entry.

Refund callbacks arrive through the bot's webhook, so they work only while the bot is enabled and accepting updates (see [Bot Settings](../architecture/bot-settings.md)).

## Payment support commands

`/terms`, `/support` and `/paysupport` are available while payment support is on, which is always the case while donations are on. `/terms` replies with the terms text for the chat's language, then the default entry, then the shared `TermsDefault` text filled with the support contact. The support commands reply with the support contact. These commands are ephemeral: in groups only the sender sees the answer.

## Dashboard

The Payments card on the bot dashboard shows the bot's Star balance, read with `GetMyStarBalance`, and has a reload action. `GetStarBalanceAsync` never throws for Telegram failures: it returns `Loaded`, `Failed` or `NotConfigured` (when the bot has no client). The settings dialog edits donations, preset amounts, payment support, the contact and per-language terms, and shows the problems a rejected save returns. See [Operator Dashboard](../workflows/operator-dashboard.md).

## Tests

- `tests/BotFarm.Core.UnitTests/Payments` covers the callbacks format, donation replies, donation messages, the payment update handler (payments and replies), the command and callback handlers, and refunds.
- `tests/BotFarm.Core.UnitTests/Services/PaymentsService*Tests.cs` cover saving and validation, settings caching, the Star balance and the Donate button.
- `tests/BotFarm.Shared.UnitTests/Components/DashboardPaymentsTests.cs` and `PaymentSettingsDialogTests.cs` cover the dashboard UI.
- `tests/BotFarm.IntegrationTests/Persistence/MongoPaymentSettingsStoreTests.cs` covers storage; `DonationWebhookTests` and `PaymentSupportWebhookTests` run the flows through the TestBot webhook.
