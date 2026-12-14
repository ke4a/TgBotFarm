# Feature Specification: SFTP Backup Copies

**Feature Branch**: `[master]`

**Created**: 2026-11-28

**Status**: Draft

**Input**: User description: "Copy the database backups created by the application to an SFTP server off the main server. The operator configures the SFTP server's address and credentials once; after that, every backup is uploaded automatically. The dashboard shows whether copying works, where each backup is stored, and lets administrators restore, download and delete copies."

## User Scenarios & Testing

### User Story 1 - Configure the SFTP server (Priority: P1)

As the operator, I want to give the application the address, credentials and folder of an SFTP server once, in its configuration, so it can store backup copies there without any sign-in flow, and I want to see on the dashboard that the server is set up and reachable.

**Why this priority**: Nothing can be uploaded until a server is configured; this is the entry point of the feature.

**Independent Test**: Configure an SFTP server, start the application, and verify the dashboard's backup copies card shows the server and folder, and that checking the connection from the card reports success. Remove the configuration and verify the card says copies are not set up.

**Acceptance Scenarios**:

1. **Given** no SFTP server is configured, **When** an administrator opens the dashboard, **Then** the backup copies card says the server is not set up for backup copies, naming the setup guide, and backups stay on the server only.
2. **Given** an SFTP server is configured, **When** an administrator opens the dashboard, **Then** the card shows the server, the user name and the remote folder, never a password or key.
3. **Given** an SFTP server is configured, **When** an administrator chooses "Check connection", **Then** the application signs in, creates the remote folder if it is missing, confirms it can write there, and the card reports success, or the reason it failed.
4. **Given** the server presents a host key that does not match the configured fingerprint, **When** the application connects, **Then** it refuses to send anything, and the card and logs say the host key did not match.

---

### User Story 2 - Backups are copied automatically (Priority: P1)

As the operator, I want every backup the application creates to be copied to the SFTP server without any action from me, and to see in each bot's backup list where every backup is stored, so I know a copy survives if the server or its disk is lost.

**Why this priority**: An off-server copy of each backup is the purpose of the feature.

**Independent Test**: With a server configured, create a backup for a bot from the dashboard and let the nightly backup run, then verify both archives appear in the bot's remote folder with the same names, sizes and contents as on the server, and that the bot's backup list shows both as stored on the server and remotely.

**Acceptance Scenarios**:

1. **Given** a server is configured, **When** a backup for a bot is created, either by the nightly schedule or from the dashboard, **Then** that new archive is copied into that bot's folder inside the configured remote folder, keeping its name.
2. **Given** an archive has been copied and the copy matches the archive's size and content, **When** an administrator views that bot's backups, **Then** the backup's row shows it as stored on the server and remotely.
3. **Given** a copy fails, **When** the failure happens, **Then** the local archive is kept unchanged, the backup's row shows "Copy failed" with the reason and a "Copy now" action, and the bot's admin chat receives an alert naming the bot, the archive and the reason.
4. **Given** a backup's row shows "Copy failed", **When** an administrator chooses "Copy now", **Then** the archive is copied again and the row shows the outcome.
5. **Given** some of a bot's local archives have no remote copy, because their copy failed, they were created while no server was configured, or their copy was deleted, **When** the next backup for that bot is created, **Then** only the new archive is copied, and the others keep their status.
6. **Given** a server is configured and a local archive has no copy, **When** an administrator chooses "Copy now" on its row, **Then** that archive is copied and the row shows the outcome.
7. **Given** no server is configured, **When** a backup is created, **Then** it is kept locally exactly as today and no alert about copies is sent.

---

### User Story 3 - Restore from a remote copy (Priority: P2)

As the operator, I want to see and restore backups that exist only on the SFTP server from the dashboard, so I can recover a bot after the main server was lost or after its older backups were removed from the server, without copying files by hand.

**Why this priority**: Recovering after losing the server is the reason to keep an off-server copy, and it happens under pressure on a fresh installation, where manual file handling goes wrong most easily.

**Independent Test**: On a fresh installation with an empty backups folder and the same SFTP settings, open a bot's backups, verify its remote copies are listed as "SFTP only", restore the newest one, and verify the bot's database matches that backup.

