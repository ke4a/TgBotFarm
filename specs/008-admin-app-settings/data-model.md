# Data Model: Admin-Managed App Settings

## Stored documents

Collection `AppSettings` in database `BotFarmControl`. One document per group. Every settings field is optional:
absent means the built-in default applies. Reset to default deletes the document; the Backup settings dialog resets its `backups` and `sftp` documents separately, one Reset per section.

Common fields on every document:

| Field | Type | Notes |
|-------|------|-------|
| `_id` | string | `backups`, `sftp`, `app` or `logging` |
| `version` | int64 | 1 on first save, +1 on every save; used for conflict detection |
| `updatedAtUtc` | date | Time of the last accepted save |
| `updatedBy` | string | User name of the administrator who saved last |

### `backups`

| Field | Type | Default | Rule |
|-------|------|---------|------|
| `nightlyBackupEnabled` | bool | `true` | — |
| `backupTime` | string | `05:00` | 24-hour `HH:mm` |
| `timeZone` | string | `UTC` | IANA ID known to the system |
| `keepOnServer` | int32 | 7 | 1–365 |
| `keepRemote` | int32 | 30 | 1–365 |

### `sftp`

| Field | Type | Default | Rule |
|-------|------|---------|------|
| `host` | string | none | Required for copies to be on |
| `port` | int32 | 22 | 1–65535 |
| `userName` | string | none | Required when `host` is set |
| `remoteFolder` | string | `botfarm-backups` | — |
| `hostKeyFingerprint` | string | none | Required when `host` is set; the SHA256 fingerprint of the host key: base64 of 32 bytes, optional `SHA256:` prefix (any case), optional padding |
| `protectedPassword` | string | none | Protected; password or private key required when `host` is set |
| `protectedPrivateKey` | string | none | Protected; must parse as a private key with the new or, when kept, the stored passphrase |
| `protectedPrivateKeyPassphrase` | string | none | Protected |

Backup copies are configured when `host`, `userName`, `hostKeyFingerprint` and a password or private key are all
present. With no `sftp` document, copies are not configured.

### `app`

| Field | Type | Default | Rule |
|-------|------|---------|------|
| `memoryThresholdMb` | int64 | 400 | 1–1,048,576 |
| `restartEveryHours` | int32 | 0 (off) | 0–720 |

The `app` group holds the memory threshold and the restart interval.

### `logging`

| Field | Type | Default | Rule |
|-------|------|---------|------|
| `minimumLevel` | string | `Logging:LogLevel:Default` from the settings file, else `Information` | `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` |

## Local log level copy

File `<data>/settings/log-level.json`, present only while a level is saved:

```json
{ "minimumLevel": "Debug" }
```

Written on every log level save (temporary file, then move), deleted on reset, rewritten when the level loaded
from the database differs. Not read after startup except by the controller that writes it.

## In-memory snapshot

`AppSettingsProvider` holds, per group: the stored document (or none), the unprotected SFTP secrets and whether the
saved settings were invalid or unreadable on load. It also holds one load state for all groups (`IsLoaded`):

| State | Meaning | Dashboard |
|-------|---------|-----------|
| `NotLoaded` | No load has succeeded yet; defaults apply | Dialog read-only with a "could not be read" message |
| `Loaded` | Snapshot matches the store | Dialog editable |

Effective value of each setting = saved value, else default. A `null` field is not saved.

A document that cannot be deserialized (for example a field of the wrong type), or whose values fail validation, is
invalid as a whole: its group uses the defaults, an error is logged (with the exception for an unreadable
document), the dialog says the saved settings were invalid, and the other groups load normally. An SFTP secret that
cannot be unprotected is treated as not stored and named in the error. The group keeps the stored `version` when it is a positive int64, and 0 otherwise. Saving or
resetting at that version replaces or deletes the document. Version 0 also matches a document whose `version` is
missing or is not a positive int64, so such a document can still be saved over or reset; a document with a valid
`version` is never replaced or deleted at version 0.

## What the dashboard reads and sends

The dialog reads the group's document (a `null` field shows its default with a "Default" chip) and whether the saved
settings were invalid. SFTP documents reach the dashboard with the protected values removed; only whether each
secret is stored is visible. The dialog edits a copy of the document and sends it back whole with the version it
read (0 when none exists). "Use default" sets a field to `null`; a field typed back to its default value while it
was not saved stays `null`. For each SFTP secret the dialog also sends one of Keep, Replace(value) or Clear.

## Change rules

1. Validate every field (rules above); any failure rejects the whole change with field-keyed messages.
2. Write with a filter on `_id` and the expected version (for version 0, a document whose `version` is not a positive
   int64, or none); no match is a conflict and nothing changes.
3. On success: swap the snapshot, fire the change token of the group (there is one per group), write one audit
   log entry naming the group, the administrator and the saved settings (secrets as "replaced" or "cleared"), and for `logging` update the local copy and
   the log level controller.
4. Reset: delete the document with the same filter on `_id` and version as a write, then step 3 with all defaults.

## Options filled from the snapshot

| Options type | Owner | Fields from groups |
|--------------|-------|--------------------|
| `BackupRetentionOptions` | BotFarm.Core | `backups.keepOnServer`, `backups.keepRemote` |
| `SftpOptions` | BotFarm.Core | all of `sftp`, with secrets unprotected |
| `ScheduledJobsOptions` | BotFarm | `backups.nightlyBackupEnabled`, `backups.backupTime`, `backups.timeZone`, `app.restartEveryHours` |
| `MemoryCheckOptions` (named `MemoryCheck`) | BotFarm | `app.memoryThresholdMb` |
