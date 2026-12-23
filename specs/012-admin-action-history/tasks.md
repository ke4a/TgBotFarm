# Tasks: Admin Action History

**Input**: Design documents from `/specs/012-admin-action-history/`

**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/recording.md, contracts/history-page.md, quickstart.md

**Tests**: Required by the constitution. NUnit with NSubstitute and bUnit in the unit test projects; MongoDB storage in `tests/BotFarm.IntegrationTests`. No test calls Telegram.

**Organization**: Tasks are grouped by user story. Paths are relative to the repository root.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel with the other [P] tasks next to it (different files, no dependencies on incomplete tasks)
- **[Story]**: The user story the task belongs to (US1, US2, US3, US4)

Doc comments written by these tasks: a `<summary>` of 1-2 sentences describing the purpose; remarks only for a non-obvious reason. Interface comments state the contract only.

Every phase ends with a clean build and passing tests:

```bash
dotnet build BotFarm.sln -warnaserror
```

```bash
dotnet test BotFarm.sln
```

The integration tests need Docker.

---

## Phase 1: Foundational (Blocking Prerequisites)

**Purpose**: Entries can be recorded, stored, read back and expired, and refusals can be told from failures. Nothing is recorded yet.

**CRITICAL**: No user story work can begin until this phase is complete.

- [x] T001 [P] Create the models of data-model.md in `BotFarm.Core/Models/AdminHistoryEntry.cs`: `AdminHistoryEntry` (`AtUtc`, `Administrator`, `TelegramUserId`, `BotName`, `Action`, `Target`, `TargetName`, `Result`, `Reason`, ordered `Details`), the detail pair of `Code` and `Value`, the result enum `Done`, `Partial`, `Failed`, `Requested`, `AdminHistoryFilter` (`BotName`: null is any, empty is entries without a bot; `ActionType`; `ProblemsOnly`) and `AdminHistoryPage` (entries and total count) (FR-002, FR-003)
- [x] T002 [P] Create constants in `BotFarm.Core/Models/AdminActions.cs` for the action codes, action types, reason codes and detail codes of contracts/recording.md, with a list of all action codes and of all types; the type is the part of the code before the dot (research R4)
- [x] T003 Create `IAdminHistory` with `RecordAsync` and `FindAsync` in `BotFarm.Core/Abstractions/IAdminHistory.cs`, as in contracts/recording.md; it has no update or delete (FR-012, research R2)
- [x] T004 Map `AdminHistoryEntry` and the detail pair in `BotFarm.Core/Services/MongoClassMaps.cs`: extra elements ignored, absent optional fields left out, `Result` stored as text
- [x] T005 Create `MongoAdminHistory : IAdminHistory` in `BotFarm.Core/Services/MongoAdminHistory.cs`, using `ControlDatabase`, `TimeProvider` and a logger (FR-010, research R3, R7, R8):
  - collection `AdminHistory`, with a TTL index of 90 days on `AtUtc` created on first use, as `MongoBotSettingsStore` creates its index (FR-011);
  - `RecordAsync` sets `AtUtc` from `TimeProvider`, cut to the millisecond, inserts, gives up after 5 seconds, never throws, and logs a failure at Error with the exception, action, bot, target and result (FR-009);
  - `FindAsync` applies every set filter condition, sorts by `AtUtc` then `_id`, both descending, returns the page and the total count, returns all entries for a null limit, and throws `PersistenceException` when the history cannot be read: a `MongoException` through `MongoErrors`, and the `TimeoutException` the driver throws when no server answers