**Acceptance Scenarios**:

1. **Given** a server is configured and a bot has remote copies that are not on the server, **When** an administrator views that bot's backups, **Then** those backups are listed with the others, sorted by date, and shown as "SFTP only".
2. **Given** a backup is shown as "SFTP only", **When** an administrator chooses "Restore" and confirms, **Then** the confirmation names the SFTP server as the source, the archive is downloaded to the server, and it is restored the same way as a local backup.
3. **Given** a backup was downloaded for a restore, **When** the restore finishes, **Then** the archive stays on the server as a local backup, subject to the server's retention, and its row shows it as stored on the server and remotely.
4. **Given** a downloaded archive does not match the size or content recorded for its remote copy, **When** the download finishes, **Then** the restore is not started, the downloaded file is removed, and the dashboard says the copy is damaged.
5. **Given** a backup is shown as "SFTP only", **When** an administrator chooses "Download", **Then** the archive is delivered through the dashboard.
6. **Given** the SFTP server cannot be reached, **When** an administrator views a bot's backups, **Then** the server's backups are listed as usual, with a note that the remote status is unavailable.

---

### User Story 4 - Know when copying stops working (Priority: P2)

As the operator, I want to be told when copies start failing because the SFTP server rejects the credentials, presents a different host key or cannot be reached, so I can fix it before backups go uncopied for long.

**Why this priority**: Credentials expire and servers move; a silent failure would leave the operator believing copies exist.

**Independent Test**: Configure a wrong password, create a backup, and verify the card shows the failure with its reason, the bot's admin chat gets one alert, a second backup sends no new alert, and after the configuration is fixed and the application restarted, the next backup is copied.

**Acceptance Scenarios**:

1. **Given** a server is configured, **When** it rejects the credentials or presents a host key that does not match, **Then** each affected bot's admin chat receives one alert naming the reason and what to fix, not one per archive, until a copy for that bot succeeds again.
2. **Given** copies are failing, **When** an administrator views the dashboard, **Then** the card shows when the last copy succeeded and when the last attempt failed and why.
3. **Given** copies were failing, **When** the problem is fixed, **Then** each bot's next backup is copied, and archives whose copy failed show "Copy failed" until an administrator chooses "Copy now".

---

### User Story 5 - Delete a backup from chosen places (Priority: P3)

As an administrator, I want to choose whether deleting a backup removes it from the server, from the SFTP server, or both, so an unwanted backup does not quietly live on in one of them.

**Why this priority**: Deliberate deletes are occasional, but they must do what the administrator expects.

**Independent Test**: For a backup stored in both places, delete it with both options ticked and verify it is gone from both; for another, untick the remote option and verify only the server's archive is removed and the row shows "SFTP only".

**Acceptance Scenarios**:

1. **Given** a backup is stored on the server and remotely, **When** an administrator chooses "Delete", **Then** a dialog offers "From the server" and "From the SFTP server", both ticked, and deletes the backup from the places that stay ticked when confirmed.
2. **Given** a backup is stored in only one place, **When** an administrator chooses "Delete", **Then** the dialog names that place and asks for a plain confirmation.
3. **Given** the administrator unticks both places, **When** the dialog is shown, **Then** it cannot be confirmed.
4. **Given** deleting the remote copy fails, **When** the administrator confirmed both places, **Then** the server's archive is still deleted, and the dashboard says the remote copy remains and why.
5. **Given** a backup was deleted from the SFTP server only, **When** later backups are created, **Then** that backup stays on the server only and is not copied again unless an administrator chooses "Copy now".

---

### Edge Cases

