# Tasks: Config Dialog

**Input**: Design documents from `/specs/010-config-dialog/`

**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/config-dialog.md, quickstart.md

**Tests**: Focused behavior tests with NSubstitute substitutes, in the existing test projects (`BotFarm.Core.UnitTests`, `TestBot.UnitTests`, `BotFarm.UnitTests`). No test calls Telegram.

**Organization**: Tasks are grouped by user story. Paths are relative to the repository root.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: The user story the task belongs to (US1, US2, US3)

Doc comments written by these tasks: a `<summary>` of 1-2 sentences describing the purpose; remarks only for a non-obvious reason.

---

## Phase 1: Setup

**Purpose**: Shared names and texts every story uses.

- [X] T001 [P] Add `Constants.Commands.Config = "/config"` and `Constants.Callbacks.Config = "config"`, `ConfigLanguage = "config-language"`, `ConfigClose = "config-close"`; remove `Constants.Commands.ChangeLanguage`; keep `LanguageSet` in `BotFarm.Core/Constants.cs`
- [X] T002 [P] Add the shared keys `ConfigCommandDescription`, `ConfigPrompt`, `ConfigLanguageButton`, `ConfigBackButton`, `ConfigCloseButton` and `OnlyAdmins` in en-US, ru-RU and uk-UA in `BotFarm.Core/Languages/Shared/en-US.json`, `BotFarm.Core/Languages/Shared/ru-RU.json` and `BotFarm.Core/Languages/Shared/uk-UA.json` (skip any key that already exists)
- [X] T003 [P] Create `IConfigButton : ICallbackHandler` with `LabelKey`, `AdminOnly` and `bool IsAvailable => true` in `BotFarm.Core/Abstractions/IConfigButton.cs`, as in contracts/config-dialog.md

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The markup API and the `/changelanguage` removal that all stories build on.

**CRITICAL**: No user story work can begin until this phase is complete.

- [X] T004 Update `BotFarm.Core/Abstractions/IMarkupService.cs`: replace `GenerateChangeLanguageMarkup()` with `GenerateLanguageMarkup(string language)`; add `GenerateConfigMarkup(string language, IEnumerable<IConfigButton> buttons)` and `AddConfigBackButton(InlineKeyboardMarkup keyboard, string language, string? backCallbackData = null)` with the doc comments from the contract
- [X] T005 Implement the three methods in `BotFarm.Core/Base/MarkupService.cs`: `GenerateLanguageMarkup` returns the language buttons (existing layout) followed by a Back row; `GenerateConfigMarkup` returns one button per row (Language, the buttons whose `IsAvailable` is true in the given order, Close) with localized labels; `AddConfigBackButton` appends a last row with `ConfigBackButton` leading to `config` unless `backCallbackData` is given
- [X] T006 Replace the `/changelanguage` entry with `/config` (description key `ConfigCommandDescription`, everyone, private chats and groups) and rename `ChangeLanguageDescriptionKey` in `BotFarm.Core/Services/BotCommandMenu.cs`
- [X] T007 [P] Remove `ChangeLanguageCommandDescription` from `TestBot/Languages/TestBot/en-US.json`, `TestBot/Languages/TestBot/ru-RU.json`, `TestBot/Languages/TestBot/uk-UA.json` and from `templates/BotFarm.Bot/BotTemplate/Languages/BotTemplate/{en-US,ru-RU,uk-UA}.json`

**Checkpoint**: Markup API and constants exist. The build fails from T001 (which removes `ChangeLanguage`) until T008 updates the update service; finish T001-T010 before building.

---

## Phase 3: User Story 1 - Change the chat language from the config dialog (Priority: P1) MVP

**Goal**: `/config` opens the dialog; Language, language pick, Back and Close work within one message.

**Independent Test**: In a private chat, `/config`, Language, pick a language, Back, Close: the same message changes at each step and is deleted at the end.

