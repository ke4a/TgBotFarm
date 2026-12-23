---
type: architecture
title: Persistence and Backups
description: Describes BotFarm's MongoDB ownership, the shared control database, cached chat settings, and how per-bot backup archives are created, named, locked, restored, pruned, and reported as translated failure reasons.
tags: [architecture, mongodb, backups, persistence]
sources:
  - id: openwiki-source-7ad51b6d1b593870aa816553
    resource: repo://BotFarm.Core/Abstractions/IDatabaseService.cs
  - id: openwiki-source-c20f310ef0f21eb05cbaa2d6
    resource: repo://BotFarm.Core/Base/MongoDbDatabaseService.cs
  - id: openwiki-source-394d7358c7acb4665c742341
    resource: repo://BotFarm.Core/Exceptions/BackupException.cs
  - id: openwiki-source-4f8eb3642edddaf7956b6d05
    resource: repo://BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-525e7e6c7834eaad9be6d891
    resource: repo://BotFarm.Core/Models/BackupOperationFailure.cs
  - id: openwiki-source-7e0fbf7825e41e66fdf4eae2
    resource: repo://BotFarm.Core/Models/BotControlState.cs
  - id: openwiki-source-7d566a7bdfb7e136e4ec44fd
    resource: repo://BotFarm.Core/Models/BotRuntimeStatus.cs
  - id: openwiki-source-8ca2e1285d7e7a015b568dd0
    resource: repo://BotFarm.Core/Models/ChatSettingsMoveResult.cs
  - id: openwiki-source-659f4d3ce5056ce4d3bd3ad2
    resource: repo://BotFarm.Core/Services/AppSettingsDefaults.cs
  - id: openwiki-source-0a8f4aadcf7eb30e259c5a60
    resource: repo://BotFarm.Core/Services/AppSettingsOptions.cs
  - id: openwiki-source-6f8628abbe2cf45e78944c55
    resource: repo://BotFarm.Core/Services/BackupArchiveName.cs
  - id: openwiki-source-1de9c5ed9359728ff08de041
    resource: repo://BotFarm.Core/Services/BackupOperationGate.cs
  - id: openwiki-source-89c702c4dfa26fc3c0255d0e
    resource: repo://BotFarm.Core/Services/BackupRetentionOptions.cs
  - id: openwiki-source-a3807d7afe9ffbf489fc915f
    resource: repo://BotFarm.Core/Services/ControlDatabase.cs
  - id: openwiki-source-480fc983c32a8ad500166592
    resource: repo://BotFarm.Core/Services/LocalBackupHelperService.cs
  - id: openwiki-source-b1194d5274d78cbcaf76cc82
    resource: repo://BotFarm.Core/Services/MongoAdminHistory.cs
  - id: openwiki-source-08e9c64aea0c5b9e3fb5c15d
    resource: repo://BotFarm.Core/Services/MongoAppSettingsStore.cs
  - id: openwiki-source-a06f6c23ee056cc162bc8d5a
    resource: repo://BotFarm.Core/Services/MongoBotControlStateStore.cs
  - id: openwiki-source-fd8329a660d312e225645b1a
    resource: repo://BotFarm.Core/Services/MongoBotSettingsStore.cs
  - id: openwiki-source-c36511a0bb6e7ceb140fb521
    resource: repo://BotFarm.Core/Services/MongoChatSettingsRepository.cs
  - id: openwiki-source-101408b41a10ece979884d5e
    resource: repo://BotFarm.Core/Services/MongoClassMaps.cs
  - id: openwiki-source-fda3ca8d1dc7d40f51b3c1ea
    resource: repo://BotFarm.Core/Services/MongoDbBackupService.cs
  - id: openwiki-source-16699e6a6b50295e0f1eda49
    resource: repo://BotFarm.Core/Services/MongoPaymentSettingsStore.cs
  - id: openwiki-source-0386527100450905e264f41a
    resource: repo://BotFarm.Core/Services/MongoRemoteCopyStatusStore.cs
  - id: openwiki-source-8e39bd499a764fbfeb67c26b
    resource: repo://BotFarm.Core/Services/StatsCache.cs
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-3e5fb2992c261a428803ef0a
    resource: repo://BotFarm/HostedServices/ScheduledJobsOptions.cs
  - id: openwiki-source-7f1ffe359debc4d1ba6e1788
    resource: repo://TestBot/Models/GifData.cs
  - id: openwiki-source-4cf4590d989180df848e74b8
    resource: repo://TestBot/Services/TestBotDatabaseService.cs
  - id: openwiki-source-3a8c43e08d5c8e303fca443f
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoBotControlStateStoreTests.cs
  - id: openwiki-source-8e270948a1f32961a4a6e0c7
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoChatSettingsRepositoryTests.cs
  - id: openwiki-source-2dae7d6c8c6c0c7b1c6b4e43
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoDbBackupServiceTests.cs
  - id: openwiki-source-6626ab279e0a6fc49c2b3228
    resource: repo://tests/BotFarm.IntegrationTests/Backups/MongoDbBackupServiceTests.cs
  - id: openwiki-source-1aa36b0f627137c2408dc39b
    resource: repo://tests/TestBot.UnitTests/Services/TestBotDatabaseServiceTests.cs
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
---

