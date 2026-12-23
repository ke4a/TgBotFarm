---
type: architecture
title: Bot Runtime Lifecycle
description: Explains how BotFarm restores and persists each bot's desired state, applies it to Telegram webhooks, pauses bots for maintenance, writes Telegram command menus, gates incoming updates, routes updates (including payment updates) to handlers, and runs the /config dialog with its buttons and toggles.
tags: [architecture, bots, lifecycle, updates]
sources:
  - id: openwiki-source-2282f9c8ca8dbce62b5c08f7
    resource: repo://BotFarm.Core/Abstractions/IBotWebhookInitializer.cs
  - id: openwiki-source-6f7dea2a166b86ef9000b099
    resource: repo://BotFarm.Core/Base/BotService.cs
  - id: openwiki-source-6e0de0fb9bbaa232b334d6d7
    resource: repo://BotFarm.Core/Base/MarkupService.cs
  - id: openwiki-source-60145f991035e51f8a6872fc
    resource: repo://BotFarm.Core/Base/UpdateService.cs
  - id: openwiki-source-97e8c28339d027a055eb5bf6
    resource: repo://BotFarm.Core/Controllers/UpdateControllerBase.cs
  - id: openwiki-source-fcf0387dcbb793f844dc028a
    resource: repo://BotFarm.Core/Helpers/TgUserAuthorizationHelper.cs
  - id: openwiki-source-7e0fbf7825e41e66fdf4eae2
    resource: repo://BotFarm.Core/Models/BotControlState.cs
  - id: openwiki-source-3e1d6b0678167c96f4505986
    resource: repo://BotFarm.Core/Models/CommandVisibility.cs
  - id: openwiki-source-b8e49d48cefda4c9343ba6b5
    resource: repo://BotFarm.Core/Payments/PaymentUpdateHandler.cs
  - id: openwiki-source-2205625e9661a61732854cc7
    resource: repo://BotFarm.Core/Services/BotCommandMenu.cs
  - id: openwiki-source-eac1d06e4926176426695fe7
    resource: repo://BotFarm.Core/Services/BotControlCoordinator.cs
  - id: openwiki-source-1d926748a20c3e7b9c558fe5
    resource: repo://BotFarm.Core/Services/BotWebhookInitializerService.cs
  - id: openwiki-source-a3807d7afe9ffbf489fc915f
    resource: repo://BotFarm.Core/Services/ControlDatabase.cs
  - id: openwiki-source-32d040660ba266e85195778b
    resource: repo://BotFarm.Core/Services/JsonLocalizationService.cs
  - id: openwiki-source-a06f6c23ee056cc162bc8d5a
    resource: repo://BotFarm.Core/Services/MongoBotControlStateStore.cs
  - id: openwiki-source-101408b41a10ece979884d5e
    resource: repo://BotFarm.Core/Services/MongoClassMaps.cs
  - id: openwiki-source-bf7aab55fdcc76f1565f8375
    resource: repo://BotFarm.Core/Services/TelegramBotClientFactory.cs
  - id: openwiki-source-5936765c99e3156515d8fb38
    resource: repo://BotFarm.Shared/Components/PaymentSettingsDialog.razor.cs
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-b413e9982e938bb3f4abe4ab
    resource: repo://BotFarm/HostedServices/PeriodicShutdownService.cs
  - id: openwiki-source-0e78ef6b98d18c9d1f8bff7e
    resource: repo://BotFarm/Pages/Dashboard.razor.cs
  - id: openwiki-source-254c9b517d5aa3409beaff97
    resource: repo://TestBot/Controllers/UpdateController.cs
  - id: openwiki-source-b273e7de5ce8bb6689e05057
    resource: repo://TestBot/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-499bbbc570f0855093041b33
    resource: repo://TestBot/Handlers/Callbacks/ClearChatDataCallbackHandler.cs
  - id: openwiki-source-164f87ae52eb9af8790c8a85
    resource: repo://TestBot/Services/TestBotUpdateService.cs
  - id: openwiki-source-84fd40ef616413cb117d41e1
    resource: repo://tests/BotFarm.Core.UnitTests/Helpers/TgUserAuthorizationHelperTests.cs
  - id: openwiki-source-2e24eb17d0d649cf91303988
    resource: repo://tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs
  - id: openwiki-source-39c908a420b2fc3ea4e2c02c
    resource: repo://tests/TestBot.UnitTests/Services/TestBotUpdateServiceTests.cs
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
---