- If an upload is interrupted, for example by a network failure or the application stopping, no partial file is treated as a complete copy; the archive is not shown as copied, and an administrator can copy it with "Copy now".
- "Copy now" is not offered for an archive older than the bot's oldest remote copy when the bot already has as many copies as the remote limit allows, because retention would remove it right away.
- If the SFTP server's disk is full, the copy fails with a message saying the storage is full when the server reports it, and the local archive and its retention are unaffected.
- If someone deletes a bot's remote folder, the next copy creates it again.
- If an archive with the same name already exists in the bot's remote folder and matches its size and content, it is treated as copied and not uploaded again; if it does not match, it is replaced.
- Copying never delays or blocks the backup itself or the dashboard; one archive's failed copy does not stop the next.
- If the server lacks the free space to download a "SFTP only" backup, the restore or download fails before changing the bot's database, and the dashboard says why.
- A restore from the SFTP server and a delete of the same backup cannot run at the same time; the later action is rejected with a message.
- If the configuration is changed to another SFTP server or folder, copies are made there after the application restarts and only its copies are listed; files on the previous server are left there.
- Files in a bot's remote folder that the application did not create, apart from its own archives and their checksum files, are ignored and never deleted.

## Requirements

### Functional Requirements

- **FR-001**: The dashboard MUST show whether backup copies are set up and, when they are, the SFTP server, user name and remote folder, the last successful copy time, and the time and reason of the last failed copy when the latest attempt failed.
- **FR-002**: The SFTP server's host, port, user name, password or private key, host key fingerprint and remote folder MUST come from the application's configuration. The password, private key and key passphrase are secrets and MUST be kept out of tracked files.
- **FR-003**: The application MUST connect only to a server whose host key matches the configured fingerprint, and MUST refuse to send anything to a server whose key does not match. A configuration without a fingerprint MUST be treated as not set up.
- **FR-004**: An authenticated dashboard administrator MUST be able to check the connection from the dashboard: sign in, create the remote folder if it is missing, confirm it is writable, and see success or the reason for the failure.
- **FR-005**: The application MUST never show the password, private key or passphrase on the dashboard and MUST never write them to logs, telemetry, health output, error messages, alerts or bot backups.
- **FR-006**: While a server is configured, the application MUST copy every newly created backup archive, whether nightly or created from the dashboard, into a folder for its bot inside the configured remote folder, keeping the archive's name.
- **FR-007**: The application MUST treat a copy as complete only after it has been transferred over the protected SFTP connection and its size matches the local archive's, and MUST store the archive's checksum next to the copy so later downloads can be checked against it.
- **FR-008**: A failed or skipped copy MUST NOT change, delay the creation of, or remove the local archive, and MUST NOT change the server's retention.
- **FR-009**: The application MUST copy automatically only the archive a backup has just created. An archive without a copy, whether its copy failed, it was created while no server was configured, or its copy was deleted, MUST be copied only when an administrator chooses "Copy now" on its row, which MUST be available while a server is configured.
- **FR-010**: Each bot's backup list MUST show the backups on the server and, while a server is configured, the bot's remote copies, as one list sorted by date. Each row MUST show where the backup is stored: on the server and remotely, on the server only, "Copying" while its copy is queued or uploading, "SFTP only", or "Copy failed".
- **FR-011**: The application MUST read the remote part of a backup list when the list is refreshed, and when it is opened unless that part was read in the last 5 minutes and neither the bot's copies nor the location they are stored in was changed by the application since. When the SFTP server cannot be reached, the list MUST still show the server's backups, with a note that the remote status is unavailable.
- **FR-012**: An administrator MUST be able to restore and download a "SFTP only" backup from the dashboard. The application MUST download it to the server, check that it matches the size and content recorded for its remote copy, and restore it through the same process as a local backup. The downloaded archive MUST then be kept on the server as a local backup.
- **FR-013**: Deleting a backup stored in both places MUST let the administrator choose "From the server", "From the SFTP server" or both, with both ticked by default, and MUST NOT be confirmable with neither ticked. If deleting from one place fails, deleting from the other MUST still happen and the dashboard MUST report which copy remains.
- **FR-014**: The number of newest backups kept per bot MUST be read from the application's configuration as two separate limits, each from 1 to 365: one for archives on the server, defaulting to 7 when not set, and one for remote copies, defaulting to 30 when not set. At each bot's next backup or copy, the application MUST remove the bot's older archives from the server and its older copies from the SFTP server beyond their limits, and MUST remove remotely only files it created. When a limit is not a whole number from 1 to 365, the application MUST start with that limit's default and log a warning naming the setting, the value found, the allowed range and the default used. The dashboard MUST show both limits in effect.
- **FR-015**: When a copy fails, the application MUST send an alert to the bot's admin chat naming the bot, the archive and the reason. When the server rejects the credentials or its host key does not match, it MUST instead send one alert for the bot, and send no further copy alerts for that bot until a copy for it succeeds again.
- **FR-016**: When the SFTP settings are missing or incomplete, the application MUST start normally, keep backups local, and show on the dashboard that backup copies are not set up and why.
- **FR-017**: The application MUST log each connection check, copy, failed copy, retention removal, deletion, download and restore from the SFTP server, with the bot and archive where they apply and the administrator for actions taken on the dashboard, without any secret.
- **FR-018**: The setup documentation MUST describe the SFTP server the operator needs, how to read its host key fingerprint, the configuration settings, the retention settings, and how to restore a bot from the SFTP server on a fresh installation. It MUST warn that the SFTP settings must be kept somewhere off the main server.
- **FR-019**: Each verified copy MUST be counted in the bot's telemetry as a backup-uploaded event, so the monitoring dashboard marks when it happened, like backups and restores today.