# Persistence and Backups

## MongoDB ownership

`AddCoreServices` registers one shared `IMongoClient` from `ConnectionStrings:MongoDb`; resolving it throws when the setting is missing. Core models such as `BotSettings`, `BotControlState`, `PaymentSettings`, `ChatSettings`, `RemoteCopyStatus`, `AdminHistoryEntry` and the app settings documents carry no MongoDB attributes: `MongoClassMaps.Register()` maps them (keys, ignored extra fields, enum names) once, before anything is serialized, and `AddCoreServices` and each Mongo store call it. Database statistics are the storage-neutral `DatabaseStats` record (storage, index and total bytes). Each bot's database service derives from `MongoDbDatabaseService`, which receives that client, keyed `BotIdentity`, a logger and `HybridCache`. Its database is named after the lowercase bot name, and the handle is taken once in the constructor; there is no reconnect or disconnect step, and the shared client is never disposed by a bot. The service runs the collection operations used by backups itself and delegates chat settings to `MongoChatSettingsRepository`.

Database statistics failures are logged and return `null` without an alert. Every other collection operation (listing, reading, create, drop, populate, rename, index creation) lets the driver's exception propagate, so the caller decides how to report it; the backup service logs it and sends one alert per failed backup or restore. `GetIndexDefinitions` lists a collection's indexes without the automatic `_id_` index and strips the `v` and `ns` fields so the definitions can be recreated elsewhere; a collection that does not exist (MongoDB error code 26) yields an empty list, while other listing errors propagate. `CreateIndexes` recreates such definitions with one `createIndexes` command.

`IDatabaseService` is the common bot-persistence contract for chat IDs/counts, language settings and database statistics. `IMongoDbDatabaseService` adds collection and index-definition operations used by backups. The chat count may be approximate: the Mongo implementation uses MongoDB's estimated document count of `ChatSettings`.

The web host configures MongoDB-backed ASP.NET Identity separately, in the `BotFarmIdentity` database. See [System Overview](./system-overview.md) for service composition.

## Bot data layout: TestBot GIFs

TestBot keeps every GIF record in a single `GifData` collection. The document `_id` is a compound `GifDataKey` of `ChatId` and `UserId`, serialized in that order, so each chat and user has at most one record. Uniqueness lives in `_id`, which is always unique and indexed, so it holds in every collection the bot or a restore creates without needing a secondary unique index.

`SaveGifData` replaces the record for a chat and user with an upsert. If a concurrent save makes the upsert's insert fail with a duplicate key, the replace is retried once; the last write wins. Chat-wide reads and deletes, such as `ClearChatData`, use an `_id` range from `{ChatId, UserId: MinKey}` to `{ChatId, UserId: MaxKey}`. That range covers exactly one chat only because `ChatId` is serialized first, and it is served by the `_id` index.

