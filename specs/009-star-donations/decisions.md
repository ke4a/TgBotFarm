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

## Phase 4: User Story 2 - Donate any amount

Implementer decisions:
- `DonationReplies` is an internal static class, not an injected service: `Classify(message, botId, botName, logger)`
  returns `DonationReplyKind` (`Other`, `AnswersDonationFlow`, `Unlabelled`) and writes the Debug line, and
  `TryParseAmount` reads the number. The logger is passed in, as `TryAnswerCallbackQuery` takes one.
- The bot's own ID is `client.BotId` (from the token), because `IBotService.Me` is null until the bot is initialized.
- `DonationMessages` is now public: `PaymentUpdateHandler` is public with a public constructor that `TestBot.UnitTests`
  calls, and a public constructor cannot take an internal type. Its tests and `TestBot.UnitTests` pass one.
- An unlabelled whole number outside 1 to 10,000 is passed on like other unlabelled text (it may be meant for the bot);
  only messages that answer the donation flow get the range hint for it.
- The message that carries the "Donate {amount}" button reuses the thank-you `DonationMessage`; the button label uses
  the existing `DonateAmountButton`.
- The range hint prints the limit as `10000`, as the invitation text does.
- The integration test for a message that is passed on observes TestBot's update service through an ephemeral
  `/getlastgif` command replying to the donation message (TestBot ignores other text); the number-text rules are
  covered by the unit tests.
- `TelegramUpdates` gained `WithEphemeralMessageId`, `WithReplyTo` and `WithUrlButton`.

Review changes (Phase 4):
- Private chats: `DonationReplies` also qualifies a message from a private chat. A private message that replies to the
  bot's invoice-button message answers the donation flow; one without a replied-to message is `Other` (passed on),
  since unlabelled stays ephemeral-only. The handler therefore looks at every private text message with a sender; the
  Debug line is written for each of them.
- Out-of-range unlabelled numbers are passed on whether donations are on or off (the code already did; a test for the
  off case was added).
- The private-chat unit test that put an ephemeral ID on a private message was replaced by tests for a number reply, a
  text reply and a bare number; the integration flow has the private-chat number reply, and the `/getlastgif` check
  runs as a reply to the donation message and to a non-invoice bot message.
- `DonationReplies.IsCandidate` gates both the handler and `Classify`, so a command or a non-text message never looks up
  the bot's client; the controller tests in `TestBot.UnitTests` now give the registry substitute a bot service with a
  client for the private text messages they send through the real handler.

Review findings and resolution:
- First review: no blockers. `DonationMessages` being public was confirmed and is now in plan.md.
- SPEC-ISSUE, number replies in private chats: the owner decided they count. FR-007, the "Number reply" contract,
  research R3 and T038 were updated, and the code followed (see Review changes above).
- SPEC-ISSUE, the contract table: rows now say "Whole number 1–10,000"; the code already matched.
- NITs fixed: the `Classify` remarks removed, the `WithEphemeralMessageId` summary reworded, and the pass-on
  integration check extended to a reply to a non-invoice bot message.
- Accepted as in Phase 3: the chat language is read before the settings.
- Second review of the fix round, no blockers:
  - SHOULD-FIX, fixed: the class summary, the Debug line and the payments-service log row no longer say "ephemeral",
    since private-chat messages are checked too.
  - SPEC-ISSUE, fixed: spec.md said "private reply" for a reply only the bot sees, which now reads as a private chat.
    Both places now say "a reply that only the bot sees", and User Story 2 has a private-chat scenario.
  - NITs: the T040/T041 text now names the private-chat cases; the private-chat integration test now checks the
    invoice payload and amount. Left as is: `Classify` repeating `IsCandidate`, which is cheap and keeps its tests
    self-contained.

## Phase 5: User Story 3 - Turn donations on and set the amounts

Implementer decisions:
- `PaymentSettingsDialog` receives the card's `PaymentSettings` as a parameter, not a second read, and sends
  `PaymentSupportEnabled`, `SupportContact` and `Terms` unchanged, so a save from the donation part never alters them.
  User Story 4 adds their fields.
- Without the contact field, a bot with no stored support contact cannot have donations turned on yet: the service
  answers `ContactRequired`, shown next to the donations switch with "Donations need payment support, which needs a
  support contact". User Story 4 moves it to the contact field.
