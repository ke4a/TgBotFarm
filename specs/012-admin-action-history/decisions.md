# Decisions: Admin Action History

Implementation decisions that are not in [plan.md](plan.md), deviations from it, and how review findings were
resolved, by phase of [tasks.md](tasks.md).

## Phase 1: Foundational

Implementer decisions:
- `AdminActions` holds the action codes and `All`, with nested `Types`, `Reasons` and `Details`.
- A detail is `AdminHistoryDetail(Code, Value)`. An empty `Details` list is left out of the document and reads
  back as empty.
- `AdminHistoryPage.TotalCount` is an `int`, like the table's `TotalItems`.
- `FindAsync` translates `MongoException` and `TimeoutException` only; a missing connection string is not turned
  into a `PersistenceException`.

Deviations from plan.md: none.

Review: no blockers.
- Should-fix: a refused second broadcast was logged as "already changing state". The `BotControlBusyException`
  message now covers any operation in progress.
- Spec issue: two rows of the results table in contracts/recording.md disagreed about a database failure during
  a backup action. `StoreUnavailable` now applies to all actions except backups, which keep their own reason.
- Nits left as they are: `RecordAsync` limits the write with both a token and `WaitAsync`, which also covers a
  driver call that does not react to the token; the first remarks sentence of `MongoAdminHistory`.
- For T042: the test must also fail for a code missing from `AdminActions.All`.

## Phase 2: Recording in services

Implementer decisions:
- `AppSettingsDocument.NamesOfSettingsDifferingFrom` compares two documents of a group.
- `SecretChanges` in `AppSettingsService` decides replaced or cleared for both the log and the history.
- Detail order: changed settings, then secrets; profile fields in field order; `telegram-error` last.
- A profile entry takes its reason and `telegram-error` from the first failed field.
- Texts saved before the profile dialog was closed give a `Done` entry that lists only the saved fields.
- A save or reset over an invalid stored group is recorded even without details, because it changes what is
  stored.
- Entries are recorded inside the locks of the settings services. While the history cannot be written, another
  action on the same bot or group can wait or be refused as busy for up to 5 seconds.

Deviations from plan.md: none.

Review: no blockers.
- Should-fix: a refund can get a second entry when Telegram delivers the press again because the notice could
  not be updated. Accepted by the user and added to the spec's edge cases; no code change.
- Spec issue: FR-004 and T017 disagreed about a bot settings save while the stored settings are unread. By the
  user's decision nothing is recorded; failed writes and an unreachable Telegram are recorded where they happen.
- Nits left as they are: entries recorded inside the locks; `SettingNames` next to `Describe` in
  `BotProfileService`; the reset of an invalid group has no details.
- Found while verifying: a new test waited out Telegram's retry delay for 120 seconds; it now uses a delay the
  client does not wait for.

## Phase 3: Recording in dashboard components

Implementer decisions:
- `AdminHistoryExtensions.RecordFailureAsync` in BotFarm.Shared builds the failed entry for the five components:
  reason from `AdminHistoryFailure.From`, nothing when refused, and `telegram-error`.
- `telegram-error` is also added to failed broadcasts and dropped updates, as the contract's general rule says.
- A backup delete that fails in both places takes the server's reason. A delete that throws has no places.
- `from: Sftp` is also on failed restores and downloads of an "SFTP only" backup.
- `BotEnabledControl` starts recording when the outcome is known, then reloads the card, then waits for the entry.
  A slow history does not keep the switch busy.

Deviations from plan.md: `AdminHistoryExtensions.cs` is not in the plan's file list.

Review: no blockers.
- Should-fix: `BotEnabledControl` recorded only after the Webhook card had reloaded from Telegram, so an entry
  could be late or lost. Fixed, with a test.
- Spec gap reported by the implementer: a broadcast or cleanup whose chat list cannot be loaded. By the user's
  decision nothing is recorded; added to FR-004, contracts/recording.md, T028 and T034, with a test.
- Nits left as they are: the unused `IAdminHistory` substitutes in `BotDashboardRenderTests` and
  `TestBotDashboardTests`; a chat name known only to the info dialog is not in a delete's entry; "Copy now" for
  an archive that is already queued gives a second `Requested` entry.
- For T039: a chat without any name is stored with an empty `TargetName`; the page must treat it as missing.