## Chat migration

When Telegram upgrades a group to a supergroup, the update router calls `IDatabaseService.MigrateChat(fromChatId, toChatId)` (see [Bot Runtime Lifecycle](./bot-runtime.md)). The contract is that data already stored under the new chat ID wins conflicts and that the call is safe to repeat for the same pair, since Telegram announces the upgrade in both chats.

`MongoDbDatabaseService.MigrateChat` does nothing when both IDs are equal. Otherwise it moves the chat settings first, then calls the virtual `MigrateBotChatData` for the bot's own per-chat data; the default does nothing. A failure in `MigrateBotChatData` propagates and leaves the moved settings in place. An override must touch only the bot's database, keep data under the target chat on conflict, and reach the same end state when completing a partial run.

`MongoChatSettingsRepository.MoveChatSettings` handles the settings document as raw BSON, so fields of derived settings types survive. It inserts a copy under the target ID before deleting the source, so an interrupted move finishes on the next call. A duplicate-key insert means the target already had settings, which are kept; the source is removed either way. The result is `NotFound`, `Moved`, or `KeptExisting`, and the cache entries for both chats and the chat-ID list are invalidated in every case.

TestBot's `MigrateBotChatData` reads the source chat's GIF records, upserts each under the target chat with `$setOnInsert` in an unordered bulk write, so a record already stored for the same user under the target wins, and then deletes the source records. A rerun repeats only no-op upserts and the delete.

## Chat deletion

`IDatabaseService.DeleteChat(chatId)` removes everything a bot holds for a chat, including its settings, so the chat is no longer listed; it is safe to repeat. The dashboard calls it to delete one chat or to clean up chats the bot can no longer reach (see [Operator Dashboard and Administration](../workflows/operator-dashboard.md)).

`MongoDbDatabaseService.DeleteChat` first calls the virtual `DeleteBotChatData` for the bot's own per-chat data (the default does nothing), then `MongoChatSettingsRepository.DeleteChatSettings`, which deletes the settings document by `_id`, removes the chat's cache entry and the cached chat-ID list, and reports whether a document existed. If `DeleteBotChatData` fails, the exception propagates and the settings are kept, so the chat stays listed and the deletion can be retried. An override must touch only the bot's database and be safe to repeat, including for a chat with no data. TestBot's override deletes the chat's GIF records with `ClearChatData`.

## Durable bot-control state

Platform control data has its own database, `BotFarmControl`, with these collections:

| Collection | Store | Contents |
| --- | --- | --- |
| `BotControlStates` | `MongoBotControlStateStore` | each bot's desired on/off state |
| `BotSettings` | `MongoBotSettingsStore` | each bot's encrypted token and webhook secret, admin chat, emoji, Telegram bot ID ([Bot Settings](./bot-settings.md)) |
| `BotPaymentSettings` | `MongoPaymentSettingsStore` | each bot's donation, payment support and terms settings ([Telegram Star Payments](../integrations/telegram-stars-payments.md)) |
| `AppSettings` | `MongoAppSettingsStore` | one document per app settings group, with protected SFTP secrets ([App Settings](./app-settings.md)) |
| `CloudCopyStatus` | `MongoRemoteCopyStatusStore` | remote copy failures of backups ([SFTP Backup Copies](../integrations/sftp-backup-copies.md)) |
| `AdminHistory` | `MongoAdminHistory` | administrator actions, removed by a TTL index after 90 days ([Admin Action History](./admin-history.md)) |

One `ControlDatabase` singleton holds its handle for every control store; the handle is resolved on first use, and a failed resolution is not cached, so the host starts without a working MongoDB and a later operation retries. Driver errors from the control stores are rethrown as `PersistenceException` (or `DuplicateKeyException` for a unique-index rejection).

`MongoBotControlStateStore` keeps one record per bot name with the desired enabled flag and the update time; process-local applied status is not stored. A requested state is written with an upserting replace of the whole record, so repeating a write is harmless.