# Bot Runtime Lifecycle

## Ownership and registration

The web host owns process startup. Reusable lifecycle and update-processing behavior lives in `BotFarm.Core`, and each bot project contributes its implementation through an `IBotModule` (see [Adding a Bot Module](../workflows/adding-a-bot.md)). For each discovered module the host registers the bot's `BotIdentity` as a singleton keyed by the bot name and calls `AddBotConfig(name)` for its named `BotConfig` (filled from the bot's stored settings, not from configuration; see [Bot Settings](./bot-settings.md)) and `AddBotPayments(name)`, which registers the shared payment command and callback handlers under the bot's key (see [Telegram Star Payments](../integrations/telegram-stars-payments.md)); the module then registers its `IBotService`, `IUpdateService`, database services, and command/callback handlers as keyed services under that same name. `TestBot` is the reference bot hosted in the same process.

`BotService` (in `BotFarm.Core.Base`) creates its Telegram client lazily: the first use of `Client` reads the token from the `BotConfig` named by `BotIdentity.Name` and builds the client through `ITelegramBotClientFactory`; with no token it throws `BotNotConfiguredException`. The client is kept until `ReloadClient()` drops it, which the coordinator calls after settings are loaded or the token changes, so the next use authenticates with the current token. The factory gives every Bot API request a 25-second timeout by default (a bot may pass its own `clientTimeout`), which stays well under Telegram's 60-second webhook deadline (`Constants.TelegramWebhookTimeout`), so a stalled request fails and the webhook answers before Telegram gives up. Its pooled HTTP connections are recycled (30 seconds idle, five minutes at most) so a silently dropped connection is less likely to be reused. All clients share one handler with cookies off, and the factory does not use `IHttpClientFactory`, whose request logging would write Bot API URLs containing the token. `BotService` provides initialization (`GetMe` plus a per-bot temporary folder under the data folder), webhook setup with the bot's secret token, and `Pause`, which deletes the webhook and returns `false` after logging a non-cancellation failure. It does not own the desired enabled flag and has no resume operation of its own; the control coordinator is authoritative for lifecycle state and re-applies it.

## Command menus

Enabling a bot also registers its Telegram command menus. `BotWebhookInitializerService.EnableAsync` initializes the bot, resolves the webhook base URL, builds the bot's `IUpdateService` once in a scope so that clashing handler keys fail the enable (the bot ends in `Error`) instead of the first update, and sets the webhook. Then it resolves the bot's keyed `ICommandHandler` instances in a fresh scope and calls `BotCommandMenu.Build`. The menu holds the shared `/start` (shown in private chats only) and `/config` (shown to everyone) plus every handler whose `IsAvailable` is true. A handler opts in with `DescriptionKey`, the key of its description in the bot's `Languages/` files (or the shared `Languages/Shared` set), and chooses who sees it with `Visibility` (`CommandVisibility.Everyone` by default, `GroupAdmins`, or `PrivateChats`). `IsEphemeral` is copied to the menu entry so Telegram shows the command's replies only to its sender. Visibility only shapes the menu; handlers still check permissions themselves. `IsAvailable` also gates routing: an unavailable command is treated as unknown and not answered. The payment commands use it, so `/donate` exists only while donations are on and `/terms`, `/support` and `/paysupport` only while payment support is on.

For the default language (registered without a language code) and each language the bot has a file for (registered under its two-letter code, e.g. `uk`), the builder produces four lists: the default scope (private chats, every command), all private chats (always empty), all group chats (`Everyone` commands), and all chat administrators (`Everyone` and `GroupAdmins` commands, because Telegram shows administrators only that list). Telegram prefers an all-private-chats list to the default one in private chats, so the empty list removes one left over from an earlier setup of the bot. A command whose description is missing or empty in a language is left out of that language's lists. An empty list is deleted with `DeleteMyCommands` so Telegram falls back to the broader scope; other lists are sent with `SetMyCommands`. The builder throws `InvalidOperationException` when a command breaks a Telegram limit: a name other than `/` plus 1–32 lowercase letters, digits or underscores, a description over 256 characters, a duplicate in one list, or more than 100 commands.

