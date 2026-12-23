# Feature Specification: Admin Action History

**Feature Branch**: `[master]`

**Created**: 2026-12-22

**Status**: Draft

**Input**: User description: "Admin action history. Record what administrators do: settings changes, bot on/off and retry, dropped pending updates, broadcasts, messages to a single chat, chat deletes and cleanups, bot profile changes, backup creation, copies, downloads, deletes and restores, sign-ins and the initial setup, Star refunds, and shutdowns. Each entry has the time, who did it, the bot, the target, the result and a short detail. Entries expire after 90 days. A read-only History page in the main navigation lists them newest first, with filters for bot, action type and problems only; each bot's dashboard links to it filtered to that bot. The filtered entries can be downloaded as a CSV file whose separator follows the browser's locale. Secrets, message texts and setting values are never recorded. Out of scope: scheduled restarts, nightly backups and other automatic work."

## User Scenarios & Testing

### User Story 1 - See what was done and how it ended (Priority: P1)

As an authenticated dashboard administrator, I want a history of administrator actions with who did them, when, and whether they worked, so I can find out why a bot, chat or backup is in its current state.

**Why this priority**: This is the feature's purpose; filters and export build on it.

**Independent Test**: Perform one action of each type in the Recorded actions table except Access, which User Story 3 covers, open the History page, and verify each has one entry with the right time, administrator, bot, target and result.

**Acceptance Scenarios**:

1. **Given** an administrator deleted a chat, **When** they open the History page, **Then** the newest entry shows the time, the administrator, the bot, the deleted chat and the result Done.
2. **Given** a broadcast reached 118 of 120 chats, **When** it finishes, **Then** its entry shows the result Partial with the number of chats reached, unreachable and failed, and does not contain the message.
3. **Given** a restore fails, **When** an administrator views its entry, **Then** it shows the result Failed with the reason.
4. **Given** an administrator confirms a shutdown, **When** the application is running again, **Then** the history contains the shutdown with the result Requested and the administrator who confirmed it.
5. **Given** an administrator saves a bot's settings with a new token, **When** they view the entry, **Then** it names the changed settings and says the token was replaced, without showing any value.
6. **Given** an administrator starts deleting a backup and cancels the confirmation, **When** they view the history, **Then** there is no entry for it.
7. **Given** an administrator restored a bot's backup, **When** they view the history, **Then** the entries made before the restore are still there, along with the restore itself.
8. **Given** more entries exist than fit on one page, **When** the administrator moves through the pages, **Then** every entry is reachable, newest first.

---

### User Story 2 - Narrow the history down (Priority: P2)

As an authenticated dashboard administrator, I want to filter the history by bot, action type and problems, so I can find the entries that matter among the rest.

**Why this priority**: The unfiltered list already answers most questions; filters matter as entries accumulate.

**Independent Test**: With entries for two bots, for the application itself and with different results, apply each filter alone and all together, and verify that only matching entries are listed.

**Acceptance Scenarios**:

1. **Given** entries for several bots, **When** the administrator selects one bot, **Then** only that bot's entries are listed.
2. **Given** entries that belong to no bot, such as sign-ins and shutdowns, **When** the administrator selects "App", **Then** only those are listed.
3. **Given** an action type and "Problems only" are both selected, **When** the list loads, **Then** it shows only entries of that type with the result Partial or Failed.
4. **Given** an administrator is on a bot's dashboard, **When** they choose History, **Then** the History page opens filtered to that bot.
5. **Given** no entry matches the filters, **When** the list loads, **Then** the page says that nothing matches.

---

### User Story 3 - Know who signed in (Priority: P2)

As an authenticated dashboard administrator, I want to see successful and failed sign-ins, so I can notice someone else using or trying to use the dashboard.

**Why this priority**: The dashboard controls every bot, and sign-ins explain who was behind the other entries.

**Independent Test**: Sign in correctly, with a wrong password, and with a user name that does not exist, and verify the three entries.

**Acceptance Scenarios**:

1. **Given** correct credentials, **When** an administrator signs in, **Then** the history shows a sign-in by that account with the result Done.
2. **Given** an existing account and a wrong password, **When** a sign-in is attempted, **Then** the history shows a Failed sign-in for that account.
3. **Given** an account that is locked out, **When** a sign-in is attempted, **Then** the entry is Failed and says the account is locked out.
4. **Given** a user name that matches no account, **When** a sign-in is attempted, **Then** the entry is Failed, shows the administrator as "Unknown", and the entered text appears nowhere in the history.

---

### User Story 4 - Download the history as CSV (Priority: P3)

As an authenticated dashboard administrator, I want to download the filtered history as a CSV file, so I can analyze it in a spreadsheet or keep it longer than the application does.

**Why this priority**: The page covers everyday use; the file serves occasional analysis and archiving.

**Independent Test**: Filter the history to a set larger than one page, download it, and verify the file has one row per matching entry and opens with readable Cyrillic text.

