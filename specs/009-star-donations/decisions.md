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

## Phase 3: User Story 1 - Donate a fixed amount from a group

Implementer decisions:
- `DonationMessages` has `BuildText`, `CreateKeyboardAsync` (all links at once, `null` when any link fails) and
  `CreateLinkAsync` (one link, `null` on failure; User Story 2 reuses it). It is a core singleton, since it has no
  per-bot state; the invoice title, description and price label share one localized text, `DonationInvoiceTitle`,
  because Telegram requires a description.
- One failed link fails the whole press with the "Could not create a payment link" reply, so the presser never sees a
  partial set of amounts; each failed link is logged with its amount.
- `PaymentsServiceExtensions.TryGetSettingsAsync` turns a `PersistenceException` into `null` for the Donate button,
  the Donate press and the pre-checkout, so the contract's "treat as off, do not log again" lives in one place.
- `PaymentsService` takes `ILocalizationService` for the button label; `PaymentUpdateHandler` takes the bot registry,
  the payments service, localization, `IOptionsMonitor<BotConfig>` (for the admin chat, as the notification service
  does) and a logger. Its constructor is public so `TestBot.UnitTests` can build and substitute it; those tests now
  construct it with substitutes.
- `DonateCallbackHandler` is created per bot with `ActivatorUtilities` and the bot's keyed `IBotService`.
- The notice is sent with `ParseMode.Html` like the other admin messages: the donor is a `tg://user?id=` link, the
  charge ID a `<code>` element, and the donor name and chat title are HTML-encoded. A failed `getChat` is logged as a
  warning with the exception and the chat ID is used.
- A failure to send the notice is not caught: the controller already logs it, alerts the admin chat and retries
  temporary failures. The donation is logged before the notice, so a retry logs it again.
- A private chat has no title, so the notice names it with the shared text `PrivateChatName`, in the admin chat's
  language ("a private chat", "с ботом", "з ботом", so the Russian and Ukrainian notices read "в чате с ботом"
  and "у чаті з ботом").
- A refused pre-checkout is logged at Information with bot, donor ID and name, and amount; the settings read failure
  itself is logged once by the service.
- Test support: `FakeTelegramApi` answers `createInvoiceLink` and `getChat`, and `TelegramUpdates` builds
  pre-checkout queries and successful payments. The unit tests share `FakeTelegram`, a recording client whose
  refusals are HTTP 400 as Telegram's are.

Review findings and resolution:
- Invoice texts were hard-coded in English: they now follow the chat's language (`DonationInvoiceTitle`), and
  `CreateLinkAsync` takes the language.
- A private chat showed as a bare number in the notice: named with `PrivateChatName`.
- `DonateCallbackHandler` took the bot name twice: it now reads `IBotService.Name`.
- `BotWebhookInitializerService` repeated the `PersistenceException` catch: it uses `TryGetSettingsAsync`, which
  therefore takes a cancellation token.
- The callback query was not answered when the reply failed to send: it is answered in a `finally`.
- Left as is: a refused pre-checkout reads the chat language while MongoDB is down, and the admin chat language
  lookup may create a chat record.
