# Research: SFTP Backup Copies

Decisions made while planning [spec.md](spec.md). Each lists what was chosen, why, and what else was
considered.

## R1. SFTP client library

**Decision**: Use `SSH.NET` 2026.0.1 (MIT), referenced from BotFarm.Core only, and keep every call
behind `IRemoteBackupStore` in one implementation class, `SftpBackupStore`.

**Rationale**: SSH.NET is the maintained, widely used managed SSH and SFTP client for .NET. It
supports password and private-key sign-in, exposes the server's host key during the handshake for
fingerprint checks, streams uploads and downloads, and supports the OpenSSH `posix-rename`
extension. It has no native dependencies, so the non-root Linux container needs nothing extra.

**Alternatives considered**:
- Shelling out to `sftp` or `rclone`: needs extra tools in the image, and errors arrive as text.
- Plain FTP or FTPS: FTP sends the password unencrypted, and FTPS needs certificate and port setup
  on the server. SFTP runs on any SSH server, which a VPS, NAS or storage box already has.
- An S3-compatible store: a good option too, but the operator asked for a file server they control.

## R2. Settings and host key pinning

**Decision**: A `Sftp` configuration section bound to `SftpOptions`: `Host`, `Port` (default 22),
`UserName`, `Password`, `PrivateKey`, `PrivateKeyPath`, `PrivateKeyPassphrase`, `HostKeyFingerprint` and
`RemoteFolder`.
- **Set up when:** host, user name, a password, private key text or a private key path, and the fingerprint are all
  present. Anything less counts as not set up (FR-016), and the dashboard says which setting is
  missing.
- **Host key:** `HostKeyFingerprint` is the `SHA256:...` value that `ssh-keygen -lf` prints. During
  the handshake the store compares it with the server's key and rejects any other key, so nothing is
  sent to an impostor (FR-003). The app never trusts a key on first use.
- **Secrets:** the password, private key text or file and passphrase come from environment variables, user
  secrets or a mounted file, never tracked files (constitution II).
- **Remote folder:** relative to the SFTP user's home folder when not absolute; default
  `botfarm-backups`.

**Rationale**: Configuration-only setup removes the sign-in flow, tokens, endpoints and their
storage entirely. Pinning the fingerprint is how `ssh` itself protects a known host; trusting the
first key seen would let a man in the middle collect every backup.

**Alternatives considered**:
- Trust on first use, storing the first key seen: simpler setup, but a first connection to the
  wrong host would be trusted silently.
- Storing the settings in the database and editing them on the dashboard: needs encryption at rest
  and an edit dialog; configuration already handles the database connection string the same way.

## R3. Layout, atomic uploads and checksum files

**Decision**:
- **Layout:** `<RemoteFolder>/<BotName>/<archive>.zip`, with `<archive>.zip.md5` next to each copy
  holding the archive's MD5 as lowercase hex.
- **Upload order:** upload to `<archive>.zip.partial`; compare its size with the local archive;
  write `<archive>.zip.md5`; rename the partial file over `<archive>.zip` with the OpenSSH
  `posix-rename` extension, or delete and rename when the server lacks it. A copy therefore exists
  under its final name only when its checksum file exists.
- **Listing:** the `*.zip` files in the bot's folder, each with its checksum file's MD5. A `.zip`
  without a checksum file is listed with no MD5, which never matches a local archive, so it shows
  as not copied and can be replaced with "Copy now". `.partial` files and anything else are ignored.
- **Deleting:** removes the archive and its checksum file, and nothing else (spec edge case).
- **Folders:** the bot folder is created by uploads only; listing a missing folder returns nothing.

**Rationale**: SFTP has no server-side checksum command that every server supports, so the app
records the checksum it computed. The rename makes a copy appear complete in one step, so an
interrupted upload never looks like a copy.

**Alternatives considered**:
- Reading the copy back after each upload to hash it: doubles the traffic; the SSH transport
  already protects every packet with a message authentication code.
- One manifest file per bot folder: every upload and delete would rewrite it, and a lost manifest
  would hide every copy.

## R4. Copy status

**Decision**: A single `RemoteCopyStatus` record in the `BotFarmControl` database, collection
`RemoteCopyStatus`, holding `LastSuccessAt`, `FailedCopies` (per bot, per archive: reason and time)
and `AlertedBots`. `IRemoteCopyStatusStore` reads it and changes it only with targeted, atomic
updates that create the record when it does not exist yet. `MongoRemoteCopyStatusStore` owns the
fixed key `copy-status`; the model has no key.