- [X] T008 [US1] In `BotFarm.Core/Base/UpdateService.cs`, remove the `/changelanguage` command and the protected `ChangeLanguage(...)`; add the `/config` command that replies to the command message with `ConfigPrompt` and `GenerateConfigMarkup` for the chat language (config buttons picked from the callback handlers in registration order); log opening the dialog
- [X] T009 [US1] In `BotFarm.Core/Base/UpdateService.cs`, handle the built-in callbacks: `config` edits the message to the main screen in the chat language; `config-language` edits to `ChooseLanguage` with `GenerateLanguageMarkup`; `language-set` saves the language through `SetChatLanguage<TChatSettings>` and edits to `NowISpeak` in the new language with `AddConfigBackButton`, ignoring a language the bot does not support; each answers the callback query
- [X] T010 [US1] In `BotFarm.Core/Base/UpdateService.cs`, handle `config-close`: delete the message; on `ApiRequestException` remove the message keyboard with `editMessageReplyMarkup` and log the refusal; answer the callback query
- [X] T011 [P] [US1] Update `tests/BotFarm.Core.UnitTests/Services/MarkupServiceTests.cs`: rename the `GenerateChangeLanguageMarkup` tests to `GenerateLanguageMarkup(language)` (existing layouts plus a final Back row); add tests for `GenerateConfigMarkup` (order Language, bot buttons, Close; unavailable button left out) and `AddConfigBackButton` (default `config`, custom data, localized label)
- [X] T012 [P] [US1] Update `tests/BotFarm.Core.UnitTests/Services/BotCommandMenuTests.cs`: replace every `changelanguage` / `ChangeLanguageDescriptionKey` expectation with `config` / its new key, and adjust the `MaxCommands` comment and counts at the line referring to `/start` and `/changelanguage`; keep the made-up `/clearchatdata` handler, which is only a test name
- [X] T013 [US1] Update `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`: remove the `ChangeLanguage` tests and the `TestChangeLanguage` wrapper; change the `/changelanguage` command-key cases (including the `CommandKeys` expectation) to `/config`; add tests for `/config` reply, `config`, `config-language`, `language-set` (saves, confirms in the new language with Back, unsupported language unchanged) and `config-close` (deletes; keyboard removed when delete throws `ApiRequestException`)
- [X] T014 [P] [US1] Replace the `changelanguage` command-name expectations with `config` in `tests/BotFarm.Core.UnitTests/Telemetry/UpdateMetricsTests.cs`, `tests/BotFarm.UnitTests/Telemetry/TelemetryStartupServiceTests.cs` and `tests/TestBot.UnitTests/Controllers/UpdateControllerTests.cs` (the `/changelanguage` post and its metric key)
- [X] T015 [P] [US1] Update `tests/BotFarm.Core.UnitTests/Services/BotWebhookInitializerServiceTests.cs` and `tests/BotFarm.UnitTests/WebApplicationExtensionsTests.cs`: replace `changelanguage` and its description text with `config`; keep `clearchatdata` in `WebApplicationExtensionsTests` until T024 removes TestBot's command; keep the made-up `/clearchatdata` handler in `BotWebhookInitializerServiceTests`
- [X] T016 [P] [US1] Run `tests/BotFarm.UnitTests/Localization/LanguageFileKeyParityTests.cs`, which already covers `Languages/Shared`, to confirm the new shared keys and the removed TestBot keys are in step across en-US, ru-RU and uk-UA; add no new test

**Checkpoint**: `/config`, language change, Back and Close work; the Core tests build and pass.

---

## Phase 4: User Story 2 - Keep admin-only settings for administrators (Priority: P1)

**Goal**: The platform refuses admin-only presses from non-administrators with an alert.

**Independent Test**: As a non-administrator in a group, press Language and Close: an alert appears and the message is unchanged; as an administrator and in a private chat both work.

