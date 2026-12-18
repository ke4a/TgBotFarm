# Implementation Plan: Config Dialog

**Branch**: `[master]` | **Date**: 2026-12-18 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/010-config-dialog/spec.md`

## Summary

Every bot gets a built-in `/config` command. `UpdateService<TChatSettings>` sends the main screen and
handles the built-in callbacks: `config` (main screen), `config-language` (the language list),
`language-set` (choose a language) and `config-close` (close the dialog). These replace `/changelanguage`.

Bots add buttons by registering callback handlers that also implement the new `IConfigButton`
interface (`LabelKey`, `AdminOnly`, `IsAvailable`). The update service checks admin rights and
availability before calling a handler, so every press of a config button's key is covered, nested
screens included. `MarkupService.AddConfigBackButton` gives bots a localized Back button.

Duplicate keys, and keys equal to built-in ones, make the update service constructor throw. The
webhook initializer resolves the update service before it sets the webhook, so such a bot fails to
start. TestBot moves "clear chat data" into the dialog as the example. Research decisions are in
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`).

**Primary Dependencies**: Telegram.Bot 22.10.5.1 (inline keyboards, `editMessageText`,
`deleteMessage`, `answerCallbackQuery` alerts, `getChatAdministrators`). No new packages.

**Storage**: None new; the chat language stays in each bot's chat settings.

**Testing**:
- NUnit with NSubstitute in `BotFarm.Core.UnitTests`, covering:
  - `UpdateService`: routing, permission checks, availability, clashes, Close fallback;
  - `MarkupService`: main screen, language list, Back;
  - `BotCommandMenu`;
  - `BotWebhookInitializerService`: a clash fails `InitializeAsync`.
- `TestBot.UnitTests` for the clear-chat-data button.
- `BotFarm.UnitTests` language key parity for the shared keys.
- No test calls Telegram.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service hosting bot plugin projects.

**Performance Goals**:
- One `getChatAdministrators` call per admin-only press in groups, as existing admin actions make.
- No database read beyond the chat language that is already read for each update.

**Constraints**:
- Bots need no change to their update service constructors.
- Callback data stays within 64 bytes.
- The dialog is an ordinary message, never ephemeral.

**Scale/Scope**:
- 1 interface, 2 markup methods and 4 built-in callbacks.
- Changes to `UpdateService`, `MarkupService`, `BotCommandMenu`, `Constants` and the webhook
  initializer.
- 6 shared text keys in 3 languages.
- TestBot: 1 handler converted, 1 command removed.
- Docs and template updates.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | The dialog, permission checks and Back button live in BotFarm.Core. Bots only add keyed `ICallbackHandler` registrations, under their own name, so one bot's buttons never show in another's dialog. No new project references. | Pass |
| II. Secure configuration and access | Admin-only presses are checked by the platform with the existing `IsFromAdminOrPrivate` helper. No settings or secrets are added. | Pass |
| III. Behavior-focused tests | Unit tests with substitutes cover each flow in the contract, clashes and the Close fallback. Language parity tests cover the new keys. No live Telegram. | Pass |
| IV. Isolate and protect persistent data | No new data. The language is still stored in the bot's own database. | Pass |
| V. Operable and recoverable services | Logged: opening the dialog, language changes (as today), Close and its fallback, and refused presses. A clash fails enabling with a log entry naming the key, and the dashboard shows the bot in Error, the existing recovery path. | Pass |
| VI. Simplest design | See below. | Pass |

**Simplest design notes**:
- The built-ins stay in the update service; there is no new handler hierarchy (R1).
- A config button is a callback handler with three extra members, so it needs one registration and
  no constructor changes (R2).
- One permission check, at the single dispatch point (R3).
- The Back button is a markup method; the bot edits with the plain Telegram call (R5).
- Clash detection reuses the constructor that already builds the key dictionaries, and adds a single
  resolve at startup (R7).
- The Close fallback exists because Telegram refuses to delete old messages, which happens in
  normal use (R6).

**Post-design re-check**: Pass. No item in Complexity Tracking.

## Project Structure

### Documentation (this feature)

```text
specs/010-config-dialog/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   └── config-dialog.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/IConfigButton.cs            # new
├── Abstractions/IMarkupService.cs           # GenerateLanguageMarkup, AddConfigBackButton, GenerateConfigMarkup
├── Base/MarkupService.cs                    # main screen, language list, Back
├── Base/UpdateService.cs                    # /config, built-in callbacks, checks, clashes
├── Constants.cs                             # Config command and callback keys; ChangeLanguage removed
├── Services/BotCommandMenu.cs               # /config replaces /changelanguage
├── Services/BotWebhookInitializerService.cs # resolves the update service before the webhook
└── Languages/Shared/{en-US,ru-RU,uk-UA}.json

TestBot/
├── Handlers/Callbacks/ClearChatDataCallbackHandler.cs  # becomes IConfigButton
├── Handlers/Commands/ClearChatDataCommandHandler.cs    # removed
├── Services/TestBotMarkupService.cs                    # confirmation screen with Back
├── Extensions/ServiceCollectionExtensions.cs
├── Constants.cs
└── Languages/TestBot/*.json                            # ChangeLanguageCommandDescription removed, button label added

templates/BotFarm.Bot/BotTemplate/                      # Constants comment, language files
docs/creating-a-bot.md                                  # /config and config buttons

tests/
├── BotFarm.Core.UnitTests/Services/{UpdateService,MarkupService,BotCommandMenu,BotWebhookInitializerService}Tests.cs
├── BotFarm.Core.UnitTests/Telemetry/UpdateMetricsTests.cs
├── BotFarm.UnitTests/{WebApplicationExtensions,Telemetry/TelemetryStartupService}Tests.cs
└── TestBot.UnitTests/                                  # handler and controller tests
```

**Structure Decision**: The feature lives in BotFarm.Core, next to the existing built-in commands. TestBot
is the reference use. No new project.

## Complexity Tracking

None.
