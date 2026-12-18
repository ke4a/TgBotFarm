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
