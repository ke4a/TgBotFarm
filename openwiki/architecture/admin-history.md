---
type: architecture
title: Admin Action History
description: Explains how administrator actions are recorded in the AdminHistory collection with a 90-day expiry, which component records what, how failures become reason codes, what is never stored, and how the History page filters, translates and exports entries as CSV.
tags: [architecture, history, audit, dashboard]
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
sources:
  - id: openwiki-source-f395cc6d47c2d6b729af13f5
    resource: repo://BotFarm.Core/Abstractions/IAdminHistory.cs
  - id: openwiki-source-d633a8e476380e2389cd6a01
    resource: repo://BotFarm.Core/Services/AdminHistoryFailure.cs
  - id: openwiki-source-b1194d5274d78cbcaf76cc82
    resource: repo://BotFarm.Core/Services/MongoAdminHistory.cs
  - id: openwiki-source-3f6b534a8cc4d61cb7d533a4
    resource: repo://BotFarm.Shared/Utilities/AdminHistoryExtensions.cs
  - id: openwiki-source-d7a307bf5764d5ffcff4415d
    resource: repo://BotFarm/Pages/Account/Login.cshtml.cs
  - id: openwiki-source-be0fcf384bd9b0ac0865677d
    resource: repo://BotFarm/Pages/AdminHistoryCsv.cs
  - id: openwiki-source-0e78ef6b98d18c9d1f8bff7e
    resource: repo://BotFarm/Pages/Dashboard.razor.cs
  - id: openwiki-source-6b36213728bb7355232b40d6
    resource: repo://BotFarm/Pages/HistoryDashboard.razor.cs
  - id: openwiki-source-cd0c76fca10dd801c7c05182
    resource: repo://BotFarm/wwwroot/js/site.js
  - id: openwiki-source-e21d877cacf11b90286b93e4
    resource: repo://tests/BotFarm.UnitTests/Localization/AdminHistoryTextTests.cs
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
---

# Admin Action History

BotFarm keeps a history of what administrators did: who, when, on which bot, what action on what target, and how it ended. `IAdminHistory` (in `BotFarm.Core`) is the only way in and out, and it can only add entries (`RecordAsync`) and read them (`FindAsync`). Nothing in the app edits or removes an entry.

## What an entry holds

`AdminHistoryEntry` stores codes, not texts, so every viewer sees the entry in their own language:

- `AtUtc`, set by the history when it stores the entry;
- `Administrator`, a dashboard user name, or the Telegram user's name together with `TelegramUserId` for an action taken in Telegram, or `null` when unknown;
- `BotName`, or `null` for an action that belongs to no bot (shown as "App");
- `Action`, a code from `AdminActions` such as `backup.restore`; the part before the dot is the action type used for filtering;
- `Target` (a chat ID, backup name, settings group or language) and `TargetName` (a known chat name);
- `Result`: `Done`, `Partial`, `Failed`, or `Requested` for work that finishes after the action returns (a shutdown, a queued backup copy);
- `Reason`, the code of a partial or failed result, and `Details`, ordered code and value pairs such as the names of changed settings, chat counts, Stars, or Telegram's error code.

The codes are stored, so renaming one orphans the entries that already carry it.

## Who records what

Services record actions they own, and dashboard components record the actions they start:

| Recorded by | Actions |
| --- | --- |
| `AppSettingsService` | saving and resetting backup, app and log settings |
| `BotControlCoordinator` | saving bot settings |
| `PaymentsService`, `RefundCallbackHandler` | saving payment settings; refunding a donation from the admin chat |
| `BotProfileService` | profile texts, photo and behavior settings |
| `BotEnabledControl`, `DashboardWebhook` | turning a bot on or off, retrying; dropping pending updates |
| `DashboardBackups` | creating, copying, downloading, restoring and deleting backups |
| `DashboardChats`, `SendMessageDialog` | deleting and cleaning up chats, broadcasts; a message to one chat |
| `LoginModel`, `SetupModel` | sign-in attempts; creating the admin account |
| `Dashboard` | shutting the app down, recorded before the stop begins so the entry is stored while the app still runs |

