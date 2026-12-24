# Feature Specification: Admin-Managed App Settings

**Feature Branch**: `[master]`

**Created**: 2026-12-10

**Status**: Implemented

**Input**: User description: "Admin-editable app settings. The backup schedule and retention, the nightly backup on/off switch, the SFTP connection, the memory health threshold, the automatic restart interval and the minimum log level are set on the admin dashboard and stored in the control database; the settings file and environment do not set them, and built-in defaults apply until an administrator saves a value. The log level's default stays the level the settings file sets. Changes apply without a restart; each dialog shows which values are defaults, records who saved last and when, and offers Reset to default. Each card on the main dashboard page that shows these values gets an edit button that opens its settings dialog. A log level set on the dashboard persists across restarts until someone resets it, and applies from the first log line at startup."

## User Scenarios & Testing

### User Story 1 - Change backup schedule and retention from the dashboard (Priority: P1)

As an authenticated dashboard administrator, I want to change when the nightly backup runs, whether it runs at all, and how many backups are kept on the server and on the SFTP server, so I can adjust backups without editing files on the server or restarting the application.

**Why this priority**: Retention and schedule are the settings administrators change most often.

**Independent Test**: On the main dashboard, open the backup settings from the Backup copies card, change the backup time and both retention counts, save, and verify the card shows the new values and the next nightly backup runs at the new time and keeps the new number of archives, without a restart.

**Acceptance Scenarios**:

1. **Given** no backup settings have been saved, **When** an administrator opens the Backup settings dialog, **Then** every field shows its built-in default, marked as the default.
2. **Given** the Backup settings dialog is open, **When** the administrator saves a new backup time and time zone, **Then** the next nightly backup is scheduled for the new time in the new time zone, and the Backup copies card's "Nightly backup" row shows it, such as "05:00 Europe/Berlin".
3. **Given** the administrator saves new retention counts, **When** the next backup cleanup runs, **Then** it keeps the new number of archives on the server and copies on the SFTP server for each bot, and the card shows the new counts.
4. **Given** the administrator enters a retention count outside 1–365, a backup time not in 24-hour HH:mm form, or an unknown time zone, **When** they save, **Then** the save is rejected with a message naming the field and the allowed values, and the current settings stay in effect.
5. **Given** some schedule and retention settings were saved, **When** the administrator chooses the Schedule and retention section's Reset section and confirms, **Then** those settings return to their built-in defaults and are shown as defaults, the dialog stays open, and the SFTP connection and any edits made in its section are unchanged.
6. **Given** the nightly backup is on, **When** the administrator turns it off and confirms that no automatic backups will be made, **Then** no nightly backup runs, the "Nightly backup" row shows a highlighted "Off", and manual backups from the bot dashboards still work.
7. **Given** the nightly backup is off, **When** the administrator turns it on, **Then** the next nightly backup runs at the configured time.
8. **Given** no backup settings have been saved, **When** the administrator changes only the backup time and saves, **Then** only the backup time is marked as saved and every other field still shows its default marked "Default".
9. **Given** the backup time was saved, **When** the administrator chooses Use default on that field and saves, **Then** the backup time returns to 05:00 marked "Default".

---

### User Story 2 - Set up the SFTP connection from the dashboard (Priority: P1)

As an authenticated dashboard administrator, I want to enter and change the SFTP connection used for backup copies, including its credentials, so I can set up off-site copies without putting credentials in a file on the server.

**Why this priority**: The SFTP connection holds credentials; managing it on the dashboard keeps them out of the server's files and matches how bot tokens are managed.

**Independent Test**: On an installation with no saved SFTP connection, enter a host, user name, folder, host key fingerprint and password or private key in the Backup settings dialog, save, use the existing Check connection button, and verify the next backup is copied to the SFTP server, without a restart.

**Acceptance Scenarios**:

