# Decisions: Star Donations and Payment Support

Decisions made during implementation that the spec and plan did not cover, deviations from
plan.md, and how review findings were resolved. One section per phase.

## Phase 1: Setup (Types and Contracts)

Implementer decisions:
- Callback keys are `PaymentCallbacks.Donate`, `Refund`, `RefundConfirm`, `RefundCancel`; the
  payload prefix is `DonationPayloadPrefix`.
- `BuildRefundData(donorId, amount)` returns only `<donorId>:<amount>`, the part after the callback
  key, because the dispatcher already splits at the first `:`. `TryParseRefundData` accepts digits
  only.
- `TryParseDonationPayload` accepts a leading sign, because group chat IDs are negative.
- `PaymentSettingsProblem(Kind, Language)` follows `BotProfileProblem`; `Language` is set only for
  `TermsTooLong`.
- `PaymentSettings.DonationAmounts` is `IReadOnlyList<int>` and `Terms` is
  `IReadOnlyDictionary<string, string>`; `PaymentSettingsChange` uses the same types.
- `IPaymentSettingsStore` has `GetAsync` and `UpsertAsync` and documents `PersistenceException`,
  following `IBotSettingsStore`.
- The records, interfaces and constants have no tests of their own; `PaymentCallbacks` has 33.

Review findings and resolution:
- SPEC-ISSUE, no synchronous settings read for `IsAvailable`: the owner approved adding
  `IPaymentsService.GetCachedSettings` (contract, research R12 and tasks updated).
- SPEC-ISSUE, a dashboard save after a failed read could overwrite the stored contact and terms: the
  owner approved making `GetSettingsAsync` throw `PersistenceException`; bot-side callers treat
  payments as off, and the card shows the failure with a retry and no Edit (contract, research R10,
  plan and tasks updated).
- SHOULD-FIX: `StoreUnavailable` docs now say why a change was not stored instead of calling it a
  broken rule, and say an unconfirmed write may have been stored.
- SHOULD-FIX: `StarBalanceResult.Failed` has no error code (nothing used it); data-model updated.
- NITs fixed: `Loaded` carries `long`, matching Telegram; `PaymentCallbacks` is `internal`;
  `CreateDonateButton` is `CreateDonateButtonAsync`.
- The fixes were verified by build, the core unit tests and reading the changed files, without a
  second review round.
