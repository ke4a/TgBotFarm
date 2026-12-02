---

description: "Task list for SFTP Backup Copies"
---

# Tasks: SFTP Backup Copies

**Input**: Design documents from `/specs/006-sftp-backup-copies/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/sftp-backup-copies.md](./contracts/sftp-backup-copies.md), [quickstart.md](./quickstart.md)

**Tests**: Included. Constitution principle III requires focused behavior tests for every change.
Unit tests use substitutes; the SFTP store runs against an SFTP server container and the MongoDB
stores against a MongoDB container in the integration tests.

**Organization**: Tasks are grouped by user story so each story can be implemented and tested on
its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: Which user story the task belongs to (US1–US5)

## Path Conventions

The repository's own layout: `BotFarm.Core/`, `BotFarm.Shared/`, `BotFarm/` (host), `tests/<project>/`.

## Component Map

- `SftpBackupStore` (`IRemoteBackupStore`): the SFTP implementation over SSH.NET. It describes its own
  setup through `Setup`, pins the host key, uses the layout, upload order and checksum files of
  research R3, and is the single place where SSH errors become `RemoteStorageException`.
- `RemoteStorageStatusService` (`IRemoteStorageStatusService`): the status view from the store's
  `Setup` and the copy status, and the connection check.
- `MongoRemoteCopyStatusStore` (`IRemoteCopyStatusStore`): the single `RemoteCopyStatus` record, changed
  only with targeted, upserting updates.
- `BackupCopyWorker` (`IBackupCopyQueue`): copies each requested archive, one at a time, and sends
  every copy alert.
- `BackupCatalog` (`IBackupCatalog`): the merged list, deletes from chosen places, and downloads
  through `RemoteArchiveDownloader`.
- `BackupArchiveName`, `ArchiveChecksum`, `BackupRetention`, `BackupOperationGate`: dates and
  retention, checksums, retention limits, and the per-backup lock.
- `BackupCopiesCard`: the main dashboard's card for backup copies.

Research R16 lists the shared mechanisms. Reuse them; do not add a second implementation of any.

---

## Phase 1: Setup (Packages, Types and Configuration)

- [X] T001 Add `SSH.NET` 2026.0.1 to `Directory.Packages.props` and `BotFarm.Core/BotFarm.Core.csproj`, and `Testcontainers` 4.17.0 to `Directory.Packages.props` and `tests/BotFarm.IntegrationTests/BotFarm.IntegrationTests.csproj`.
- [X] T002 [P] Add `SftpOptions` (fields and defaults from data-model.md, section `Sftp`, `MissingSetting`, `Target`) in `BotFarm.Core/Services/SftpOptions.cs`.
- [X] T003 [P] Add `RemoteCopyStatus` and `BackupCopyFailure` in `BotFarm.Core/Models/RemoteCopyStatus.cs`, `RemoteStorageSetup` in `BotFarm.Core/Models/RemoteStorageSetup.cs`, and `RemoteStorageAvailability`, `LastCopyFailure` and `RemoteStorageView` in `BotFarm.Core/Models/RemoteStorageView.cs`.
- [X] T004 [P] Add `BackupOperationFailure` (values from data-model.md, including `HostKeyMismatch`) with `ToEnglishText()` in `BotFarm.Core/Models/BackupOperationFailure.cs`, `ReasonError<TReason>` in `BotFarm.Core/Models/ReasonError.cs`, and `RemoteStorageException` in `BotFarm.Core/Exceptions/RemoteStorageException.cs`.
- [X] T005 [P] Add `BackupEntry`, `BackupLocation`, `BackupLocations`, `RemoteListStatus`, `BackupList`, `BackupDeleteOutcome` and `BackupDeleteResult` in `BotFarm.Core/Models/BackupEntry.cs`; make `BackupInfo` a record and add `RemoteBackupCopy : BackupInfo` with `Md5` in `BotFarm.Core/Models/RemoteBackupCopy.cs`.
- [X] T006 [P] Add the interfaces from the contract: `IRemoteBackupStore`, `IRemoteCopyStatusStore`, `IRemoteStorageStatusService`, `IBackupCopyQueue`, `IBackupCatalog` and `IDiskSpace` in `BotFarm.Core/Abstractions/`. Doc comments state the contract only.
- [X] T007 Add the `Backups` section (`KeepOnServer: 7`, `KeepRemote: 30`) and the `Sftp` section (empty values, `Port: 22`, `RemoteFolder: "botfarm-backups"`) to `BotFarm/appsettings.json`. Leave `BotFarm/appsettings.Development.json` untouched.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Archive dates, retention, checksums, the lock, the SFTP store, the copy status store and
their registrations work and are tested.

### Tests for Phase 2

- [X] T008 [P] Add archive name, checksum, retention and gate tests in `tests/BotFarm.Core.UnitTests/Services/{BackupArchiveNameTests,ArchiveChecksumTests,BackupRetentionTests,BackupOperationGateTests}.cs`.
- [X] T009 [P] Update `tests/BotFarm.Core.UnitTests/Services/LocalBackupHelperServiceTests.cs`: dates from names, `.partial` files, configured cleanup, `FindArchivePath`, `PrepareDownloadPath`, `AddDownloadedArchive`, and `RemoveBackup` reasons with no alert.
- [X] T010 [P] Add SFTP store integration tests in `tests/BotFarm.IntegrationTests/Backups/SftpBackupStoreTests.cs` with an `atmoz/sftp:alpine` fixture that reads the container's host key fingerprint: upload with its checksum file and no `.partial`, replace, list (checksums, ignored files, date fallback, missing folder), download, delete, `CheckAccess`, private-key sign-in, wrong fingerprint sends nothing, wrong password, read-only folder, unreachable port.
- [X] T011 [P] Add `tests/BotFarm.Core.UnitTests/Services/{SftpOptionsTests,SshTransientErrorClassifierTests}.cs`.
- [X] T012 [P] Add copy status store integration tests in `tests/BotFarm.IntegrationTests/Persistence/MongoRemoteCopyStatusStoreTests.cs`, and update `MongoClassMapsTests.cs` and `CoreServicesDependencyInjectionTests.cs`.

### Implementation for Phase 2

- [X] T013 [P] Implement `BackupArchiveName`, `ArchiveChecksum`, `BackupRetention` (reading `Backups:KeepOnServer` and `Backups:KeepRemote`) and `BackupOperationGate` in `BotFarm.Core/Services/`, and give `NightlyBackupService` and `MongoDbBackupService` the retention.
- [X] T014 Update `LocalBackupHelperService` and `ILocalBackupHelperService` for name dates, configured cleanup, archive paths, downloads and reason-carrying deletes.
- [X] T015 Implement `SftpBackupStore` in `BotFarm.Core/Services/SftpBackupStore.cs` as in research R3, R6 and R7, including `Setup`, and `SshTransientErrorClassifier` in `BotFarm.Core/Services/SshTransientErrorClassifier.cs`.
- [X] T016 Map `RemoteCopyStatus` in `BotFarm.Core/Services/MongoClassMaps.cs` and implement `MongoRemoteCopyStatusStore` in `BotFarm.Core/Services/MongoRemoteCopyStatusStore.cs`.
- [X] T017 Register everything above in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`.

