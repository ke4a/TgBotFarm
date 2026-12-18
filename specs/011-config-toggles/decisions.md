# Decisions: Config Toggles

Decisions made during implementation that the spec, plan and tasks don't record, per phase.

## Phases 1-2: Setup and Foundational

Implemented together, because Phase 1 is a single interface file.

Implementer decisions:
- `MarkupService.cs` had no BOM; the marker literals make it UTF-8, still without a BOM.
- `ReadToggleStates` reads only available toggles, so the dictionary holds exactly what the markup needs.
- `MarkupService` indexes `toggleStates[key]` directly; a missing state throws `KeyNotFoundException`, as
  the contract requires every available toggle's state.
- The "must hold every available toggle's state" rule is in the `IMarkupService` doc comment.

Deviations from plan.md: none.

Review: no blockers, should-fix or spec issues. Two nits left as they are: `OpenConfig` logs the
opening before reading states, so a failing `IsOn` leaves an "opened" entry followed by the error; and
`IsAvailable` is read twice (in `ReadToggleStates` and in the markup), which only matters if it changes
between two adjacent reads.

## Phases 3-4: User Stories 1 and 2

Implemented together, because both change `SwitchToggle` and the same test file.

Implementer decisions:
- The switch is logged as `Toggle '{CallbackKey}' switched to {IsOn} by {User} in chat '{ChatTitle}' ({ChatId})`.
  The invalid-state warning mirrors the unsupported-language one and includes the bad parameter.
- A missing parameter (no `:`) counts as invalid, like an empty one; `TryParseCallbackData` gives an
  empty string for both.
- `SwitchToggle` takes the toggle found in `ProcessUpdate` rather than looking it up again.

Deviations from plan.md: none.

Review: one should-fix, fixed in one round. The stale-press test and the parameterized press test used a
stored state opposite to the carried target, so a read-and-flip design would also have passed; they now
include a stored state equal to the target and still expect the carried state to be saved. Nits left as
they are: `IsAvailable` read twice (as in Phases 1-2), and the warning logs the raw parameter, which only a
tampered client can choose and which is at most 64 bytes.

## Phases 5-6: User Story 3 and Polish

Implementer decisions:
- The guide's example is a hypothetical previews setting of a bot called MyBot (`MyBotChatSettings`,
  `MyBotDatabaseService`), off by default and admin-only; TestBot has no toggle.
- The toggle clash test covers the four callback reserved keys; `/start` and `/config` are already
  covered by the config-button clash test, and both use the same reserved-key list.
- The new MarkupService length tests use a surrogate-pair emoji, so counting UTF-16 chars instead of text
  elements would fail them.

Deviations from plan.md: none.

Review: one should-fix, fixed in one round: the guide's `ProcessUpdate` override rule now lists toggle
presses, which only `base.ProcessUpdate` handles. Nits fixed: the example is marked hypothetical with
neutral names, and the template's doc comment keeps a one-sentence summary with the notes in remarks.
Nit left as it is: the toggle reserved-key test skips `/start` and `/config`.

T015 ran after the code changes (build clean; 1656, 83 and 492 tests pass); the review fixes were docs
and comments only. T016 (manual walkthrough) needs a bot with a toggle and is left to the user.
