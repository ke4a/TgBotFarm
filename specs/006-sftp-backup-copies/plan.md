# Implementation Plan: SFTP Backup Copies

**Branch**: `[master]` | **Date**: 2026-11-28 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/006-sftp-backup-copies/spec.md`

## Summary

The operator configures one SFTP server in a new `Sftp` configuration section: host, port, user name,
a password or private key, the server's host key fingerprint and a remote folder. `SftpBackupStore`
implements the neutral `IRemoteBackupStore` over SSH.NET. It checks the host key on every connection,
uploads each archive to a partial file, writes a checksum file and renames the copy into place, and
is the single place where SSH errors are translated.

After each successful backup, the backup service queues the archive it just created. A hosted copy
worker copies archives one at a time, verifies them, counts a `backup_uploaded` telemetry event,
applies the remote retention, and records the outcome in a `RemoteCopyStatus` record in the
`BotFarmControl` database. Only the new archive is copied automatically; anything else is copied only
with "Copy now". A rejected sign-in or mismatched host key alerts each bot once until a copy for it
succeeds.

Each bot's backup card merges local archives and remote copies into one list showing where each
backup is stored. Remote-only backups can be downloaded or restored through the shared download
routine and the existing restore. Deleting asks which places to delete from. A backup copies card on
the main dashboard shows the target, the latest outcomes and both retention limits, and checks the
connection on request. Both retention limits come from the `Backups` section. Research decisions are
in [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`)

**Primary Dependencies**:
- Existing: ASP.NET Core and Blazor Server, MudBlazor 9.14, MongoDB.Driver, FluentResults.
- New: `SSH.NET` 2026.0.1 (MIT), referenced by BotFarm.Core only.
- New test dependency: `Testcontainers` 4.17.0, the generic container package that
  `Testcontainers.MongoDb` already builds on, for an SFTP server container in the integration tests.

**Storage**:
- MongoDB: a `RemoteCopyStatus` collection in the existing `BotFarmControl` database, holding a single
  record created by the first copy outcome.
- Files: local archives stay in `<data>/backups/<BotName>/`; downloads are written there under a
  partial name first.
- SFTP server: copies in `<RemoteFolder>/<BotName>/`, each with a `.md5` checksum file.

**Testing**:
- NUnit 5 with NSubstitute. `IRemoteBackupStore` and `IRemoteCopyStatusStore` are substituted in the
  copy, list, delete, restore and retention tests.
- `SftpBackupStore` runs against a real SFTP server (`atmoz/sftp`) in Testcontainers in
  `BotFarm.IntegrationTests`.
- bUnit 2.15 for the backup copies card, the merged backup list and the delete dialog.
- Testcontainers MongoDB for the copy status store and host startup without SFTP settings.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service with a Blazor admin UI, plus bot plugin projects.

**Performance Goals**:
- Creating a backup does no SFTP work; it only queues the archive.
- Opening a backup card makes one SFTP connection that lists the bot folder and reads the small
  checksum files; failures or slowness leave the server's list on screen.
- Uploads and downloads stream from and to disk; archives are never held in memory whole.

**Constraints**:
- The SFTP password, private key and passphrase never appear in logs, telemetry, health output,
  alerts, backups or rendered pages (FR-005, SC-004).
- Nothing is sent to a server whose host key does not match (FR-003).
- A failed, skipped or slow copy never changes or delays local backups (FR-008, SC-005).
- The app starts without SFTP settings and with invalid retention values (FR-014, FR-016).
- Single application instance.

**Scale/Scope**:
- A handful of bots, with up to 365 copies per bot on the SFTP server.
- 1 collection, 1 SFTP store, 1 status service, 1 copy worker and queue, 1 dashboard card, 1 delete
  dialog, a merged backup list, and translations in 3 languages.
- Updates to `appsettings.json`, `docker-compose.yml`, `.env.example`, the README and the
  constitution.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | The SFTP store, status service and store, copy worker, retention and backup catalog live in BotFarm.Core next to the existing backup services. The backup copies card lives in BotFarm beside the main dashboard; the merged backup list and delete dialog live in BotFarm.Shared. Only BotFarm.Core gains a package; no new project references. | Pass |