- Problem placement: the four amount kinds appear under the amount list; `ContactRequired` under the donations
  switch; `ContactTooLong`, `TermsTooLong`, `StoreUnavailable` and an unexpected exception in the alert at the end of
  the dialog. The two length kinds cannot occur until User Story 4 and their texts carry no language yet.
- The dialog does not validate: an empty amount entry is sent as 0 and the service rejects it as out of range, so
  the rules live in one place. Add is disabled at six entries and remove at one, so `NoAmounts` and `TooManyAmounts`
  are only shown if the service ever returns them.
- The limits in the messages come from `PaymentLimits` as format arguments, not from the text.
- An unexpected exception while saving is logged with the exception and shown as "The payment settings could not be
  saved"; the dialog stays open. It does not reuse the `StoreUnavailable` text, which says the database did not
  confirm the change.
- The command menu is registered after every accepted save of an enabled bot, as the contract says, not only when
  payment support changed. A failed registration is reported by the initializer, so the dialog still closes as saved.
- The dialog draws its own title and asks before closing through the close button and Cancel, like
  `BotProfileDialog`, with its own `PaymentSettingsDialog.Discard.*` texts. Escape and a backdrop click do not close it.
- The card reads the settings itself and treats only `PersistenceException` as "could not be loaded" (the service has
  logged it, so the card does not log again). It reloads after a saved dialog, not on cancel. It is not recreated when
  the Settings card saves, because payment settings do not depend on bot settings.
- The card shows donations as "On" or "Off" and the amounts under "Amounts, Stars", also while donations are off.
- Tests: bUnit dialog tests answer the unsaved-changes prompt without awaiting the click that opened it, as
  `BotProfileDialogTests` does; `BotDashboardRenderTests` stubs the new card and expects it after Settings in the
  narrow column.

Review changes (Phase 5):
- `DashboardPayments.OpenDialog` reads the settings again when the dialog opens, so a second administrator's save is
  not reverted by a copy the card loaded earlier; when that read fails with `PersistenceException` the card shows its
  read-failure state with a retry and no Edit button, and the dialog does not open. The card shows the fresh settings
  even when the dialog is cancelled.
- The amount remove button uses `Color.Error` and `Icons.Material.Outlined.Delete`, like the other remove actions.
- Russian and Ukrainian texts say "донат" / "Донаты" / "Донати" instead of "пожертвование" / "пожертва", in the shared
  bot texts (`DonationsUnavailable`, `DonationInvoiceTitle`, `DonationNotice`, `TermsDefault`,
  `TermsCommandDescription`) and the matching test. The admin strings already used it.
- Left as is: the empty amount entry is rejected by the service, not by the dialog.

Review findings and resolution:
- No blockers.
- SPEC-ISSUE, US3 cannot be tested on its own: turning donations on needs payment support with a contact, and the
  contact field comes in Phase 6. The owner chose to note the dependency: the US3 Independent Test in spec.md and
  the Phase 5 test, checkpoint and dependency notes in tasks.md now say so. No code change.
- SHOULD-FIX, fixed: the dialog edited the settings read when the card loaded, so a second admin's save could
  silently revert the first. The card now reads the current settings when Edit is pressed.
- NIT, fixed: the amount remove button uses `Color.Error` with the outlined delete icon, like the other removes.
- NIT, owner decision: Russian and Ukrainian use "донат" / "Донаты" / "Донати" everywhere, including the bot's own
  texts; the button label and the word for Stars are unchanged.
- NIT, left as is: two blank amounts give both the range and the duplicate message, since validation stays in the
  service.
- Forward note for Phase 9: `DashboardPayments` is not keyed on the dashboard's settings version, so the balance's
  "unavailable until the bot is configured" state needs the card to reload (or be keyed) when a token is saved.
- Decided before Phase 6 (spec updated): an anonymous group administrator's /terms, /support or /paysupport gets an
  ordinary group message (FR-012, the "Ephemeral reply" contract, research R2, T051, T057).

## Phase 6: User Story 4 - Offer payment support

Implementer decisions:
- `TermsCommandHandler` and `SupportCommandHandler` are internal and created per bot with `ActivatorUtilities` and the
  bot's keyed `IBotService`, like `DonateCallbackHandler`. `SupportCommandHandler` takes the command as a constructor
  argument and picks the answer and description keys from it; `AddBotPayments` registers it twice.
