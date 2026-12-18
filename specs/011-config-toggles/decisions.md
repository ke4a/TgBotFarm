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