An action that never starts is not recorded: a cancelled confirmation, rejected values, a busy bot or backup, a not configured bot. Neither is a save that changes nothing. Scheduled work (nightly backups and their copies, retention, periodic restarts) and what chat administrators do in a bot's own dialogs are not administrator actions here.

Entries name what changed but never hold values: no secrets, setting values, profile texts or message texts. A secret appears only as replaced or cleared. A sign-in with an unknown user name is recorded without the entered text, because `LoginModel` looks the user up first and passes only the stored name.

## Failure reasons

`AdminHistoryFailure.From` turns an exception into a reason code. `BotControlBusyException`, `BotNotConfiguredException` and a `Busy` `BackupException` give `null`, meaning the action was refused before it started and is not recorded. Other backup failures keep the name of their `BackupOperationFailure`; a Telegram API error is `RefusedByTelegram`, a failed request `Unreachable`, a persistence, MongoDB or timeout error (also as the inner exception) `StoreUnavailable`, and anything else `Unexpected`. Request errors are matched before store errors because they can wrap a timeout. Components use the `RecordFailureAsync` extension in `BotFarm.Shared`, which applies this rule and adds Telegram's error code as a detail.

Actions over several items can end `Partial`: a broadcast or clean-up that reached only some chats, a backup deleted from only one of its two places, or a profile save where only some texts were accepted. Settings that were stored but could not be applied to Telegram are `Partial` with `NotApplied`.

## Storage

`MongoAdminHistory` is a singleton that writes to the `AdminHistory` collection of `BotFarmControl` (see [Persistence and Backups](./persistence-and-backups.md)), so restoring a bot's backup leaves the history alone. A TTL index on `AtUtc`, created before the first use in each process, removes entries after 90 days.

`RecordAsync` never throws. A write is given up after five seconds, because callers await it and the driver would wait much longer for an unreachable server; an entry that could not be stored is logged as an error with its action, bot, target and result. So an entry can be missing, but recording never breaks the action itself. `FindAsync` does throw: read failures become `PersistenceException`. It returns one page, newest first, with the total number of matches, and sorts by time and then `_id` so that entries with equal times are neither repeated nor skipped between pages.

## History page

`/dashboard/history` (the drawer's History link) lists the entries in a server-side paged table, 10 rows by default. It filters by bot (or "App"), by action type, and to problems only (`Partial` and `Failed`). The History button on a bot's page opens it with `?bot=<name>`; that bot is offered as a choice even when it is no longer installed. Changing a filter returns to the first page, and a load that was superseded by a newer one cannot change what the newer one shows. Times are in the viewer's time zone.

Texts are looked up by code under `History.<family>.<code>` in the host's admin translation set (see [Admin UI Localization](./admin-localization.md)). A code without a text, such as one stored by a later version, is shown as it is. Adding an action, reason, detail or setting therefore needs a text in every language; `AdminHistoryTextTests` fail when one is missing.

**Download CSV** saves every entry that matches the filters, not only the page shown. `AdminHistoryCsv` writes UTF-8 with a byte order mark, UTC times and untranslated codes, so the content is the same for every administrator. Only the separator differs: semicolons when the browser's locale writes decimals with a comma, commas otherwise or when the browser cannot tell. Text that a spreadsheet would run as a formula gets a leading apostrophe; plain numbers such as chat IDs do not.

## Extending it

To record a new action, add its code to `AdminActions` and to `AdminActions.All`, add the texts to the three host language files, and record the entry where the outcome is known. Put new administrator actions that fail by exception through `RecordFailureAsync` so refusals stay out of the history.

## Focused tests

`MongoAdminHistoryTests` in `BotFarm.Core.UnitTests` cover the time stamp, the five-second limit, and logging instead of throwing; the integration tests of the same name check order, stable paging, combined filters and the 90-day index against real MongoDB. `AdminHistoryFailureTests` cover the reason codes, `HistoryDashboardRenderTests` the page's filters, superseded and failed loads and download, and `AdminHistoryCsvTests` the file format and formula guard. The tests of each recording service and component check its own entries. See [Testing Strategy](../testing/strategy.md).

Related: [App Settings](./app-settings.md), [Bot Settings](./bot-settings.md), [Telegram Star Payments](../integrations/telegram-stars-payments.md), [Operator Dashboard and Administration](../workflows/operator-dashboard.md).
