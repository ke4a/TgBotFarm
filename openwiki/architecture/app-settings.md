---
type: architecture
title: App Settings
description: How the application-wide settings that administrators edit on the dashboard (backup schedule and retention, the SFTP connection, the memory threshold, the restart interval and the log level) are stored in MongoDB, protected, validated, loaded at startup and applied without a restart.
tags: [settings, configuration, mongodb, data-protection, dashboard]
sources:
  - id: openwiki-source-fa1fd48ae85e6ab6689f6481
    resource: repo://BotFarm.Core/Models/AppSettingsDocuments.cs
  - id: openwiki-source-659f4d3ce5056ce4d3bd3ad2
    resource: repo://BotFarm.Core/Services/AppSettingsDefaults.cs
  - id: openwiki-source-0a8f4aadcf7eb30e259c5a60
    resource: repo://BotFarm.Core/Services/AppSettingsOptions.cs
  - id: openwiki-source-5f4df69d340c7c65b80f512a
    resource: repo://BotFarm.Core/Services/AppSettingsProtector.cs
  - id: openwiki-source-c45f8b395de1cf147822d76a
    resource: repo://BotFarm.Core/Services/AppSettingsProvider.cs
  - id: openwiki-source-9ce690699591ec04fc94abc4
    resource: repo://BotFarm.Core/Services/AppSettingsService.cs
  - id: openwiki-source-835102e3d9bf7dbddad045c9
    resource: repo://BotFarm.Core/Services/AppSettingsValidator.cs
  - id: openwiki-source-89c702c4dfa26fc3c0255d0e
    resource: repo://BotFarm.Core/Services/BackupRetentionOptions.cs
  - id: openwiki-source-08e9c64aea0c5b9e3fb5c15d
    resource: repo://BotFarm.Core/Services/MongoAppSettingsStore.cs
  - id: openwiki-source-ae5ac32e416ec18d275bd056
    resource: repo://BotFarm/Components/BackupSettingsDialog.razor.cs
  - id: openwiki-source-16cd45085d0d6ec961432a0a
    resource: repo://BotFarm/Extensions/HealthCheckExtensions.cs
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-3264aa3406d15ad227cba0d7
    resource: repo://BotFarm/HostedServices/AppSettingsStartupService.cs
  - id: openwiki-source-3e5fb2992c261a428803ef0a
    resource: repo://BotFarm/HostedServices/ScheduledJobsOptions.cs
  - id: openwiki-source-68f4536635a50f4d8abdf12f
    resource: repo://BotFarm/Logging/LogLevelController.cs
  - id: openwiki-source-28081e19fa0768d84d8b5007
    resource: repo://BotFarm/nlog.config
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
---

# App Settings

Most operational settings are no longer configuration keys. The backup schedule and retention, the SFTP server for backup copies, the memory health threshold, the periodic restart interval and the minimum log level are edited on the main dashboard and stored in MongoDB. They take effect without a restart. Configuration still supplies what the app needs before it can reach the database (connection string, webhook URL, data path, setup code, telemetry, health API key); see [Configuration and Operations](../operations/deployment.md).

## Groups and documents

Settings are split into four `AppSettingsGroup` values, each stored as one document and edited together:

| Group | Document | Settings | Default |
| --- | --- | --- | --- |
| `Backups` | `BackupSettingsDocument` | nightly backup on/off, backup time (`HH:mm`), IANA time zone, archives kept on the server, copies kept on the SFTP server | on, `05:00`, `UTC`, 7, 30 |
| `Sftp` | `SftpSettingsDocument` | host, port, user name, remote folder, host key fingerprint, protected password / private key / passphrase | port 22, folder `botfarm-backups`, off without a host |
| `App` | `AppGroupSettingsDocument` | memory threshold (MB), restart every N hours | 400 MB, 0 (off) |
| `Logging` | `LoggingSettingsDocument` | minimum log level | the settings file's `Logging:LogLevel:Default`, else `Information` |

Every settings field is nullable: `null` means "not saved", and `AppSettingsDefaults` supplies the built-in value. Each document also carries `Version` (rises by one on every save and reset), `UpdatedAtUtc` and `UpdatedBy`. `MongoAppSettingsStore` keeps them in the `AppSettings` collection of the `BotFarmControl` database, one upserted document per group; a reset deletes the group's document. App settings are not part of bot backups.

## Secrets

The SFTP password, private key text and passphrase are stored only in protected form. `AppSettingsProtector` uses the host's data-protection key ring with purpose `BotFarm.AppSettings.v1` and sub-purpose `sftp`, the same `dpkeys` key ring that protects bot tokens (see [Bot Settings](./bot-settings.md)). The dashboard never receives a secret: `IAppSettingsService.GetSettings` returns an SFTP document whose stored secrets are replaced by empty strings, so only the `Has*` flags tell what is stored, and the record's `ToString` prints those flags instead of the values. A save takes an `SftpSecretChanges` with a `Keep`, `Replace` or `Clear` decision per secret; a kept secret is taken from the stored document, never from what the browser sent. Replacing or clearing a secret is logged by name and administrator, never by value.