## Phase 4: History page

Implementer decisions:
- The pager texts `Common.Pager.*` are also in the `BotFarm` set, because the page's localizer does not read the
  shared set.
- The action cell reads `Action: target`, with one muted line per detail code and its values joined by commas.
- Every detail value is looked up as `History.Setting.<value>`; numbers have no text and are shown as they are.
- Settings group names are translated only for `settings.save` and `settings.reset`.
- Refresh stays enabled while loading. A newer load cancels the older one, which shows no error.
- `AdminHistoryTextTests` also fails for an action or type constant missing from `AdminActions.All`.

Deviations from plan.md: none.

Review: no blockers.
- Should-fix: a failed load of a later page made the table return to page 1 and load again by itself. The page now
  returns the last known total, so the table stays there and Refresh loads that page. Fixed, with a test.
- Spec gap reported by the implementer: what the table says after a failed load. By the user's decision it shows
  the load error instead of "No actions recorded yet"; added to the spec's edge cases, contracts/history-page.md,
  T039 and T041, with a test.
- Nit fixed: the SFTP fingerprint reason uses the words of the Backups card in Russian and Ukrainian.
- Nits left as they are: a cleared secret is "Очищено" in the history and "Удалить" in the settings dialog;
  `AdminHistoryTextTests` checks every language, although the key parity test already compares them.

## Phase 5: Filters and bot links

Implementer decisions:
- A filter change goes to the first page, which makes the table load by itself, or reloads when already there. Either
  way there is one load.
- A load replaced by a newer one is dropped even if its read finishes, so it cannot change the newer one's message
  or count.
- A filter change resets the remembered total, so a failed filtered load does not show the previous count.
- A new address changes only the bot filter; action type and "Problems only" stay.
- The History button is written directly in `BotDashboard.razor`, without a component of its own.

Deviations from plan.md: none.

Review: no blockers and nothing to fix.
- Nits left as they are: a bot chosen in the filter stays when History is clicked in the main navigation, because
  the address does not change; `History.Link` has the same text as `Nav.History`.

## Phase 6: Sign-ins and setup

Implementer decisions:
- The setup entry is stored before the automatic sign-in, so it is kept even if that sign-in fails.
- A refused sign-in that is not a lockout is recorded as `InvalidCredentials`, like the message the visitor sees.

Deviations from plan.md: none.

Review: no blockers and nothing to fix. What a visitor sees on the sign-in page is unchanged.
- Spec gap reported by the implementer: a sign-in or setup that stops with an error. By the user's decision nothing
  is recorded; added to the spec's edge cases and FR-001, contracts/recording.md, T050 and T051, with tests.
- Nits left as they are: the summary of `SetupModel.OnPost` does not mention recording; only a throwing sign-in is
  tested, not a throwing lookup; Identity's own sign-in metric, which the application does not export, no longer
  counts unknown users; correct credentials with an external return address are recorded as `Done`.

## Phase 7: CSV export

Implementer decisions:
- Download CSV is an icon button with a tooltip, like the other card header buttons.
- It is disabled while the table loads or when the last known count is 0. After a failed refresh the count stays, so
  the button stays available, and a press reads the history again.
- Only a `JSException` from the question about the decimal separator falls back to commas, with a warning in the
  log. Any other failure shows the download error, one text for reading and sending.
- For the formula protection, a number is an optional sign, digits and an optional decimal point.

Deviations from plan.md: none.

Review: no blockers and nothing to fix.
- Nits left as they are: the stream is closed by both `BrowserFile` and its caller; the button stays enabled while a
  file is sent, so a second press downloads a second file; closing the tab during a download logs an error, as for
  backups.

## Phase 8: Documentation and validation

- The README names the `AdminHistory` collection, as the neighboring sections name theirs.
- Validation: no build warnings; all 3,406 tests passed. The manual checks (T064) are left to the user.

Deviations from plan.md: none.

Review: no blockers, and no requirement of the spec is missing.
- Should-fix: the README did not say that an action can be missing after a database failure or an interruption.
  Added, with the pointer to the application log.
- Nits left as they are: the README does not list every case of an action that never starts, or the apostrophe in
  front of formula-like CSV values.
- `usesDecimalComma` in `site.js` has no automated test; step 9 of quickstart.md checks it.