The control models are mapped with `SetIgnoreExtraElements`, so documents written by older versions (for example a `BotControlState` that still has a removed `Revision` or command ID field) still deserialize.

The bot tokens, webhook secrets and SFTP secrets can only be read with the host's Data Protection key ring, so a copy of `BotFarmControl` restored on another host without the `dpkeys` folder leaves them unreadable until they are entered again.

Per-bot backup archives do not include this control database: backup and restore resolve only the selected bot's `IMongoDbDatabaseService` through `IBotRegistry`. Preserve `BotFarmControl` (and the key ring) separately if lifecycle intent, bot, payment and app settings, or the administrator history must survive MongoDB replacement. See [Bot Runtime Lifecycle](./bot-runtime.md) for how desired state is applied.

## Chat settings and cache

`MongoChatSettingsRepository` stores `ChatSettings` documents in the `ChatSettings` collection keyed by `ChatId`, and uses `HybridCache` for individual settings and for the list of known chat IDs. Cache keys include the bot name, so the same chat ID in two bots never shares an entry. Reads populate the cache; saves and updates use upserts and refresh the cached values; deletes remove the cached entry. Enumerating all chat settings also seeds each yielded entry in the per-chat cache. Every cache entry is tagged with the bot name, which lets a restore drop all of a bot's cached settings at once.

`GetChatCountsByLanguage` groups the `ChatSettings` collection by `Language` on the server and returns `ChatLanguageCount` records, most-used language first and then by language code. A missing, non-string or blank language is counted under a `null` language ("not set"). The result is cached for five minutes (`StatsCache.Duration`) under a bot-scoped key tagged with the bot name; settings writes do not invalidate it, and `refresh: true` drops the cached entry and reads again. `MongoDbDatabaseService.GetDatabaseStats` uses the same five-minute cache and `refresh` switch, but a `null` result from a failed read is removed from the cache so the next call retries. The dashboard's Stats card shows both values (see [Operator Dashboard and Administration](../workflows/operator-dashboard.md)).

When a chat has no language or a blank one, `GetChatLanguage` writes the default language and returns it. Updating settings always drops the cached chat-ID list instead of loading it to check whether the chat is new, so the list is reloaded only when next needed. The chat count uses MongoDB's estimated count and never loads the ID list.

`IDatabaseService.GetChatSettingValues(chatId)` returns what a bot stores for one chat as `ChatSettingValue` name and text pairs, for display in the dashboard's chat info dialog (see [Operator Dashboard and Administration](../workflows/operator-dashboard.md)). `MongoChatSettingsRepository` reads the chat's document as raw BSON, so fields of a bot's derived settings type are included, and returns them in stored order, leaving out fields whose name starts with an underscore (such as `_id` and the `_t` type discriminator). It returns `null` when the chat has no settings document and never creates one, and it neither reads nor writes the settings cache, so every call reads the database. Values are formatted with the invariant culture: strings as they are, booleans as `true` or `false`, numbers as plain digits, dates as UTC `yyyy-MM-dd HH:mm:ss'Z'`, a null or undefined value as no text (`null`), and arrays and nested documents as relaxed extended JSON.

## Backup creation and retention

`MongoDbBackupService.BackupDatabase` first checks that the bot is registered, failing with `NoDatabase` otherwise. It then runs the archive work inside `IBotControlService.RunWithUpdatesPausedAsync`, so an enabled bot's webhook is paused for the duration and its desired state is re-applied afterwards. If the pause cannot be confirmed, no archive is created; the service alerts and fails with `UpdatesNotPaused`.

Inside the pause, it writes one `<collection>.bson` ZIP entry per collection, followed by an `indexes/<collection>.bson` entry holding that collection's index definitions. The index entry is written even when the collection has no secondary indexes, so a restore can tell an empty list from an archive that predates index saving. Each document is serialized to a seekable in-memory buffer before being appended, because BSON serialization backpatches the document length. Any failure is logged with its exception and sent as one alert, the partial archive is deleted, and the call fails with `BackupFailed`. Cancellation also deletes the partial archive but rethrows without an alert.

