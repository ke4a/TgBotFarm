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

## Phase 4: User Story 2

Implementer decisions:
- The check is a private `IsRefusedAsAdminOnly`, called in `ProcessUpdate` before the callback key is
  routed, because the built-in keys never reach `HandleCallback`. A refused press is logged at
  Information with the key, user and chat; the alert uses the chat's stored language.

Deviations from plan.md: the check sits in `ProcessUpdate`, not in `HandleCallback` as research R3
first said. The reviewer raised this as a SPEC-ISSUE; with the user's approval R3, T017, T019, T028
and the contract now place the check in `ProcessUpdate`, put the availability check (T019) just
before it, and tell bots that override `ProcessUpdate` to pass callback queries to the base method or
check admin rights themselves. R3's FR-009 rationale now says anonymous administrators pass because
Telegram lists them with their user IDs and a press carries the real user.

Review: no blockers or should-fix findings. Nits: the anonymous-administrator test listed in T018 was
missing and is added; `_callbackHandlers` is looked up twice per press, left as is.

## Phase 5: User Story 3

Implementer decisions:
- The availability check sits in `ProcessUpdate` just before `IsRefusedAsAdminOnly`.
- The constructor builds both key dictionaries through `ToHandlerDictionary`, which throws
  `InvalidOperationException` ("Bot 'X' registers the command|callback key 'K' more than once." or
  "... which the platform reserves."). One reserved set (`/start`, `/config`, `config`,
  `config-language`, `config-close`, `language-set`) applies to commands and callbacks; the core payment
  keys every bot gets take part in the duplicate check.
- `BotWebhookInitializerService.EnableAsync` resolves the update service after `Initialize` and the
  base URL, before the webhook is set.
- TestBot's button label is `ClearChatDataButton` ("🗑 Clear chat data"); any parameter other than
  `yes` shows the confirmation screen.
- The test helper `CreateConfigButton` sets `IsAvailable` to true, because NSubstitute returns false
  for default interface members.

Deviations from plan.md: none in code. The reviewer raised a SPEC-ISSUE: plan.md, research R7 and
T021/T026 named `InitializeAsync`; with the user's approval they now say `EnableAsync`.

Review: no blockers or should-fix findings. Nits fixed: a duplicate config-button test removed; a
TestBot test renamed to match the screen it checks. Nits left: the duplicate-key message says "more
than once" when a bot key matches a core payment key; a `/clearchatdata` prompt sent earlier shows the
new confirmation screen when its No is pressed; a clash is retried three times after network calls;
one test asserts text its own stub supplies.

## Phase 6: Polish

Implementer decisions:
- The guide's `DescriptionKey`/`Visibility` example uses a made-up `/stats` command shown to group
  administrators, because TestBot no longer has an admin-only command.
- The guide lists `OpenConfig`, `ShowConfig`, `ShowLanguages`, `CloseConfig` and `SetLanguage` among the
  protected helpers, and states the `ProcessUpdate` override rule once, in the routing paragraph.
- The integration tests were not run: Docker is not available on this machine. T031 (manual
  walkthrough against a live bot) is left to the user.

Deviations from plan.md: none.

Review: two should-fix findings, both fixed in one round: the guide said a `LabelKey` missing from one
language file breaks `/config` in that language (it falls back to the en-US label), and that all dialog
texts come from the shared files (the language screen's `ChooseLanguage`, `NowISpeak` and `Language`
come from the bot's own files). Nits fixed: placeholder constructor in the handler snippet, the
duplicated override rule, line wrapping, "are built in". The T030 nit did not apply: the build and the
three test projects ran in this phase.