- [x] T006 [P] Create `AdminHistoryFailure.From(Exception)` in `BotFarm.Core/Services/AdminHistoryFailure.cs`, returning a reason code or null for a refusal (research R6, FR-004). Public, because the components use it. Null: `BotControlBusyException`, `BotNotConfiguredException`, `BackupException` with `Busy`. Other `BackupException`: its `BackupOperationFailure` name. `ApiRequestException`: `RefusedByTelegram`. Other `RequestException` and `HttpRequestException`: `Unreachable`. `PersistenceException`, `MongoException` or `TimeoutException`, or an exception whose inner exception is one of them: `StoreUnavailable`; check this after the request exceptions, which can wrap a timeout. Anything else: `Unexpected`
- [x] T007 [P] In `BotFarm.Core/Services/TelegramBroadcastService.cs`, throw `BotControlBusyException(botName)` while another broadcast of the bot runs, and update the expected exception type in `tests/BotFarm.Core.UnitTests/Services/TelegramBroadcastServiceTests.cs` (research R6, FR-004)
- [x] T008 Register `IAdminHistory` as the singleton `MongoAdminHistory` in `AddCoreServices` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`, and assert the registration in `tests/BotFarm.Core.UnitTests/Extensions/CoreServicesDependencyInjectionTests.cs`
- [x] T009 [P] Create `tests/BotFarm.Core.UnitTests/Services/MongoAdminHistoryTests.cs` with a substitute database and `ManualTimeProvider`: the entry is inserted with the current time cut to the millisecond; a failed insert or index creation does not throw and is logged at Error with action, bot, target and result; a write that does not finish is given up after 5 seconds without throwing; a read that fails with a `MongoException` or a `TimeoutException` throws `PersistenceException`
- [x] T010 [P] Add tests in `tests/BotFarm.Core.UnitTests/Services/MongoClassMapsTests.cs`: an entry round-trips; absent optional fields are not written; `Result` is written as text; an unknown element is ignored; an action code the application does not know is read as it is
- [x] T011 [P] Create `tests/BotFarm.Core.UnitTests/Services/AdminHistoryFailureTests.cs` covering every mapping of T006, including each refusal returning null, a `MongoException`, a `TimeoutException`, and a `RequestException` that wraps a timeout staying `Unreachable`
- [x] T012 [P] Create `tests/BotFarm.IntegrationTests/Persistence/MongoAdminHistoryTests.cs`: entries are stored and read back newest first, with a stable order for equal times; pages neither repeat nor skip an entry; a null limit returns all; each filter alone and all together, including entries without a bot; the TTL index exists with 90 days (FR-011)
- [x] T013 [P] Add a test in `tests/BotFarm.IntegrationTests/Backups/MongoDbBackupServiceTests.cs`: history entries made before a restore of a bot's backup are all still there afterwards (FR-010, SC-004)

**Checkpoint**: Build and tests pass. The application behaves as before.

---

## Phase 2: User Story 1 - Recording in services (Priority: P1) MVP

**Goal**: Settings saves and resets, bot profile changes and Star refunds are each recorded once.

**Independent Test**: With a substitute `IAdminHistory`, each operation records the entry of contracts/recording.md, and a rejected, refused or unchanged one records nothing.

The entries built here name the administrator from the name the service already receives, and hold setting and field names only, never a value (FR-005, FR-007). Each service takes `IAdminHistory` in its constructor.

### Implementation

- [x] T014 [US1] Add an internal method in `BotFarm.Core/Models/AppSettingsDocuments.cs` that compares two documents of one group and returns the names of the settings that differ: the concrete type's own settable properties, without the `Protected...` secrets (research R5)
- [x] T015 [US1] Record `settings.save` and `settings.reset` in `BotFarm.Core/Services/AppSettingsService.cs`, with the group as target (FR-001, FR-003, FR-004):
  - `changed` for each name from T014; `replaced` or `cleared` for `Password`, `PrivateKey` and `PrivateKeyPassphrase`, decided as `LogSecret` decides;
  - `Done` after the settings are stored; `Failed` with `StoreUnavailable` when the store write fails;
  - nothing for `NotLoaded`, `Conflict`, `Invalid`, a save that changes nothing, or a reset of a valid group that has no stored setting or secret
- [x] T016 [P] [US1] Record `settings.save` with target `Payments` in `SaveAsync` in `BotFarm.Core/Services/PaymentsService.cs`: `changed` for each name from `ChangedFields`; `Done` when stored, `Failed` with `StoreUnavailable` when not; nothing for rejected values or when no field changes
- [x] T017 [P] [US1] Record `settings.save` with target `Bot` in `SaveAsync` in `BotFarm.Core/Services/BotControlCoordinator.cs` (FR-003, FR-004):
  - details from the changed setting names: `replaced` for `Token` and a submitted `WebhookSecret`, `cleared` for a custom webhook secret given up for the derived one, `changed` for `AdminChatId` and `Emoji`;
  - `Saved`: `Partial` with `NotApplied` when the bot had to be applied (new token or webhook secret, or it was not configured) and ends in `Error` or `Unknown`, otherwise `Done`;
  - `Rejected` because the settings could not be stored: `Failed` `StoreUnavailable`; with `TelegramUnreachable`: `Failed` `Unreachable`;
  - nothing when the stored settings could not be read before the save, for any other rejection, for `NeedsAccountChangeConfirmation`, or for a save that names no changed setting
- [x] T018 [P] [US1] Record profile changes in `BotFarm.Core/Services/BotProfileService.cs`, each with the change's `ChangedBy` or `changedBy` (FR-003, FR-004):
  - `profile.texts`: target is the language code, none for the default entry; `changed` and `not-changed` name the fields; `Done` when all were saved, `Partial` or `Failed` with the first failure's `BotProfileFailureKind` otherwise; record beside the existing "saved" log, before the profile is reloaded, from the outcomes reached, so fields saved before a cancellation are recorded;
  - `profile.photo-set` and `profile.photo-remove`: `Done`, or `Failed` with the failure kind;
  - `profile.settings`: `changed` or `not-changed` names the settings sent (`CanJoinGroups`, `CanReadAllGroupMessages`, `SupportsInlineQueries`) without their values;
  - add `telegram-error` when the failure has an error code; nothing for `NotConfigured`, a rejected change, or a change with nothing to send
- [x] T019 [P] [US1] Record `refund.donation` in `RefundAsync` in `BotFarm.Core/Payments/RefundCallbackHandler.cs`, right after Telegram answers and before the notice is edited: administrator is `PaymentUpdateHandler.DisplayName(administrator)` with `TelegramUserId`, target is the donor ID, detail `stars`; `Done`, or `Failed` with `AlreadyRefunded` or `RefusedByTelegram` and `telegram-error`. Other request errors are not recorded (research R13, FR-005)

### Tests

- [x] T020 [P] [US1] Update the constructors in `tests/BotFarm.Core.UnitTests/Services/AppSettingsServiceTests.cs`, `tests/BotFarm.Core.UnitTests/Services/AppSettingsAuditLogTests.cs` and `tests/BotFarm.IntegrationTests/Persistence/AppSettingsEncryptionTests.cs`, and add tests in `AppSettingsServiceTests.cs`: save and reset of each group with target and changed names; secrets as replaced or cleared; store failure as `Failed`; nothing for not loaded, conflict, invalid, unchanged save and reset with nothing stored; no setting value, secret or protected value in any entry; a new settings property is named without further code
- [x] T021 [P] [US1] Update the constructors in `tests/BotFarm.Core.UnitTests/Services/PaymentsServiceSaveTests.cs`, `PaymentsServiceSettingsTests.cs`, `PaymentsServiceBalanceTests.cs` and `PaymentsServiceDonateButtonTests.cs` (same folder), and add tests in `PaymentsServiceSaveTests.cs`: a change records the changed names; store failure is `Failed`; nothing for rejected values or an unchanged save; no amount, contact or terms text in the entry
- [x] T022 [P] [US1] Update the constructors in `tests/BotFarm.Core.UnitTests/Services/BotControlCoordinatorTests.cs`, `BotControlCoordinatorSettingsTests.cs`, `BotSettingsAuditLogTests.cs` (same folder), `tests/BotFarm.UnitTests/HostedServices/BotControlStartupServiceTests.cs` and any other file that constructs the coordinator, and add tests in `BotControlCoordinatorSettingsTests.cs`: each result and reason of T017; an emoji change on a failed bot is `Done`; nothing for busy, invalid values, a token Telegram rejects, a duplicate account, an unconfirmed account change or an unchanged save; no token, webhook secret, chat ID or emoji in any entry
- [x] T023 [P] [US1] Update the constructors in `tests/BotFarm.Core.UnitTests/Services/BotProfileServiceLoadTests.cs`, `BotProfileServicePhotoTests.cs`, `BotProfileServiceSaveTests.cs` and `BotProfileServiceSettingsTests.cs` (same folder), and add tests in the last three: each action with its target, fields, result, reason and `telegram-error`; some and no texts saved; fields saved before a cancellation are recorded; nothing for not configured, rejected texts or photo, and an empty change; no profile text, photo data or setting value in any entry
- [x] T024 [P] [US1] Update `HandlerFor` in `tests/BotFarm.Core.UnitTests/Payments/RefundCallbackHandlerTests.cs` and add tests: a refund is `Done` with the Telegram user's name and ID, donor and Stars; already refunded and refused are `Failed`; nothing for asking, cancelling, a press outside the admin chat, unreadable data or another request error; the entry is recorded even when editing the notice fails

**Checkpoint**: Build and tests pass. Saves, profile changes and refunds appear in the `AdminHistory` collection.

---

## Phase 3: User Story 1 - Recording in dashboard components (Priority: P1)

**Goal**: Bot control, dropped updates, messages, chats, backups and shutdown are each recorded once.

**Independent Test**: With a substitute `IAdminHistory`, each dashboard action records its entry for success and failure, and a cancelled or refused one records nothing.

Rules for every task here (contracts/recording.md caller rules): inject `IAdminHistory` (and `AuthenticationStateProvider` where missing); read the administrator's name before starting the action; record after it, whether or not the component is disposed; get the reason from `AdminHistoryFailure.From` and record nothing when it returns null; existing snackbars and log entries stay.

### Implementation

- [x] T025 [P] [US1] Record `bot.enable`, `bot.disable` and `bot.retry` in `BotFarm.Shared/Components/BotEnabledControl.razor.cs`: on or off that ends in `Error` or `Unknown` is `Partial` `NotApplied`; a retry that ends in `Error` or `Unknown` is `Failed` `NotApplied`; a retry that finds the bot not configured records nothing; an exception is `Failed` with its reason (FR-003)
- [x] T026 [P] [US1] Record `bot.drop-updates` in `DropPendingUpdates` in `BotFarm.Shared/Components/DashboardWebhook.razor.cs`
- [x] T027 [P] [US1] Record `message.send` in `Send` in `BotFarm.Shared/Components/SendMessageDialog.razor.cs`, only when `SubmitHandler` is null: target is the chat ID, `TargetName` the chat name; add `telegram-error` when there is one; nothing for an empty message; never the message (FR-007)
- [x] T028 [P] [US1] Record in `BotFarm.Shared/Components/DashboardChats.razor.cs` (FR-003, FR-004):
  - `message.broadcast` with `sent`, `unreachable`, `failed`: `Done` when all were reached, `Partial` `SomeChatsFailed` when some were, `Failed` `AllChatsFailed` when none was; an exception is `Failed` with its reason; never the message;
  - `chat.delete` with the chat ID as target and `TargetName` when `chat.Available`;
  - `chat.cleanup` with `deleted` and `found`, with the same three results;
  - nothing for a cancelled dialog or confirmation, no chats, a chat list that cannot be loaded, no unreachable chat, or a bot that is not configured
- [x] T029 [P] [US1] Record in `BotFarm.Shared/Components/DashboardBackups.razor.cs`, after the action and before the list is reloaded (FR-003, FR-004):
  - `backup.create` with the new file name; a failure has no target;
  - `backup.copy` as `Requested`;
  - `backup.delete`: `deleted-from` lists the places that were deleted or did not hold the backup, `not-deleted-from` the failed ones, as `Server` and `Sftp` (`BackupLocations.Remote`); `Done` when none failed, `Partial` with the failed place's `BackupOperationFailure` when one did, `Failed` when all did; nothing for a cancelled dialog or when the failure is `Busy`;
  - `backup.download` and `backup.restore`, with `from: Sftp` for the "SFTP only" variants; a download is `Done` once the file was sent to the browser; a missing server archive is `Failed` `NotFound`; if sending the file throws, record `Failed` and rethrow; nothing for a cancelled confirmation
- [x] T030 [P] [US1] In `BotFarm/Pages/Dashboard.razor.cs`, inject `IAdminHistory` and `AuthenticationStateProvider` and await an `app.shutdown` entry with result `Requested` in `Shutdown` before `StopApplication` (FR-008); a cancelled confirmation records nothing

### Tests

- [x] T031 [US1] Register an `IAdminHistory` substitute, and authorization where missing, in `tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs`, `DashboardBackupsRenderTests.cs`, `DashboardChatsRenderTests.cs`, `DashboardWebhookRenderTests.cs`, `SendMessageDialogRenderTests.cs` (same folder), `tests/BotFarm.UnitTests/Pages/DashboardBotControlRenderTests.cs`, `DashboardLogsRenderTests.cs` (same folder) and `tests/TestBot.UnitTests/Pages/TestBotDashboardTests.cs`
- [x] T032 [P] [US1] Register the substitute and add tests in `tests/BotFarm.Shared.UnitTests/Components/BotEnabledControlTests.cs`: on, off and retry with each result; nothing when the bot is busy or not configured; the administrator is the signed-in name; a slow or unavailable history does not change what the control shows
- [x] T033 [P] [US1] Add tests in `tests/BotFarm.Shared.UnitTests/Components/DashboardWebhookRenderTests.cs` (done, unreachable, refused by Telegram, nothing for busy, not configured or a cancelled confirmation) and `SendMessageDialogRenderTests.cs` (sent and failed with chat ID and name; nothing for an empty message, not configured or a `SubmitHandler`; the message text is in no entry)
- [x] T034 [P] [US1] Register the substitute and add tests in `tests/BotFarm.Shared.UnitTests/Components/DashboardChatsTests.cs`: broadcast done, partial, all failed and thrown, with counts and without the message; chat delete done and failed, with and without a known name; cleanup done, partial and none deleted; nothing for a cancelled broadcast, delete or cleanup, a second running broadcast, no chats, a chat list that cannot be loaded, no unreachable chat or a bot that is not configured; a broadcast that ends after the component is disposed is recorded
- [x] T035 [P] [US1] Register the substitute and add tests in `tests/BotFarm.Shared.UnitTests/Components/DashboardBackupsTests.cs`: each backup action with target, result, reason and details; delete from one, both and neither place, and already gone; `from: Sftp`; copy and create; nothing for a cancelled dialog or a `Busy` backup
- [x] T036 [P] [US1] Add tests in `tests/BotFarm.UnitTests/Pages/DashboardMemoryRenderTests.cs`, registering the substitute there: a confirmed shutdown records `Requested` with the signed-in name before `StopApplication` is called; a cancelled one records nothing and does not stop

**Checkpoint**: Build and tests pass. Every action of the Recorded actions table except Access is stored.

---

## Phase 4: User Story 1 - History page (Priority: P1)

**Goal**: Administrators see all entries, newest first, in their interface language.

**Independent Test**: Delete a chat and a backup, then open History: each has one entry with time, administrator, bot, target and result, and more entries than one page are all reachable.

### Implementation

- [x] T037 [P] [US1] Add the text `Nav.History` to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`
- [x] T038 [P] [US1] Add to `BotFarm/AdminLanguages/BotFarm/en-US.json`, `ru-RU.json` and `uk-UA.json` the page texts (title, columns, Refresh, "Unknown", "Telegram" administrator form, "No actions recorded yet", load error, pager) and a text for every code under the key families of contracts/history-page.md (FR-018):
  - `History.Action.<code>`, `History.Type.<type>`, `History.Target.<group>`, `History.Result.<result>`;
  - `History.Reason.<code>`: the reasons of contracts/recording.md and every `BotProfileFailureKind` and `BackupOperationFailure` name;
  - `History.Detail.<code>`;
  - `History.Setting.<name>`: every name that appears as a detail value, which are the settings of the four app settings documents, the SFTP secrets, payment settings, bot settings, profile texts and behavior settings, and the backup places `Server` and `Sftp`