If a stored secret cannot be unprotected (for example after the key ring is lost), the load logs an error and treats that secret as not stored, so the operator re-enters it in the Backup settings dialog.

## Loading and applying

`AppSettingsProvider` (a singleton) holds the settings in effect. It starts with every group empty, so defaults apply until the saved settings are read. `AppSettingsStartupService` calls `LoadAsync` in the background as soon as the host starts and retries a failed read with a backoff from 5 seconds to at most 5 minutes; the host does not wait for it.

When a group is loaded, its secrets are unprotected and the document is validated. A group whose saved document fails validation is invalid as a whole: an error is logged, every setting of that group uses its default, and the dashboard shows the group as invalid until it is saved again or reset. Its version is kept, so a save still works.

Readers consume the settings through options:

- `BackupRetentionOptionsSetup` and `SftpOptionsSetup` (in `BotFarm.Core`) fill `BackupRetentionOptions` and `SftpOptions`; the SFTP remote folder is trimmed and loses a trailing slash.
- `ScheduledJobsOptionsSetup` (host) fills the nightly backup time, time zone and on/off flag and the periodic shutdown interval.
- The memory health check's `MemoryCheckOptions.ThresholdMb` comes from the `App` group.

Each has an `AppSettingsChangeTokenSource<TOptions>` bound to its groups, so `IOptionsMonitor` reloads when the provider applies a change; a failing listener is logged and does not stop the others. The log level is not an option: `LogLevelController.Attach` follows the `Logging` group and sets NLog's `minLevel` global diagnostics value (read by `nlog.config` for the console and file targets) and the logging factory filter that the OTLP log export uses. It also writes the saved level to `settings/log-level.json` in the data folder, so the level applies at the next start before the database is reachable; an unusable copy is reported as a warning and the default applies until the database is read.

## Saving and resetting

`AppSettingsService` implements `IAppSettingsService`. Saves and resets run one at a time behind a semaphore and report outcomes as `AppSettingsSaveResult` values rather than exceptions:

- `NotLoaded` — the saved settings have not been read yet, so nothing is stored.
- `Conflict` — the submitted `Version` is not the group's current version; the result carries the current settings (without secrets) so the dialog can reload them.
- `Invalid` — `AppSettingsValidator` rejected one or more fields; each `AppSettingsFieldFailure` names the document property (or `Password`, `PrivateKey`, `PrivateKeyPassphrase`) and never contains a secret.
- `Failed` — the store write failed or could not be confirmed.
- `Saved` — the store accepted the write; only then does the provider apply the new document and fire the group's change token. A save that changes nothing returns `Saved` without writing.

A save or reset that changes the group is recorded in the [Admin Action History](./admin-history.md) with the names of the changed settings and whether each secret was replaced or cleared, never a value. A failed store write is recorded as failed with `StoreUnavailable`; `NotLoaded`, `Conflict`, `Invalid` and a save or reset that changes nothing are not recorded.

Validation covers: a 24-hour backup time and an IANA time zone known to the system; retention counts from 1 to 365; SFTP port 1–65535, and when a host is set, a user name, a SHA256 host key fingerprint and a password or a readable private key (checked with its passphrase); a memory threshold from 1 to 1,048,576 MB; a restart interval of 0 or 1–720 hours; and a known log level. Reset removes the group's document when the expected version still matches, so every setting returns to its default; it also clears a group that was invalid.

## Dashboard dialogs

The main dashboard opens three dialogs from pencil buttons (see [Operator Dashboard and Administration](../workflows/operator-dashboard.md)):

- `BackupSettingsDialog` (Backup copies card) edits the `Backups` and `Sftp` groups in two sections. The time zone field searches IANA IDs and display names, so a city name finds its zone. Saving writes the schedule first and then the connection, and reports a partial save if the connection fails. Turning the nightly backup off asks for confirmation, and each section has its own reset. Secret fields use `SecretField`, which never shows a stored value and keeps browsers from offering to save it.
- `AppSettingsDialog` (Application card) edits the `App` group.
- `LogSettingsDialog` (Logs card) edits the `Logging` group.

Each dialog shows a conflict (settings changed since they were opened) with the current values reloaded, the per-field messages of an invalid save, and the time and administrator of the last save in the viewer's time zone.

## Testing

`tests/BotFarm.Core.UnitTests` covers the provider, service, validator, protector and options setups; the integration tests cover `MongoAppSettingsStore` against MongoDB; `tests/BotFarm.UnitTests` covers the startup loader, `LogLevelController` and the host dialogs with bUnit. See [Testing Strategy](../testing/strategy.md).

Related: [Admin Action History](./admin-history.md), [Persistence and Backups](./persistence-and-backups.md), [SFTP Backup Copies](../integrations/sftp-backup-copies.md), [Metrics and Observability](../operations/observability.md).
