# Implementation Plan: Admin-Managed App Settings

**Branch**: `[master]` | **Date**: 2026-12-10 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/008-admin-app-settings/spec.md`

## Summary

The backup schedule and retention, the nightly backup switch, the SFTP connection, the memory threshold, the
restart interval and the log level move into an `AppSettings` collection in the `BotFarmControl` database, one
document per settings group. SFTP secrets are encrypted with the host's data-protection key ring, as bot tokens
are. Administrators edit each group from a dialog opened by a pencil button on the Backup copies, Application and Logs
cards of the main dashboard.

An `AppSettingsProvider` in BotFarm.Core keeps a snapshot of the stored groups, merges in the built-in defaults,
and fills the existing options types (`BackupRetentionOptions`, `SftpOptions`, `ScheduledJobsOptions`,
`MemoryCheckOptions`) through `IConfigureOptions` setups with change token sources. Readers move to
`IOptionsMonitor` and react to changes: the nightly backup and periodic shutdown services re-arm their timers,
retention and SFTP read the current value per operation. None of these options are bound to configuration any
more; leftover keys in configuration have no effect.

The log level is applied by a `LogLevelController` that reads a local copy in `<data>/settings` while the host is
built, so the level applies from the first log line. It drives both filters that decide what is written: the NLog
rules, whose minimum level becomes an NLog global value instead of a fixed `Info`, and a logging filter that
reads the controller's current level, which the OpenTelemetry log export follows. Without a saved level, both use
the default level from the settings file's `Logging` section. Research decisions are in
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`)

**Primary Dependencies**:
- Existing: ASP.NET Core and Blazor Server, ASP.NET Core Data Protection, MudBlazor, MongoDB.Driver, SSH.NET,
  NLog.Web.AspNetCore.
- No new packages.

**Storage**: MongoDB. A new `AppSettings` collection in `BotFarmControl` with four documents (`backups`, `sftp`,
`app`, `logging`). A local copy of the saved log level in `<data>/settings/log-level.json`.

**Testing**:
- NUnit with NSubstitute for unit tests; `FakeTimeProvider` for the backup and shutdown schedules;
  `EphemeralDataProtectionProvider` where real protection is needed.
- bUnit for the three cards and dialogs.
- Testcontainers MongoDB in `BotFarm.IntegrationTests` for the store, encryption at rest and host startup.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service with a Blazor admin UI, plus bot plugin projects.

**Performance Goals**:
- Reading a setting stays an in-memory options lookup.
- A save is one validated MongoDB write per group, then an in-memory snapshot swap and change signal.

**Constraints**:
- SFTP secrets never appear in plain form in MongoDB, logs, configuration, health output or rendered pages
  (FR-017, SC-003); they are never put into `IConfiguration`.
- The application always starts: an unreachable database or an unreadable saved value falls back to defaults.
- The log level applies before the host's services exist (FR-024).
- Single application instance.

**Scale/Scope**:
- 4 stored documents.
- 1 provider, store, service and protector; 4 options setups.
- 1 log level controller in the host.
- 3 dialogs and 3 card changes, translations in 3 languages.
- Removal of the configuration binding for 4 option types and of `SftpOptions.PrivateKeyPath`; updates to
  `appsettings.json`, `nlog.config`, `docker-compose.yml`, `.env.example`, the README and the docs.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | Store, provider, protector, validation, service and the options setups for Core-owned options live in BotFarm.Core. Host-owned options (`ScheduledJobsOptions`, `MemoryCheckOptions`) get their setups in BotFarm, reading the provider's snapshot. The dialogs live in BotFarm/Components next to the cards they belong to, since the main dashboard is a host page. No new project references. | Pass |
| II. Secure configuration and access | Settings reach readers as options filled from a store-backed service, which the principle allows. SFTP secrets are encrypted at rest and never reach `IConfiguration`, logs or pages; the dialog only accepts them. Editing uses the existing authenticated dashboard. Credentials leave `docker-compose.yml`, `.env.example` and `appsettings.json`. | Pass |
| III. Behavior-focused tests | Unit tests with substitutes cover validation, defaults, precedence, change signals, rescheduling, the log level controller and the dialogs. The store gets Testcontainers integration coverage like the other control stores. No live SFTP, Telegram or deployed MongoDB. | Pass |
| IV. Isolate and protect persistent data | Settings are platform-wide data in `BotFarmControl`, which the principle names for this purpose. Per-bot databases, backups and restores are untouched. | Pass |
| V. Operable and recoverable services | The app starts on defaults when settings cannot be read and retries in the background. Turning the nightly backup off is confirmed and shown on the card, as the amended constraint requires. Unreadable saved values are logged as errors; leftover configuration keys have no effect and are not logged. A lost key ring is recovered by re-entering the SFTP connection on the dashboard. | Pass |
| VI. Simplest design that meets the spec | Each settings group is one nullable record that the dialogs edit as a copy and send whole, so there is no per-field patch model. There is one change token per group, and one `Apply` that swaps a group's snapshot. The log export's level is a single filter delegate over the current level, not a provider of its own. Leftover configuration keys are ignored without warnings, so no code detects them. Only unreadable or invalid saved groups, which normal operation can produce, fall back to the defaults. | Pass |
| Additional constraints: daily backup | The nightly backup stays on by default; turning it off is an explicit, visible administrator choice (constitution 1.3.0). Retention defaults stay 7 and 30. | Pass |
| Development workflow: persisted data and deployment | Upgrading needs the moved values entered once on the dashboard; until then the Backup copies card shows copies as not configured. Rollback is covered below. | Pass |

