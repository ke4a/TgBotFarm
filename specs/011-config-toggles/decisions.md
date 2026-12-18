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