`RegisterCommandMenusAsync` is public on `IBotWebhookInitializer`, so the menus are written again whenever the bot's payment settings are saved; writing the same lists twice is harmless. A failed registration does not fail enabling or the save. It is logged and reported to the bot's admin chat, and the bot keeps running with its old menu. The log entry carries the full exception, and the alert names the exception type and message.

## Durable desired state and process-local status

`BotControlState` is the durable desired state, stored in the `BotFarmControl` MongoDB database's `BotControlStates` collection with the bot name as record ID. It holds the desired enabled value and its UTC update time. `MongoBotControlStateStore` reads by bot name, inserts an initial state, and stores a requested state with an upserting replace, so writing the same state twice is harmless.

`BotRuntimeStatus` is an in-memory view of whether this process has applied the desired state. Its `Unknown`, `Pending`, `Applied`, `Error`, and `NotConfigured` states include nullable desired/applied values, last-attempt time, and a sanitized error summary.

`BotControlStartupService` is a hosted service that waits for `ApplicationStarted`, so the web server already accepts requests when webhooks are registered, and then calls `BotControlCoordinator.InitializeAsync`. Stopping the host during initialization ends the service quietly. For each bot not already `Applied`, the coordinator takes the bot's operation lock, marks it `Pending`, loads the bot's settings and reloads its client. If the settings store cannot be read, the bot stays `Unknown` (gated, retryable). Otherwise it loads the persisted desired state; if no record exists, it seeds one as disabled, so a new bot starts off until an operator turns it on. When the settings are not usable (incomplete or unreadable), the bot becomes `NotConfigured` with its saved desired state and applied enabled false, and nothing is sent to Telegram; otherwise the desired state is applied.

`NotConfigured` bots are gated like disabled ones. `SetEnabledAsync`, `GetWebhookInfoAsync` and `DropPendingUpdatesAsync` throw `BotNotConfiguredException` for them; `RetryAsync` accepts them and reloads settings. Saving usable settings applies the saved desired state (see [Bot Settings](./bot-settings.md)).

## Applying an operator command

The coordinator serializes operations per bot with one semaphore each; settings saves take the same lock, so a save never interleaves with an enable, disable, retry or maintenance pause. `SetEnabledAsync` is accepted only when that bot is `Applied`; if another operation holds the lock or the status is not stable, it throws `BotControlBusyException`. It marks the bot `Pending` and persists the requested target before contacting Telegram. If the write fails, the bot becomes `Unknown` with the requested value as its desired state, the call throws `InvalidOperationException` ("could not be confirmed; the bot remains gated"), and `RetryAsync` writes the same state again.

After persistence is confirmed, enabling initializes the bot, resolves the webhook base URL, and sets the bot's update endpoint; disabling succeeds only when the bot confirms the webhook was deleted. A transition gets up to three attempts, waiting one and then two seconds between them. Success records the target as both desired and applied. Exhausted failures leave `Error` with the previous applied value; persistence uncertainty or cancellation leaves `Unknown`. Status errors contain exception type names and attempt counts, never exception messages that could include secrets. When an operator's enable, disable or retry ends `Applied` in a different on/off state than before, the coordinator counts a `BotEnabled` or `BotDisabled` event in `BotEventMetrics`; a successful drop of pending updates counts `PendingUpdatesDropped` (see [Metrics and Observability](../operations/observability.md)).

Because the write is a plain upsert of the whole state, an ambiguous MongoDB outcome needs no read-back: retrying it is always safe. `RetryAsync` is accepted only from `Unknown`, `Error` or `NotConfigured` (otherwise `BotControlBusyException`): from `Unknown` with a requested value it stores that value again and applies it; otherwise it reloads settings and the stored desired state and applies them.

## Maintenance pauses and shutdown

`RunWithUpdatesPausedAsync` runs an action, such as a backup or restore, while the bot's webhook is paused, holding the bot's operation lock throughout:

- An `Applied`, enabled bot is marked `Pending` and paused. If the pause is not confirmed, it throws `BotUpdatesPauseException` and the action does not run. After the action (even if it failed or was cancelled), the coordinator re-applies the enabled state with retries using a non-cancellable token. If that still ends in `Error`, it sends an admin alert asking the operator to use Retry.
- An `Applied`, disabled bot runs the action without touching the webhook.
- A bot in `Unknown`, `Pending`, `Error` or `NotConfigured` is paused if it has usable settings and stays off afterwards; the operator brings it back with Retry. A bot without usable settings has no webhook to pause, so only the action runs.