**Rationale**: The dashboard needs the last outcome and the per-archive failures across restarts;
the worker needs to know which bots it already alerted. Without a sign-in record, nothing else
creates the document, so the updates upsert. Targeted updates keep concurrent writers from
overwriting each other.

## R5. Copy pipeline

**Decision**: `IBackupCopyQueue`, implemented by `BackupCopyWorker`, a hosted service reading an
unbounded channel of single archives, with duplicate requests for the same archive collapsed.
- `MongoDbBackupService.BackupDatabase` queues the archive it just created, after a successful
  backup and its local cleanup.
- "Copy now" queues the archive on its row; it is the only way an older archive gets copied.
- Requests are dropped while the SFTP settings are not set up.
- For each archive, the worker takes the per-backup lock (waiting), skips a local file that is
  gone, uploads and verifies (R3, R6), applies the remote retention, and records the outcome.
- Archives are processed one at a time, and uploads stop with the host.

**Rationale**: The backup returns as soon as the archive is written (FR-008), one upload at a time
keeps bandwidth predictable, and copying only new archives means a deleted copy never comes back on
its own (FR-009, SC-008).

## R6. Verifying copies and downloads

**Decision**:
- **Uploads:** the partial file's size must equal the local archive's size; the MD5 that
  `ArchiveChecksum` computed locally is written to the checksum file and returned as the copy's MD5.
- **Same name already there:** a copy whose size and checksum file match is treated as copied;
  otherwise it is replaced.
- **Downloads:** the downloaded file's size and MD5 must match the copy's size and checksum file
  before it is used.

**Rationale**: The size check catches truncated uploads; the SSH transport's integrity protection
covers content in transit; the checksum file catches corruption at rest when the copy comes back.

## R7. Error translation

**Decision**: `SftpBackupStore` is the single place that turns SSH.NET errors into
`RemoteStorageException` with a `BackupOperationFailure`:
- a host key that does not match the fingerprint → `HostKeyMismatch` (new value);
- a rejected sign-in (`SshAuthenticationException`) or permission denied → `AccessRejected`;
- a missing file or folder (`SftpPathNotFoundException`) → `NotFound`;
- a failure that `TransientErrors` recognizes → `Network`. `SshTransientErrorClassifier`, registered
  next to the MongoDB classifier, adds SSH.NET's connection and timeout exceptions;
- a generic SFTP failure whose message contains "No space left on device", which OpenSSH sends
  for a full disk → `StorageFull`;
- anything else → `Unexpected`.

**Rationale**: One translation keeps every operation consistent and keeps SSH.NET types out of
core contracts, as `MongoErrors` does for MongoDB.

## R8. Alerts for sign-in and host key problems

**Decision**: On `AccessRejected` or `HostKeyMismatch`, the worker records the archive's failure,
sends no per-archive alert, and sends one alert for the bot when
`IRemoteCopyStatusStore.TryAddAlertedBotAsync` adds it. A successful copy for the bot removes it from
`AlertedBots`, so the next outage alerts again. While a bot is listed in `AlertedBots`, no other copy
failure for it sends an alert either: failures are still recorded and shown on the dashboard. Other
failures of a bot that is not listed alert per archive with the reason's English text.

**Rationale**: A wrong password fails every copy the same way; one alert per bot per outage is
enough (FR-015). After a failed sign-in, OpenSSH 9.8 and later refuse new connections from the same
address for a while, so the next copies fail as `Network`; without the suppression, the operator
would get one alert per archive for a problem already reported. The success path is the natural "fixed" signal now that there is no reconnect step.

## R9. Connection check

**Decision**: `IRemoteBackupStore.CheckAccess` connects, signs in, creates the remote folder if
it is missing, writes and deletes a small test file, and throws `RemoteStorageException` with the reason on
failure. `IRemoteStorageStatusService.CheckConnection(userName)` calls it, logs the outcome with the
administrator and returns a `ReasonError<BackupOperationFailure>` on failure; the card shows it.

**Rationale**: Configuration errors show up immediately instead of at the next nightly backup
(FR-004).

## R10. Configurable retention and the constitution

**Decision**: The `Backups` section has `KeepOnServer` (default 7) and `KeepRemote` (default 30),
each a whole number from 1 to 365. `BackupRetention` reads them once and exposes `KeepOnServer` and
`KeepRemote`; a missing value uses the default silently, an invalid one uses the default with a
startup warning. Server cleanup uses `KeepOnServer`; the copy worker applies `KeepRemote`.

