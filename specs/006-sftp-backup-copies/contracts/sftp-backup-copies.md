# Contract: SFTP Backup Copies

These are the interfaces this feature adds or changes, as seen by callers. The shapes are a contract,
not code; final names may differ only in casing. A backup operation that fails throws a
`BackupException` whose `Reason` is the `BackupOperationFailure` that stopped it.

## Services (BotFarm.Core)

### IRemoteStorageStatusService

| Member | Contract |
|--------|----------|
| `Task<RemoteStorageView> GetView(CancellationToken)` | The store's `Setup` and the latest outcomes. Never contains a secret. |
| `Task CheckConnection(string userName, CancellationToken)` | Signs in to the SFTP server, creates the remote folder if it is missing, and confirms it is writable. Throws `BackupException` with the reason, `NotConfigured` when backup copies are not set up. Logged with the administrator. |

### IRemoteBackupStore

The off-server store for backup copies. Callers address copies by bot name and backup name only.
Every method throws `BackupException` with a `BackupOperationFailure`.

| Member | Contract |
|--------|----------|
| `Setup` | A `RemoteStorageSetup`: whether copies are set up (the SFTP host is set) and the target (`user@host:port/folder`). Never a secret. Core services use it for "set up" instead of reading provider settings. |
| `List(botName, cancellationToken)` | The bot's copies as `RemoteBackupCopy` (a `BackupInfo` with `Md5`, empty when the copy has no checksum file); empty when the bot has none yet. Never creates anything. |
| `Upload(botName, localPath, md5, cancellationToken)` | Stores the archive under its file name with `md5` as its checksum, replacing a same-name copy, so it appears complete in one step. Returns the stored `RemoteBackupCopy`, whose size the caller verifies. The caller computes `md5` with `ArchiveChecksum`. |
| `Download(botName, backupName, destinationPath, cancellationToken)` | Streams the copy to the destination file. `NotFound` when there is none. |
| `Delete(botName, backupName, cancellationToken)` | Deletes a copy the app created and its checksum. `NotFound` when there is none. |
| `CheckAccess(cancellationToken)` | Signs in, creates the remote folder if it is missing, and confirms it can be written, leaving no test file behind. |

**SFTP implementation, `SftpBackupStore`:** the only class that uses SSH.NET. It checks the host key
against `SftpOptions.HostKeyFingerprint` on every connection, uses the layout, upload order and
checksum files of research R3, and is the single place where SSH.NET errors are translated (R7):
- host key mismatch → `HostKeyMismatch`;
- a private key that cannot be read or decrypted → `PrivateKeyUnreadable`, before connecting;
- rejected sign-in or permission denied → `AccessRejected`;
- missing file or folder → `NotFound`;
- a failure `TransientErrors.IsTransient` recognizes, which includes SSH.NET connection, timeout and proxy errors → `Network`;
- a generic failure whose message contains "No space left on device" → `StorageFull`;
- anything else → `Unexpected`.

### IRemoteCopyStatusStore

| Member | Contract |
|--------|----------|
| `GetAsync` | The stored copy status, or `null` when there has been no outcome yet. |
| `RecordCopySuccessAsync(botName, backupName, at)` | Removes the archive's failure, removes the bot from the alerted bots, and sets the last success. |
| `RecordCopyFailureAsync(botName, backupName, reason, at)` | Replaces any earlier failure of the archive. |
| `RemoveFailuresAsync(botName, backupNames)` | Removes the named failures. |
| `TryAddAlertedBotAsync(botName)` | `true` when the bot was added; `false` when it was already listed. |

Every method throws `PersistenceException` when the store cannot be read or written, and every
update creates the record when it does not exist yet.

### IBackupCopyQueue

| Member | Contract |
|--------|----------|
| `void QueueArchive(string botName, string backupName)` | Requests that the archive be copied in the background. A repeated request while it is still waiting or uploading has no further effect; a request while backup copies are not set up is ignored. |
| `bool IsCopying(string botName, string backupName)` | Whether a copy has been requested and has not finished yet. |
| `event Action<string, string>? CopyFinished` | Raised with the bot and backup names after each copy attempt. |

### IBackupCatalog

| Member | Contract |
|--------|----------|
| `Task<BackupList> List(string botName, CancellationToken)` | The merged backups and `RemoteStatus` from the data model. When the SFTP server cannot be read, only the server's archives are listed and the status is `Unavailable`. |
| `Task<BackupDeleteResult> Delete(string botName, string backupName, BackupLocations locations, string userName)` | Deletes from each chosen place independently. Reports per place: `Deleted`, `NotFound`, `Failed` with a `BackupOperationFailure`, or `NotRequested`. Never causes a copy. |
| `Task<string> DownloadFromRemote(string botName, string backupName, string userName, CancellationToken)` | Ensures a verified local archive of the copy and returns its path. Throws `BackupException` with the reason. |

