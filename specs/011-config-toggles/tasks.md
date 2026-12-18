# Tasks: Config Toggles

**Input**: Design documents from `/specs/011-config-toggles/`

**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/config-toggles.md, quickstart.md

**Tests**: Focused behavior tests with NSubstitute substitutes in `tests/BotFarm.Core.UnitTests`. No test calls Telegram.

**Organization**: Tasks are grouped by user story. Paths are relative to the repository root.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: The user story the task belongs to (US1, US2, US3)

Doc comments written by these tasks: a `<summary>` of 1-2 sentences describing the purpose; remarks only for a non-obvious reason. Interface comments state the contract only.

---

## Phase 1: Setup

**Purpose**: The toggle contract every story uses.

- [ ] T001 Create `IConfigToggle : IConfigButton` with `Task<bool> IsOn(long chatId)`, `Task SetOn(long chatId, bool on)` and a default explicit implementation `Task ICallbackHandler.Handle(...) => Task.CompletedTask` in `BotFarm.Core/Abstractions/IConfigToggle.cs`, as in contracts/config-toggles.md

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The main screen can show toggle states. Existing behavior is unchanged for bots without toggles.

**CRITICAL**: No user story work can begin until this phase is complete. The solution does not build between T002 and T005.

- [ ] T002 Add the parameter `IReadOnlyDictionary<string, bool> toggleStates` to `GenerateConfigMarkup` in `BotFarm.Core/Abstractions/IMarkupService.cs`, with the doc comment from the contract
- [ ] T003 In `BotFarm.Core/Base/MarkupService.cs`, build each available `IConfigToggle`'s button from `toggleStates[toggle.CallbackKey]`: label `"✅ " + text` with callback data `"<CallbackKey>:0"` when on, `"❌ " + text` with `"<CallbackKey>:1"` when off; other buttons unchanged. Keep the markers as private constants; the labels go through the existing pairing rule with the marker included
- [ ] T004 In `BotFarm.Core/Base/UpdateService.cs`, add a private method that reads `IsOn(chatId)` for each available toggle in `_configButtons`, one after another, and returns the states keyed by callback key; use it in `OpenConfig` and `ShowConfig` with the message's chat ID and pass the result to `GenerateConfigMarkup`. Do not catch exceptions from `IsOn`
- [ ] T005 Update the existing calls and substitutes of `GenerateConfigMarkup` in `tests/BotFarm.Core.UnitTests/Services/MarkupServiceTests.cs` (pass an empty dictionary) and `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs` (match any third argument)

**Checkpoint**: `dotnet build BotFarm.sln -warnaserror` is clean and all existing tests pass.

---

## Phase 3: User Story 1 - Switch a bot setting on or off from the main screen (Priority: P1) MVP

**Goal**: The main screen shows each toggle's state, and a press saves the target state and redraws the main screen in place.

**Independent Test**: In a bot with a toggle, `/config` shows ✅ or ❌ matching the setting; pressing it shows the opposite marker in the same message.

- [ ] T006 [P] [US1] Add tests in `tests/BotFarm.Core.UnitTests/Services/MarkupServiceTests.cs`: a toggle that is on gets `"✅ <text>"` and `"<key>:0"`; a toggle that is off gets `"❌ <text>"` and `"<key>:1"`; an unavailable toggle is left out
- [ ] T007 [US1] In `BotFarm.Core/Base/UpdateService.cs`, route a press whose handler is an `IConfigToggle` (after the existing availability check and `IsRefusedAsAdminOnly`) to a new private `SwitchToggle`: parse `1`/`0` from the parameter, call `SetOn(message.Chat.Id, target)`, log at Information with user (`user.Describe()`), chat title and ID, callback key and new state, then call `ShowConfig`
- [ ] T008 [US1] Add tests in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`:
  - `/config` reads `IsOn` with the command's chat ID and passes the states to `GenerateConfigMarkup`;
  - the `config` callback (Back) reads fresh states;
  - a press with `:0` calls `SetOn(chatId, false)` and a press with `:1` calls `SetOn(chatId, true)`, then edits the same message to the main screen and answers the callback;
  - `SetOn` is called before the states are read for the redraw;
  - the switch is logged at Information;
  - a press in a private chat switches the toggle

**Checkpoint**: US1 works with the existing permission checks already applied.

---

## Phase 4: User Story 2 - Toggle presses are safe for everyone in the chat (Priority: P1)

**Goal**: Stale, refused, unavailable and malformed presses never change a setting unexpectedly.

**Independent Test**: Two dialogs show a toggle as off; pressing it on both leaves it on.

- [ ] T009 [US2] In `SwitchToggle` in `BotFarm.Core/Base/UpdateService.cs`, treat a parameter other than `1` or `0` (including empty) as invalid: log a warning like the unsupported-language case, answer the callback, and neither save nor edit
- [ ] T010 [US2] Add tests in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`:
  - two presses with the same stale `:1` data both call `SetOn(chatId, true)` and never `SetOn(chatId, false)`;
  - an admin-only toggle pressed by a non-admin in a group shows the `OnlyAdmins` alert and `SetOn` is not called;
  - an unavailable toggle press is answered silently and `SetOn` is not called;
  - a press with an empty or other parameter is answered, `SetOn` is not called and no message is edited;
  - when `IsOn` throws on `/config` or on a press, the exception propagates and no message is sent or edited;
  - when `SetOn` throws, the exception propagates and no message is edited