Host shutdown does not pause webhooks: the dashboard's shutdown button (after recording the shutdown in the [Admin Action History](./admin-history.md)) and `PeriodicShutdownService` call `IHostApplicationLifetime.StopApplication`, and Telegram redelivers whatever the stopping process did not acknowledge once the host is back.

## Webhook inspection and pending updates

`GetWebhookInfoAsync` reads the bot's webhook registration and delivery health (URL, pending update count, last error) straight from Telegram; it takes no lock and changes nothing. `DropPendingUpdatesAsync` discards the updates Telegram has queued for the bot without changing whether it is enabled. It takes the bot's operation lock without waiting and throws `BotControlBusyException` if an enable, disable or maintenance pause holds it, so the webhook is never changed while a transition is being applied. The work is done by `BotService.DropPendingUpdates`: with a registered webhook it sets the same URL again with the bot's secret and `dropPendingUpdates`; without one it calls `DeleteWebhook` with `dropPendingUpdates`, so the bot stays without a webhook. The dashboard's webhook card uses both operations; see [Operator Dashboard and Administration](../workflows/operator-dashboard.md).

## Inbound update gate and routing

`UpdateService.CanProcessUpdates` delegates to the coordinator: a bot may process updates only when its status is `Applied` and `AppliedEnabled` is true. The shared `UpdateControllerBase` checks the webhook secret and then this gate before forwarding the update to `PaymentUpdateHandler`, which handles donation pre-checkout queries, successful donation payments and replies to a donation prompt itself and passes every other update to the bot's `IUpdateService.ProcessUpdate` (see [Telegram Star Payments](../integrations/telegram-stars-payments.md)); the gate is closed as soon as a state-changing command or maintenance pause begins. Secret validation, duplicate suppression, and failure responses are described in [Telegram Webhook Integration](../integrations/telegram-webhooks.md). Every delivery is also recorded in `UpdateMetrics`; `IUpdateService.Describe` tells the controller how to count an update (command with its key, callback query, or other) without doing I/O, and `UpdateService<TChatSettings>` reuses its own routing so a group command addressed to another bot counts as other and a command with no built-in flow or handler gets the `(unknown)` key.

The generic `UpdateService<TChatSettings>` base class owns routing:

- A bot command is handled when it starts the message and either the chat is private or the command is addressed to this bot's username (`/start@my_bot`, case-insensitive). `/start` sends the localized welcome, `/config` opens the config dialog described below, and other commands go to the registered `ICommandHandler` with that key when its `IsAvailable` is true.
- Callback data is split at the first `:` into a key and a parameter. The config dialog's own keys and the bot's config buttons are handled as described below. `language-set` stores the chat language only when the bot has a translation for it (compared ignoring case against `ILocalizationService.GetAvailableLanguages`); an unsupported language is logged as a warning, the callback is just acknowledged, and nothing is saved. Other keys go to the registered `ICallbackHandler`, which checks permissions itself. Callbacks without a message or with empty data are ignored.
- A message announcing that this bot joined a chat sends the welcome.
- The service message Telegram posts in a new supergroup upgraded from a group (`MigrateFromChatId`) moves the chat's data from the group's ID to the supergroup's ID through `IDatabaseService.MigrateChat`, then calls the overridable `OnChatMigrated(fromChatId, toChatId)` hook. The matching notice in the old group (`MigrateToChatId`) is not treated as a migration and falls through to `OnUpdate`, so the move runs once per upgrade.
- Anything else goes to the overridable `OnUpdate`. A command or callback key with no registered handler completes without action.

Chat texts come from `ILocalizationService.GetLocalizedString`, which looks the key up in the bot's file for the chat's language, then the shared `Languages/Shared` file for it, then the bot's and the shared default-language files, and returns an empty string only when none has the key. A chat whose stored language has no translation file therefore still gets default-language texts.

Before moving data the router logs both chat IDs. `MigrateChat` moves the chat settings and then the bot's own per-chat data (see [Persistence and Backups](./persistence-and-backups.md)). When the move fails, the router logs an error with both chat IDs, rethrows to the caller of `ProcessUpdate`, and skips `OnChatMigrated`. The default `OnChatMigrated` does nothing; a bot overrides it only for one-time side effects such as messaging the upgraded chat, which must target the new supergroup ID because the old group no longer accepts messages.

