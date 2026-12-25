---
type: integration
title: SFTP Backup Copies
description: How BotFarm copies each new backup archive to an SFTP server, verifies and prunes the copies, alerts on failures, merges server and remote backups into one list, restores or downloads SFTP-only backups, deletes from chosen places, and keeps SFTP secrets out of logs and views.
tags: [integration, backups, sftp, ssh]
sources:
  - id: openwiki-source-f72f09a03a8e532dfd32102b
    resource: repo://BotFarm.Core/Abstractions/IBackupCatalog.cs
  - id: openwiki-source-27bd50c83e322d9d12df26ed
    resource: repo://BotFarm.Core/Abstractions/IRemoteCopyStatusStore.cs
  - id: openwiki-source-af0f35b3ce4f52d8a4d0417a
    resource: repo://BotFarm.Core/Helpers/TransientErrors.cs
  - id: openwiki-source-c071952f91fc4626427ff492
    resource: repo://BotFarm.Core/Models/BackupEntry.cs
  - id: openwiki-source-0a8f4aadcf7eb30e259c5a60
    resource: repo://BotFarm.Core/Services/AppSettingsOptions.cs
  - id: openwiki-source-6dd9c9a108c849f6b84c20de
    resource: repo://BotFarm.Core/Services/BackupCatalog.cs
  - id: openwiki-source-98c56e8428edd42144345e40
    resource: repo://BotFarm.Core/Services/BackupCopyWorker.cs
  - id: openwiki-source-fda3ca8d1dc7d40f51b3c1ea
    resource: repo://BotFarm.Core/Services/MongoDbBackupService.cs
  - id: openwiki-source-0386527100450905e264f41a
    resource: repo://BotFarm.Core/Services/MongoRemoteCopyStatusStore.cs
  - id: openwiki-source-d06d28e77d2305d094218d33
    resource: repo://BotFarm.Core/Services/RemoteArchiveDownloader.cs
  - id: openwiki-source-940a9b77a382036e298a2529
    resource: repo://BotFarm.Core/Services/RemoteStorageStatusService.cs
  - id: openwiki-source-702a8c0baf0b570af26bd4d8
    resource: repo://BotFarm.Core/Services/SftpBackupStore.cs
  - id: openwiki-source-5498b0559deea5ac091751e1
    resource: repo://BotFarm.Core/Services/SftpOptions.cs
  - id: openwiki-source-e438b6ea641cd5119b384c2e
    resource: repo://tests/BotFarm.IntegrationTests/Host/SftpSecretExposureTests.cs
  - id: openwiki-source-f8f5ea69d25f98cb267dcc59
    resource: repo://tests/BotFarm.IntegrationTests/Host/SftpStartupTests.cs