1. **Given** no SFTP connection has been saved, **When** an administrator views the Backup copies card, **Then** it shows backup copies as not configured, naming the first missing setting.
2. **Given** the Backup settings dialog is open, **When** the administrator saves a complete SFTP connection, **Then** the Backup copies card shows copies as set up, Check connection tests the new connection, and the next backup copy uses it.
3. **Given** a password, private key or passphrase is stored, **When** an administrator opens the dialog, **Then** each such field shows only that a value is stored, with options to replace or clear it, and never shows the value.
4. **Given** the administrator saves without touching a stored secret, **When** the save completes, **Then** the stored secret is kept unchanged.
5. **Given** the administrator enters a port outside 1–65535, or saves a host without a user name, a host key fingerprint, or a password or private key, **When** they save, **Then** the save is rejected with a message naming the field, and the current connection stays in effect.
6. **Given** an SFTP connection was saved, **When** the administrator chooses the SFTP connection section's Reset section and confirms (a confirmation that names the stored credentials), **Then** the stored connection, including its secrets, is removed, backup copies are shown as not configured, the dialog stays open, and the schedule and retention settings and any edits made in their section are unchanged.
7. **Given** the administrator edited both sections, **When** the schedule and retention are saved and the SFTP connection is rejected, **Then** the dialog says that the schedule and retention were saved and the connection was not, shows the reason under the rejected fields, and closing the dialog still refreshes the Backup copies card.
8. **Given** the administrator enters a host key fingerprint that is not a SHA256 fingerprint (an MD5 colon form or a full `ssh-keygen` line), **When** they save, **Then** the save is rejected with a message that asks for the SHA256 fingerprint.

---

### User Story 3 - Keep SFTP credentials out of reach (Priority: P1)

As the operator of the server, I want SFTP credentials to be unreadable in the database, in logs and on the dashboard, so that a leaked database dump, log file or screenshot does not expose access to the backup server.

**Why this priority**: Storing credentials in the database is only acceptable if they are no easier to steal there than anywhere else.

**Independent Test**: Save a password, a private key and a passphrase, then inspect the stored records, application logs, health output and the dashboard's page content, and verify none of them contain any of the values.

**Acceptance Scenarios**:

1. **Given** SFTP secrets have been saved, **When** someone reads the stored settings directly from the database, **Then** no secret can be read without the application's protection keys.
2. **Given** settings are saved or reset, or fail to load, **When** the application logs the event, **Then** a save or reset names the group and the administrator who made it, a load failure names the group, and no secret value is ever logged. A rejected save is shown in the dialog and is not logged.

---

### User Story 4 - Change the memory threshold and automatic restart interval (Priority: P2)

As an authenticated dashboard administrator, I want to change the memory health threshold and how often the application restarts itself, so I can tune health alerts and restarts to how the server is behaving.

**Why this priority**: These settings change less often than backups.

**Independent Test**: Open the App settings dialog from the Application card, save a new memory threshold and a restart interval, and verify the memory bar and the next health check use the new threshold and the Application card shows "Restarts every" with the new interval, without a restart.

**Acceptance Scenarios**:

1. **Given** the App settings dialog is open, **When** the administrator saves a new memory threshold, **Then** the next health check and the Application card's memory bar use it.
2. **Given** the administrator saves a restart interval of N hours, **When** N hours have passed since the save, **Then** the application stops so its supervisor can restart it, and the Application card shows "Restarts every" with the interval in hours, for example "24 h".
3. **Given** the administrator saves a restart interval of 0, **When** the save completes, **Then** automatic restarts are off and the Application card shows "Restarts every" as off.
4. **Given** the administrator enters a memory threshold that is not a whole number of megabytes from 1 to 1,048,576, or a restart interval that is not 0 or a whole number of hours from 1 to 720, **When** they save, **Then** the save is rejected with a message naming the field.

---

### User Story 5 - Raise the log level to investigate a problem (Priority: P2)

As an authenticated dashboard administrator, I want to change the application's minimum log level from the dashboard and have it stay in effect across restarts, including for the messages logged while the application starts, so I can collect detailed logs of a problem, even one that happens at startup.

**Why this priority**: Detailed logs are needed only while investigating, but without this the only way to get them is to edit the settings file and restart.

**Independent Test**: Open the Log settings dialog from the Logs card, set the level to Debug, verify Debug messages appear in the log without a restart, restart the application and verify Debug messages from the start of the run are in the log, then reset to default and verify the settings file's level applies again.

**Acceptance Scenarios**:

1. **Given** the Log settings dialog is open, **When** the administrator saves a minimum level from Trace to Critical, **Then** messages at that level and above are logged from then on, without a restart.
2. **Given** a log level was saved, **When** the application restarts, **Then** the saved level applies from the first message the application logs, including messages logged before the database is reachable.
3. **Given** a log level was saved, **When** an administrator views the Logs card, **Then** its "Log level" row shows the level and is highlighted to show it differs from the default.
4. **Given** a log level was saved, **When** the administrator chooses Reset to default, **Then** the settings file's level applies from then on and after later restarts.

---

### User Story 6 - Settings files contain only what is read (Priority: P3)

As an operator, I want the shipped settings files to contain only settings the application reads, so I am not misled into editing values that have no effect.

**Why this priority**: These settings are set on the dashboard; listing them in the shipped files would invite edits that do nothing.