- [x] T039 [US1] Create `BotFarm/Pages/HistoryDashboard.razor` and `HistoryDashboard.razor.cs` at `/dashboard/history` with `[Authorize]`, built like `HealthDashboard` (FR-012, FR-013, FR-014, FR-017, FR-018):
  - card header with the title and Refresh;
  - server-side `MudTable` over `IAdminHistory.FindAsync`, with the pager of the Chats card; nothing to edit or delete;
  - columns as in contracts/history-page.md: time in the cascaded `DisplayTimeZone`; administrator (`Name (Telegram <ID>)`, or "Unknown"); bot or a dash; action with target (`Name (ID)` for a named chat, translated settings group) and details in muted text; result chip with text and color, and the reason below;
  - codes are translated at display time, and a code without a text is shown as it is;
  - "No actions recorded yet" when empty; an error notification when loading fails, with the same text in the table instead of the empty message, and Refresh tries again
- [x] T040 [US1] Add the "History" `MudNavLink` after "Health" in `BotFarm.Shared/MainLayout.razor` (FR-013)

### Tests

- [x] T041 [P] [US1] Create `tests/BotFarm.UnitTests/Pages/HistoryDashboardRenderTests.cs`: the page requires authorization; rows are shown as returned, with time zone, every administrator form, bot or dash, target and details; each result has its text and color; an entry is shown in the viewer's language; an unknown code is shown as it is; the pager asks for the next entries; empty state; a failed load shows the error, also in the table, and Refresh loads again
- [x] T042 [P] [US1] Create `tests/BotFarm.UnitTests/Localization/AdminHistoryTextTests.cs`: every language file of the `BotFarm` set has a text for every action code, type, settings group, result, reason, detail code and setting name of T038, taken from the constants of `AdminActions`, the enums and the settings types. These keys are built at run time, which `AdminLanguageKeyUsageTests` does not check
- [x] T043 [P] [US1] Add a test in `tests/BotFarm.Shared.UnitTests/Components/MainLayoutTests.cs`: the History link is in the navigation after Health