**Recovery and storage impact**: a lower server limit means fewer local restore points, with older
ones still restorable as "SFTP only"; a higher one grows disk use linearly; the remote limit sets
how far back a lost server can be recovered.

**Rationale**: A wrong retention number cannot lose data the way a wrong schedule can skip backups,
so falling back is safer than refusing to start.

## R11. Archive dates

**Decision**: `BackupArchiveName` parses `yyyyMMddHHmmss.zip` as the server's local time. Listing,
the merged list order and both retentions use that date. A name that does not parse falls back to
the local file's last write time or the remote file's modification time, and sorts as older than any
parsed name. Each source applies the rule where it builds its `BackupInfo`.

**Rationale**: A downloaded archive is a new file, so file times would make it look newest; the
name is the real timestamp on both sides.

## R12. Restoring and downloading "SFTP only" backups

**Decision**: `IBackupService.RestoreFromRemote` and `IBackupCatalog.DownloadFromRemote` each take the
per-backup lock once and call the shared `RemoteArchiveDownloader`, which never takes the lock: find
the copy, return an identical local archive without a transfer, check free space (copy size plus
10%), download to the `.partial` path from the local helper, verify (R6), and move it into place.
A restore then runs the existing restore path under the same hold; a download streams the verified
file to the browser and keeps it as a local archive.

**Rationale**: The existing restore keeps webhook pausing, collection staging and cache clearing in
one place (constitution IV); one routine keeps download and restore identical.

## R13. Deleting from chosen places

**Decision**: `DeleteBackupDialog` offers "From the server" and "From the SFTP server" for a backup in
both places, or a plain confirmation for one place. `IBackupCatalog.Delete` takes the lock once,
deletes each chosen place independently, removes the archive's stored failure when either place
ends up without it, and reports each place's outcome.

## R14. Operator setup

**Decision**: The README's "SFTP backup copies" section covers: the SFTP server needed (any SSH
server with an account that can write the remote folder); reading the fingerprint with
`ssh-keyscan -p <port> <host> > host_key` and `ssh-keygen -lf host_key`; the settings and their
environment variables, with the private key mounted as a file in Docker; the retention settings;
checking the connection on the dashboard; the meaning of each "Stored in" value; delete choices;
recovering a fresh server; and a warning to keep the SFTP settings somewhere off the main server.

## R15. Testing

**Decision**:
- **Business rules:** unit tests substitute `IRemoteBackupStore` and `IRemoteCopyStatusStore`.
- **The SFTP store:** integration tests run `SftpBackupStore` against a real SFTP server in a
  Testcontainers container (`atmoz/sftp`), read its host key fingerprint during setup, and cover
  upload, list, download, delete, the checksum files, atomic rename, a wrong fingerprint, a wrong
  password and a missing folder.
- **The status store:** Testcontainers MongoDB, like the other control stores.
- **Secrets:** log-capture and host tests check that no password, key or passphrase appears in logs,
  health output, telemetry or dashboard pages.

**Rationale**: Constitution III wants substitutes in routine tests; the container tests stay in the
integration project, which runs separately, and exercise the real protocol instead of a hand-made
fake.

## R16. One mechanism per concern

**Decision**: Each cross-cutting concern has one implementation:
- **Provider out of core:** core contracts and models stay neutral (`IRemoteBackupStore`,
  `IRemoteStorageStatusService`, `IRemoteCopyStatusStore`, `RemoteBackupCopy`, `RemoteStorageSetup`, `RemoteStorageException`,
  `Remote` location names). Core services learn whether copies are set up, and where they go, only
  from `IRemoteBackupStore.Setup`. SSH.NET types and SFTP concepts appear only in `SftpBackupStore`,
  `SftpOptions` and `SshTransientErrorClassifier` in `BotFarm.Core/Services`, next to the `Mongo*`
  implementations.
- **Error translation:** only in `SftpBackupStore` (R7).
- **Temporary failures:** `TransientErrors` with `SshTransientErrorClassifier`.
- **Failure reasons:** one `BackupOperationFailure` enum with one English text per value and one
  translation key per value.
- **Checksums:** `ArchiveChecksum`; **retention:** `BackupArchiveName.SelectExpired`; **local
  paths:** `ILocalBackupHelperService`; **downloads:** `RemoteArchiveDownloader`; **locking:**
  `BackupOperationGate`.
- **Stored state:** nothing that can be derived is stored; the last failure is worked out from
  `FailedCopies`.

**Kept apart on purpose**: `BackupInfo`, `RemoteBackupCopy` and `BackupEntry` describe different
sources; there is one storage implementation and no provider selection.
