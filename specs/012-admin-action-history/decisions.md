# Decisions: Admin Action History

Implementation decisions that are not in [plan.md](plan.md), deviations from it, and how review findings were
resolved, by phase of [tasks.md](tasks.md).

## Phase 1: Foundational

Implementer decisions:
- `AdminActions` holds the action codes and `All`, with nested `Types`, `Reasons` and `Details`.
- A detail is `AdminHistoryDetail(Code, Value)`. An empty `Details` list is left out of the document and reads
  back as empty.
- `AdminHistoryPage.TotalCount` is an `int`, like the table's `TotalItems`.
- `FindAsync` translates `MongoException` and `TimeoutException` only; a missing connection string is not turned
  into a `PersistenceException`.

Deviations from plan.md: none.

Review: no blockers.
- Should-fix: a refused second broadcast was logged as "already changing state". The `BotControlBusyException`
  message now covers any operation in progress.
- Spec issue: two rows of the results table in contracts/recording.md disagreed about a database failure during
  a backup action. `StoreUnavailable` now applies to all actions except backups, which keep their own reason.
- Nits left as they are: `RecordAsync` limits the write with both a token and `WaitAsync`, which also covers a
  driver call that does not react to the token; the first remarks sentence of `MongoAdminHistory`.
- For T042: the test must also fail for a code missing from `AdminActions.All`.