**Acceptance Scenarios**:

1. **Given** a filter matches more entries than one page shows, **When** the administrator chooses Download CSV, **Then** the file contains every matching entry, newest first, and no others.
2. **Given** two administrators use different interface languages and time zones, **When** both download the same entries, **Then** the files have the same columns and values.
3. **Given** a chat's name starts with `=`, **When** the file is opened in a spreadsheet application, **Then** the name is shown as text and not run as a formula.
4. **Given** a chat name contains commas, semicolons, quotes, line breaks or Cyrillic letters, **When** the file is opened, **Then** the name is intact and stays in its column.
5. **Given** no entry matches the filters, **When** the administrator views the page, **Then** Download CSV is unavailable.
6. **Given** a browser whose locale writes decimals with a comma, such as Russian, Ukrainian or German, **When** the administrator downloads the history, **Then** the columns are separated by semicolons; with a locale that writes them with a point, such as US English, they are separated by commas.

---

### Edge Cases

- An entry cannot be stored, for example because the database is unreachable: the action itself still completes and reports its own result; the application log gets an error naming the action that was not recorded.
- The administrator leaves the page while a broadcast is running: the broadcast finishes and its entry is recorded.
- The application stops while an action is running: that action might have no entry.
- The administrator closes the bot profile dialog while it is saving: texts saved before that are recorded; a photo or behavior settings change that was interrupted has no entry, because its outcome is unknown.
- Telegram gives no final answer to a refund, even after its repeated deliveries: the refund has no entry, and the application log has the error.
- Telegram answers a refund, but the notice in the admin chat cannot be updated for a moment: Telegram delivers the press again, and the refund can get another entry, Failed because it was already refunded or refused again. If the first answer was lost on the way, only the "already refunded" entry is there.
- A sign-in or the initial setup stops with an error before it has an outcome, for example because the database is unreachable: it has no entry, and the application log has the error.
- The history cannot be loaded: the page shows an error, also in place of the message for no entries, and Refresh tries again.
- A bot was removed from the installation: its entries stay until they expire and are listed while no bot is selected.
- A chat was deleted: its earlier entries keep its ID, and its name if it was known, until they expire.
- An entry has an action the running version does not know, after going back to an earlier version: the page shows its action code.
- The History page is opened with a bot in its address that is not installed: the page lists that bot's entries, if any.

## Requirements

### Recorded actions

| Action type | Actions | Target | Detail |
|-------------|---------|--------|--------|
| Settings | Bot, payment, backup, app and log settings saved; backup, app and log settings reset to default | Settings group | Names of the changed settings; secrets as replaced or cleared |
| Bot control | Bot turned on, turned off or retried; pending updates dropped | – | – |
| Messages | Broadcast; message to one chat | Chat, for a single message | Broadcast: chats reached, unreachable and failed |
| Chats | Chat deleted; unreachable chats cleaned up | Chat, for a single delete | Cleanup: chats deleted out of those found |
| Bot profile | Texts, photo or behavior settings changed; photo removed | Profile language, for texts | Names of the changed fields, and of those that failed |
| Backups | Backup created, copied to the SFTP server, downloaded, deleted or restored | Backup name | Places it was deleted from; whether a restore or download came from the SFTP server |
| Access | Sign-in; initial administrator account created | – | – |
| Refunds | Star donation refunded from the bot's admin chat | Telegram user ID of the donor | Number of Stars |
| Application | Shutdown from the dashboard | – | – |

### Functional Requirements

#### Recording

- **FR-001**: The system MUST record one entry for each action in the Recorded actions table that an administrator performs, except for the interrupted, unanswered and repeatedly delivered actions, and the sign-ins and setups stopped by an error, listed under Edge Cases. Settings groups saved together, and profile texts and behavior settings saved together, are separate actions.
- **FR-002**: Each entry MUST have the time, the administrator, the action and the result and, where they apply, the bot, the target, a detail as listed in the table, and the reason for a Partial or Failed result.
- **FR-003**: The result MUST be one of: Done, when everything the action covers succeeded; Partial, when only some of it did, including settings or a bot state that were saved but could not be applied; Failed, when none of it did; Requested, for a shutdown and for a backup copy, which finish after the action returns.
- **FR-004**: An action that never started MUST NOT be recorded: a cancelled confirmation, a change rejected because its values are invalid or outdated, a save or reset that changes nothing, a cleanup that finds no unreachable chat, a broadcast or cleanup whose chat list cannot be loaded, or an action refused because the bot or backup is busy, the bot is not configured, or the saved settings have not been read yet.
- **FR-005**: The administrator of an entry MUST be the dashboard account that performed the action or, for a refund, the Telegram user who confirmed it, shown with their name and ID and marked as a Telegram user.
- **FR-006**: A failed sign-in MUST name the account only when it exists; otherwise the administrator MUST be shown as "Unknown" and the entered user name MUST NOT be recorded.
- **FR-007**: Entries MUST NOT contain secrets, setting values, profile texts, or the text of broadcasts and messages.
- **FR-008**: A shutdown MUST be recorded before the application begins to stop.
- **FR-009**: A failure to record an entry MUST NOT prevent the action, fail it or change its result, and MUST be logged as an error. It may briefly delay the confirmation the administrator sees.
- **FR-010**: The history MUST be stored in the control database, separate from every bot's data, and MUST NOT be changed by a bot's backup or restore.
- **FR-011**: Entries MUST be removed automatically 90 days after they were made.
- **FR-012**: Entries MUST NOT be editable or removable from the dashboard.