- [X] T017 [US2] In `ProcessUpdate` in `BotFarm.Core/Base/UpdateService.cs`, before routing a callback to a built-in or to `HandleCallback`, run `TgUserAuthorizationHelper.IsFromAdminOrPrivate(message, BotService, Logger, user)` when the key is `config-language`, `language-set` or `config-close`, or the handler is an `IConfigButton` with `AdminOnly`; on refusal answer the callback query with the `OnlyAdmins` text and `show_alert` true, log the refused press, and do nothing else
- [X] T018 [US2] Add tests in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`: non-admin refused with the alert for each admin-only built-in and nothing edited or saved; admin, private-chat user and anonymous admin (listed by `getChatAdministrators` with `IsAnonymous`) allowed; `config` and Back allowed for anyone

**Checkpoint**: Admin-only built-ins are protected; stories 1 and 2 pass together.

---

## Phase 5: User Story 3 - Add a bot's own settings to the config dialog (Priority: P2)

**Goal**: A bot registers an `IConfigButton` and gets the button, the permission check, availability handling and Back; TestBot is the example; clashes fail the bot's start.

**Independent Test**: In TestBot, Clear chat data appears on the main screen, opens a confirmation with Back, is refused for non-administrators, and `/clearchatdata` no longer exists.

- [ ] T019 [US3] In `ProcessUpdate` in `BotFarm.Core/Base/UpdateService.cs`, just before the permission check, for an `IConfigButton` whose `IsAvailable` is false, answer the callback query with no text and do not call `Handle`. This check runs for every press of its key so an unavailable button never shows the alert
- [ ] T020 [US3] In the `UpdateService` constructor in `BotFarm.Core/Base/UpdateService.cs`, throw `InvalidOperationException` naming the key when two command keys or two callback keys are equal, or one equals `/start`, `/config`, `config`, `config-language`, `config-close` or `language-set`. The coordinator logs the failure when enabling the bot
- [ ] T021 [US3] In `BotFarm.Core/Services/BotWebhookInitializerService.cs`, resolve the bot's keyed `IUpdateService` in a scope in `InitializeAsync` before the webhook is set, so a constructor clash fails enabling the bot
- [ ] T022 [US3] Convert `TestBot/Handlers/Callbacks/ClearChatDataCallbackHandler.cs` into an `IConfigButton` (`AdminOnly` true, `LabelKey` for the button label): the empty-parameter press shows the confirmation screen with Yes, No and Back; Yes clears and shows `DataCleared` with `AddConfigBackButton`; No carries the `config` callback data, so the platform shows the main screen; remove its own admin check
- [ ] T023 [P] [US3] Update `TestBot/Services/TestBotMarkupService.cs` and `TestBot/Abstractions/ITestBotMarkupService.cs` so the confirmation keyboard has Yes, No (callback data `config`) and the Back button via `AddConfigBackButton`, and update `TestBot/Constants.cs` and `TestBot/Extensions/ServiceCollectionExtensions.cs` (register the button as a keyed `ICallbackHandler`; drop the command registration and its constants)
- [ ] T024 [P] [US3] Delete `TestBot/Handlers/Commands/ClearChatDataCommandHandler.cs` and `tests/TestBot.UnitTests/Handlers/Commands/ClearChatDataCommandHandlerTests.cs`; add the button label key (for example `ClearChatDataButton`) to `TestBot/Languages/TestBot/en-US.json`, `TestBot/Languages/TestBot/ru-RU.json` and `TestBot/Languages/TestBot/uk-UA.json`, and remove `ClearChatDataCommandDescription` and the now unused `OnlyAdminsClear` from them; drop `clearchatdata` from the expected command lists in `tests/BotFarm.UnitTests/WebApplicationExtensionsTests.cs`
- [ ] T025 [P] [US3] Add tests in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`: a config button is shown, and its `Handle` is called with the empty parameter and with its own parameters; admin-only button refused for a non-admin on a nested-screen press; unavailable button not called and answered without text; duplicate command keys, duplicate callback keys and each built-in clash throw `InvalidOperationException` naming the key
- [ ] T026 [P] [US3] Add a test in `tests/BotFarm.Core.UnitTests/Services/BotWebhookInitializerServiceTests.cs` that `InitializeAsync` fails and sets no webhook when resolving the update service throws, and resolves it before the webhook is set when it does not
- [ ] T027 [P] [US3] Update `tests/TestBot.UnitTests/Handlers/Callbacks/ClearChatDataCallbackHandlerTests.cs` and `tests/TestBot.UnitTests/Services/TestBotMarkupServiceTests.cs` for the config-button behavior (confirmation with Back, Yes clears and shows Back, No carries `config`, `AdminOnly` is true, label key set)

