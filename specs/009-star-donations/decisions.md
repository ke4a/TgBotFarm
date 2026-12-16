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

## Phase 2: Foundational (Blocking Prerequisites)

Implementer decisions:
- `PaymentUpdateHandler.HandleAsync(Update, IUpdateService)` is `virtual` and itself calls
  `updateService.ProcessUpdate` for what it does not handle, so the controller calls only the handler; the
  controller tests substitute it to cover a handled update.
- The handler is registered as a singleton; `PaymentsService` and `MongoPaymentSettingsStore` are internal.
- `PaymentsService.GetStarBalanceAsync` and `CreateDonateButtonAsync` throw `NotImplementedException` until
  User Stories 7 and 1, because the interface requires them and nothing calls them yet.
- `PaymentReplies` is a static helper with `SendToSenderAsync` (a message, receiver = the sender) and
  `SendToPresserAsync` (a callback, receiver = the presser through `callback_query_id`). Only replies to
  the user's own ephemeral message set `reply_parameters.ephemeral_message_id`.
- `PaymentsService.SaveAsync` validates the amounts and the contact length whatever the switches say, requires
  the contact only while payment support is on, and lists one problem per kind (one `TermsTooLong` per language).
  A store failure is logged at Error with the exception and returned as `StoreUnavailable`; the changed-fields
  log line names fields, not values.
- Shared texts use positional `{0}` placeholders and PascalCase keys; one `Languages/Shared`
  Content item flowing to every referencing project's output and publish folders.
- `AddBotPayments(botName)` is an empty registration, so the per-bot call in the host has no observable effect
  to test yet; the host test checks the payment services resolve after `AddBotFarm`.
- Existing tests that substituted `ICommandHandler` now set `IsAvailable` to true, because a substitute
  returns `false` for a default interface member.
- Review fixes: the store wraps `TimeoutException`, `InvalidOperationException` and `IOException` through
  `PersistenceFailures.Is`, and its tests sit at the store layer (a substitute collection), as for
  `MongoAppSettingsStore`; the service still catches only `PersistenceException`. `JsonLocalizationService` gained
  a constructor taking the Languages folder so its tests use a temp folder; one test still uses the default
  constructor to check the shipped shared texts load. A save with no changed fields logs "no fields".


Review findings and resolution:
- SHOULD-FIX, a MongoDB outage escaped the store as `TimeoutException`: the store now wraps persistence
  failures as `MongoAppSettingsStore` does; store-layer tests added.
- SHOULD-FIX, a reply to a button press set `reply_parameters.ephemeral_message_id` from the pressed
  message, which Telegram rejects after 15 seconds: removed; contracts/telegram-flows.md and T019 reworded.
- SHOULD-FIX, a three-sentence doc summary with a "why": `<inheritdoc/>` plus remarks.
- NITs fixed: contract-only wording on `IBotWebhookInitializer`; first read cached with `GetOrAdd` so a
  concurrent save wins; "no fields" log for an unchanged save; the admin notice text needs no plural form;
  localization tests use a temp folder instead of deleting the shipped shared texts.
- NITs left: a bot named "Shared" would collide with the shared texts (only a developer can cause it).
- Open spec question, for User Story 4: an anonymous group admin's command comes from GroupAnonymousBot,
  so a private answer has no real receiver.
- The fixes were verified by build and the full test suite, without a second review round.