After a successful archive, `LocalBackupHelperService.CleanupBackups` keeps the newest `BackupRetentionOptions.KeepOnServer` archives (read from `IOptionsMonitor`, so a change applies to the next backup) and also deletes stale partial downloads (`.partial` files not written for an hour). It skips any archive whose `BackupOperationGate` lock is held, so a backup being restored, copied or downloaded is kept until a later cleanup. A cleanup failure is logged and alerted, but the backup still succeeds. The copy failures stored for the removed archives are then deleted (a failure here is only logged), and the new archive, and only that one, is queued for copying to the SFTP server; see [SFTP Backup Copies](../integrations/sftp-backup-copies.md). The call returns the archive's file name.

Retention and the nightly schedule are app settings edited on the dashboard, not configuration (see [App Settings](./app-settings.md)): `KeepOnServer` (default 7) and `KeepRemote` (default 30) are whole numbers from 1 to 365, validated when saved, and `BackupRetentionOptionsSetup` fills `BackupRetentionOptions` from the saved `Backups` group with the defaults for unsaved values. The nightly backup runs at the saved time of day in the saved IANA time zone (default `05:00` UTC) and can be turned off; `BackupSchedule` parses the `HH:mm` time and looks up the zone.

### Archive names and locks

`BackupArchiveName` owns the naming rules. A new archive is named after the server's local time as `yyyyMMddHHmmss.zip`; only the lower-case `.zip` extension counts, and a file being transferred carries an extra `.partial` extension and is never listed. Archives sort newest first by the time in the name; names without a time count as older than every dated name. Retention on the server and on the SFTP server both pick the expired names with `SelectExpired`, so the two places agree on which backups are oldest. `IsPlainName` rejects names with a folder part, which is how every lookup by name guards against path traversal.

Archives live under the data folder's `backups/<bot-name>/` directory (see `IAppDataPaths`). The local helper lists archive metadata newest-first, taking each date from the archive name or, when the name has none, from the file's last write time; resolves a named archive path; deletes archives; and prepares and finalizes downloaded archives. A missing folder yields an empty list. Its failures are logged and thrown as `BackupException`; it sends no alerts itself.

`BackupOperationGate` is an in-process lock per backup, identified by bot name and archive name (`BackupKey`, compared exactly). Copying waits for it; restoring, downloading and deleting take it only when it is free and otherwise fail with `Busy`; server and remote retention skip a held backup until their next run. Entries exist only while held or awaited, and disposing a hold releases it once. `ArchiveChecksum` computes an archive's MD5, cached by full path, size and last write time.

### Failure reasons

Backup operations report failure by throwing `BackupException`, whose `Reason` is a `BackupOperationFailure` value (for example `Busy`, `NotEnoughSpace`, `Network`, `StorageFull`, `AccessRejected`, `HostKeyMismatch`, `ChecksumMismatch`, `NotFound`, `UpdatesNotPaused`, `BackupFailed`, `RestoreFailed`, `NotConfigured`, `Unexpected`). The exception message is the reason's fixed English text from `ToEnglishText()`, and the underlying error is kept only as the inner exception, so exception details never reach the dashboard. Alerts and logs use the English text; the dashboard shows a translated text for the reason (see [Operator Dashboard and Administration](../workflows/operator-dashboard.md)).

Each finished backup is counted in `BotEventMetrics` as `BackupCreated` or `BackupFailed` (a cancelled backup is not counted), and each restore, including a restore from the SFTP server whose download failed, as `BackupRestored` or `RestoreFailed`; see [Metrics and Observability](../operations/observability.md).

## Restore lifecycle and limits

`RestoreBackup` first takes the backup's gate lock without waiting (failing with `Busy` while another action holds it) and holds it for the whole restore. It then resolves the archive path, failing with `NotFound` before pausing anything when the archive is missing, and runs inside `RunWithUpdatesPausedAsync`. If the pause fails, restore fails with `UpdatesNotPaused` without reading the archive. `RestoreFromRemote` holds the same lock once across downloading the SFTP copy and restoring it, and restores nothing when the download fails; see [SFTP Backup Copies](../integrations/sftp-backup-copies.md).

