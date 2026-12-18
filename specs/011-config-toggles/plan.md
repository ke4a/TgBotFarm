# Implementation Plan: Config Toggles

**Branch**: `[master]` | **Date**: 2026-12-18 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/011-config-toggles/spec.md`

## Summary

Bots add on/off settings to the `/config` main screen by registering a callback handler that implements
the new `IConfigToggle : IConfigButton` (`IsOn`, `SetOn`). `UpdateService` reads every available toggle's
state before it draws the main screen, and `MarkupService.GenerateConfigMarkup` takes those states to label
each toggle with ✅ or ❌ and give its button the target state (`<key>:1` or `<key>:0`). A toggle press passes
the existing availability and admin checks, then `UpdateService` saves the target state, logs it and redraws
the main screen in place. Research decisions are in [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`).

**Primary Dependencies**: Telegram.Bot 22.10.5.1 (`editMessageText`, `answerCallbackQuery`). No new packages.

**Storage**: None new in the platform; each bot stores its toggles' states, usually in its chat settings.

**Testing**:
- NUnit with NSubstitute in `BotFarm.Core.UnitTests`:
  - `MarkupServiceTests`: on/off markers and callback data, toggles mixed with plain buttons keep their
    order, the marker counts toward the pairing length.
  - `UpdateServiceTests`: `/config` shows current states and calls `IsOn` with the dialog's chat ID; a press
    saves the target and redraws in place; a repeated stale press keeps the state; a non-admin gets the alert
    and `SetOn` is not called; an unavailable toggle does nothing; an invalid parameter does nothing; an
    `IsOn` failure draws nothing.
- Existing spec 010 tests still pass, with the new `GenerateConfigMarkup` argument.
- No test calls Telegram.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service hosting bot plugin projects.

**Performance Goals**: One state read per available toggle when the main screen is drawn; no other reads.

**Constraints**:
- Bots without toggles need no change.
- `IMarkupService` gains one parameter; its only implementation is the abstract `MarkupService`.
- Callback data stays within 64 bytes (a toggle key leaves 2 bytes for `:1`).

**Scale/Scope**:
- 1 new interface, 1 changed markup method.
- `UpdateService`: state resolution, toggle routing, 1 new private method.
- Docs and template comment; no TestBot change.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | Display, routing and checks stay in BotFarm.Core; the state lives in each bot's own storage, behind the bot's toggle. No new project references. | Pass |
| II. Secure configuration and access | Admin-only toggles use the existing `IsRefusedAsAdminOnly`; nothing is saved before it passes. No settings or secrets. | Pass |
| III. Behavior-focused tests | Unit tests with substitutes cover each flow in the contract, including stale, refused, invalid and failing presses. | Pass |
| IV. Isolate and protect persistent data | No platform data; a bot's toggle writes only its own chat settings. | Pass |
| V. Operable and recoverable services | Each switch is logged with user, chat, key and state; invalid presses log a warning; read and save failures reach the update controller's existing error log and alert. The target-state design makes Telegram redeliveries safe. | Pass |
| VI. Simplest design | See below. | Pass |

**Simplest design notes**:
- A toggle is a config button, so registration, order, checks and clash detection are reused (R1).
- One new markup parameter instead of a new view model (R4).
- States are read in sequence; there are only a few (R3).
- No new startup check: toggle keys are callback keys (R1).

**Post-design re-check**: Pass. No item in Complexity Tracking.

## Project Structure

### Documentation (this feature)

```text
specs/011-config-toggles/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   └── config-toggles.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/IConfigToggle.cs     # new
├── Abstractions/IMarkupService.cs    # GenerateConfigMarkup gains toggleStates
├── Base/MarkupService.cs             # markers and target-state callback data
└── Base/UpdateService.cs             # state resolution, SwitchToggle routing

templates/BotFarm.Bot/BotTemplate/Extensions/ServiceCollectionExtensions.cs  # comment names IConfigToggle
docs/creating-a-bot.md                                                         # "Toggle buttons" section

tests/BotFarm.Core.UnitTests/Services/{MarkupService,UpdateService}Tests.cs
```

**Structure Decision**: All behavior lives in BotFarm.Core next to the config dialog from spec 010. No new
project, no TestBot change.

## Complexity Tracking

None.
