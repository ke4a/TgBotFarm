# Research: Admin Action History

Sources: the current code of the services and dashboard components named below, and the behavior of the
MongoDB .NET driver and MudBlazor already used by the project.

## R1. Where an action is recorded

**Decision**: Record each action once, at the place that already knows both the administrator and the
outcome:

| Place | Actions |
|-------|---------|
| `AppSettingsService`, `PaymentsService`, `BotControlCoordinator.SaveAsync`, `BotProfileService` | Settings saved or reset, bot profile changes |
| Dashboard components in BotFarm.Shared (`DashboardBackups`, `DashboardChats`, `SendMessageDialog`, `BotEnabledControl`, `DashboardWebhook`) | Backups, chats, messages, bot control |
| Host pages (`Dashboard`, `Login`, `Setup`) | Shutdown, sign-in, initial setup |
| `RefundCallbackHandler` | Star refunds |

**Rationale**: The four services already take the administrator's name and compute the changed fields for
their log entries. The other services take no name, and the nightly backup calls the same
`IBackupService.BackupDatabase` as the dashboard, so recording in the component leaves automatic work out
without a flag and without changing any service signature.

**Alternatives considered**:
- Recording everything in services: adds an administrator parameter to five public interfaces, and the
  nightly backup would need a way to opt out.
- Recording everything in components: they do not know which settings changed.
- Building the history from the application log: log entries are filtered by the minimum log level and
  expire with the log files.

## R2. One interface, one class

**Decision**: `IAdminHistory` has two methods, `RecordAsync(entry)` and `FindAsync(filter, skip, limit)`,
implemented by the singleton `MongoAdminHistory`. There is no separate store and service.

**Rationale**: Nothing sits between the caller and the database but a timestamp and error handling.
A singleton keeps working after the page that started a broadcast is closed.

## R3. Recording never affects the action

**Decision**: `RecordAsync` catches every exception, logs it as an error with the action, bot, target
and result, and never throws. It gives up after 5 seconds. Callers await it after the action has finished; only a
shutdown is recorded first.

**Rationale**: While MongoDB is unreachable, the driver waits 30 seconds for a server by default, which
would hold the page long after the action is done. Five seconds is enough for a normal write. Awaiting,
instead of writing in the background, means a shutdown entry is stored before the application begins to stop.

**Alternatives considered**: A background queue: needs a hosted service and draining at shutdown.

## R4. Stored codes instead of text

**Decision**: Actions, results, reasons and details are stored as codes; the page translates them and the
CSV file prints them. Actions are strings such as `backup.delete` whose part before the dot is the action
type. A code with no translation is shown as it is.

**Rationale**: Entries follow the viewer's language (FR-018) and the file is the same for everyone
(FR-021). String codes instead of a stored enum let an earlier version read entries of a later one. With
the type inside the code, the type filter is a prefix match and needs no second field.

## R5. Details

**Decision**: `Details` is an ordered list of code and value pairs, such as `sent: 118` or
`changed: AdminChatId`. Setting names are the property names the services already log, translated on the
page.

**Rationale**: One shape covers changed settings, counts, places and Stars, with one renderer for the page
and one for the file. Values are limited to the codes in the [contract](contracts/recording.md), so
no setting value or message text can enter through them.

**Changed app settings**: `AppSettingsDocument` gets a method that compares two documents of one group
property by property and returns the names that differ, leaving out the protected secrets, which are
reported as replaced or cleared. A new setting is covered without further code.

## R6. Results of refused actions

**Decision**: `AdminHistoryFailure.From(exception)` in BotFarm.Core turns an exception into a reason, or into
nothing when the action was refused before it started: `BotControlBusyException`,
`BotNotConfiguredException` and `BackupException` with `Busy`. Components use it in their existing catch
blocks. A second broadcast started while one is running is refused by the broadcast service with an
`InvalidOperationException`; it now throws `BotControlBusyException`, so it is treated the same way.

Database errors become `StoreUnavailable`: `PersistenceException`, and the driver's own `MongoException` and
`TimeoutException`, which reach the components from bot databases.

**Rationale**: FR-004 leaves out refusals, and seven handlers need the same decision.

## R7. Expiry

**Decision**: A TTL index on the entry's time with 90 days, created on first use, as
`MongoBotSettingsStore` creates its index.

**Rationale**: MongoDB removes the entries itself; no scheduled job is needed. It runs about once a
minute, which is precise enough for a 90-day limit.

## R8. Paging and sorting

**Decision**: The page reads one page at a time with a count, sorted by time and then `_id`, both
descending. The export uses the same query without a limit and builds the file in memory.

**Rationale**: `_id` keeps the order stable for entries in the same millisecond, so paging neither repeats
nor skips one. A few administrators produce at most some thousands of entries in 90 days, so no further
index or streaming is needed.

## R9. CSV file

**Decision**: A small static writer in the host builds the file: UTF-8 with a byte order mark, CRLF line
ends. A value is quoted when it contains a comma, semicolon, quote or line break, whichever separator is
used. A text value that starts with `=`, `+`, `-`, `@`, a tab or a carriage return gets a leading
apostrophe, unless the whole value is a number.

**Rationale**: The byte order mark is what Excel recognizes UTF-8 by. The number exception keeps negative
chat IDs unchanged (FR-023). Seven columns do not justify a CSV package.

## R10. Separator

**Decision**: A JavaScript function next to `getBrowserTimeZone` in `site.js` returns whether the browser's
default locale uses a decimal comma, read from `Intl.NumberFormat().formatToParts(1.5)`. The page calls it
when Download CSV is pressed. If the call fails, commas are used.

**Rationale**: It covers every locale without a language list and asks the browser, not the interface
language (FR-022).

## R11. Download

**Decision**: `BrowserFile` gets an overload that sends a stream; the existing file overload calls it.

**Rationale**: The JavaScript module already takes a stream, so no temporary file and no new endpoint
that would need its own authorization.

## R12. Sign-ins

**Decision**: `LoginModel` looks the user up by name first. Without a user, the attempt fails as "invalid
credentials" and is recorded without an administrator; otherwise it signs in with the found user and
records the stored user name.

**Rationale**: `PasswordSignInAsync(string, …)` does the same lookup internally, so behavior and timing
stay the same, and the entered text is never passed to the history (FR-006).

## R13. Refunds

**Decision**: `RefundCallbackHandler` records a refund when Telegram accepts or refuses it. Other request
errors keep going to the update controller, which asks Telegram to deliver the press again, and are not
recorded.

**Rationale**: Recording each delivery would give one refund several entries. If every delivery fails, the
refund has no entry, only the existing error log. A delivery repeated because the notice could not be updated
records Telegram's new answer, usually "already refunded"; its reason explains the extra entry, so there is no
state to detect repeats.

## R14. Filter in the page address

**Decision**: The page reads one query parameter, `bot`, and applies it when the address changes. The filters
on the page do not change the address.

**Rationale**: It is all the History link of a bot's dashboard needs, and the main navigation link clears
the filter by opening the address without it.