| II. Secure configuration and access | The SFTP settings come from configuration; the password, key and passphrase come from environment variables, user secrets or a mounted key file, never tracked files. The host key is pinned. The connection check runs only for signed-in administrators. Logs carry reasons and targets, never secrets. | Pass |
| III. Behavior-focused tests | Unit tests use substitutes. The SFTP store and the status store run against disposable containers in the integration project, which CI runs separately; no test reaches a deployed service. | Pass |
| IV. Isolate and protect persistent data | Copy status is platform-wide control data, kept in `BotFarmControl`, which the amended principle allows. Per-bot databases and their backups never contain it. Restoring a remote copy ends in the existing restore. | Pass |
| V. Operable and recoverable services | The card shows the target and latest outcomes and checks the connection on request; failures alert the bot's admin chat; the README documents recovery on a fresh install and keeping the SFTP settings off the server. The copy worker stops with the host and never marks a partial copy complete. | Pass |
| Additional constraints: runtime dependencies | SSH.NET is the maintained managed SSH client; writing SFTP by hand is not an option. It has no native code. | Pass |
| Additional constraints: daily backup and retention | Server retention is configurable with a default of 7, so installations that set nothing behave as before; impact in [research.md](research.md#r10-configurable-retention-and-the-constitution). | Pass |
| Development workflow: persisted data and deployment | The status collection is created by the first copy outcome; rollback leaves it unused. | Pass |

The constitution (1.2.0) describes `BotFarmControl` as holding platform-wide data, such as the status
of backup copies, and a configurable server retention that defaults to seven archives.

## Compatibility and Rollback

- **Configuration**: The `Backups` and `Sftp` sections are optional. Without them, the server keeps 7
  archives per bot and backup copies are shown as not set up.
- **Archive dates**: Dates and retention order come from the `yyyyMMddHHmmss` archive name; existing
  archives keep their order.
- **Data**: The `RemoteCopyStatus` collection is created by the first copy outcome.
- **Rollback**: The previous version ignores the collection, the configuration sections and the
  remote copies.

## Project Structure

### Documentation (this feature)

```text
specs/006-sftp-backup-copies/
├── plan.md              # This file
├── research.md          # Phase 0 decisions
├── data-model.md        # Stored record, settings, backup locations and rules
├── quickstart.md        # Validation guide
├── contracts/
│   └── sftp-backup-copies.md  # Services, configuration, dashboard, logs and alerts
├── checklists/
│   └── requirements.md  # Spec quality checklist
└── tasks.md             # Phase 2 output (/speckit-tasks)
```

### Source Code (repository root)

```text
BotFarm.Core/
├── BotFarm.Core.csproj               # SSH.NET reference
├── Abstractions/
│   ├── IBackupCatalog.cs             # merged list, delete, download
│   ├── IBackupCopyQueue.cs           # request a copy in the background
│   ├── IBackupService.cs             # RestoreFromRemote
│   ├── IRemoteBackupStore.cs          # neutral list, upload, download, delete, check access
│   ├── IRemoteCopyStatusStore.cs      # copy outcomes and alerted bots
│   ├── IRemoteStorageStatusService.cs # status view and connection check
│   ├── IDiskSpace.cs
│   └── ILocalBackupHelperService.cs  # configured retention, archive paths, downloads
├── Models/
│   ├── BackupInfo.cs, BackupEntry.cs # backups and where they are stored
│   ├── BackupOperationFailure.cs     # the one failure reason enum and its English texts
│   ├── RemoteBackupCopy.cs
│   ├── RemoteCopyStatus.cs            # stored copy outcomes
│   ├── RemoteStorageView.cs           # status view
│   └── ReasonError.cs
├── Exceptions/RemoteStorageException.cs
├── Services/
│   ├── ArchiveChecksum.cs, BackupArchiveName.cs, BackupRetention.cs
│   ├── BackupCatalog.cs, BackupCopyWorker.cs, BackupOperationGate.cs, RemoteArchiveDownloader.cs
│   ├── RemoteStorageStatusService.cs  # status view and connection check
│   ├── SftpBackupStore.cs            # IRemoteBackupStore over SSH.NET; the one SSH error translation
│   ├── SftpOptions.cs                # the Sftp settings section
│   ├── SshTransientErrorClassifier.cs
│   ├── LocalBackupHelperService.cs, MongoDbBackupService.cs
│   ├── MongoClassMaps.cs             # RemoteCopyStatus map
│   └── MongoRemoteCopyStatusStore.cs
└── Extensions/ServiceCollectionExtensions.cs

BotFarm.Shared/
├── AdminLanguages/BotFarm.Shared/    # en-US, ru-RU, uk-UA strings
└── Components/
    ├── DashboardBackups.razor(.cs)   # merged list, location column, Copy now, remote status note
    └── DeleteBackupDialog.razor(.cs) # choose server, SFTP server or both

BotFarm/
├── Components/BackupCopiesCard.razor(.cs) # target, outcomes, limits, check connection
├── Pages/Dashboard.razor(.cs)        # hosts the card
├── AdminLanguages/                   # host strings in 3 languages
├── HostedServices/NightlyBackupService.cs # resolves BackupRetention at startup
└── appsettings.json                  # Backups and Sftp sections

docker-compose.yml, .env.example      # Sftp and Backups variables, private key mount
README.md                             # SFTP backup copies section
monitoring/grafana/dashboards/botfarm-dashboard.json # "Backup uploaded" annotation
.specify/memory/constitution.md       # 1.2.0

tests/
├── BotFarm.Core.UnitTests/           # archive names, retention, catalog, copy worker, status service,
│                                     # gate, downloader, backup service, secret-free logs
├── BotFarm.Shared.UnitTests/Components/ # backup list, delete dialog
├── BotFarm.UnitTests/                # backup copies card, nightly service startup warning
└── BotFarm.IntegrationTests/
    ├── Backups/SftpBackupStoreTests.cs # against an SFTP container
    ├── Persistence/                  # copy status store
    └── Host/                         # startup without SFTP settings, secret exposure
```

**Structure Decision**: Follow the existing layering. Storage-neutral logic and the SFTP
implementation sit in BotFarm.Core with the other backup services; the farm-wide card belongs to the
host's main dashboard; the per-bot backup list stays in BotFarm.Shared. No new projects.

## Complexity Tracking

No constitution violations to justify.