#### History page

- **FR-013**: The dashboard MUST have a History page, linked in the main navigation after Health and available only to authenticated administrators.
- **FR-014**: The page MUST list entries newest first, in pages, with the time in the dashboard's display time zone, administrator, bot or "App" for entries without a bot, action with its target and detail, and result with its reason. Each result MUST be recognizable by its text as well as its color.
- **FR-015**: The page MUST offer three filters that combine: "Bot / App", for one bot or for "App"; one action type; and "Problems only" for Partial and Failed results. Changing a filter MUST return to the first page.
- **FR-016**: Each bot's dashboard MUST have a History link next to its Metrics link that opens the page filtered to that bot. The History link MUST be there even when the Metrics link is not.
- **FR-017**: The page MUST have a Refresh button and MUST show a message when there are no entries, and a different one when no entry matches the filters.
- **FR-018**: Actions, results and reasons the application words itself MUST be shown in the viewer's current interface language, including for entries made while another language was in use.

#### CSV export

- **FR-019**: The page MUST have a Download CSV button that downloads every entry matching the current filters, newest first. It MUST be unavailable when no entry matches.
- **FR-020**: The file MUST have a header row and the columns time, admin, bot, action, target, result and details, where details includes the reason for a Partial or Failed result. Entries without a bot MUST leave that column empty.
- **FR-021**: Apart from the separator, the file MUST NOT depend on the administrator's locale, interface language or time zone: times are in UTC in ISO 8601 form, and the header, actions, results, details and reasons use fixed English wording or codes.
- **FR-022**: The file MUST be UTF-8 text that spreadsheet applications recognize as UTF-8. Its columns MUST be separated by semicolons when the browser's locale writes decimals with a comma, and by commas otherwise, whatever the interface language. Names with commas, semicolons, quotes or line breaks MUST stay intact.
- **FR-023**: Text values that a spreadsheet application would run as a formula MUST be written so that they are shown as text. Numeric IDs, including negative chat IDs, MUST be written unchanged.

#### Documentation

- **FR-024**: The documentation MUST describe the History page, what is and is not recorded, the 90-day limit, the CSV columns and how the separator is chosen.

### Key Entities

- **History entry**: One administrator action: time, administrator, bot if any, action, target if any, result, detail and reason. It never changes after it is made and expires after 90 days.
- **Administrator of an entry**: A dashboard account, a Telegram user who confirmed a refund, or "Unknown" for a sign-in with a user name that matches no account.

## Success Criteria

### Measurable Outcomes

- **SC-001**: Every action FR-001 covers produces exactly one entry with the correct administrator, bot, target and result.
- **SC-002**: For any entry, an administrator can tell who did what, to which bot, and whether it worked, from the History page alone. For a Requested entry, the page shows that the action was started.
- **SC-003**: No secret, setting value, message text, profile text or unrecognized sign-in name appears in any entry or downloaded file.
- **SC-004**: Restoring any backup of any bot leaves every history entry in place.
- **SC-005**: While the history cannot be written, every administrator action still completes with the same result as before.
- **SC-006**: A downloaded file has exactly one row for each entry that matches the filters, and all its values open as text, numbers or times, never as formulas.

## Assumptions

- The dashboard has a single administrator role; every authenticated administrator can see and download the whole history.
- The history starts empty; earlier actions are not imported from the application log.
- The 90-day limit is fixed. Administrators who need entries longer download them.
- The application log keeps its current entries; the history does not replace it.
- Automatic work is not recorded: scheduled restarts, nightly backups and their copies, and retention cleanup. Actions of chat administrators in a bot's own dialogs are not recorded either.
- Viewing pages, logs and chat details, refreshing, checking the SFTP connection, signing out, downloading logs or the history itself, and changing the interface language or theme are not recorded.
- A requested backup copy's final outcome is shown on the bot's Backups card, not in the history.
- Every failed sign-in is recorded, so repeated attempts by an outsider appear as separate entries.
- Entries identify the chat or Telegram user an action concerned but hold no other bot data, so they are platform control data.
- Text search, date-range filters, live updates and other export formats are out of scope.
- The browser's locale usually matches the regional settings a spreadsheet application uses. Where it does not, the administrator uses the application's import function to split the columns.
