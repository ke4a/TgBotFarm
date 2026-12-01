# Data Model: SFTP Backup Copies

## CloudCopyStatus (MongoDB, `BotFarmControl.CloudCopyStatus`)

A single record of copy outcomes shared by all bots. When it does not exist yet, there have been no
copy outcomes. Field names are stored as the model's property names, like the other control
documents.

| Field | Type | Rules |
|-------|------|-------|
| `LastSuccessAt` | date (UTC), optional | Time of the latest verified copy. |
| `FailedCopies` | map of bot name → list of `{ BackupName, Reason, At }` | One entry per archive whose latest attempt failed. An entry is removed when the archive is copied, deleted from either place, or removed by the server's retention. |
| `AlertedBots` | list of string | Bots already alerted that the SFTP server rejected the sign-in or its host key; a bot is removed when a copy for it succeeds. |

`Reason` is a `BackupOperationFailure`, stored as a string. Raw server messages are never stored.

The latest failure is not stored separately: the latest attempt failed when the newest
`FailedCopies` entry is later than `LastSuccessAt`.

`MongoClassMaps` maps the model, which carries no storage attributes and no key.
`MongoCloudCopyStatusStore` owns the fixed key: every read and targeted update uses `_id`
`"copy-status"`, and the updates create the record when it does not exist yet.

## SftpOptions (configuration `Sftp`)

| Key | Rules |
|-----|-------|
| `Sftp:Host` | Required. |
| `Sftp:Port` | Optional; default 22. |
| `Sftp:UserName` | Required. |
| `Sftp:Password` | Secret. Required unless `PrivateKey` or `PrivateKeyPath` is set. |
| `Sftp:PrivateKey` | Secret. The text of an OpenSSH private key. Used instead of `PrivateKeyPath` and the password when set. |
| `Sftp:PrivateKeyPath` | Path to an OpenSSH private key file. Used instead of the password when set and `PrivateKey` is not. |
| `Sftp:PrivateKeyPassphrase` | Secret, optional; for an encrypted private key. |
| `Sftp:HostKeyFingerprint` | Required. The `SHA256:...` value `ssh-keygen -lf` prints. |
| `Sftp:RemoteFolder` | Optional; default `botfarm-backups`, relative to the SFTP user's home folder unless absolute. |

Backup copies are set up when every required setting is present. Secrets are kept out of tracked
files and logs.

## CloudStorageSetup

Returned by `ICloudBackupStore.Setup`, so core services never read provider settings.

| Field | Meaning |
|-------|---------|
| `IsConfigured` | Whether every required setting is present. |
| `Target` | When configured, `user@host:port/folder`. |
| `MissingSetting` | When not configured, the first required setting that is missing. |

## CloudStorageView

The status returned by `ICloudStorageStatusService.GetView`. It never contains a secret.

| Field | Meaning |
|-------|---------|
| `Availability` | `NotConfigured` or `Configured`. |
| `MissingSetting` | When not configured, the first required setting that is missing. |
| `Target` | When configured, `user@host:port/folder`. |
| `LastSuccessAt` | As stored. |
| `LastFailure` | The newest `FailedCopies` entry with its bot name, when it is later than `LastSuccessAt`; otherwise none. |

## Backup locations

### BackupEntry

A backup in a bot's backup list, built by `IBackupCatalog.List(botName)`. It extends `BackupInfo`
(`Name`, `Size`, `Date`), so those three fields are defined once.

| Field | Meaning |
|-------|---------|
| `Name` | Archive name, such as `20261128050000.zip`. |
| `Date` | Parsed from `Name` as server local time; otherwise the local file's last write time, or the remote file's modification time. |
| `Size` | Local size, or the copy's size for a remote-only backup. |
| `Location` | See below. |
| `FailureReason` | Set when `Location` is `CopyFailed`. |
| `CanCopyToCloud` | Whether a copy can be requested (see Operation rules); the dashboard shows **Copy now** when it is true. |

