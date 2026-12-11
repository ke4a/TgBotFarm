---

description: "Task list for Admin-Managed App Settings"
---

# Tasks: Admin-Managed App Settings

**Input**: Design documents from `/specs/008-admin-app-settings/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/app-settings.md](./contracts/app-settings.md), [quickstart.md](./quickstart.md)

**Tests**: Included. Constitution principle III requires focused behavior tests for every change. Unit tests use
substitutes and `FakeTimeProvider`; the MongoDB store and host startup run against a MongoDB container in the
integration tests.

**Organization**: Tasks are grouped by user story so each story can be implemented and tested on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: Which user story the task belongs to (US1–US6)

## Path Conventions

The repository's own layout: `BotFarm.Core/`, `BotFarm/` (host), `tests/<project>/`.

## Component Map

- `MongoAppSettingsStore` (`IAppSettingsStore`): reads all group documents, versioned replace and delete in the
  `AppSettings` collection of `BotFarmControl` (research R1, R2).
- `AppSettingsProvider`: in-memory snapshot of the groups, effective values (saved or default), load state,
  one change token per group (research R3, R5).
- `AppSettingsService` (`IAppSettingsService`): view, save and reset per group, returning
  `AppSettingsSaveResult` (contract), and the audit logs.
- `AppSettingsValidator`: every field rule, for saves and for loaded values (research R10).
- `AppSettingsDefaults`: the built-in defaults of data-model.md in one place.
- `AppSettingsProtector`: data protection for SFTP secrets (research R6).
- Options setups: fill `BackupRetentionOptions`, `SftpOptions`, `ScheduledJobsOptions` and the named
  `MemoryCheckOptions` from the provider (research R3).
- `AppSettingsStartupService`: initial load with retry (research R5).
- `LogLevelController`: local copy, NLog global value, current level for the logging filter
  (research R8).

Follow the bot settings feature's patterns (`BotSettingsProvider`, `BotSettingsOptionsSetup`,
`BotSettingsChangeTokenSource`, `BotSettingsProtector`, `MongoBotSettingsStore`, `BotSettingsDialog`); do not add a
second mechanism for the same job.

---

## Phase 1: Setup

**Purpose**: Types shared by every story.

- [X] T001 [P] Create `AppSettingsGroup` enum (`Backups`, `Sftp`, `App`, `Logging`) and the stored document records `BackupSettingsDocument`, `SftpSettingsDocument`, `AppGroupSettingsDocument` (memory threshold and restart interval), `LoggingSettingsDocument` with the common `Version`, `UpdatedAtUtc`, `UpdatedBy` fields and nullable settings fields per data-model.md in BotFarm.Core/Models/AppSettingsDocuments.cs
- [X] T002 [P] Create the group documents (`BackupSettingsDocument`, `SftpSettingsDocument`, `AppGroupSettingsDocument`, `LoggingSettingsDocument`, a null field meaning not saved), `SftpSecretChanges` and `SecretChange` (Keep/Replace/Clear), `AppSettingsFieldFailure` and `AppSettingsSaveResult` (Saved, Invalid, Conflict, NotLoaded, Failed) in BotFarm.Core/Models/AppSettingsDocuments.cs, BotFarm.Core/Models/SftpSecretChanges.cs and BotFarm.Core/Models/AppSettingsSaveResult.cs
- [X] T003 [P] Create `AppSettingsDefaults` holding every default of data-model.md (nightly backup on, 05:00, UTC, 7, 30, port 22, folder `botfarm-backups`, 400 MB, restart 0) in BotFarm.Core/Services/AppSettingsDefaults.cs, and point `BackupRetentionOptions`, `SftpOptions`, `ScheduledJobsOptions` and `MemoryCheckOptions` defaults at it
- [X] T004 [P] Create `IAppSettingsStore` (`GetAllAsync`, `ReplaceAsync(document, expectedVersion)` returning conflict on no match, `DeleteAsync(group, expectedVersion)`) and `IAppSettingsService` per contracts/app-settings.md in BotFarm.Core/Abstractions/IAppSettingsStore.cs and BotFarm.Core/Abstractions/IAppSettingsService.cs

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Storage, snapshot, validation, save/reset flow and startup loading that every story builds on.

**⚠️ CRITICAL**: No user story work can begin until this phase is complete.

### Tests

- [X] T005 [P] Integration tests for `MongoAppSettingsStore`: first save inserts version 1, save with the current version increments it, save or delete with a stale version reports a conflict and changes nothing, delete removes the document, documents live in `BotFarmControl.AppSettings` in tests/BotFarm.IntegrationTests/Persistence/MongoAppSettingsStoreTests.cs
- [X] T006 [P] Unit tests for `AppSettingsProvider`: before load every group is empty and state is NotLoaded; a load swaps the documents and fires change tokens; a failed load keeps the documents; a loaded document that cannot be read or fails validation makes its whole group invalid, with the defaults applying, its version kept and an error logged, in tests/BotFarm.Core.UnitTests/Services/AppSettingsProviderTests.cs
- [X] T007 [P] Unit tests for `AppSettingsService`: Saved stores the document with the next version, `UpdatedBy` and `UpdatedAtUtc`; a save equal to the stored document writes nothing; Invalid names each field and changes nothing; Conflict returns the current document; NotLoaded before the first load; Failed when the store throws; reset restores the defaults; one audit log entry per save or reset, plus one per replaced or cleared secret, in tests/BotFarm.Core.UnitTests/Services/AppSettingsServiceTests.cs
- [X] T008 [P] Unit tests for `AppSettingsStartupService`: loads once at start, retries with backoff from 5 s to 5 min after failures until a load succeeds, stops quietly on shutdown in tests/BotFarm.UnitTests/HostedServices/AppSettingsStartupServiceTests.cs

### Implementation

- [X] T009 Implement `MongoAppSettingsStore` with BSON class maps for the four documents (registered in BotFarm.Core/Services/MongoClassMaps.cs), versioned `ReplaceOne` with upsert only for version 0 and duplicate-key-as-conflict, wrapping driver errors in `PersistenceException`, in BotFarm.Core/Services/MongoAppSettingsStore.cs
- [X] T010 Implement `AppSettingsValidator` skeleton with field-keyed failures and allowed values, used for saves and loads, in BotFarm.Core/Services/AppSettingsValidator.cs (each story adds its group's rules)
- [X] T011 Implement `AppSettingsProvider`: snapshot per group, `IsLoaded`, `LoadAsync`, effective-value accessors, one `ConfigurationReloadToken` per group exposed through `AppSettingsChangeTokenSource<T>` (`IOptionsChangeTokenSource<T>`) adapters, and a single `Apply` that swaps one group's snapshot and fires its token, in BotFarm.Core/Services/AppSettingsProvider.cs
- [X] T012 Implement `AppSettingsService` on the provider, store and validator, with audit logging per contracts/app-settings.md, in BotFarm.Core/Services/AppSettingsService.cs
- [X] T013 Register store, provider, validator, service and change token sources in BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
- [X] T014 Implement `AppSettingsStartupService` and register it in BotFarm/HostedServices/AppSettingsStartupService.cs and BotFarm/Extensions/WebApplicationExtensions.cs; the scheduled services do not depend on registration order, since they re-read their options when the load fires the change tokens
- [X] T015 Create a shared field wrapper for the settings dialogs that shows a field's value or its default, a "Default" chip when the value is null, and a Use default button when it has a value, and reports the new value or null, in BotFarm/Components/SettingsField.razor and BotFarm/Components/SettingsField.razor.cs, with bUnit tests in tests/BotFarm.UnitTests/Components/SettingsFieldTests.cs
- [X] T016 Add shared dialog strings (Default marker, Use default, Last saved by, Reset to default and its confirmation, settings changed conflict, settings could not be read, Save, Cancel) in en-US, ru-RU and uk-UA to BotFarm/AdminLanguages/BotFarm/en-US.json, ru-RU.json and uk-UA.json

**Note**: Settings are one nullable record per group; the dialogs edit a copy of it and send it whole with its version, and the options setups fill the unsaved fields from `AppSettingsDefaults`.

**Checkpoint**: Settings can be stored, loaded, validated, saved and reset; nothing reads them yet.

---

## Phase 3: User Story 1 - Change backup schedule and retention from the dashboard (Priority: P1) 🎯 MVP

**Goal**: Administrators set the backup time, time zone, nightly on/off and both retention counts from the
Backup copies card, applied without a restart.

**Independent Test**: Open Backup settings, change the time and retention counts, save; the card shows them and
the next nightly backup runs at the new time and keeps the new counts (quickstart §3).

### Tests for User Story 1

- [X] T017 [P] [US1] Validator tests for the backups group: retention 1–365, `HH:mm`, known IANA time zone, messages name the field and allowed values in tests/BotFarm.Core.UnitTests/Services/AppSettingsValidatorTests.cs
- [X] T018 [P] [US1] Options tests: `BackupRetentionOptions` and the backup fields of `ScheduledJobsOptions` come from the provider, not configuration, and change after a save in tests/BotFarm.Core.UnitTests/Services/AppSettingsOptionsTests.cs and tests/BotFarm.UnitTests/HostedServices/ScheduledJobsOptionsTests.cs
- [X] T019 [P] [US1] Update `BackupRetention` tests: values follow `IOptionsMonitor.CurrentValue` on each access in tests/BotFarm.Core.UnitTests/Services/BackupRetentionTests.cs
- [X] T020 [P] [US1] Add `TestBackupRetention.Create(keepOnServer, keepRemote)` to tests/BotFarm.TestKit/TestBackupRetention.cs and use it wherever tests call `new BackupRetention(` (tests/BotFarm.TestKit/BackupCatalogBuilder.cs and the tests in BotFarm.Shared.UnitTests, BotFarm.UnitTests, BotFarm.Core.UnitTests and BotFarm.IntegrationTests)
- [X] T021 [P] [US1] `NightlyBackupService` tests with `FakeTimeProvider`: a time change reschedules the next run; a change during a running backup does not cancel it; while off no backup runs and turning it on schedules the next run; settings loaded after the service started reschedule it, in tests/BotFarm.UnitTests/HostedServices/NightlyBackupServiceTests.cs
- [X] T022 [P] [US1] bUnit tests: Backup copies card shows a pencil button and a "Nightly backup" row with time and zone or a highlighted Off; the Schedule and retention section shows defaults marked "Default", sends the edited copy whole with its version, sets a field back to not saved with Use default, shows field errors, asks for confirmation before turning the backup off, resets to default after confirmation, and is read-only while settings are not loaded in tests/BotFarm.UnitTests/Components/BackupCopiesCardTests.cs and tests/BotFarm.UnitTests/Components/BackupSettingsDialogTests.cs

### Implementation for User Story 1

- [X] T023 [US1] Add the backups group rules to BotFarm.Core/Services/AppSettingsValidator.cs, reusing the parsing in `ScheduledJobsOptions.TryGetBackupTime`/`TryGetTimeZone`
- [X] T024 [US1] Replace `BackupRetentionOptionsSetup` with a setup that fills from the provider, and remove the configuration reading, in BotFarm.Core/Services/BackupRetentionOptions.cs and BotFarm.Core/Services/AppSettingsOptions.cs
- [X] T025 [US1] Make `BackupRetention` read `IOptionsMonitor<BackupRetentionOptions>.CurrentValue` per property access in BotFarm.Core/Services/BackupRetention.cs
- [X] T026 [US1] Add `NightlyBackupEnabled` to `ScheduledJobsOptions`, delete `ScheduledJobsOptionsValidator` and its configuration binding, and add a host setup filling the backup fields from the provider, in BotFarm/HostedServices/ScheduledJobsOptions.cs and BotFarm/Extensions/WebApplicationExtensions.cs; delete tests/BotFarm.UnitTests/HostedServices/ScheduledJobsOptionsValidatorTests.cs
- [X] T027 [US1] Rework `NightlyBackupService` to read `IOptionsMonitor<ScheduledJobsOptions>`, wait for the next run or an options change, recompute on change, and wait only for a change while off, in BotFarm/HostedServices/NightlyBackupService.cs
- [X] T028 [US1] Create `BackupSettingsDialog` with the Schedule and retention section (switch with off confirmation, time, time zone, two counts, each in the shared settings field wrapper, last saved line, Reset to default, field errors, conflict reload, not-loaded state) in BotFarm/Components/BackupSettingsDialog.razor and BotFarm/Components/BackupSettingsDialog.razor.cs
- [X] T029 [US1] Add the pencil button and the "Nightly backup" row to the card, refreshing after a save, in BotFarm/Components/BackupCopiesCard.razor and BotFarm/Components/BackupCopiesCard.razor.cs
- [X] T030 [US1] Add Backup settings and Nightly backup strings in all three languages to BotFarm/AdminLanguages/BotFarm/en-US.json, ru-RU.json and uk-UA.json

**Checkpoint**: Schedule and retention are fully managed from the dashboard.

---

## Phase 4: User Story 2 - Set up the SFTP connection from the dashboard (Priority: P1)

**Goal**: Administrators enter and change the SFTP connection, including secrets, from the Backup settings
dialog; copies and Check connection use it without a restart.

**Independent Test**: With no saved connection, enter one against a local SFTP container, save, Check connection
succeeds, and the next backup is copied (quickstart §4).

### Tests for User Story 2

- [X] T031 [P] [US2] Validator tests for the sftp group: port 1–65535; host requires user name, host key fingerprint and a password or private key; an unparsable private key is rejected; an encrypted key is checked with the new passphrase or, when the passphrase is kept, the stored one, in tests/BotFarm.Core.UnitTests/Services/AppSettingsValidatorTests.cs
- [X] T032 [P] [US2] `AppSettingsProtector` tests: round trip, a value protected for another purpose fails, in tests/BotFarm.Core.UnitTests/Services/AppSettingsProtectorTests.cs
- [X] T033 [P] [US2] Service tests for secrets: Keep leaves the stored value, Replace protects the new one, Clear removes it, reset removes all secrets, in tests/BotFarm.Core.UnitTests/Services/AppSettingsServiceTests.cs
- [X] T034 [P] [US2] Update `SftpBackupStore` tests: `Setup` follows the current options after a save; an operation in progress keeps the options it started with; no `PrivateKeyPath`, in tests/BotFarm.Core.UnitTests/Services/SftpOptionsTests.cs and tests/BotFarm.IntegrationTests/Backups/SftpBackupStoreTests.cs
- [X] T035 [P] [US2] bUnit tests for the SFTP section: fields (port 22 and folder `botfarm-backups` shown as defaults, the others empty), the edited copy sent whole, Use default on port and folder, secret fields showing "Stored" with Replace and Clear, multi-line private key, field errors, reset confirmation, in tests/BotFarm.UnitTests/Components/BackupSettingsDialogTests.cs

### Implementation for User Story 2

- [X] T036 [US2] Implement `AppSettingsProtector` (purpose `BotFarm.AppSettings.v1`, sub-purpose `sftp`) in BotFarm.Core/Services/AppSettingsProtector.cs and register it
- [X] T037 [US2] Add the sftp group rules to BotFarm.Core/Services/AppSettingsValidator.cs, checking an encrypted private key with the passphrase from the same change or, when kept, the stored one
- [X] T038 [US2] Handle SFTP secrets in the provider and service: protect on Replace, unprotect on load, treat an unreadable secret as not stored and log its name, expose only `Has*` flags on the dashboard's copy of the SFTP document, in BotFarm.Core/Services/AppSettingsProvider.cs and BotFarm.Core/Services/AppSettingsService.cs
- [X] T039 [US2] Remove `PrivateKeyPath` and the `Sftp` configuration binding; add an `SftpOptions` setup filling from the provider, in BotFarm.Core/Services/SftpOptions.cs, BotFarm.Core/Services/AppSettingsOptions.cs and BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
- [X] T040 [US2] Make `SftpBackupStore` read `IOptionsMonitor<SftpOptions>`: snapshot `CurrentValue` at the start of each operation and compute `Setup` from the current value, in BotFarm.Core/Services/SftpBackupStore.cs
- [X] T041 [US2] Add the SFTP connection section to the dialog (host, port, user name, remote folder and host key fingerprint in the shared settings field wrapper; password, private key text area and passphrase with Stored/Replace/Clear) in BotFarm/Components/BackupSettingsDialog.razor and BotFarm/Components/BackupSettingsDialog.razor.cs
- [X] T042 [US2] Refresh the card's target and status after an SFTP save so Check connection uses the new connection, in BotFarm/Components/BackupCopiesCard.razor.cs
- [X] T043 [US2] Add SFTP section strings in all three languages to BotFarm/AdminLanguages/BotFarm/en-US.json, ru-RU.json and uk-UA.json

**Checkpoint**: Backup copies are configured entirely from the dashboard.

---

## Phase 5: User Story 3 - Keep SFTP credentials out of reach (Priority: P1)

**Goal**: SFTP secrets are unreadable in the database, logs, health output and pages.

**Independent Test**: Save a password, private key and passphrase; inspect the stored document, logs, health
output and dashboard HTML; none contain the values (quickstart §4 step 6).

### Tests for User Story 3

- [X] T044 [P] [US3] Integration test: after a save through the service, the `sftp` document holds only protected values that the default data protector cannot read without the purpose, in tests/BotFarm.IntegrationTests/Persistence/AppSettingsEncryptionTests.cs
- [X] T045 [P] [US3] Update the host secret exposure test to save secrets through the dashboard service and assert they appear in no log line, health response or rendered Backup copies card or dialog, in tests/BotFarm.IntegrationTests/Host/SftpSecretExposureTests.cs
- [X] T046 [P] [US3] Audit log tests: secret changes logged as `replaced`/`cleared`, an unreadable secret logged as an error naming it, never a value, in tests/BotFarm.Core.UnitTests/Services/AppSettingsAuditLogTests.cs

### Implementation for User Story 3

- [X] T047 [US3] Check that the settings documents, `SftpOptions` and every log call in the provider, service and `SftpBackupStore` contain no secret value, and that secrets appear in logs only as `replaced` or `cleared`, in BotFarm.Core/Services/AppSettingsProvider.cs, BotFarm.Core/Services/AppSettingsService.cs, BotFarm.Core/Services/SftpBackupStore.cs and BotFarm.Core/Services/SftpOptions.cs

**Checkpoint**: Secret handling is verified end to end.

---

## Phase 6: User Story 4 - Change the memory threshold and automatic restart interval (Priority: P2)

**Goal**: Administrators set the memory threshold and restart interval from the Application card.

**Independent Test**: Save a threshold and an interval; the memory bar and health check use the threshold and the
card shows "Restarts every" (quickstart §5).

### Tests for User Story 4

- [X] T048 [P] [US4] Validator tests for the app group: threshold 1–1,048,576 MB (0 and 1,048,577 rejected), interval 0–720 hours (720 accepted, 721 and -1 rejected), in tests/BotFarm.Core.UnitTests/Services/AppSettingsValidatorTests.cs
- [X] T049 [P] [US4] Update memory options tests: the named `MemoryCheckOptions` come from the provider, not configuration, and `MemoryHealthCheck` and `AppMemoryMetrics` see a saved value without restart, in tests/BotFarm.UnitTests/Extensions/MemoryCheckOptionsTests.cs and tests/BotFarm.UnitTests/Health/MemoryHealthCheckTests.cs
- [X] T050 [P] [US4] `PeriodicShutdownService` tests with `FakeTimeProvider`: an interval saved later counts from the save; a shorter interval already elapsed since start does not stop immediately; 0 never stops; changing from 0 starts the interval, in tests/BotFarm.UnitTests/HostedServices/PeriodicShutdownServiceTests.cs
- [X] T051 [P] [US4] bUnit tests: Application card pencil button between Refresh and Shutdown, "Restarts every" row with hours or Off, App settings dialog fields, errors, Default markers, the edited copy of the app document sent whole with its version, Use default (a field set to null) and reset, the warning that the saved settings were invalid and the defaults apply, in tests/BotFarm.UnitTests/Pages/DashboardMemoryRenderTests.cs and tests/BotFarm.UnitTests/Components/AppSettingsDialogTests.cs
- [X] T052 [P] [US4] Assert an anonymous request to `/dashboard` is redirected to sign-in, in tests/BotFarm.IntegrationTests/Host/AdminSignInTests.cs

### Implementation for User Story 4

- [X] T053 [US4] Add the app group rules (threshold 1–1,048,576 MB, interval 0–720 hours) to BotFarm.Core/Services/AppSettingsValidator.cs
- [X] T054 [US4] Replace the `MemoryCheckOptions` configuration binding and its positive-value startup validation with a named setup filling from the provider, in BotFarm/Extensions/HealthCheckExtensions.cs
- [X] T055 [US4] Fill `ScheduledJobsOptions.ShutdownEveryHours` from the provider's app group in the host setup added in T026, in BotFarm/Extensions/WebApplicationExtensions.cs
- [X] T056 [US4] Rework `PeriodicShutdownService` to read `IOptionsMonitor<ScheduledJobsOptions>`, wait for the interval or a change, and restart the interval from the change, in BotFarm/HostedServices/PeriodicShutdownService.cs
- [X] T057 [US4] Create `AppSettingsDialog` (memory threshold MB, restart every hours with 0 = off, both in the shared settings field wrapper; edits a copy of the app document and sends it whole with its version; shows the invalid-saved warning while the group is invalid; shared dialog behavior) in BotFarm/Components/AppSettingsDialog.razor and BotFarm/Components/AppSettingsDialog.razor.cs
- [X] T058 [US4] Add the Application card pencil button and "Restarts every" row, refreshing health after a save, in BotFarm/Pages/Dashboard.razor and BotFarm/Pages/Dashboard.razor.cs
- [X] T059 [US4] Add App settings strings in all three languages to BotFarm/AdminLanguages/BotFarm/en-US.json, ru-RU.json and uk-UA.json

**Checkpoint**: Health threshold and restarts are managed from the dashboard.

---

## Phase 7: User Story 5 - Raise the log level to investigate a problem (Priority: P2)

**Goal**: Administrators set the minimum log level from the Logs card; it applies immediately, survives restarts
and applies from the first log line.

**Independent Test**: Save Debug, see Debug lines, restart, see Debug from the first lines, reset (quickstart §6).

### Tests for User Story 5

- [X] T060 [P] [US5] `LogLevelController` tests: startup level from a valid local copy, else `Logging:LogLevel:Default`, else Information; a missing, unreadable or unknown local copy is ignored and reported once logging is up; save writes the copy atomically and updates both filters; reset deletes the copy; a database level different from the copy replaces it, in tests/BotFarm.UnitTests/Logging/LogLevelControllerTests.cs. An unusable copy is reported once; a missing one is the normal state and is not reported.
- [X] T061 [P] [US5] NLog rule tests: with the minimum level global value at Debug a Debug entry reaches `nlog-all.log`; at Info it does not; the value survives a reload of the configuration file; with the value at Debug, `Microsoft.AspNetCore` and `System.Net` Debug entries reach neither file; `Microsoft.*` Info entries still stay out of `nlog-own.log`, in tests/BotFarm.UnitTests/Logging/NLogConfigTests.cs
- [X] T062 [P] [US5] Integration tests: with a local copy at Debug in the data folder, a host started against an unreachable MongoDB writes Debug entries from its first log lines; without a copy it does not; a saved Debug level reaches the log export while category levels still apply, in tests/BotFarm.IntegrationTests/Host/LogLevelStartupTests.cs and TelemetryExportTests.cs
- [X] T063 [P] [US5] bUnit tests: Logs card pencil button and "Log level" row highlighted when saved; Log settings dialog lists the six levels, shows the settings file's level marked Default, saves the edited copy of the logging document, Use default (the level set to null), resets, warns when the saved settings were invalid, in tests/BotFarm.UnitTests/Components/LogSettingsDialogTests.cs and tests/BotFarm.UnitTests/Pages/DashboardLogsRenderTests.cs

### Implementation for User Story 5

- [X] T064 [US5] Add the logging group rule (six level names) to BotFarm.Core/Services/AppSettingsValidator.cs
- [X] T065 [US5] Implement `LogLevelController` (reads and writes `<data>/settings/log-level.json`, exposes the level in effect for the logging filter, sets the NLog `minLevel` global value and calls `ReconfigExistingLoggers`) in BotFarm/Logging/LogLevelController.cs
- [X] T066 [US5] Create the controller in `Program.Main` before the host is built, which sets the NLog global value before `UseNLog`, add a logging filter that reads the controller's level, register the instance in DI and attach it to the provider once the host is built, in BotFarm/Program.cs
- [X] T067 [US5] Add `Microsoft.*` and `System.*` rules with `maxlevel="Debug" final="true"` before all other rules, change the console and file rules to `minlevel="${gdc:item=minLevel:whenEmpty=Info}"`, and keep the `Microsoft.*` Info routing rule, in BotFarm/nlog.config
- [X] T068 [US5] Subscribe the controller to the provider's logging group: apply on save, reset and load, fixing the local copy when it differs from the database, in BotFarm/Logging/LogLevelController.cs
- [X] T069 [US5] Create `LogSettingsDialog` (level select in the shared settings field wrapper; edits a copy of the logging document and sends it whole with its version; shows the invalid-saved warning while the group is invalid; shared dialog behavior) in BotFarm/Components/LogSettingsDialog.razor and BotFarm/Components/LogSettingsDialog.razor.cs
- [X] T070 [US5] Add the Logs card pencil button and highlighted "Log level" row in BotFarm/Pages/Dashboard.razor and BotFarm/Pages/Dashboard.razor.cs
- [X] T071 [US5] Add Log settings strings in all three languages to BotFarm/AdminLanguages/BotFarm/en-US.json, ru-RU.json and uk-UA.json

**Checkpoint**: Log level is managed from the dashboard and applies from startup.

---

## Phase 8: User Story 6 - Settings files contain only what is still read (Priority: P3)

**Goal**: Shipped files no longer contain the moved settings; leftover values have no effect.

**Independent Test**: With `Backups__KeepOnServer` and `Sftp__Host` set, the defaults apply and copies are not
configured (quickstart §2).

### Tests for User Story 6

- [X] T073 [P] [US6] Update host startup tests: with SFTP and retention set only in configuration, copies are not configured and the defaults apply, in tests/BotFarm.IntegrationTests/Host/SftpStartupTests.cs
- [X] T074 [P] [US6] Cover that no moved options type is bound to configuration, in tests/BotFarm.Core.UnitTests/Services/AppSettingsOptionsTests.cs, tests/BotFarm.UnitTests/HostedServices/ScheduledJobsOptionsTests.cs and tests/BotFarm.UnitTests/Extensions/MemoryCheckOptionsTests.cs

### Implementation for User Story 6

- [X] T076 [P] [US6] Remove the `ScheduledJobs`, `Backups`, `Sftp` sections and `HealthChecks:Memory` from BotFarm/appsettings.json
- [X] T077 [P] [US6] Remove the `Sftp__*`, `Backups__*` and `HealthChecks__Memory__ThresholdMb` variables and the private key volume example from docker-compose.yml, and `SFTP_*`, `BACKUPS_KEEP_*` and `MEMORY_THRESHOLD_MB` from .env.example

**Checkpoint**: Shipped files match the new behavior.

---

## Phase 9: Polish & Cross-Cutting Concerns

- [X] T078 [P] Replace the moved settings in the README configuration tables with a pointer to the dashboard cards and their defaults, in README.md
- [X] T079 [P] Rewrite the scheduling, retention and SFTP setup sections to describe the Backup settings dialog, the off switch and its recovery impact, and remove key-file instructions, in docs/backups.md
- [X] T080 [P] Describe the memory threshold, restart interval and log level dialogs in docs/monitoring.md
- [X] T081 Remove now-unused code and tests for configuration reading of the moved settings (search for `SectionName` uses of the four option types) across BotFarm.Core/ and BotFarm/
- [X] T082 Run the quickstart validation and record deviations, in specs/008-admin-app-settings/quickstart.md

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: depends on Setup; blocks all stories.
- **US1, US2, US4, US5**: each depends only on Foundational and can proceed in parallel, except where noted below.
- **US3**: depends on US2 (it verifies US2's secret handling).
- **US6**: depends on US1, US2 and US4 having removed their configuration bindings; T076 and T077 must not land
  before those stories, or installations would silently lose their values.
- **Polish**: after the stories it documents.

### Within-Story Notes

- US2 adds the SFTP section to the dialog created in US1 (T028); do US1's T028 first or create the dialog shell
  in US2 if it runs alone.
- US4's T055 extends the `ScheduledJobsOptions` setup created in US1's T026.
- US4 and US5 both edit `Dashboard.razor`; do T058 and T070 one after the other.
- Tests in each story are written first and fail before implementation.

### Parallel Opportunities

- T001–T004 in parallel.
- T005–T008 in parallel.
- Within each story, all tests marked [P] in parallel; then implementation, mostly sequential because tasks share
  the validator, provider and dialog files.
- After Foundational: US1, US4 and US5 can run in parallel with separate owners; US2 follows US1's dialog shell.

### Parallel Example: User Story 1

```text
T017 validator tests   T018 options tests   T019 retention tests   T021 nightly backup tests   T022 card/dialog tests
```

### Parallel Example: User Story 5

```text
T060 controller tests   T061 NLog rule tests   T062 startup integration test   T063 dialog/card tests
```

---

## Implementation Strategy

### MVP First (User Story 1)

1. Phases 1 and 2.
2. Phase 3 (US1): retention and schedule from the dashboard.
3. Stop and validate with quickstart §3.

### Incremental Delivery

1. US1: backup schedule, retention and off switch.
2. US2 + US3: SFTP connection with verified secret handling.
3. US4: memory threshold and restarts.
4. US5: log level.
5. US6: shipped file cleanup, once every binding is gone.
6. Polish: documentation and final quickstart run.
