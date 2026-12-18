# Decisions: Config Dialog

Decisions made during implementation that the spec and plan did not cover, deviations from
plan.md, and how review findings were resolved. One section per phase.

## Phase 1: Setup

Implementer decisions:
- Shared texts (en-US): `ConfigPrompt` "Bot settings", `ConfigLanguageButton` "🌐 Language",
  `ConfigBackButton` "⬅️ Back", `ConfigCloseButton` "✖️ Close", `OnlyAdmins` "Only administrators can
  do this.", `ConfigCommandDescription` "Open the bot settings"; ru-RU and uk-UA translate them. The
  emoji prefixes follow the existing ⭐ donation buttons.
- `ChooseLanguage` and `NowISpeak` stay in each bot's language files (research R8).

Deviations from plan.md: none. The build fails until Phase 3 removes the remaining uses of
`Constants.Commands.ChangeLanguage`, as the Phase 2 checkpoint in tasks.md states.

Review: no blockers or should-fix findings. One nit: the `IsAvailable` summary did not mention
presses on the button's nested screens; reworded in `IConfigButton.cs` and the contract.

## Phase 2: Foundational

Implementer decisions:
- `BotCommandMenu.ChangeLanguageDescriptionKey` is renamed `ConfigDescriptionKey` (value `ConfigCommandDescription`).
- `GenerateConfigMarkup` and `AddConfigBackButton` read the labels from the shared keys `ConfigLanguageButton`,
  `ConfigCloseButton` and `ConfigBackButton` through the bot's localization service, so a bot can override them.

Deviations from plan.md: none. BotFarm.Core does not build until Phase 3 updates `UpdateService.cs`.

Review: no blockers or should-fix findings. Nits: the UTF-8 BOM dropped from `IMarkupService.cs` was
restored; a `LabelKey` missing from every language file makes `/config` fail to send, which only a
typo by the bot author causes, so no code was added and the guide (T028) says the key must exist.

## Phase 3: User Story 1

Implementer decisions:
- `UpdateService` gains protected `OpenConfig`, `ShowConfig`, `ShowLanguages` and `CloseConfig`, next to
  the existing protected `Welcome` and `SetLanguage`; `SetLanguage` keeps its signature.
- The constructor keeps the `IConfigButton` handlers in a list, in registration order.
- `WebApplicationExtensionsTests` keeps `clearchatdata` until TestBot's command is removed; T015 and
  T024 in tasks.md now say so.
- The menu test descriptions are renamed to match `ConfigDescriptionKey`.

Deviations from plan.md: none.

Review: no blockers or should-fix findings. Nits left as they are: two presses of Close or of the same
navigation button at nearly the same moment make the second Telegram edit fail and alert the operator,
the same as a double press on the language list before this feature; the new methods could be private;
some language-set tests overlap; the Back label language in `GenerateLanguageMarkup` is covered only
through `AddConfigBackButton`.