`Location` is one of:
- `ServerAndCloud`: a local archive and a copy with the same name, size and MD5.
- `ServerOnly`: a local archive with no copy, no recorded failure and no copy in progress.
- `Copying`: the archive is queued for copying or uploading now.
- `CopyFailed`: a local archive with a `FailedCopies` entry and no matching copy.
- `CloudOnly`: a copy with no local archive.

The list also carries `CloudStatus`: `NotConnected` (not set up; server archives only), `Available`
(remote copies included) or `Unavailable` (the SFTP server could not be read; server archives only,
with a note). Backups are sorted by `Date`, newest first.

### Remote files

| Item | Path | Notes |
|------|------|-------|
| Bot folder | `<RemoteFolder>/<BotName>` | Created by uploads. |
| Copy | `<RemoteFolder>/<BotName>/<archive>.zip` | Exists only once its checksum file exists. |
| Checksum file | `<RemoteFolder>/<BotName>/<archive>.zip.md5` | The archive's MD5 as lowercase hex. |
| Upload in progress | `<RemoteFolder>/<BotName>/<archive>.zip.partial` | Never listed. |

Retention and deletes remove only a copy and its checksum file. Other files are ignored.

## Retention settings (configuration `Backups`, read by `BackupRetention`)

| Key | Default | Allowed |
|-----|---------|---------|
| `Backups:KeepOnServer` | 7 | Whole number 1–365 |
| `Backups:KeepRemote` | 30 | Whole number 1–365 |

- **Missing or empty:** the default is used.
- **Anything else:** the default is used, with one startup warning.
- **Applying them:** server cleanup runs after each backup; remote cleanup runs after each copy.
  Both keep the newest backups by `Date`.

## BackupOperationFailure

One reason enum for every backup operation that can fail: copying, downloading, restoring from the
SFTP server, deleting, and checking the connection. `CloudStorageException`, stored copy failures,
`BackupEntry.FailureReason`, `BackupDeleteResult` and `ReasonError<BackupOperationFailure>` results all
use it.

| Value | Meaning |
|-------|---------|
| `Busy` | Another action is running on this backup. |
| `NotEnoughSpace` | The server lacks the free space for a download. |
| `Network` | The SFTP server could not be reached or failed temporarily, as decided by `TransientErrors`. |
| `StorageFull` | The SFTP server reported that its disk is full ("No space left on device"). |
| `AccessRejected` | The SFTP server rejected the sign-in or denied access to the remote folder. |
| `HostKeyMismatch` | The SFTP server's host key does not match the configured fingerprint. |
| `PrivateKeyUnreadable` | The configured private key could not be read or decrypted. |
| `ChecksumMismatch` | A transferred file's size or MD5 does not match. |
| `NotFound` | The archive or copy does not exist. |
| `Unexpected` | Anything else. |

Each value has one English text in core, `ToEnglishText()`, used by alerts and logs, and one
translation key, `BackupFailure.<Value>`, used by the backup list and the backup copies card.

## Operation rules

- **Per-backup lock:** `BackupOperationGate` holds one lock per `(botName, backupName)`. Copying,
  restoring from the SFTP server, downloading and deleting take it. A second operation on the same
  backup is rejected as `Busy`; the copy worker waits instead.
- **Downloads:** a download writes `<name>.partial` in the bot's local backups folder, verifies it,
  then renames it. Local `.partial` files are never listed, and server cleanup removes any not
  written to for an hour.
- **What gets copied:** a backup queues only the archive it created; any other archive is copied
  only through "Copy now". Requests while not set up are dropped. A queued archive whose local file
  is gone is skipped with no failure and no alert. Each copy then applies the remote retention.
- **When a copy can be requested (`CanCopyToCloud`):** for `ServerOnly` and `CopyFailed` backups
  while set up, except an archive older than the oldest copy when the bot already has `KeepInCloud`
  copies.
- **Alerts:** an ordinary copy failure alerts the bot's admin chat with the archive and reason.
  `AccessRejected`, `HostKeyMismatch` and `PrivateKeyUnreadable` alert the bot once, through `AlertedBots`; while the bot is
  listed, no copy failure for it alerts, until a copy for it succeeds.
- **Server retention:** `CleanupBackups` reports the archives it removed, and the backup service
  removes their stored copy failures.