**Checkpoint**: All three stories work; TestBot demonstrates a config button with nested screens.

---

## Phase 6: Polish & Cross-Cutting Concerns

- [ ] T028 [P] Update `docs/creating-a-bot.md`: describe `/config`, the built-in language button, `IConfigButton` registration as a keyed `ICallbackHandler`, `AddConfigBackButton`, the clash rules, that a config button's `LabelKey` must exist in the bot's language files, that a bot overriding `ProcessUpdate` passes callback queries to `base.ProcessUpdate` or checks admin rights itself; replace the `/changelanguage`, `ChangeLanguage` and `ChangeLanguageCommandDescription` references; rewrite the `ClearChatDataCommandDescription` and `ClearChatDataCallbackHandler` examples to match TestBot's config button
- [ ] T029 [P] Update `templates/BotFarm.Bot/BotTemplate/Constants.cs` (the comment naming `/start` and `/changelanguage` becomes `/start` and `/config`), and add a short comment in `templates/BotFarm.Bot/BotTemplate/Extensions/ServiceCollectionExtensions.cs` saying that a config button is an `IConfigButton` registered as a keyed `ICallbackHandler`, pointing to `docs/creating-a-bot.md`
- [ ] T030 Run `git grep -il changelanguage -- ':!openwiki' ':!specs'` and fix any remaining reference; then build the solution and run `dotnet test` for `tests/BotFarm.Core.UnitTests`, `tests/TestBot.UnitTests` and `tests/BotFarm.UnitTests` (see quickstart.md)
- [ ] T031 Walk through the manual checks in `specs/010-config-dialog/quickstart.md` against a running TestBot

---

## Dependencies & Execution Order

- **Phase 1** has no dependencies; T001, T002 and T003 run in parallel.
- **Phase 2** needs Phase 1. T004 before T005; T006 needs T001; T007 is independent.
- **US1 (Phase 3)** needs Phase 2. T008 before T009 and T010 (same file). T011, T012, T014, T015 and T016 are independent files and can run in parallel with each other once T008-T010 settle the API; T013 follows T008-T010.
- **US2 (Phase 4)** needs T008-T010 (same file as US1); T018 follows T017.
- **US3 (Phase 5)** needs Phase 2 and US2's T017 (same `ProcessUpdate`). T019 and T020 follow T017 (same file); T019 places the availability check before T017's permission check. T021 needs T020. T022 needs T003 and T005. T023, T024, T025, T026 and T027 are different files and can run in parallel after their code tasks.
- **Polish** needs all stories; T028 and T029 can run in parallel; T030 is last before T031.

### Parallel Example

```text
Phase 1: T001, T002, T003
US1 tests: T011, T012, T014, T015, T016
US3 tail: T023, T024, T025, T026, T027
Polish: T028, T029
```

## Implementation Strategy

1. Complete Phases 1 and 2.
2. Complete US1 and validate the `/config` language flow (MVP).
3. Add US2 so the dialog is safe to share in groups; US1 and US2 together are the P1 delivery.
4. Add US3 (bot buttons, clash detection, TestBot example).
5. Finish with docs, template, the `changelanguage` grep, build and tests.

## Notes

- Specs and tasks describe the current state only.
- No task covers states reachable only through hand-edited data or misuse.
- Do not edit anything under `openwiki/`.