---

## Phase 3: User Story 1 - Configure the SFTP server (Priority: P1) 🎯 MVP

**Independent Test**: Quickstart scenarios 1–3.

- [X] T018 [P] [US1] Add `tests/BotFarm.Core.UnitTests/Services/RemoteStorageStatusServiceTests.cs`, `tests/BotFarm.UnitTests/Components/BackupCopiesCardTests.cs` and `tests/BotFarm.IntegrationTests/Host/SftpStartupTests.cs`.
- [X] T019 [US1] Implement `RemoteStorageStatusService` in `BotFarm.Core/Services/RemoteStorageStatusService.cs`, using only `IRemoteBackupStore` and `IRemoteCopyStatusStore`.
- [X] T020 [US1] Create `BotFarm/Components/BackupCopiesCard.razor(.cs)`, show it on `BotFarm/Pages/Dashboard.razor`, and add its strings and `BackupFailure.<Value>` strings in en-US, ru-RU and uk-UA.

---

## Phase 4: User Story 2 - Backups are copied automatically (Priority: P1)

**Independent Test**: Quickstart scenarios 4–6.

- [X] T021 [P] [US2] Add `tests/BotFarm.Core.UnitTests/Services/{BackupCopyWorkerTests,BackupCatalogListTests}.cs`, update `MongoDbBackupServiceTests.cs` and `BotEventMetricsTests.cs`, and update `tests/BotFarm.Shared.UnitTests/Components/DashboardBackups*.cs`.
- [X] T022 [US2] Implement `BackupCopyWorker` (hosted service and `IBackupCopyQueue`, `BotEvent.BackupUploaded`) and `BackupCatalog.List` in `BotFarm.Core/Services/`, and queue the new archive from `MongoDbBackupService.BackupDatabase`.
- [X] T023 [US2] Show the merged list, the "Stored in" column, **Copy now** and the remote-status note in `BotFarm.Shared/Components/DashboardBackups.razor(.cs)`, with strings in en-US, ru-RU and uk-UA.
- [X] T024 [P] [US2] Add the "Backup uploaded" annotation to `monitoring/grafana/dashboards/botfarm-dashboard.json`.