**Independent Test**: Check that the shipped settings file and container files set none of the settings managed on the dashboard, and that a value set in configuration for one has no effect.

**Acceptance Scenarios**:

1. **Given** the shipped settings file, compose file and environment example, **When** an operator reads them, **Then** none of them sets a setting managed on the dashboard.
2. **Given** an SFTP connection or retention count is set only in the settings file or environment, **When** the application starts, **Then** it ignores the value: the defaults apply and backup copies are shown as not configured until an administrator saves the connection on the dashboard.

---

### Edge Cases

- A group's saved settings become invalid later, such as a time zone this system no longer knows: the application uses the built-in defaults for that group, logs an error naming the group and the problem, and the dialog says the saved settings were invalid and the defaults apply.
- The database is unreachable when the application starts: built-in defaults apply, except the log level, which uses the last level saved on the dashboard; saved settings apply once they can be read.
- The local copy of the log level is missing, unreadable or names an unknown level: the settings file's level applies until the saved level is read from the database, and the local copy is rewritten from it.
- The local copy of the log level disagrees with the database: the database's level applies once read, and the local copy is updated to match.
- The log level is set above Information: save and reset entries are not written while it is; each dialog still shows who saved last and when.
- Two administrators edit the same dialog at once: the second save is rejected with a message that the settings changed, and the dialog shows the current values.
- The backup time is changed while a backup is running: the running backup finishes; the new time applies to the next run.
- The nightly backup is turned off while a backup is running: the running backup finishes; no later nightly backup runs until it is turned on.
- The nightly backup is off: existing archives and copies are kept as they are; retention cleanup runs only when a backup is made.
- The restart interval is shortened to a value that has already passed since the application started: the interval is counted from the save, so the application does not stop immediately.
- The SFTP connection is changed while a backup copy is in progress: the copy in progress finishes with the old connection; later copies use the new one.
- A saved value equals the built-in default: it still counts as saved until reset, so a later change of the built-in default does not change it.

## Requirements

### Functional Requirements

#### Storage and defaults

- **FR-001**: The system MUST store the settings named in this specification in the control database, separate from any bot's data.
- **FR-002**: Each setting MUST take its value only from the dashboard; a setting with no saved value MUST use its built-in default: nightly backup on at 05:00 UTC, 7 archives kept per bot on the server, 30 copies kept per bot on the SFTP server, SFTP port 22, SFTP remote folder "botfarm-backups", no SFTP connection, memory threshold 400 MB, automatic restarts off. The log level's default MUST be the default level the settings file sets.
- **FR-003**: The settings file and environment MUST NOT set any setting named in this specification other than the log level's default; a value set there MUST have no effect.
- **FR-004**: Saved settings MUST apply without an application restart, at the points described in the user stories.
- **FR-005**: The system MUST record, for each dialog, who last saved it and when, and show this in the dialog.
- **FR-006**: The system MUST log every save and reset as an Information entry, with the administrator, the group and the settings now saved, except secret values, which are logged only as replaced or cleared.
- **FR-007**: A save MUST be rejected when the dialog's settings changed after the dialog was opened.

#### Dashboard

- **FR-008**: The Backup copies, Application and Logs cards on the main dashboard page MUST each have an edit button in their header, next to Refresh, that opens that card's settings dialog.
- **FR-009**: Each dialog MUST show, for every setting, its current value and whether it is the default or was saved on the dashboard. A setting with no saved value MUST show its default value, editable, marked "Default"; settings without a default start empty.
- **FR-009a**: A setting the administrator did not set MUST stay on its default after a save, so a later change to the default applies to it. Each saved setting MUST offer a "Use default" action that shows the default again and, on save, removes the saved value; a setting without a default is cleared in its input instead.
- **FR-010**: Each dialog MUST offer Reset to default, which after confirmation removes that dialog's saved values so the defaults apply again. The Backup settings dialog MUST visibly separate its two sections and offer a separate "Reset section" in each, Schedule and retention and SFTP connection, each with its own confirmation (the SFTP one names the stored credentials it removes); a section reset MUST keep the dialog open, reload only that section and leave the other section's edits as they are.
- **FR-011**: A rejected save MUST name each invalid field and the allowed values, and MUST leave the current settings in effect.
- **FR-012**: Only authenticated dashboard administrators MUST be able to view or change these settings.

#### Backup settings