### Key Entities

- **Remote Storage Settings**: The configured SFTP server: host, port, user name, password or private key with optional passphrase, host key fingerprint and remote folder. Kept in configuration; never stored by the application or shown with its secrets.
- **Copy Status**: The farm's shared record of copy outcomes: when the last copy succeeded, the archives whose latest copy attempt failed with the reason and time, and the bots already alerted about a rejected sign-in or host key.
- **Backup Copy**: A backup archive's copy on the SFTP server, belonging to one bot and matched to a backup by name, with the stored checksum used to confirm it is complete and undamaged.
- **Backup Archive**: An existing local backup of one bot's database, kept under the server's configured retention limit.
- **Backup**: What a row in a bot's backup list shows: one backup identified by its name, with a local archive, a remote copy, or both.

## Success Criteria

### Measurable Outcomes

- **SC-001**: An operator can set up backup copies with configuration alone, and the dashboard confirms the connection works without a restart beyond the one that loads the settings.
- **SC-002**: While the server is reachable and accepts the credentials, every backup created gets a complete copy with its checksum on the SFTP server without any administrator action.
- **SC-003**: After copying stops working, the operator is alerted no later than the next scheduled backup, and after the problem is fixed, each bot's next backup is copied again.
- **SC-004**: The SFTP password, private key and passphrase appear nowhere outside the application's memory and its configuration: not in logs, telemetry, health output, alerts, bot backups or dashboard page content.
- **SC-005**: The SFTP server being unreachable, full or misconfigured never causes a local backup to be missing or changed.
- **SC-006**: On a fresh installation, an operator who kept the SFTP settings can restore a bot from its newest remote copy using only the dashboard after configuring the settings.
- **SC-007**: Every deletion removes the backup from exactly the places the administrator chose, or the dashboard reports which copy remains.
- **SC-008**: A backup copy is uploaded again only when an administrator asks for it; deleted or failed copies never reappear on their own.

## Assumptions

- The existing authenticated dashboard users are the administrators; no separate role is introduced.
- One SFTP server and remote folder serve all bots; configuring a separate server per bot is out of scope.
- The operator provides the SFTP server, for example a VPS, a NAS or a hosted storage box, and an account that can create folders and write files in the remote folder. Plain FTP and FTPS are out of scope because they send credentials or files without SSH's protection or need extra setup.
- The operator reads the server's host key fingerprint once, for example with `ssh-keyscan` and `ssh-keygen -lf`, and puts it in the configuration; the application never trusts a key on first use.
- Settings changes, including the retention limits, take effect after the application restarts.
- Copy outcomes are platform-wide data kept in the application's shared control store.
- Copies are not encrypted by the application beyond what the SFTP connection provides in transit; encrypting archives before upload is out of scope.
- Only a fixed count of copies is kept remotely; keeping daily, weekly and monthly copies on separate schedules is out of scope.
- Other storage services are out of scope.
- The current deployment runs one application instance; coordinating copies across several instances is out of scope.