**Checkpoint**: US1 and US2 make up the P1 delivery.

---

## Phase 5: User Story 3 - Add a toggle to a bot (Priority: P2)

**Goal**: Toggles mix with other config buttons and are documented for bot authors.

**Independent Test**: Following the guide, a bot adds a toggle backed by one chat setting, and it appears in registration order with its state.

- [ ] T011 [P] [US3] Add tests in `tests/BotFarm.Core.UnitTests/Services/MarkupServiceTests.cs`: toggles mixed with plain buttons keep their order between Language and Close; the marker counts toward the pairing length (a 13-character label is paired, a 14-character label gets its own row once the 2-character marker is added)
- [ ] T012 [P] [US3] Add a test in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`: a toggle whose key equals a reserved key, or another handler's key, makes the constructor throw, as for other callback handlers
- [ ] T013 [P] [US3] In `docs/creating-a-bot.md`, add a "Toggle buttons" subsection to the config dialog section:
  - what a toggle is and how it shows its state;
  - a minimal example: a `bool` property on the bot's chat settings, two database service methods built on `GetChatSettings` and `UpdateChatSettings`, and an `IConfigToggle` that calls them;
  - registration as a keyed `ICallbackHandler`, like other config buttons;
  - that a toggle key must leave 2 bytes for `:1` within the 64-byte callback data limit;
  - that its `LabelKey` text is shown after the marker, which counts toward the 15-character pairing limit;
  - when to use a toggle (one on/off setting) instead of a button with nested screens (more than two values, or an action with a confirmation)
- [ ] T014 [P] [US3] Extend the config-button comment in `templates/BotFarm.Bot/BotTemplate/Extensions/ServiceCollectionExtensions.cs` to name `IConfigToggle` for on/off settings

---

## Phase 6: Polish & Cross-Cutting Concerns

- [ ] T015 Run `dotnet build BotFarm.sln -warnaserror`, `dotnet test tests/BotFarm.Core.UnitTests`, `dotnet test tests/TestBot.UnitTests` and `dotnet test tests/BotFarm.UnitTests`
- [ ] T016 Manual walkthrough in quickstart.md (needs a bot with a toggle; left to the user)

---

## Dependencies & Execution Order

- Phase 1 → Phase 2 → Phase 3 (US1) → Phase 4 (US2) → Phase 5 (US3) → Phase 6.
- US2 extends `SwitchToggle` from US1 (T007 before T009).
- US3's tests and docs depend only on Phase 2 and T007; they can run in parallel with each other.
- T005 must follow T002–T004, because they change the signatures the tests call.

### Parallel Example

```text
Phase 5: T011, T012, T013 and T014 touch different files and can run together.
```

## Implementation Strategy

- **MVP**: Phases 1–3. The main screen shows states and a press switches them, with the existing admin and availability checks.
- **P1 complete**: add Phase 4 for malformed and failing presses and their tests.
- **Then**: Phase 5 docs and mixed-order tests, Phase 6 checks.

## Notes

- TestBot gets no toggle (research R7).
- Double presses on the same dialog make Telegram reject the second, identical edit; this is accepted behavior, as for other dialog buttons (research R5).