generated: { by: "claude-code", at: "2026-12-25T10:08:50.044Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# SFTP Backup Copies

Backups are created on the server (see [Persistence and Backups](../architecture/persistence-and-backups.md)). When an SFTP server is set up on the dashboard, every new archive is also copied there automatically, so a copy survives if the server or its disk is lost. The code calls this off-server place "remote storage" whatever provider sits behind it; `IRemoteBackupStore` is the provider contract and `SftpBackupStore` the only implementation. Without an SFTP host, backups stay on the server and nothing about copies is attempted or alerted.

## Configuration

The SFTP connection is an app settings group edited in the **Backup settings** dialog, opened from the pencil on the main dashboard's Backup copies card; it is not read from configuration, so `Sftp:*` keys or `SFTP_*` variables have no effect (see [App Settings](../architecture/app-settings.md)). `SftpOptionsSetup` fills `SftpOptions` from the saved settings, and `IOptionsMonitor` hands every operation the current values, so a change applies to the next connection without a restart:

| Setting | Meaning |
| --- | --- |
| `Host` | Turns copies on: `IsConfigured` is true exactly when a host is saved. |
| `UserName`, `HostKeyFingerprint` | Required once a host is set. The fingerprint is the `SHA256:...` value `ssh-keygen -lf` prints; only a server whose host key matches is trusted. |
| `Password` or `PrivateKey` | One is required once a host is set. The private key text (an OpenSSH key, line breaks included) wins over the password; `PrivateKeyPassphrase` decrypts an encrypted key. The validator checks on save that the key can be read. |
| `Port` | Default 22. |
| `RemoteFolder` | Default `botfarm-backups`; relative to the SFTP user's home folder unless absolute; trimmed and stored without a trailing slash. |

The password, key text and passphrase are stored only in protected form with the host's key ring and never shown, logged or sent to the browser. `Target` (`user@host:port/folder`) is the only description of the server that is logged; the Backup copies card does not show it. Moving to another server or folder leaves the copies on the previous one there.

How many copies are kept per bot is `KeepRemote` (default 30, 1 to 365), saved with the backup schedule in the same dialog and read through `IOptionsMonitor<BackupRetentionOptions>`.

## The SFTP store

`SftpBackupStore` opens a new SSH connection for every operation, with the settings current at that moment, and closes it afterwards. During the handshake it compares the server's SHA256 host key fingerprint with the configured one and refuses any other key before anything is sent. A private key that cannot be read or decrypted fails before connecting with `PrivateKeyUnreadable`, keeping only the reader's exception type because its messages can quote key text.

Copies are kept as `<RemoteFolder>/<BotName>/<archive>.zip`, each with `<archive>.zip.md5` holding the archive's MD5 as lowercase hex. An upload is written to `<archive>.zip.partial`; if its size differs from the local archive's, it is deleted and the upload fails with `ChecksumMismatch`. Otherwise the checksum file is written and the partial file is renamed over the copy with OpenSSH's `posix-rename` (or delete-then-rename when the server lacks it). A copy therefore appears under its final name, complete and with its checksum, in one step, so an interrupted upload never looks like a copy.

Listing reads the `.zip` files of the bot's folder together with their checksum files; a copy without a checksum file lists with an empty MD5, and partial and foreign files are ignored. A missing bot folder lists as empty: only uploads and the access check create folders. Deleting removes a copy and its checksum file only, so files the farm did not create are never touched. `CheckAccess` signs in, creates the remote folder if it is missing, and confirms it can write there without leaving a test file.

The store is the one place where SSH.NET errors become `BackupException` reasons: a rejected host key gives `HostKeyMismatch`; a rejected sign-in or denied permission `AccessRejected`; a missing file or folder `NotFound`; an error `TransientErrors.IsTransient` recognizes (SSH connection and timeout errors, and SFTP failures reporting no or a lost connection) `Network`; a message containing "No space left on device" `StorageFull`; anything else `Unexpected`. Cancellation is never translated.

## Copying archives

After each successful backup, `MongoDbBackupService` queues the new archive, and only that one, on `IBackupCopyQueue`. The queue is `BackupCopyWorker`, a hosted background service that copies archives one at a time in queue order. Queuing an archive that is already waiting or uploading is collapsed into the pending request. The dashboard's **Copy now** queues an archive the same way. For each request the worker:

1. drops it while copies are not set up;
2. takes the backup's `BackupOperationGate` lock, waiting for any restore, download or delete on it to finish;
3. skips an archive whose local file is gone, recording nothing;
4. treats a remote copy with the same name, size and MD5 (computed through the cached `ArchiveChecksum`) as already copied, and otherwise uploads the archive with its MD5, replacing a same-name copy;
5. records a verified copy with `RecordCopySuccessAsync`, counts an actual upload as the `BackupUploaded` event, and then deletes the bot's copies beyond `KeepRemote`, chosen by the same newest-first name order as server retention, skipping any copy whose lock is held;
6. on failure, records the archive's failure with its reason and alerts.

Alerting is per bot. `AccessRejected`, `HostKeyMismatch` and `PrivateKeyUnreadable` mean the settings must be fixed, so the bot's admin chat is told that once, when `TryAddAlertedBotAsync` adds the bot to the alerted list, until a copy for that bot succeeds again. Other failures alert with the archive name and the reason's English text, unless the bot is already on the alerted list (a server that has just rejected a sign-in may refuse new connections, so later failures are the same problem). If the status store cannot be read or written, the alert is sent anyway. A failed archive is not retried on its own; it stays "Copy failed" until it is queued again. Stopping the host cancels a running upload without recording it as copied or failed. `CopyFinished` is raised after each request, which lets open dashboards refresh.

### Stored copy status

`MongoRemoteCopyStatusStore` keeps one farm-wide `RemoteCopyStatus` document in the `BotFarmControl` database's `CloudCopyStatus` collection (the name is part of the stored data and keeps its older wording), with the fixed key `copy-status`. It holds the last success time, the failed copies (bot, archive, reason, time) and the bots already alerted. Every change is a targeted atomic update with upsert, so concurrent writers never overwrite each other and the first outcome creates the document. A success removes the archive's failure and the bot from the alerted list; server retention removes the failures of archives it deletes; deleting a backup removes its failure.

## One backup list across both places

`BackupCatalog` (`IBackupCatalog`) gives the dashboard a bot's backups from both places, merged by name and sorted newest first. A server archive and a remote copy are the same backup when name, size and MD5 match. Each `BackupEntry` has a `BackupLocation`:

- `ServerAndRemote` — a local archive with a matching copy;
- `ServerOnly` — no copy, no recorded failure, no copy in progress;
- `Copying` — queued or uploading;
- `CopyFailed` — the latest attempt failed (with `FailureReason`) and there is no matching copy;
- `RemoteOnly` — a copy with no local archive (shown as "SFTP only"); its size and date are the copy's.

`CanCopyToRemote` is true for `ServerOnly` and `CopyFailed` entries while copies are set up, except for a backup older than the bot's oldest copy when the bot already has `KeepRemote` copies, because retention would delete the new copy at once.

If the server's archives cannot be read, the list fails and remote storage is not read. Remote storage is read only while copies are set up, and never creates anything there. The remote listing is cached for five minutes per bot and target in `HybridCache`; every upload or delete through the store drops that bot's entry, and the dashboard's refresh asks for a fresh read. A remote read that fails or takes more than 10 seconds makes the list's `RemoteStatus` `Unavailable`: the server's archives are still listed, with their stored failures and running copies, and copies can still be requested. Without an SFTP host the status is `NotConnected`.

## Restoring and downloading SFTP-only backups

`RemoteArchiveDownloader` turns a remote copy into a verified local archive; the caller holds the backup's lock for the whole call. A copy without a stored checksum cannot be verified and fails with `ChecksumMismatch` before any transfer. When the server already has an archive with the copy's name, size and MD5, it is used as is. Otherwise the download needs free disk space for the copy's size plus 10% (`NotEnoughSpace` otherwise), is written to a `.partial` file in the bot's backup folder, is compared with the copy's size and MD5, and only then is renamed into place; the partial file is deleted on any failure or cancellation, and server cleanup removes partial files left untouched for an hour.

`MongoDbBackupService.RestoreFromRemote` holds the backup's lock once across the download and the restore, restores nothing when the download fails, and counts the outcome as `BackupRestored` or `RestoreFailed`. The downloaded archive stays on the server as a local backup subject to server retention, so the entry then shows as stored in both places. `BackupCatalog.DownloadFromRemote` does the same download under the lock for the dashboard's **Download** action. Both fail with `Busy` while another action holds the backup.

## Deleting from chosen places

`BackupCatalog.Delete` takes `BackupLocations` flags (`Server`, `Remote`). It takes the backup's lock without waiting; while another action holds it, each requested place fails with `Busy`. Otherwise it deletes from each requested place independently, so a failed remote delete still lets the server archive go, and returns `Deleted`, `NotFound`, `Failed` (with a reason) or `NotRequested` per place. When the backup is gone from either place, its stored copy failure is removed. Deleting only the remote copy never queues the backup for copying again. The dashboard dialog that drives this is described in [Operator Dashboard and Administration](../workflows/operator-dashboard.md).

## Status and connection check

`RemoteStorageStatusService` combines the store's `Setup` (set up or not, and the target) with the stored outcomes: the last success, and the latest failure when it is newer than the last success. `CheckConnection` runs `CheckAccess` and logs the target and the requesting administrator; without settings it fails with `NotConfigured` without contacting any server. The host's `BackupCopiesCard` on the main dashboard shows this: when not set up, a note that copies are off; when set up, the last success and latest failure, and a **Check connection** action. Its pencil button opens the Backup settings dialog. Both retention limits are always shown, and the card still shows them when the status cannot be read.

## Focused tests

`BackupCopyWorkerTests` cover queue order and collapsing, skipping when not set up or when the archive is gone, matching existing copies, waiting for the backup's lock, recording outcomes, remote retention skipping held copies, and the once-per-bot settings alert. `BackupCatalogListTests`, `BackupCatalogDeleteTests` and `BackupCatalogDownloadTests` cover merging and locations, `CanCopyToRemote`, unavailable and slow remote storage, per-place delete outcomes and `Busy`, and verified downloads. `RemoteStorageStatusServiceTests`, `SftpOptionsTests`, `SftpSettingsDocumentTests` and `TransientErrorsTests` cover the status, the settings and error classification; `BackupCopiesCardTests` render the card.

`SftpBackupStoreTests` in `BotFarm.IntegrationTests` run the store against an `atmoz/sftp:alpine` container: upload with checksum, replacing a copy, listing that ignores partial and foreign files, missing folders, download, delete of a copy and its checksum only, the access check, password, key-file and key-text sign-in, a wrong fingerprint sending nothing, a wrong password and read-only folders as `AccessRejected`, and an unreachable server as `Network`. `SftpStartupTests` boot the host with SFTP and retention values only in configuration and check that they are ignored: the status says not set up, the retention defaults apply, backups stay local with no copy attempted, and the connection check contacts no server. `SftpSecretExposureTests` boot the host with saved SFTP secrets (password, then key text) and check that none appears in the status view, health output, telemetry, logs, alerts or pages. See [Testing Strategy](../testing/strategy.md).