- Both handlers read `IPaymentsService.GetCachedSettings` for availability, the contact and the terms, so a command reads
  no database; the router checks `IsAvailable` before `Handle`.
- The terms lookup matches the chat language exactly, then the default entry, then the shared `TermsDefault` text with the
  contact. The answer is plain text, so a contact or terms text with markup is shown as typed.
- `PaymentReplies.SendToSenderAsync` sends an ordinary group message, with no reply parameters, to any sender whose
  message has a `sender_chat`: an anonymous group administrator or a member posting as a channel. Telegram shows both as a
  shared account that cannot receive an ephemeral message. This holds for commands from the menu with an
  `ephemeral_message_id` and for number replies, so an anonymous administrator's donation button or range hint is a
  message everyone in the group sees; the owner accepted this.
- The dialog reuses `BotProfileLanguagePicker` and the `profile-counter` styles for the terms language picker and count.
  The picker gained an optional `AriaLabel`, so it does not read out "Profile language" in this dialog. The dialog's
  entries are the default entry and `ILocalizationService.GetAvailableLanguages(botName)`; terms of a language the bot no
  longer has stay in the settings and are saved unchanged.
- The dialog sends the terms dictionary as edited, and the service trims and drops empty entries. The unsaved-changes check
  compares the trimmed non-empty entries, so an empty or whitespace-only edit is not a change. The terms field has no
  `MaxLength`: the counter turns red above 4096 and the service rejects the save, as for the amounts.
- Payment support is sent as `donations on || switch`, so toggling donations on and off again returns the switch to its
  stored value.
- Problem placement now: `ContactRequired` and `ContactTooLong` under the contact field, `TermsTooLong` under the terms
  field, naming the entry ("The default terms ..." or "The terms for ru-RU ..."); `StoreUnavailable` and an unexpected
  error stay in the alert at the end. The `ContactRequired` text changed to "Payment support needs a support contact."
  because it no longer sits under the donations switch.
- The card shows payment support on or off, the support contact ("Not set" when empty), which terms entries are set
  ("Default", then language codes; "None" when there are none) and, whenever the default entry is not set, the note that
  the shared default terms are used where the bot has none of its own. The note follows the default entry, not an empty
  terms set, because a bot with terms for one language only still falls back to the shared terms in the others.
- The integration test registers the menus through `IBotWebhookInitializer.RegisterCommandMenusAsync` after saving the
  settings, as the dialog does, and reads the `setMyCommands` calls made after that. `TelegramUpdates` gained
  `FromAnonymousAdministrator`.
- `AddBotFarm_TestBotServicesReceiveTheBotsIdentity` now lists TestBot's two commands and the three payment commands
  instead of counting two.

Review changes (Phase 6):
- A message with any `sender_chat` gets the ordinary group message, not only one whose `sender_chat` is the group, so a
  member posting as a channel is answered too. The private-chat check in that condition was dropped as redundant.
- A test pins the anonymous administrator's number reply: an ordinary group message with the "Donate 7" button.
- `LanguageNames.Of(code)` (BotFarm.Shared/Utilities) gives the culture name the terms picker shows, and the picker, the
  `TermsTooLong` message and the card's Terms row all use it; the default entry stays "Default".
- Russian `TermsDefault` says "обращайтесь" like `SupportAnswer`.

Review findings and resolution:
- No blockers.
- SPEC-ISSUE, an anonymous admin's number reply: because the rule sits in the shared `SendToSenderAsync`, the
  payment button or range hint goes to the whole group. The owner accepted this: anyone who uses the button only
  donates to the bot. spec.md (FR-007 and Edge Cases), the "Ephemeral reply" contract and research R2 now say so, and
  a test pins it.
- SPEC-ISSUE, a member posting as a channel: their command got no answer. The owner chose the same ordinary group
  message; the check is now `sender_chat` set, in the spec, contract, research, T051 and T057. The test that used a
  message shape Telegram never sends was replaced.
- NITs fixed: the redundant private-chat check was dropped. The terms error and the card's Terms row show language
  names through the new `LanguageNames.Of`, which the picker also uses. The Russian default terms say "обращайтесь".