- **FR-013**: The Backup settings dialog MUST let administrators set the nightly backup time (24-hour HH:mm), its time zone (IANA ID), the number of archives kept per bot on the server, and the number of copies kept per bot on the SFTP server (each a whole number from 1 to 365).
- **FR-014**: The Backup settings dialog MUST let administrators turn the nightly backup off and on. Turning it off MUST ask for confirmation that names the consequence: no automatic backups are made.
- **FR-015**: The Backup copies card MUST show a "Nightly backup" row with the backup time and time zone or, while the nightly backup is off, a highlighted "Off" stating that no automatic backups are made.
- **FR-016**: The Backup settings dialog MUST let administrators set the SFTP host, port (1–65535), user name, remote folder, host key fingerprint, password, private key and private key passphrase. A saved connection with a host MUST also have a user name, a host key fingerprint, and a password or private key. The host key fingerprint MUST be the SHA256 fingerprint of the server's host key, as `ssh-keygen -lf` prints it: base64 of 32 bytes, with or without the `SHA256:` prefix (any case) and with or without padding; the connection to the server compares fingerprints with the same rules. When a save of the Backup settings dialog stores the schedule and retention but rejects the SFTP connection, the dialog MUST say so.
- **FR-017**: SFTP secrets (password, private key, passphrase) MUST be encrypted at rest with the same protection used for bot tokens, MUST never be shown back on the dashboard, and MUST each offer replace and clear actions; a save that leaves a secret untouched MUST keep it.
- **FR-018**: The existing Check connection button on the Backup copies card MUST test the connection currently in effect.

#### App settings

- **FR-019**: The App settings dialog MUST let administrators set the memory health threshold (a whole number of megabytes from 1 to 1,048,576) and the automatic restart interval (a whole number of hours from 1 to 720; 0 turns it off).
- **FR-020**: A new restart interval MUST be counted from the moment it is saved.
- **FR-021**: The Application card MUST show a "Restarts every" row with the interval, or that automatic restarts are off.

#### Log settings

- **FR-022**: The Log settings dialog MUST let administrators set the application's minimum log level to Trace, Debug, Information, Warning, Error or Critical.
- **FR-023**: The saved log level MUST replace the settings file's default level. Framework messages (`Microsoft.*`, `System.*`) below Information MUST NOT be written to the console or log files at any level; levels the settings file sets for specific log categories MUST still apply to exported logs.
- **FR-024**: The saved log level MUST stay in effect across restarts until reset, and MUST apply from the first message the application logs, before the database is reachable.
- **FR-025**: The system MUST keep a local copy of the saved log level in the application's data folder for use at startup; the level in the database MUST remain authoritative, and the local copy MUST be updated or removed whenever the level is saved or reset.
- **FR-026**: The Logs card MUST show a "Log level" row with the level in effect, highlighted when it was saved on the dashboard.

#### Documentation

- **FR-027**: The shipped settings file and the documentation MUST list none of the settings managed on the dashboard, and the documentation MUST describe where each is set on the dashboard and its default.

### Key Entities

- **App settings**: The values saved on the dashboard for the whole installation, grouped as backup schedule and retention, SFTP connection, app health and restart, and logging. Each group records who saved it last and when. A setting that is absent uses its default.
- **SFTP connection**: Host, port, user name, remote folder, host key fingerprint and, in protected form, password, private key and passphrase.
- **Local log level copy**: The last log level saved on the dashboard, kept in the application's data folder so it can apply before the database is reachable.

## Success Criteria

### Measurable Outcomes

- **SC-001**: An administrator can change every setting named in this specification from the dashboard, and see it take effect, without editing a file on the server or restarting the application.
- **SC-002**: The application reads no SFTP credentials from its settings file or environment, and backup copies succeed with a connection entered only on the dashboard.
- **SC-003**: No SFTP secret appears in the database in readable form, in any log, in health output or on any dashboard page.
- **SC-004**: After a restart with a dashboard-saved Debug level, the log contains Debug messages from the first message of that run.
- **SC-005**: Every invalid value an administrator can enter is rejected with a message naming the field, and no invalid value ever takes effect.
- **SC-006**: An installation whose settings file or environment sets dashboard-managed settings runs on the defaults until the values are saved on the dashboard.

## Assumptions

- The dashboard has a single administrator role; every authenticated administrator can change every setting. Access control is the main dashboard's existing sign-in requirement; the dialogs are reachable only from it.
- The dashboard accepts a private key's contents, not a path to a key file on the server; key files on the server are not used.
- Values set in an existing installation's settings file or environment are not imported; entering them once on the dashboard is the upgrade step.
- Settings needed before the dashboard is available or that hold deployment secrets stay in the settings file: the database connection, setup code, health API key, telemetry export address and headers, and webhook URL. The telemetry dashboard address and other built-in limits and timings are also out of scope.
- New retention counts apply at the next cleanup; archives beyond the new count are not removed at the moment of saving.
