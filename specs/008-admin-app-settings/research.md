# Research: Admin-Managed App Settings

## R1. Storage layout

**Decision**: One `AppSettings` collection in `BotFarmControl` with one document per group, keyed by `_id`:
`backups`, `sftp`, `app`, `logging`. Each document carries `version`, `updatedAtUtc` and `updatedBy`; a missing
field means "use the default". Reset deletes the group's document.

**Rationale**: Groups match the dialogs, so each save and reset is a single-document write, and FR-005 (who saved
each dialog) and FR-007 (concurrent edits) are per document. Deleting on reset makes "no saved value" and "reset"
the same state.

**Alternatives considered**: One document for everything (a save in one dialog would conflict with an unrelated
save in another). One document per setting (no natural place for per-dialog audit fields, and saves stop being
atomic).

## R2. Concurrent edits

**Decision**: Optimistic concurrency on `version`. The dialog keeps the version it loaded. `AppSettingsService` runs
saves and resets one at a time and compares that version with the settings in memory; a difference is a conflict: the
save is rejected and the dialog shows the current settings. An accepted save stores the document with the next version;
an accepted reset deletes the document and moves the version in memory to the next one, so a version is never reused
while the app runs. After a restart a group without a saved document starts at 0, which is safe because dialogs end
with the process.

**Rationale**: Meets FR-007. The application runs as one process and is the only writer, so the settings in memory
match the store and the store needs no version check of its own.

**Alternatives considered**: Last write wins (violates FR-007). Comparing `updatedAtUtc` (clock resolution makes
it unreliable).

## R3. How settings reach readers

**Decision**: `AppSettingsProvider` (BotFarm.Core) holds the loaded documents and unprotected SFTP secrets in
memory and exposes the effective values (saved value or default). `IConfigureOptions` setups fill
`BackupRetentionOptions` and `SftpOptions` in Core and `ScheduledJobsOptions` and the named `MemoryCheckOptions`
in the host from that snapshot. One `IOptionsChangeTokenSource` per options type fires after every load, save or
reset. Readers use `IOptionsMonitor`.

**Rationale**: Principle II asks settings to reach readers through the options pipeline; the bot settings feature
uses the same provider-plus-setup pattern. Existing readers and their tests keep their option types.

**Alternatives considered**: A custom `IConfigurationProvider` for all settings (SFTP secrets would sit in plain
form in `IConfiguration`, which anything can enumerate). Readers calling the provider directly (bypasses the
options pipeline and rewrites every reader).

## R4. Applying changes without a restart

**Decision**:
- `NightlyBackupService` computes the next run from the current options and waits for that time or the options
  change, whichever comes first; on a change it recomputes. While the backup is off it waits only for a change.
  A running backup is not cancelled by a change.
- `PeriodicShutdownService` waits for the interval or a change; on a change it starts the new interval from the
  moment of the change (FR-020). An interval of 0 waits only for a change.
- The backup and copy services read `IOptionsMonitor<BackupRetentionOptions>.CurrentValue` on each use, so the next
  cleanup uses the new counts.
- `SftpBackupStore` takes `CurrentValue` once at the start of each operation, so an operation in progress keeps
  its connection, and computes `Setup` from the current value.
- `MemoryHealthCheck` and `AppMemoryMetrics` already read `IOptionsMonitor`.

**Rationale**: Each reader picks up changes at the point the spec describes, with no restart and no lost work.

**Alternatives considered**: Restarting hosted services on change (the host has no supported way to restart one).

## R5. Loading and an unreachable database

**Decision**: `AppSettingsStartupService` loads every group at startup. The scheduled services do not depend on
it finishing first: they start on defaults and re-read their options when the load fires the change tokens. On failure the provider keeps the defaults and the service retries with backoff from 5 seconds up to
5 minutes until a load succeeds. While nothing has loaded, the dialogs show that saved settings could not be read
and disable Save and Reset, so a save cannot overwrite settings it has not seen. A saved value that fails
validation on load (such as an unknown time zone) makes its whole group fall back to the defaults; this is logged as
an error and the dialog says the saved settings were invalid and the defaults apply.

**Rationale**: The application always starts (principle V), defaults are safe, and saved settings take over once
readable, as the spec's edge cases require.

**Alternatives considered**: Failing startup (contradicts the spec). Loading only on first dashboard visit (the
scheduled services would run on defaults indefinitely).

## R6. SFTP secrets

**Decision**: `AppSettingsProtector` wraps the host's `IDataProtectionProvider` with purpose
`BotFarm.AppSettings.v1` and sub-purpose `sftp`. The password, private key and passphrase are stored only in
protected form. A secret that cannot be unprotected is treated as not stored and logged as an error that names it
and never its value; when the rest of the SFTP group then fails validation, the whole group falls back to the
defaults, so a lost key ring means entering the SFTP connection again. Audit logs record a secret change as
"replaced" or "cleared".

**Rationale**: Same protection as bot tokens (FR-017); separate purpose so a value protected for one use cannot be
unprotected for another.

**Alternatives considered**: Reusing `BotSettingsProtector` with a fake bot name (mixes purposes).

## R7. Private key files

**Decision**: `SftpOptions.PrivateKeyPath` is removed; the dialog accepts the key's text. The private key field is
a multi-line text area.

**Rationale**: A path on the server cannot be validated or managed from the dashboard, and the key text is
protected at rest like the other secrets.

**Alternatives considered**: Keeping the path as a dashboard field (it would point at a file the dashboard cannot
see, and the docker volume for it would still be needed).