- NIT, carried to T070: a bot that registers its own `/terms`, `/support` or `/paysupport` has two handlers for one
  command and cannot handle any update, so the developer docs must say these names are reserved.

## Phase 7: User Story 5 - Refund a donation

Implementer decisions:
- `RefundCallbackHandler` is internal and takes its callback key as a constructor argument, so `AddBotPayments` registers
  one instance per key (`pay-refund`, `pay-refund-yes`, `pay-refund-no`), as `SupportCommandHandler` is registered once per
  command. It reads the admin chat from `IOptionsMonitor<BotConfig>`, like `PaymentUpdateHandler`.
- The Refund keyboard is built by the static `RefundCallbackHandler.CreateRefundKeyboard`, which the notice and the Cancel
  callback share. `PaymentUpdateHandler.DisplayName` became internal so the "Refunded by" line names the administrator the
  way the notice names the donor.
- The notice is edited by appending a line to `message.Text` and sending the message's own entities back, with no parse
  mode, so the donor link and the code entity keep their places and the omitted keyboard is removed.
- Only `ApiRequestException` counts as Telegram refusing the refund. A transport failure or timeout is not caught: it is a
  temporary error, so the controller answers 503 and Telegram sends the Confirm update again. A repeat after a refund
  that went through gets `CHARGE_ALREADY_REFUNDED` and marks the notice as already refunded.