---

## Phase 5: User Story 3 - Restore from a remote copy (Priority: P2)

**Independent Test**: Quickstart scenarios 7–8 and section 4.

- [X] T025 [P] [US3] Add `tests/BotFarm.Core.UnitTests/Services/BackupCatalogDownloadTests.cs` and the restore tests in `MongoDbBackupServiceTests.cs`, including a copy with no checksum.
- [X] T026 [US3] Implement `RemoteArchiveDownloader`, `BackupCatalog.DownloadFromRemote` and `MongoDbBackupService.RestoreFromRemote` in `BotFarm.Core/Services/`.
- [X] T027 [US3] Enable **Restore** and **Download** for "SFTP only" rows in `BotFarm.Shared/Components/DashboardBackups.razor.cs`, with the SFTP restore confirmation string.

---

## Phase 6: User Story 4 - Know when copying stops working (Priority: P2)

**Independent Test**: Quickstart scenario 11.

- [X] T028 [P] [US4] Add worker tests: `AccessRejected` and `HostKeyMismatch` alert each bot once through `TryAddAlertedBotAsync`, and a successful copy clears the bot.
- [X] T029 [US4] Implement the once-per-bot alert in `BotFarm.Core/Services/BackupCopyWorker.cs`, telling the operator to fix the backup copy settings.

---

## Phase 7: User Story 5 - Delete a backup from chosen places (Priority: P3)

**Independent Test**: Quickstart scenario 9.

- [X] T030 [P] [US5] Add `tests/BotFarm.Core.UnitTests/Services/BackupCatalogDeleteTests.cs` and `tests/BotFarm.Shared.UnitTests/Components/DeleteBackupDialogTests.cs`.
- [X] T031 [US5] Implement `BackupCatalog.Delete`, `BotFarm.Shared/Components/DeleteBackupDialog.razor(.cs)` and its use in `DashboardBackups`, with strings in en-US, ru-RU and uk-UA.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [X] T032 [P] Add `tests/BotFarm.IntegrationTests/Host/SftpSecretExposureTests.cs`: the SFTP password and passphrase never appear in the status view, health output, exported telemetry, app logs or alerts.
- [X] T033 [P] Describe `BotFarmControl` as holding platform-wide data such as the status of backup copies, and the configurable server retention, in `.specify/memory/constitution.md` (1.2.0).
- [X] T034 [P] In `docker-compose.yml` and `.env.example`, pass `Sftp__Host`, `Sftp__Port`, `Sftp__UserName`, `Sftp__Password`, `Sftp__PrivateKeyPath`, `Sftp__PrivateKeyPassphrase`, `Sftp__HostKeyFingerprint`, `Sftp__RemoteFolder`, `Backups__KeepOnServer` and `Backups__KeepRemote` from `.env` like the other settings, with a commented example of mounting a private key file read-only. Remove every other backup-copy variable.
- [X] T035 [P] Write the README's "SFTP backup copies" section, covering research R14, and make every other README mention of backup copies match it (scheduled backups, data volume note, metrics markers, appsettings example, purpose list). One command per code block; current state only.
- [X] T036 Run `dotnet build BotFarm.sln` and fix any warning; search the repository (excluding `bin`, `obj`, `openwiki` and `specs`) for text about another storage service and remove it.
- [X] T037 Run each test project from section 1 of `specs/006-sftp-backup-copies/quickstart.md`, one at a time, and report any failure with its full output.
- [X] T038 Run the manual scenarios and the recovery section of `specs/006-sftp-backup-copies/quickstart.md` with a local SFTP container. Ask the user before starting, and report which scenarios were run and which were skipped.

---

## Dependencies & Execution Order

- Phases 1–7 and T032–T033 are done.
- T034–T036 can run in parallel; T036 follows them; T037 and T038 come last.

## Notes

- [P] tasks touch different files and have no dependencies on incomplete tasks.
- Doc comments describe purpose and current behavior only. Interface comments state the contract;
  mechanism notes go in the implementation's remarks.
- Pass exceptions to the logger. Never log or render the SFTP password, private key or passphrase,
  including in test failure messages.
- SSH.NET types and SFTP concepts stay in `SftpBackupStore`, `SftpOptions` and
  `SshTransientErrorClassifier`; core services use `IRemoteBackupStore.Setup`.
- Commit only when asked, directly to `master`.
