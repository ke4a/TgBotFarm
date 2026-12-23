# Contract: Recording

## IAdminHistory (BotFarm.Core)

```csharp
public interface IAdminHistory
{
    // Stores the entry with the current time. Never throws; an entry that cannot be stored is logged
    // as an error.
    Task RecordAsync(AdminHistoryEntry entry);

    // The matching entries, newest first, and how many match in total. A null limit returns all.
    // Throws PersistenceException when the history cannot be read.
    Task<AdminHistoryPage> FindAsync(AdminHistoryFilter filter, int skip = 0, int? limit = null,
        CancellationToken cancellationToken = default);
}
```

**Caller rules**:
- Read the administrator's name before starting the action, because the page may be gone when it ends.
- Record after the action, whether or not the page is still open. A shutdown is recorded before.
- Record nothing for a cancelled confirmation, a rejected or outdated change, a save or reset that changes
  nothing, a cleanup that finds no unreachable chat, a broadcast or cleanup whose chat list cannot be
  loaded, or a refusal because the bot or backup is busy, the bot is not configured, or the saved settings
  have not been read yet.
- Closing the profile dialog cancels its requests to Telegram. Texts saved before that are recorded; a
  cancelled photo or behavior settings request is not, because its outcome is unknown.
- A sign-in or setup that stops with an error before it has an outcome is not recorded.

## Actions

| Code | Recorded by | Target | Details |
|------|-------------|--------|---------|
| `settings.save` | `AppSettingsService`, `PaymentsService`, `BotControlCoordinator` | `Bot`, `Payments`, `Backups`, `Sftp`, `App`, `Logging` | `changed`, `replaced`, `cleared` |
| `settings.reset` | `AppSettingsService` | `Backups`, `Sftp`, `App`, `Logging` | `changed`, `cleared` |
| `bot.enable`, `bot.disable`, `bot.retry` | `BotEnabledControl` | – | – |
| `bot.drop-updates` | `DashboardWebhook` | – | – |
| `message.broadcast` | `DashboardChats` | – | `sent`, `unreachable`, `failed` |
| `message.send` | `SendMessageDialog` | chat | – |
| `chat.delete` | `DashboardChats` | chat | – |
| `chat.cleanup` | `DashboardChats` | – | `deleted`, `found` |
| `profile.texts` | `BotProfileService` | language code; none for the default entry | `changed`, `not-changed` |
| `profile.photo-set`, `profile.photo-remove` | `BotProfileService` | – | – |
| `profile.settings` | `BotProfileService` | – | `changed` or `not-changed` |
| `backup.create`, `backup.copy` | `DashboardBackups` | backup name, when there is one | – |
| `backup.download`, `backup.restore` | `DashboardBackups` | backup name | `from: Sftp` for an "SFTP only" backup |
| `backup.delete` | `DashboardBackups` | backup name | `deleted-from`, `not-deleted-from`: `Server`, `Sftp` |
| `access.sign-in` | `LoginModel` | – | – |
| `access.setup` | `SetupModel` | – | – |
| `refund.donation` | `RefundCallbackHandler` | donor's Telegram user ID | `stars` |
| `app.shutdown` | `Dashboard` | – | – |

Settings that are saved per group give one entry per group: saving both sections of the Backup settings
dialog gives a `Backups` and an `Sftp` entry. In the same way, texts and behavior settings saved together in
the profile dialog give two entries.

A Telegram error code, when there is one, is added to the details as `telegram-error`.

## Results

| Outcome | Result | Reason |
|---------|--------|--------|
| Everything succeeded; a backup to delete was already gone | Done | – |
| Settings stored, but the bot could not be brought in line; on/off state stored, but not applied | Partial | `NotApplied` |
| The database could not be read or written, for any action except backups, sign-ins and the setup | Failed | `StoreUnavailable` |
| New token could not be verified because Telegram did not answer | Failed | `Unreachable` |
| Retry did not bring the bot in line | Failed | `NotApplied` |
| Broadcast or cleanup reached only some chats | Partial | `SomeChatsFailed` |
| Broadcast or cleanup reached no chat | Failed | `AllChatsFailed` |
| Some profile texts were saved | Partial | the first failed text's `BotProfileFailureKind` |
| No profile text was saved; photo or behavior settings not saved | Failed | its `BotProfileFailureKind` |
| Backup deleted from one of two places | Partial | the failed place's `BackupOperationFailure` |
| Backup action failed | Failed | its `BackupOperationFailure` |
| Telegram refused a message or refund | Failed | `RefusedByTelegram`, `AlreadyRefunded` |
| Telegram could not be reached for a message or dropping updates | Failed | `Unreachable` |
| Wrong password | Failed | `InvalidCredentials` |
| User name matches no account | Failed | `UnknownUser` |
| Account locked out | Failed | `LockedOut` |
| Any other error, except in a sign-in or the setup | Failed | `Unexpected` |
| Backup copy or shutdown | Requested | – |

## Log line

| Event | Level | Fields |
|-------|-------|--------|
| Entry could not be stored | Error (exception attached) | action, bot, target, result |

The existing log entries of all actions stay as they are.