- Both refusals, the already-refunded one and any other, are logged as Warning with the exception and Telegram's
  description (the contract's "Refund refused" row); a refund that went through is logged at Information.
- A callback with unreadable refund data, or from a chat other than the admin chat, is only answered. A notice without its
  code entity is not guarded against, since only the bot's own notices carry the buttons.
- The amount in the callback data is `(int)payment.TotalAmount`, because `SuccessfulPayment.TotalAmount` is `long` and the
  amount is at most 10,000.
- Test support: `FakeTelegram` answers `edit*` methods with a message, as Telegram does for chat messages. `FakeTelegramApi`
  gained `Refuse(method, when, description)` to make one Bot API call fail with a 400 error, and `TelegramUpdates` gained
  `WithEntity` and an optional presser for `CallbackQuery`. The integration test rebuilds the notice as Telegram delivers
  it with a button press (plain text with a `code` entity) rather than converting the HTML the bot sent.

Review findings and resolution:
- No blockers, no SPEC-ISSUE.
- SHOULD-FIX, fixed: the decisions above described the transport-failure path wrongly (it is retried through Telegram's
  redelivery, not left to the administrator) and called research R7 stale after it had been brought in line.
- NIT, fixed: the refund log lines no longer print the administrator's ID twice.
- Accepted, rare races between administrators or with timeouts, each leaving the notice marked as refunded:
  - two Confirms at once can end with "Already refunded." in place of "Refunded by …" (the log keeps the name);
  - a refund whose response is lost is retried and logged as an already-refunded Warning;
  - a second identical press gets Telegram's "message is not modified", logged as an error, as elsewhere in the code;
  - a Cancel racing a Confirm can restore the Refund button, and pressing it then marks the notice already refunded.
- Left as is: the two test fakes' `Refuse` methods take their parameters in different orders.

## Phase 8: User Story 6 - Add the Donate button to a bot's message

Implementer decisions:
- `DonateCommandHandler` builds the keyboard itself with `new InlineKeyboardMarkup(donate)`, so `ITestBotMarkupService` is
  not involved: the whole payment part of TestBot is the `CreateDonateButtonAsync` call.
- The handler answers in every case. While donations are off, the reply is the same demo message with no keyboard, as
  quickstart step 1 expects. The message is a reply to the command, like TestBot's other handlers.
- The demo text says what donations are for ("Donations help keep this bot running."), in the TestBot language files under
  `DonateDemoMessage`; the command description key is `DonateCommandDescription`. Russian and Ukrainian use "донат" /
  "Донаты" / "Донати". All three files have the same keys.
- The developer docs are a new final section, "11. Add the Donate button (optional)", so the numbered steps keep their
  numbers. It links to `DonateCommandHandler` as the example and states that `/terms`, `/support` and `/paysupport` are
  reserved, carrying forward the Phase 6 note.
- `/donate` is now a command in TestBot's menus, so `WebApplicationExtensionsTests` expects it in TestBot's handler list and
  in the group and administrator menus.
- The integration tests set donations on or off through `IPaymentsService.SaveAsync` before sending `/donate`, like
  `DonationWebhookTests`.

Review findings and resolution:
- No blockers, no SPEC-ISSUE.
- SHOULD-FIX, fixed: the docs said a bot registering its own `/terms`, `/support` or `/paysupport` fails to start. It
  starts, but its update service cannot be built, so every update fails. The docs now say not to register them, and why.
- NIT, left as is: `TestBotWebhookTests` has its own copy of the small `DonationsAre` helper, since each fixture owns
  its app.

## Phase 9: User Story 7 - See the bot's Star balance

Implementer decisions:
- `PaymentsService` takes `IBotRegistry` (new constructor parameter) to reach the bot's client, as `BotProfileService`
  does; `BotNotConfiguredException` from the client maps to `NotConfigured`. The three earlier test fixtures that build the
  service pass a registry substitute.
- `GetStarBalanceAsync` catches `RequestException`, `HttpRequestException` and `OperationCanceledException`, rethrows a
  cancellation the caller requested, and logs any other failure at Error with the exception and the bot name. It logs
  nothing for `NotConfigured`, and no log entry carries a token. `StarAmount.Amount` is returned whole.
- T073 said `Failed` carries Telegram's error code; the Phase 1 decision (`StarBalanceResult.Failed` has no code) and the
  data model say it does not, so the task text was corrected and the exception in the log carries the error.
- The balance is the first row of the card and is independent of the settings: it shows while the settings cannot be read,
  and a failed balance does not hide the settings. `OnInitializedAsync` starts the balance load without awaiting it, so the
  settings rows appear as soon as they are read; a skeleton shows until Telegram answers.
- Reload is a small `Color.Info` refresh icon button beside the amount, like the other cards' refresh buttons, disabled
  while loading; the previous amount stays shown while it reloads. The failure shows the message and an outlined Retry
  button; "unavailable" shows text only, since saving a token recreates the card.
- Forward note from the Phase 5 review: `DashboardPayments` is keyed on `_settingsVersion` in `BotDashboard`, like the
  Profile, Settings and Webhook cards, so saving a token from the Settings or Webhook card recreates it and reloads both the
  settings and the balance. `BotDashboardRenderTests` covers it.
- Admin keys `Payments.Balance`, `.LoadError`, `.Reload`, `.Retry`, `.Unavailable` exist in all three languages; the label
  is "Balance, Stars" / "Баланс, Stars", like "Amounts, Stars".
- The core balance tests were written before the service body but after the signature existed, so they were not run against
  the `NotImplementedException` stub; the card tests were run first and failed on the missing elements.

Review findings and resolution:
- No blockers, no SHOULD-FIX.
- SPEC-ISSUE, fixed: the contract's log table had no row for the balance read failure; "Balance read failed | Error
  (exception attached) | bot" was added.
- NITs, left as is: the fire-and-forget balance load has no catch-all, because the service already catches every failure
  Telegram.Bot raises. The load is not cancelled when the card goes away, a single cheap call Blazor ignores once the
  card is disposed. `Payments.Balance.Retry` repeats `Payments.Retry`, as T074 asked for a separate string.
- The `@key` on the settings version was checked: nothing is lost while the Payments dialog is open, and the recreated
  card reads the balance with the newly applied client.

## Phase 10: Polish

Implementer decisions:
- T078 is marked done without the group privacy mode result, which depends on the manual checks of T081. The sentence
  about it is added to the README's Payments section after T081.
- The README documents the feature in a new "Payments" section under Configuration, after "Bot profile", and adds one
  line to the Features list. The Donate button for bot developers is linked to the existing section 11 of
  `docs/creating-a-bot.md` instead of being repeated.
- T079 found nothing to change. The doc comments of the files in the task, and of the new models, the Mongo store and the
  `ICommandHandler` and `IUpdateService` additions, already have one or two sentence purpose summaries, interface docs
  that state the contract, and remarks only on the implementations (`PaymentsService`, `PaymentReplies`,
  `RefundCallbackHandler`, `DashboardPayments`, `PaymentSettingsDialog`). A search for history and old-behaviour wording
  in them found none.
- T080 needed no fixes: `dotnet build BotFarm.sln -warnaserror -nodeReuse:false` has no warnings, and the full suite
  passes (TestBot 88, Shared 715, Core 1565, BotFarm 492, integration 156).

Review findings and resolution:
- No blockers. T079 confirmed by a spot-check.
- SHOULD-FIX, fixed in README.md: the shared-terms note is on the card, not the dialog; the terms fallback goes to
  the shared terms whenever the default entry is missing; command answers are seen by everyone when sent by an
  anonymous administrator or a member posting as a channel (and an anonymous administrator's amount reply likewise).
- SPEC-ISSUE, fixed: US4 scenario 6 and FR-014 said "a bot without any terms" gets the shared terms; they now say a
  language without its own terms and without default terms gets them, as the code and the card do.
- NITs, fixed in README.md: the card's contents are listed, the command menu is also refreshed when payment settings
  are saved, and an already refunded payment marks the notice instead of a failure message.
- Left open: T081, the manual checks against real Telegram, and the README's group privacy mode sentence that depends
  on it.

## After implementation: ephemeral commands in the private-chat menu

- The owner's manual check found that Telegram hides commands marked `is_ephemeral` from the private-chat menu; the
  group menus show them. `BotCommandMenu.Build` now marks no command ephemeral in the default (private-chat) list and
  keeps `IsEphemeral` in the group and group-administrator lists. research R2, the command table in the Telegram flows
  contract, the `IsEphemeral` note in the payments-service contract and plan.md say so.

## After implementation: group privacy mode

- The owner's manual check (quickstart step 5) found no difference with group privacy mode on or off: donations,
  number replies and `/support` behave the same. The README's Payments section says so.

## After implementation: typed commands in groups

- The owner's manual check (quickstart step 6) found that Telegram sends a typed `/support@<bot>` as an ephemeral
  message, visible only to the bot, like one chosen from the menu. The spec's edge case, research R2, the "Ephemeral
  reply" definition and quickstart step 6 now say so. The code needed no change.

## After implementation: /donate follows the donations setting

- The owner decided that TestBot's `/donate` disappears from the menu and goes unanswered while donations are off,
  instead of sending the demo text without a button. `DonateCommandHandler.IsAvailable` reads
  `GetCachedSettings(...).DonationsEnabled`; the menus are refreshed when payment settings are saved. FR-019,
  quickstart steps 1, 2 and 8 and the developer guide say so.

## After implementation: dashboard and keyboard tweaks

- The donations switch says it offers the Donate command, which is how an administrator sees donations in TestBot.
- The Payments card shows the balance after "⭐" under "Balance", and whether donations and payment support are on.
  The amounts, support contact and terms rows are gone: the dialog shows them.
- Language names drop the region ("Russian", not "Russian (Russia)"), in the terms picker and the terms error.
  The picker marks each entry with terms, counting text typed but not saved yet. The mark is an optional parameter
  of `BotProfileLanguagePicker`, so the profile dialog is unchanged.
- The donation message puts its amount buttons three to a row.

## Phase 11: `/donate` for every bot

- `/donate` became a core command for every bot, available while donations are on, so users of a bot whose code adds
  no Donate button can still donate. It answers with the donation message itself, not with a message carrying the
  Donate button, shown only to the sender in groups like the support commands. TestBot's demo command was removed;
  the Donate button stays for bots that want it on their own messages.
- The callback and the command share `DonationMessages.BuildReplyAsync`, which reads the settings fresh and returns
  the text and keyboard for the donations-off, donation message and link-failure outcomes. It takes
  `IPaymentsService` as an argument, so the class's constructor is unchanged.
- `/donate` is registered before the support commands, so it comes first of the four in the menu. Its description:
  "Support the bot with Telegram Stars" / "Поддержать бота звёздами Telegram" / "Підтримати бота зірками Telegram".
- Review: the amounts hint in the dialog no longer names the Donate button ("The amounts offered in the donation
  message"). SPEC-ISSUE fixed in plan.md: `/donate` is listed among the reserved commands, and a duplicate leaves the
  bot unable to handle any update. NITs fixed: the README covers `/donate` from an anonymous administrator, the
  callback handler's wrapper was inlined, and an unused using was removed.