## R8. Log level from the first line

**Decision**: NLog's provider removes the logging factory's filters for NLog by default, so the `nlog.config`
rules decide what reaches the console and the log files, while `Logging:LogLevel` and
`Logging:OpenTelemetry:LogLevel` decide what the OpenTelemetry log export receives. A `LogLevelController` in the
host drives both:
- `Program` creates it before building the host. It reads `<data>/settings/log-level.json`, takes the level from
  there, else from `Logging:LogLevel:Default`, else `Information`, and exposes it as `Level`.
- The `nlog.config` rules read their minimum level from the NLog global value `minLevel`
  (`${gdc:item=minLevel:whenEmpty=Info}`). A global value, unlike a `${var}`, is kept when the file reloads
  (`autoReload`). The controller sets it as soon as it exists and again on every change, and calls
  `ReconfigExistingLoggers`.
- `Program` adds one logging filter, `level >= controller.Level`. The
  export's providers match it as a rule without provider or category, so a category level from `Logging:LogLevel` or
  `Logging:OpenTelemetry:LogLevel` is more specific and still wins, and the filter reads the level on every message,
  so a change needs no reload.
- Once the host is built, the controller follows the settings provider's `logging` group: on every load, save and
  reset it takes the level the provider holds, rewrites the local copy (temporary file, then move) or deletes it when
  no level is saved, so the database stays authoritative.
- A local copy that cannot be read or names an unknown level is ignored and reported once as a warning when logging
  is up. A missing copy is the normal state while no level is saved and is not reported.

A provider default set in the settings file, such as `Logging:OpenTelemetry:LogLevel:Default`, takes precedence over the
saved level for the export. Because NLog does not see `Logging:LogLevel`, category levels from the settings file apply only to the export. To
keep a saved Debug or Trace level from flooding the files with framework messages, `nlog.config` starts with two
rules that drop `Microsoft.*` and `System.*` messages at Debug and below (`maxlevel="Debug" final="true"`). At the
default Info level this changes nothing, since those messages were already below the rules' minimum. The rule that
sends `Microsoft.*` messages at Info only to `nlog-all.log` stays.

**Rationale**: Only a value available before the host is built can affect the first log lines (FR-024). The
database stays authoritative (FR-025). Driving both filters keeps files, console and export consistent.

**Alternatives considered**: Changing only `Logging:LogLevel:Default` (has no effect on the NLog files). A
configuration source and provider supplying `Logging:LogLevel:Default` with a reload token (a source, a provider and
a token to manage, for the same outcome as the filter). An NLog `${var}` (reset when the file reloads, so every
reload would need the level applied again). Loading
the level from MongoDB during startup (the connection itself is among the messages to capture, and startup would
block on the database). Generating NLog rules from the `Logging:LogLevel` categories (honors every category, but
rebuilds the NLog configuration on every settings change for little benefit over the two fixed framework rules).

## R9. Configuration keys that are no longer read

**Decision**: The options types are not bound to configuration, so a leftover key has no effect; no warning is
logged. The shipped `appsettings.json`, `docker-compose.yml` and `.env.example` drop these keys. The startup
validators for the backup time, time zone and memory threshold are removed; their rules live in
`AppSettingsValidator`.

**Rationale**: FR-003 and SC-006. The installation has one operator, who enters the values on the dashboard once;
a startup report of leftover keys would be code kept for a single upgrade.

**Alternatives considered**: Importing the values once (permanent code for a single upgrade; the spec rules it
out).

## R10. Validation

**Decision**: `AppSettingsValidator` checks each change and returns failures keyed by field, with the allowed
values, which the dialog shows under each field:
- retention: 1–365;
- backup time: 24-hour `HH:mm`;
- time zone: known IANA ID;
- port: 1–65535;
- SFTP: a host requires a user name, a host key fingerprint, and a password or private key; a private key that
  cannot be parsed is rejected, using the passphrase entered in the same save or, when the passphrase is kept, the
  stored one; a host key fingerprint that is not blank must be the SHA256 fingerprint, base64 of 32 bytes with an
  optional `SHA256:` prefix in any case and optional padding, whether or not a host is set;
- memory threshold: a whole number of MB from 1 to 1,048,576, so the byte value cannot overflow;
- restart interval: 0, or a whole number of hours from 1 to 720, since timer waits are limited to about 49 days;
- log level: one of the six levels.

The same rules check values loaded from the store.

**Rationale**: One rule set for saves and loads (FR-011, edge case on invalid saved values).

## R11. Dashboard

**Decision**: The three dialogs live in `BotFarm/Components` and follow `BotSettingsDialog`: MudBlazor dialog,
each field prefilled with its effective value, a "Default" marker on values that are not saved and a "Use default"
button on values that are, a footer line with the last save, Reset to default with a confirmation, and Save (the Backup settings dialog has two bordered sections, each with its last-save line and a Reset section button in its header). The
dialog edits a copy of the group's document, where a `null` field is a default, and sends it back whole with its
version; a field left on its default stays `null`, so a save never turns untouched defaults into saved values
(FR-009a), and the version check stops a save from overwriting a change the dialog has not seen (FR-007). Turning the nightly backup off opens a confirmation naming the consequence (FR-014).
Secret fields show "Stored" with Replace and Clear. The cards gain the pencil button next to Refresh and the new
rows (Nightly backup, Restarts every, Log level), with the Off and overridden states highlighted. Strings go into
`AdminLanguages/BotFarm/*.json` in all three languages.

**Rationale**: Matches the agreed placement and the existing bot settings dialog.