Each ZIP entry is extracted to the data folder's temporary directory and read in batches of up to 500 BSON documents into a uniquely named `_restore_<guid>` staging collection. The staging collection is then renamed over the destination with `DropTarget` enabled; an empty entry creates an empty staging collection and still replaces the destination. Entries under `indexes/` are not restored as collections; they are read together with their collection. Before the rename, the archived index definitions are created on the staging collection; an archive without an index entry for the collection (made before indexes were saved) reuses the destination's current indexes instead. If staging, index creation, or rename fails, the destination is left untouched, and the staging collection and extracted file are cleaned up.

Restore replaces collections one by one and is not an archive-wide transaction: a failure partway through can leave earlier collections restored and later ones unchanged. Any exception is logged and sent as exactly one alert, and the call fails with `RestoreFailed`. Whether the restore succeeded or not, the service then removes every `HybridCache` entry tagged with the bot name, so cached chat settings and cached dashboard statistics never outlive data they no longer match, even after a partial restore. Because the coordinator owns the pause, the bot's desired state is re-applied after the restore whether it succeeded or not; if re-enabling fails, the bot goes to `Error` and admins are alerted.

## Focused tests

`MongoChatSettingsRepositoryTests` cover the settings cache (including updates that drop the chat-ID list without loading it and an estimated chat count), settings moves (a missing source, copy-then-delete, a kept existing target, and keeping the source when the insert fails for another reason), settings deletion with cache removal, and reading a chat's stored fields as text (stored order, internal fields left out, `null` without writes for an unknown chat). `MongoDbDatabaseServiceTests` cover database statistics caching until a refresh, `MigrateChat` ordering, equal IDs, failure propagation with settings left moved, the no-op default hook, and logging, plus `DeleteChat` ordering (bot data before settings) and keeping settings when the bot hook fails. `TestBotDatabaseServiceTests` cover compound-key lookups, the upsert and its single duplicate-key retry, chat-range deletes that never drop a collection, GIF migration (existing target records kept, no records, bulk-write failure leaving the source), and deleting a chat's GIF records. `GifDataSerializationTests` cover the `ChatId`-first key order and reading restored documents. `MongoDbDatabaseServiceTests` also cover the single database handle and stats mapping and failure; index-definition reads and creation are exercised by the backup tests and the integration restore test. `MongoClassMapsTests` check that each control model still reads documents with unknown fields. `MongoDbBackupServiceTests` cover unknown bots, refusal when pausing fails, one alert per failed backup or restore, cancellation and partial-archive cleanup, queueing only the new archive after cleanup and removing the pruned archives' copy failures, writing each collection's index definitions, creating archived indexes before the rename and keeping current indexes for older archives, 500-document batching, empty-collection replacement, target preservation when staging, index creation, or rename fails, clearing the bot's cache after a restore, `Busy` while the backup's lock is held, and restoring from the SFTP server inside one hold. `LocalBackupHelperServiceTests` cover name-based retention, skipping held archives, stale partial files, listing order and dates, plain-name checks and downloaded-archive handling; `BackupArchiveNameTests`, `BackupOperationGateTests` and `ArchiveChecksumTests` cover the naming rules, the lock and the checksum cache; retention and schedule settings are covered with the app settings tests. The integration tests in `tests/BotFarm.IntegrationTests/Persistence` exercise chat settings storage (including counts by language and reading stored fields the base settings type does not know), the bot-control state store, and the bot settings store and its encryption against a real MongoDB container, and `tests/BotFarm.IntegrationTests/Backups/MongoDbBackupServiceTests` runs a real backup and restore, checking documents, indexes and chat settings come back and that bot settings are neither changed nor archived and history entries survive a restore (see [Testing Strategy](../testing/strategy.md)). Operator actions are described in [Operator Dashboard](../workflows/operator-dashboard.md); scheduled backups are in [Configuration and Operations](../operations/deployment.md).
