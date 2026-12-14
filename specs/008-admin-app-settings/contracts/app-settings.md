# Contract: App Settings

## `IAppSettingsService` (BotFarm.Core)

| Member | Behavior |
|--------|----------|
| `AppSettingsDocument GetSettings(AppSettingsGroup group)` | The group's saved settings (`null` fields use their defaults), last save and version, without protected secret values. |
| `bool IsInvalid(AppSettingsGroup group)` | Whether the group's saved settings were invalid, so the defaults apply. |
| `Task<AppSettingsSaveResult> SaveAsync(AppSettingsDocument settings, string userName, SftpSecretChanges? secrets, CancellationToken)` | Validates the whole document, checks its version, stores it with the next one, applies. |
| `Task<AppSettingsSaveResult> ResetAsync(AppSettingsGroup group, long expectedVersion, string userName, CancellationToken)` | Checks the version, deletes the group's saved values, applies defaults at the next version; also replaces settings that were invalid. |
| `bool IsLoaded` | Whether saved settings have been read since startup. |

`AppSettingsGroup`: `Backups`, `Sftp`, `App`, `Logging`.

`AppSettingsSaveResult` is one of:
- `Saved(settings)`;
- `Invalid(failures)`, where each failure carries the field and the allowed values;
- `Conflict(settings)`, when the settings changed since the dialog loaded;
- `NotLoaded`, when saved settings have not been read yet;
- `Failed`, when the store could not be written; the message carries no secret.

Save and reset never throw for these outcomes. Only callers that are authenticated dashboard administrators reach
the service; it records `userName` as given.

## Options

Readers get settings only through `IOptionsMonitor<T>` for `BackupRetentionOptions`, `SftpOptions`,
`ScheduledJobsOptions` and the named `MemoryCheckOptions`. `OnChange` fires after every successful load, save and
reset that affects the type. None of these types is bound to `IConfiguration`.

- `ScheduledJobsOptions` gains `bool NightlyBackupEnabled` (default `true`).
- `SftpOptions` loses `PrivateKeyPath`.
- `BackupRetentionOptions.KeepOnServer` and `KeepRemote` are read from `IOptionsMonitor` on each use.
- `IRemoteBackupStore.Setup` returns the setup for the current `SftpOptions`.

## Dashboard (`/dashboard`)

| Card | Header button | Dialog | New card rows |
|------|---------------|--------|---------------|
| Backup copies | Pencil, next to Refresh | Backup settings: Schedule and retention section, SFTP connection section | Nightly backup: `HH:mm <time zone>` or highlighted Off |
| Application | Pencil, between Refresh and Shutdown | App settings: memory threshold (MB), restart every (hours, 0 = off) | Restarts every: `N h` (hours) or Off |
| Logs | Pencil, next to Refresh | Log settings: minimum level | Log level: level, highlighted when saved |

Every dialog:
- prefills each field with its effective value; fields without a default start empty;
- shows each setting as one row: label and hint, input, and beside it "Default" when the value is not saved or a Use
  default icon button, whose tooltip names the default, when it is;
- sends the edited copy of each section that has edits whole, with the version it loaded; Use default and Clear set a
  field back to not saved;
- shows "Last saved by <user> on <time>" once saved;
- offers Reset to default, with a confirmation (the Backup settings dialog offers one per section, see below);
- shows validation messages under each field;
- on a conflict, shows a message and reloads.

While settings are not loaded, the dialog explains this and disables Save and every Reset.

Backup settings dialog specifics:
- Turning the nightly backup off asks for confirmation that no automatic backups are made.
- SFTP secret fields show "Stored" with Replace and Clear, or an empty input when nothing is stored.
- The private key is a multi-line input.
- The existing Check connection button on the card tests the connection currently in effect.
- Fields without a default (host, user name, host key fingerprint) have a clear button inside the input.
- The time zone is picked from the list that typing filters; leaving the field without picking restores the zone it had.
- The host key fingerprint is trimmed, an optional `SHA256:` prefix (any case) is removed, and the rest must be
  base64, padding optional, of 32 bytes. The save is rejected otherwise (an MD5 colon form and a full
  `ssh-keygen` line are rejected). The connection to the server compares the presented fingerprint with the saved
  one using the same parsing.
- Each section, Schedule and retention (group `backups`) and SFTP connection (group `sftp`), has its own Reset
  section button beside its "Last saved" line, with its own confirmation; the SFTP confirmation names the stored password,
  private key and passphrase. A section reset resets only that group, keeps the dialog open, reloads only that
  section, keeps the other section's edits, and shows a confirmation message. The dialog has no Reset in its footer.
- Save stores each group that has edits as its own save, the schedule first, and stops at the first group that is
  not saved. When the schedule was saved and the SFTP group was rejected, conflicted or failed, the dialog says that
  the schedule and retention were saved and the connection was not.
- When a save or reset stored something, closing the dialog by any means makes the card read the settings again.

## Logging

- **Audit**: one Information entry per save or reset, naming the administrator, the group and the saved settings.
  Secrets are logged as `replaced` or `cleared`, never by value.
- **Load failures**: a warning with the exception, then a retry; invalid saved settings are an error
  naming the group and the problem; an unreadable secret is an error naming the secret, never its value.
- **Ignored configuration**: keys under `Backups`, `ScheduledJobs`, `Sftp` or `HealthChecks:Memory` are not read and not reported.

## Log level

- **Startup**: the level comes from `<data>/settings/log-level.json` if present and valid, otherwise
  `Logging:LogLevel:Default`, otherwise `Information`. It applies to the NLog console and file rules and to the
  filter of the log export before the host is built.
- **Save**: the new level applies immediately to all of them, and the local copy is written.
- **Reset**: the settings file's default applies immediately, and the local copy is deleted.
- **Local copy**: one that cannot be read or names an unknown level is ignored and reported once as a warning;
  a missing one is not reported.
- **Framework messages**: `Microsoft.*` and `System.*` messages at Debug and below are never written to the
  console or log files, whatever the level.
- **Export precedence**: a provider default set in the settings file, such as `Logging:OpenTelemetry:LogLevel:Default`,
  takes precedence over the saved level for the export.
- **Unchanged**: category levels under `Logging:LogLevel` and `Logging:OpenTelemetry:LogLevel`, which apply to the
  export, and the NLog rule that keeps `Microsoft.*` Info messages out of `nlog-own.log`.

## Configuration

**No longer read**:
- `Backups:KeepOnServer`, `Backups:KeepRemote`;
- `ScheduledJobs:BackupTime`, `ScheduledJobs:TimeZone`, `ScheduledJobs:ShutdownEveryHours`;
- `Sftp:*`;
- `HealthChecks:Memory:ThresholdMb`.

**Removed from the shipped files**:
- these keys from `appsettings.json`;
- the matching variables from `docker-compose.yml` and `.env.example`: `SFTP_*`, `BACKUPS_KEEP_*` and
  `MEMORY_THRESHOLD_MB`.

**Still read**:
- `Logging:*`;
- `DataPath`, which also locates `settings/log-level.json`.