**Checkpoint**: Build and tests pass. US1 is usable end to end: this is the P1 delivery.

---

## Phase 5: User Story 2 - Narrow the history down (Priority: P2)

**Goal**: The history can be filtered by bot, action type and problems, and each bot's dashboard links to its own entries.

**Independent Test**: With entries for two bots, the application and several results, each filter alone and all together list only matching entries.

### Implementation

- [x] T044 [P] [US2] Add the filter labels, choices and "Nothing matches the filters" to `BotFarm/AdminLanguages/BotFarm/en-US.json`, `ru-RU.json` and `uk-UA.json`
- [x] T045 [P] [US2] Add the History link text to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`
- [x] T046 [US2] Add the filters above the table in `BotFarm/Pages/HistoryDashboard.razor` and `.razor.cs` (FR-015, FR-017, research R14):
  - Bot: All, App, each installed bot; Action type: All and the nine types; Problems only;
  - changing a filter reloads from the first page and leaves the address as it is;
  - the `bot` query parameter is applied when the address changes, and a bot that is not installed is added to the choices;
  - "Nothing matches the filters" when a filter is set and no entry matches
- [x] T047 [P] [US2] In `BotFarm.Shared/Components/BotDashboard.razor`, add a History icon button to the app bar before the Metrics link, opening `/dashboard/history?bot=<name>`, shown with or without a Metrics link (FR-016)

### Tests

- [x] T048 [P] [US2] Add tests in `tests/BotFarm.UnitTests/Pages/HistoryDashboardRenderTests.cs`: each filter and their combination reach `FindAsync`, with "App" as the empty bot name; a change returns to the first page; `?bot=` preselects, including a bot that is not installed; opening the address without it clears the bot filter; the two empty messages
- [x] T049 [P] [US2] Add tests in `tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs`: the History link targets the bot, with and without a Metrics link, and comes before it

**Checkpoint**: Build and tests pass.

---

## Phase 6: User Story 3 - Know who signed in (Priority: P2)

**Goal**: Successful and failed sign-ins and the initial setup are recorded.

**Independent Test**: Outside `Development`, sign in correctly, with a wrong password and with an unknown name, and check the three entries.

### Implementation

- [x] T050 [P] [US3] In `BotFarm/Pages/Account/Login.cshtml.cs`, find the user with `UserManager.FindByNameAsync`, then sign in with that user, and record `access.sign-in` (FR-005, FR-006, research R12):
  - no user: the invalid credentials message, `Failed` `UnknownUser`, no administrator, and the entered name is not passed to the history;
  - otherwise the stored user name, with `Done`, `Failed` `LockedOut` or `Failed` `InvalidCredentials`;
  - nothing when the name or password is missing, or when the lookup or sign-in throws
- [x] T051 [P] [US3] In `BotFarm/Pages/Account/Setup.cshtml.cs`, record `access.setup` as `Done` with the created user's name after the account is created; nothing for an invalid code, invalid input, a failed, an already completed or a throwing setup

### Tests

- [x] T052 [P] [US3] Update `tests/BotFarm.UnitTests/Pages/Account/LoginModelTests.cs` for the lookup and the sign-in by user, and add tests: done, wrong password, locked out and unknown user; the unknown entry has no administrator and the entered text is nowhere in it; no password in any entry; nothing for missing credentials; the page result is unchanged
- [x] T053 [P] [US3] Update `tests/BotFarm.UnitTests/Pages/Account/SetupModelTests.cs` for the new constructor parameter and add tests: a completed setup records the new account; no entry otherwise; no setup code or password in the entry

**Checkpoint**: Build and tests pass, including `AdminSignInTests` and `InitialSetupTests`. Every action of the Recorded actions table is recorded.

---

## Phase 7: User Story 4 - Download the history as CSV (Priority: P3)

**Goal**: The filtered entries can be downloaded as a CSV file with a separator that follows the browser's locale.

**Independent Test**: Download a filtered set larger than one page: one row per matching entry, Cyrillic readable, semicolons with a Russian browser and commas with US English.

### Implementation

- [x] T054 [P] [US4] Create a static writer in `BotFarm/Pages/AdminHistoryCsv.cs` that turns entries and a separator into the file's bytes, exactly as in contracts/history-page.md (FR-020 to FR-023, research R9):
  - UTF-8 with a byte order mark, CRLF, header `time,admin,bot,action,target,result,details`;
  - UTC ISO 8601 times, codes and fixed English words only, invariant culture;
  - `details` as `code=value` pairs joined with `, `, then `reason=<code>`;
  - quote a value with a comma, semicolon, quote or line break, doubling quotes;
  - prefix an apostrophe to a value starting with `=`, `+`, `-`, `@`, tab or carriage return, unless it is a number
- [x] T055 [P] [US4] Add a function next to `getBrowserTimeZone` in `BotFarm/wwwroot/js/site.js` that returns whether the browser's default locale writes decimals with a comma, from `Intl.NumberFormat().formatToParts(1.5)` (research R10)
- [x] T056 [P] [US4] Add an overload of `DownloadAsync` that sends a stream in `BotFarm.Shared/Utilities/BrowserFile.cs`, and make the file overload call it (research R11)
- [x] T057 [P] [US4] Add the "Download CSV" and download error texts to `BotFarm/AdminLanguages/BotFarm/en-US.json`, `ru-RU.json` and `uk-UA.json`
- [x] T058 [US4] Add the Download CSV button to the card header in `BotFarm/Pages/HistoryDashboard.razor` and `.razor.cs` (FR-019, FR-022):
  - disabled while loading and while no entry matches;
  - reads all matching entries with `FindAsync` without a limit;
  - asks the browser for the separator, using commas if the call fails;
  - downloads `botfarm-history-<yyyy-MM-dd>.csv`, the UTC date from `TimeProvider`;
  - an error notification when loading or downloading fails

### Tests

- [x] T059 [P] [US4] Create `tests/BotFarm.UnitTests/Pages/AdminHistoryCsvTests.cs`: byte order mark, CRLF and header; the example of contracts/history-page.md; both separators; the same output under different cultures apart from the separator; quoting of commas, semicolons, quotes, line breaks and Cyrillic; each formula start gets an apostrophe; negative chat IDs are unchanged; empty bot and administrator "Unknown"
- [x] T060 [P] [US4] Add tests in `tests/BotFarm.UnitTests/Pages/HistoryDashboardRenderTests.cs`: the button is disabled without matches; the file holds every entry of the current filters, not only the page; the separator follows the browser's answer, with commas when the call fails; file name; a failed load or download shows an error
- [x] T061 [P] [US4] Add a test in `tests/BotFarm.Shared.UnitTests/Utilities/BrowserFileTests.cs` for the stream overload

**Checkpoint**: Build and tests pass.

---

## Phase 8: Documentation & Final Validation

- [x] T062 Add a "History" section to `README.md` (FR-024): the History page and its filters; what is and is not recorded (the Recorded actions table and the Assumptions of spec.md); that entries never hold secrets, setting values or texts; the 90-day limit; the CSV columns; how the separator is chosen. No build or test run for this task
- [x] T063 Run the full validation:

  ```bash
  dotnet build BotFarm.sln -warnaserror
  ```

  ```bash
  dotnet test BotFarm.sln
  ```

- [ ] T064 Manual checks in `specs/012-admin-action-history/quickstart.md` (need a running application, a configured TestBot and a test group; left to the user)

---

## Dependencies & Execution Order

- Phase 1 → Phase 2 → Phase 3 → Phase 4 → Phase 5 → Phase 6 → Phase 7 → Phase 8.
- Phases 2, 3, 4 and 6 need only Phase 1 and could be implemented in any order. They are reviewed one at a time in the order above.
- US2 (Phase 5) and US4 (Phase 7) extend the page of Phase 4. US4 also exports whatever the US2 filters select.
- Within Phase 1: T001 before T003 and T004; T001–T004 before T005; T004 before T010; T002 before T006; T006 before T011; T005 before T008, T009, T012 and T013.
- Within a story phase, implementation comes before its tests. The solution builds again once the phase's constructor updates in the tests are done.
- T014 before T015. T031 touches files that T033 extends, so T031 comes first. T038 and T039 before T041.

### Parallel Examples

```text
Phase 2: T016, T017, T018 and T019 change different services.
Phase 3: T025–T030 change different components.
Phase 7: T054–T057 change different files.
```

## Implementation Strategy

- **MVP**: Phases 1–4. Every action except sign-ins and the setup is recorded and listed.
- **Then**: Phase 5 filters and dashboard links, Phase 6 access entries.
- **Then**: Phase 7 CSV export, Phase 8 documentation and validation.

## Notes

- No public service interface changes its signature, and bots need no change.
- A failed history write never affects an action: `RecordAsync` handles it (T005, T009), so callers add no error handling around it.