### IBackupService

| Member | Contract |
|--------|----------|
| `BackupDatabase` | Unchanged result. A successful backup also removes the bot's oldest archives beyond the server limit and, while backup copies are set up, starts copying the new archive in the background without waiting for it. |
| `Task RestoreFromRemote(string backupName, string botName, string userName)` | Downloads the copy with the same routine as `DownloadFromRemote`, then runs the existing restore, all under one per-backup lock. Records `BackupRestored` or `RestoreFailed` like `RestoreBackup`. |

### ILocalBackupHelperService

| Member | Contract |
|--------|----------|
| `CleanupBackups(string botName, int maxBackupsToKeep)` | Removes the bot's archives beyond the newest `maxBackupsToKeep` by archive date, and stale partial downloads, and returns the names of the archives it removed. |
| `GetBackupsList` | The bot's archives, newest first by archive date; partial downloads are not listed. |
| `FindArchivePath(botName, backupName)` | The full path of an existing archive, or `null`. No alert. |
| `PrepareDownloadPath(botName, backupName)` / `AddDownloadedArchive(botName, partialPath, backupName)` | Where a download is written, and moving a verified download into place. |
| `RemoveBackup(fileName, botName)` | Deletes one archive; throws `BackupException` with `NotFound` or `Unexpected`. Sends no alert. |

## Configuration

```jsonc
"Backups": {
  "KeepOnServer": 7,          // newest archives kept per bot on the server, 1–365
  "KeepRemote": 30            // newest copies kept per bot on the SFTP server, 1–365
},
"Sftp": {
  "Host": "",                 // required
  "Port": 22,
  "UserName": "",             // required
  "Password": "",             // secret; required unless PrivateKey or PrivateKeyPath is set
  "PrivateKey": "",           // secret; OpenSSH private key text; used first when set
  "PrivateKeyPath": "",       // OpenSSH private key file; used instead of the password when set
  "PrivateKeyPassphrase": "", // secret; for an encrypted key
  "HostKeyFingerprint": "",   // required; "SHA256:..." as printed by ssh-keygen -lf
  "RemoteFolder": "botfarm-backups"
}
```

The invalid-retention warning reads:
`Setting 'Backups:KeepOnServer' has invalid value '{value}'. Use a whole number from 1 to 365; using the default {default}.`

## Dashboard

- **Backup copies card (main dashboard):**
  - **Not set up:** says the server is not set up for backup copies because the SFTP host is missing, and
    to enter the SFTP connection in the backup settings.
  - **Set up:** shows the target, the last successful copy, and the last failure with its reason.
  - **Check connection:** shows success or the reason in a snackbar.
  - **Always:** both retention limits, read from `BackupRetentionOptions`.
- **Backup card (each bot):**
  - **"Stored in" values:** "Server · SFTP", "Server", "Copying…", "Copy failed: {reason}" or
    "SFTP only". **Copy now** appears when `CanCopyToRemote` is true.
  - **Actions:** Download, Delete and Restore on every row.
  - **When the SFTP server can't be read:** a note above the table.
- **Restore confirmation:** names the SFTP server for remote-only rows.
- **Delete dialog:** "From the server" and "From the SFTP server" for backups in both places, or a
  plain confirmation naming the only place. It reports any copy that remains.

## Logs and alerts

| Event | Level | Fields (never a password, key or passphrase) |
|-------|-------|-----------------------------------------------|
| Connection checked | Information / Warning | Target, administrator, reason on failure |
| Copy succeeded | Information | Bot, archive, size |
| Copy failed | Warning | Bot, archive, reason; exception passed to the logger |
| Sign-in rejected or host key mismatch | Error | Bot, reason |
| Retention removed a copy | Information | Bot, archive |
| Deleted from server / SFTP server | Information | Bot, archive, place, administrator |
| Downloaded / restored from the SFTP server | Information | Bot, archive, administrator |
| Invalid retention setting | Warning | Setting, value, default |

Telemetry: each verified copy records `BotEvent.BackupUploaded` (tag `event="backup_uploaded"`) on the
`botfarm.bot.events` counter for the bot. The Grafana dashboard marks it with a "Backup uploaded"
annotation.

Alerts to the bot's admin chat:
- **Copy failed:** names the bot, the archive and the reason text.
- **Sign-in rejected or host key mismatch:** sent once per bot, naming the reason and that the
  settings must be fixed. Until a copy for the bot succeeds, no other copy failure for it alerts.