**Post-design re-check (after Phase 1)**: Still passing. Shared contracts that change, all with every caller in
this repository:
- `BackupRetention` reads current values on each access instead of once.
- `IRemoteBackupStore.Setup` reflects the current SFTP settings instead of startup values.
- `SftpOptions.PrivateKeyPath` is removed.
- `ScheduledJobsOptions` gains `NightlyBackupEnabled`; its startup validator is replaced by save-time validation.
- `IAppSettingsService` is new.

## Compatibility and Rollback

- **Configuration**: `Backups:*`, `ScheduledJobs:*`, `Sftp:*` and `HealthChecks:Memory:ThresholdMb` are no longer
  read; a value still set has no effect and is not logged. `Logging:*` keeps working and supplies the
  log level's default.
- **Upgrade**: After the upgrade the defaults apply and backup copies are not configured until the SFTP connection
  is entered on the dashboard.
- **Logging output**: The console and log files now follow `Logging:LogLevel:Default` instead of a fixed `Info`.
  Production's default is `Information`, so its output is unchanged; development's `appsettings.Development.json`
  sets `Debug`, so development logs gain the application's Debug messages. `Microsoft.*` and `System.*` messages at
  Debug and below are never written to the console or files, and the NLog rule that keeps `Microsoft.*` Info
  messages out of `nlog-own.log` stays.
- **Data**: The `AppSettings` collection is created on the first save; `<data>/settings` on the first log level
  save.
- **Rollback**: The previous version reads these settings from configuration and ignores the collection and the
  local file. Keep the old environment values until the upgrade is confirmed, or put them back before rolling
  back.

## Project Structure

### Documentation (this feature)

```text
specs/008-admin-app-settings/
├── plan.md              # This file
├── research.md          # Phase 0 decisions
├── data-model.md        # Stored documents, defaults, validation, change rules
├── quickstart.md        # Validation guide
├── contracts/
│   └── app-settings.md  # Service, options, dashboard, logging and configuration contract
├── checklists/
│   └── requirements.md  # Spec quality checklist
└── tasks.md             # Phase 2 output (/speckit-tasks)
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/
│   ├── IAppSettingsService.cs        # new: read, save, reset per group; audit logs
│   └── IAppSettingsStore.cs          # new: read all, versioned replace, delete
├── Extensions/ServiceCollectionExtensions.cs  # settings registrations; no configuration binding
├── Models/AppSettings*.cs            # new: group documents, secret changes, save results
└── Services/
    ├── AppSettingsDefaults.cs        # new: built-in defaults in one place
    ├── AppSettingsValidator.cs       # new: rules reused from the old option validators
    ├── AppSettingsProtector.cs       # new: data-protection wrapper for SFTP secrets
    ├── AppSettingsProvider.cs        # new: document per group, load, change tokens
    ├── AppSettingsOptions.cs         # new: setups for BackupRetentionOptions and SftpOptions
    ├── MongoAppSettingsStore.cs      # new
    ├── BackupRetention.cs            # reads IOptionsMonitor per access
    ├── BackupRetentionOptions.cs     # configuration setup removed
    ├── SftpOptions.cs                # PrivateKeyPath removed
    └── SftpBackupStore.cs            # IOptionsMonitor, current Setup

BotFarm/
├── Program.cs                        # creates the log level controller, adds its logging filter
├── nlog.config                       # rule minimum level from an NLog global value
├── Logging/LogLevelController.cs     # new: local copy, NLog global value, current level for the filter
├── appsettings.json                  # moved sections removed
├── Extensions/
│   ├── WebApplicationExtensions.cs   # scheduled jobs options from the provider
│   └── HealthCheckExtensions.cs      # memory options from the provider
├── HostedServices/
│   ├── AppSettingsStartupService.cs  # new: load, retry
│   ├── NightlyBackupService.cs       # re-arms on change; off switch
│   ├── PeriodicShutdownService.cs    # re-arms on change, counted from the save
│   └── ScheduledJobsOptions.cs       # NightlyBackupEnabled; validator removed
├── Components/
│   ├── BackupCopiesCard.razor(.cs)   # edit button, Nightly backup row
│   ├── BackupSettingsDialog.razor(.cs) # new
│   ├── AppSettingsDialog.razor(.cs)  # new
│   └── LogSettingsDialog.razor(.cs)  # new
├── Pages/Dashboard.razor(.cs)        # edit buttons, Restarts every and Log level rows
└── AdminLanguages/BotFarm/           # en-US, ru-RU, uk-UA strings

docker-compose.yml, .env.example      # moved variables removed
README.md, docs/backups.md, docs/monitoring.md  # settings tables point to the dashboard

tests/
├── BotFarm.Core.UnitTests/Services/  # validator, provider, options setups, protector, retention, SFTP store
├── BotFarm.UnitTests/
│   ├── HostedServices/               # nightly backup, periodic shutdown, startup service
│   ├── Components/                   # cards and dialogs
│   └── Logging/                      # LogLevelControllerTests.cs; NLogConfigTests.cs (Debug reaches files)
└── BotFarm.IntegrationTests/
    ├── Persistence/                  # store, concurrency, encryption at rest
    └── Host/                         # startup with leftover keys ignored, log level from the local copy
```

**Structure Decision**: Follow the existing layering. Settings storage and logic sit in BotFarm.Core next to the
bot settings and the other control stores; host-owned options and the main dashboard's dialogs stay in BotFarm.
No new projects.

## Complexity Tracking

No constitution violations to justify.