`TestBotUpdateService` only overrides `OnUpdate`: it saves animation (GIF) messages with the chat ID, sender user ID, and file ID, skipping messages without a sender user. When saving throws, it logs the failure and sends an error notification.

## Config dialog

`/config` replies with one message that is edited in place from then on. Its main screen has the built-in Language button, the bot's own config buttons in registration order, and Close on a row of its own. `MarkupService` puts two buttons on a row, except that a label longer than 15 user-perceived characters gets a row to itself so Telegram does not cut it on a phone. Language opens the list of the bot's languages, and choosing one saves it and confirms in that language with a Back button. Close deletes the message, or removes its keyboard when Telegram refuses to delete an old one.

A bot adds a button by registering a keyed `ICallbackHandler` that implements `IConfigButton` (`LabelKey`, `AdminOnly`, `IsAvailable`). For every press of its key, `UpdateService.ProcessUpdate` checks two things before calling the handler: a press while `IsAvailable` is false is only acknowledged, and an `AdminOnly` button pressed by someone who is not an administrator is refused with a localized alert and logged. Language, `language-set` and Close are always administrator-only; opening the dialog and returning to its main screen are not. Because the checks go by callback key, a button's own screens must use the same key with a parameter to be covered.

`IConfigToggle` is a config button for one on/off chat setting. The bot supplies only `IsOn` and `SetOn`; the platform draws a ✅ or ❌ marker before the label, saves the new state and redraws the main screen. The button carries the state it switches to (`<key>:1` or `<key>:0`) rather than "flip", so two presses of the same drawn button cannot undo each other; any other parameter is logged and changes nothing. Every available toggle's `IsOn` is read each time the main screen is drawn.

Handler keys must be unique within a bot and must not be a reserved one: `/start`, `/config`, `config`, `config-language`, `config-close` or `language-set`. The `UpdateService` constructor throws `InvalidOperationException` naming the bot and key otherwise.

TestBot's **Clear chat data** button (`ClearChatDataCallbackHandler`) is the reference: an administrator-only `IConfigButton` whose first press shows a confirmation (Yes, No, Back) and whose `yes` parameter clears the chat's data. How to write one is in [Adding a Bot Module](../workflows/adding-a-bot.md#config-buttons-and-toggles).

The administrator check is `TgUserAuthorizationHelper`, which allows private chats directly. In groups and supergroups, a message posted on behalf of the group itself (its `SenderChat` is the chat) comes from an anonymous administrator and passes without a lookup; this shortcut applies only when no separate callback sender is supplied, and a message sent as another chat (such as a linked channel) does not get it. Otherwise the helper queries Telegram's administrator list for the sender; for a callback that is the user who pressed the button. Telegram API, HTTP, or timeout failures during the lookup are logged and deny the action.

## Focused tests

`BotControlCoordinatorTests` and `BotControlCoordinatorInitializationTests` cover persistence-before-apply, startup seeding (disabled by default, `NotConfigured` and unreadable-store outcomes), per-bot concurrency, gating, dropping pending updates under the operation lock, failed writes and retries, maintenance pauses, and sanitized failures. `BotControlStartupServiceTests` cover waiting for application start and quiet cancellation. `UpdateServiceTests` and `TestBotUpdateServiceTests` cover command addressing, callback parsing, handler dispatch, the welcome flow, supergroup migration routing (data move before the hook, old-group notice ignored, failure logging and skipped hook), and GIF saving. `UpdateServiceTests` also checks that an unsupported language is not saved, and covers the config dialog, its availability and administrator checks, toggles, and duplicate or reserved handler keys; `MarkupServiceTests` cover the button layout and toggle markers. Authorization-helper tests cover private chats, anonymous group administrators, administrator lookup, callback-sender checks, and denials, and `ClearChatDataCallbackHandlerTests` the confirmation screen and clearing. `BotCommandMenuTests` cover the scopes per language, missing descriptions, and the Telegram limits, and `BotWebhookInitializerServiceTests` cover building the update service before the webhook is set, registering, deleting empty lists, and reporting a failed registration without failing enable. See [Testing Strategy](../testing/strategy.md) for the full map.
