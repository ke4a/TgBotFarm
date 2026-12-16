---

description: "Task list for Star Donations and Payment Support"
---

# Tasks: Star Donations and Payment Support

**Input**: Design documents from `/specs/009-star-donations/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/payments-service.md](./contracts/payments-service.md), [contracts/telegram-flows.md](./contracts/telegram-flows.md), [quickstart.md](./quickstart.md)

**Tests**: Included. Constitution principle III requires focused behavior tests for every change.
Unit tests answer Telegram requests with the TestKit `FakeHttpMessageHandler` and use NSubstitute
for the store, the registry and other services; component tests use bUnit with a substitute
`IPaymentsService`; integration tests use `FakeTelegramApi` and the test MongoDB. No test calls
Telegram. Each test task follows the implementation it covers, so the solution builds after every
task.

**Organization**: Tasks are grouped by user story. User Story 1 delivers the Donate press, the
payment approval and the admin notice. User Story 2 adds number replies. User Story 3 adds the
dashboard card and the donation part of its dialog. User Story 4 adds the payment support commands
and the rest of the dialog. User Story 5 adds refunds. User Story 6 adds the TestBot demo command and
the developer documentation. User Story 7 adds the Star balance. Stories 2 to 7 each build on the
Foundational phase and on User Story 1 where noted under Dependencies.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: Which user story the task belongs to (US1 to US7)

## Path Conventions

The repository's own layout: `BotFarm.Core/`, `BotFarm.Shared/`, `BotFarm/` (host), `TestBot/`,
`tests/<project>/`.

## Component Map

- `PaymentsService` (`IPaymentsService`): cached payment settings, validated saves, the Star
  balance and the Donate button. Reads and writes settings through `IPaymentSettingsStore`.
- `PaymentLimits`, `PaymentCallbacks`: the limits, callback keys and the `donation:<chatId>`
  payload. Pure constants and helpers.
- `PaymentReplies`: sends a reply as an ordinary message, or as an ephemeral one in groups.
- `DonationMessages`: creates the invoice links and the donation message.
- `DonationReplies`: decides whether an ephemeral number reply is a donation amount.
- `DonateCallbackHandler`, `RefundCallbackHandler`, `TermsCommandHandler`, `SupportCommandHandler`:
  keyed handlers registered for every bot by `AddBotPayments(botName)`.
- `PaymentUpdateHandler`: injected into `UpdateControllerBase.Post`; handles pre-checkout queries,
  successful payments and number replies, and passes everything else to the bot's update service.
- `IBotWebhookInitializer.RegisterCommandMenusAsync`: the existing menu registration, made public; run
  on enable and by the Payments dialog after a payment settings save.
- `DashboardPayments`, `PaymentSettingsDialog`: the Payments card and its editor in
  `BotFarm.Shared`.

---

## Phase 1: Setup (Types and Contracts)

- [X] T001 [P] Add `PaymentLimits` (donation range 1 to 10,000 Stars, at most six fixed amounts, default amounts 10, 50 and 100, support contact up to 256 characters, terms up to 4096 characters) and `PaymentCallbacks` (callback keys `pay-donate`, `pay-refund`, `pay-refund-yes`, `pay-refund-no`, with a builder and a parser for the refund data `<donorId>:<amount>`; the `donation:` payload prefix with a builder and a parser for `donation:<chatId>`) in `BotFarm.Core/Payments/PaymentLimits.cs` and `BotFarm.Core/Payments/PaymentCallbacks.cs`.
- [X] T002 [P] Add the `PaymentSettings` model with the fields and defaults of data-model.md (`BotName`, `DonationsEnabled`, `DonationAmounts`, `PaymentSupportEnabled`, `SupportContact`, `Terms`, `UpdatedAtUtc`, `UpdatedBy`) in `BotFarm.Core/Models/PaymentSettings.cs`.
- [X] T003 [P] Add `PaymentSettingsChange` (`DonationsEnabled`, `DonationAmounts`, `PaymentSupportEnabled`, `SupportContact`, `Terms`) and the closed result type `PaymentSettingsSaveResult` (`Saved(Settings)`, `Rejected(Problems)`) with the problem kinds `AmountOutOfRange`, `DuplicateAmount`, `NoAmounts`, `TooManyAmounts`, `ContactRequired`, `ContactTooLong`, `TermsTooLong` (with the language) and `StoreUnavailable`, in `BotFarm.Core/Models/PaymentSettingsChange.cs` and `BotFarm.Core/Models/PaymentSettingsSaveResult.cs`.
- [X] T004 [P] Add the closed result type `StarBalanceResult` (`Loaded(Amount)`, `NotConfigured`, `Failed`) in `BotFarm.Core/Models/StarBalanceResult.cs`, following the pattern of `BotProfileLoadResult`.
- [X] T005 [P] Add `IPaymentSettingsStore` (read one bot's settings or null, save one bot's settings) in `BotFarm.Core/Abstractions/IPaymentSettingsStore.cs`.
- [X] T006 Add `IPaymentsService` with `GetSettingsAsync`, `GetCachedSettings`, `SaveAsync`, `GetStarBalanceAsync` and `CreateDonateButtonAsync`, exactly as in contracts/payments-service.md, in `BotFarm.Core/Abstractions/IPaymentsService.cs` (depends on T002 to T004). Public members get `<summary>` comments of one or two sentences that state purpose only.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The seams every story uses: handler availability, the command menu, shared texts, the
settings store and service, ephemeral replies and update routing.

**CRITICAL**: No user story work can begin until this phase is complete.

### Handler and menu seams

- [X] T007 Add `ICommandHandler.IsAvailable` (default `true`) and `IsEphemeral` (default `false`) in `BotFarm.Core/Abstractions/ICommandHandler.cs`, add `IUpdateService.GetChatLanguage(long chatId)` in `BotFarm.Core/Abstractions/IUpdateService.cs`, and in `BotFarm.Core/Base/UpdateService.cs` implement `GetChatLanguage` and make command routing check `IsAvailable` on every update, so an unavailable command is treated as unknown and is not answered.
- [X] T008 [P] Cover `GetChatLanguage`, routing of an available command and no answer for an unavailable one in `tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs`; fix any substitute of `IUpdateService` in the test projects that no longer compiles.
- [X] T009 Make `BotCommandMenu.Build` leave out commands whose `IsAvailable` is `false` and copy `IsEphemeral` into `BotCommand.is_ephemeral`, in `BotFarm.Core/Services/BotCommandMenu.cs`.
- [X] T010 [P] Cover unavailable commands left out and `IsEphemeral` copied in `tests/BotFarm.Core.UnitTests/Services/BotCommandMenuTests.cs`.

### Shared user texts

- [X] T011 Make `JsonLocalizationService` fall back to the shared set, in the order bot language, shared language, bot default language, shared default language, in `BotFarm.Core/Services/JsonLocalizationService.cs`. Add the `Languages/Shared` folder of `BotFarm.Core` to the build and publish output so `Languages/Shared/<culture>.json` sits next to the bots' folders, in `BotFarm.Core/BotFarm.Core.csproj`.
- [X] T012 [P] Add `BotFarm.Core/Languages/Shared/en-US.json`, `ru-RU.json` and `uk-UA.json` with every user text of the feature from contracts/telegram-flows.md and spec.md: the Donate button label, the donation message and its invitation, the amount and "Donate {amount}" button labels, the range hint, "Donations are not available", the link failure, the admin notice and its refunded line, the refund confirm, cancel and failure texts, the shared default terms (donations are voluntary, give nothing in return, refund requests go to the support contact), the `/support` and `/paysupport` answers and the three command descriptions. All three files define the same keys with non-empty values.
- [X] T013 [P] Cover the fallback order and a bot override of a shared text in `tests/BotFarm.Core.UnitTests/Services/JsonLocalizationServiceTests.cs`.

### Settings store and service

- [X] T014 Add `MongoPaymentSettingsStore` over the `BotPaymentSettings` collection of the BotFarmControl database, following `MongoBotControlStateStore`, with `BotName` as the document id so there is one document per bot, and map `PaymentSettings` in `BotFarm.Core/Services/MongoClassMaps.cs`, in `BotFarm.Core/Services/MongoPaymentSettingsStore.cs`.
- [X] T015 [P] Cover save and read, a missing document, and replacing a bot's document without touching another bot's, in `tests/BotFarm.IntegrationTests/Persistence/MongoPaymentSettingsStoreTests.cs`, and the new class map in `tests/BotFarm.Core.UnitTests/Services/MongoClassMapsTests.cs`.
- [X] T016 Add `PaymentsService` in `BotFarm.Core/Services/PaymentsService.cs` with: `GetSettingsAsync` (cached per bot after the first read, defaults for a bot without a document, a read failure logged with the exception, not cached, and thrown as `PersistenceException`); `GetCachedSettings` (the cached copy, everything off while none is cached); and `SaveAsync` (trim, sort the amounts, save payment support as on whenever donations are on, validate against `PaymentLimits`, store, replace the cached copy only on success, log the change or the rejection with the bot and the administrator). `GetStarBalanceAsync` and `CreateDonateButtonAsync` are added in User Stories 7 and 1.
- [X] T017 [P] Cover the defaults, the cache after the first read, a read failure thrown and logged with the exception and not cached, and `GetCachedSettings` before and after a read, in `tests/BotFarm.Core.UnitTests/Services/PaymentsServiceSettingsTests.cs`.
- [X] T018 [P] Cover every problem kind, trimming and ascending order, the donations-on forces payment support on rule, the rejected save leaving the stored and cached settings unchanged, an empty terms value removing its key, and the saved and rejected log lines, in `tests/BotFarm.Core.UnitTests/Services/PaymentsServiceSaveTests.cs`.

### Replies and update routing

- [X] T019 Add `PaymentReplies` in `BotFarm.Core/Payments/PaymentReplies.cs`: sends text with an optional keyboard as an ephemeral reply to the user when the incoming message or callback came from a group (with `reply_parameters.ephemeral_message_id` when answering the user's own ephemeral message, never for a button press), and as an ordinary message in a private chat.
- [X] T020 [P] Cover the group and private cases, with and without an `ephemeral_message_id`, in `tests/BotFarm.Core.UnitTests/Payments/PaymentRepliesTests.cs`.
- [X] T021 Add `PaymentUpdateHandler` in `BotFarm.Core/Payments/PaymentUpdateHandler.cs` as a pass-through: it takes an `Update` and the bot's `IUpdateService`, handles nothing yet and passes the update on. The branches are added in User Stories 1 and 2.
- [X] T022 Add the `[FromServices] PaymentUpdateHandler` action parameter to `UpdateControllerBase.Post` in `BotFarm.Core/Controllers/UpdateControllerBase.cs`, so the handler runs before the bot's update service, and update the existing callers of `Post` in the tests.
- [X] T023 [P] Cover a handled update not reaching the bot's update service and an unhandled one reaching it, in `tests/TestBot.UnitTests/Controllers/UpdateControllerTests.cs`.
- [X] T024 Register `IPaymentSettingsStore`, `IPaymentsService` and `PaymentUpdateHandler` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`, add the extension `AddBotPayments(botName)` there as an empty registration of the keyed core handlers (handlers are added by the stories), and call it for each bot module in `BotFarm/Extensions/WebApplicationExtensions.cs`.
- [X] T025 [P] Cover the new registrations in `tests/BotFarm.Core.UnitTests/Extensions/CoreServicesDependencyInjectionTests.cs` and the per-bot call in `tests/BotFarm.UnitTests/WebApplicationExtensionsTests.cs`.

### Command menu refresh

- [X] T026 Add `RegisterCommandMenusAsync(IBotService botService)` to `BotFarm.Core/Abstractions/IBotWebhookInitializer.cs` and implement it in `BotFarm.Core/Services/BotWebhookInitializerService.cs` by making the existing private menu registration public; it first awaits `IPaymentsService.GetSettingsAsync` for the bot, so the settings cache is filled before `IsAvailable` is read; a read failure builds the menu with payments off. Enabling a bot keeps calling it, with unchanged behavior.
- [X] T027 [P] Cover `RegisterCommandMenusAsync` loading the payment settings before building the menu, and enabling still registering the menu, in `tests/BotFarm.Core.UnitTests/Services/BotWebhookInitializerServiceTests.cs`.

**Checkpoint**: Foundation ready. The settings can be stored, read and saved through the service, and
payment updates can be routed.

---

## Phase 3: User Story 1 - Donate a fixed amount from a group (Priority: P1) MVP

**Goal**: A member presses Donate on a bot's message, sees the fixed amounts only they can see, pays
one in Stars, the bot approves it and the admin chat gets a silent notice.

**Independent Test**: With donations on (settings saved through `IPaymentsService`), send the Donate
callback in a group, check that only the presser receives the amount buttons, send the pre-checkout
query and the successful payment, and check the approval, the log line and the silent notice. With
donations off, the press and the pre-checkout are refused.

### Implementation for User Story 1

- [X] T028 [P] [US1] Add `DonationMessages` in `BotFarm.Core/Payments/DonationMessages.cs`: creates one invoice link per fixed amount in parallel (title, description and price label from a localized donation title in the chat's language, currency `XTR`, one price, payload `donation:<chatId>`) through the bot's `ITelegramBotClient`, and builds the donation message text and a keyboard of "⭐ {amount}" URL buttons in ascending order, in the chat's language. A failed link creation is logged with the exception, the bot, the chat and the amount.
- [X] T029 [US1] Add `CreateDonateButtonAsync(botName, language)` to `BotFarm.Core/Services/PaymentsService.cs`: a callback button with data `pay-donate` and the localized label while donations are on, otherwise `null`, also when the settings cannot be read.
- [X] T030 [US1] Add `DonateCallbackHandler` in `BotFarm.Core/Payments/DonateCallbackHandler.cs` (callback key `pay-donate`): donations off or a settings read failure gives the ephemeral "Donations are not available" reply; donations on sends the donation message through `DonationMessages` and `PaymentReplies`; a link failure gives the ephemeral "Could not create a payment link" reply; the callback query is answered in each case (depends on T028, T029).
- [X] T031 [US1] Add the payment branches to `BotFarm.Core/Payments/PaymentUpdateHandler.cs`: a pre-checkout query with a `donation:` payload is answered `ok = true` while donations are on, otherwise (also on a settings read failure) `ok = false` with the localized "Donations are not available" error in the language of the chat in the payload, and a refusal is logged; a `successful_payment` with a `donation:` payload logs the donation (bot, amount, donor ID and name, origin chat, charge ID) and sends the bot's admin chat a silent notice (`disable_notification = true`) in the admin chat's language, naming the amount, the donor as a profile link, the chat by its title from `getChat` ("a private chat", localized, for a private chat; its ID when `getChat` fails) and the payment ID as a `code` entity, with no notice when the bot has no admin chat. Pre-checkout queries and payments with any other payload are passed on unchanged.
- [X] T032 [US1] Register `DonateCallbackHandler` for each bot in `AddBotPayments` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`.

### Tests for User Story 1

- [X] T033 [P] [US1] Cover one link per amount, the payload and currency, ascending buttons and a failed link in `tests/BotFarm.Core.UnitTests/Payments/DonationMessagesTests.cs`.
- [X] T034 [P] [US1] Cover the button present with the right data and label while on and `null` while off in `tests/BotFarm.Core.UnitTests/Services/PaymentsServiceDonateButtonTests.cs`.
- [X] T035 [P] [US1] Cover the on, off and link failure cases, the group reply being ephemeral to the presser and the private reply being ordinary, and the callback being answered, in `tests/BotFarm.Core.UnitTests/Payments/DonateCallbackHandlerTests.cs`.
- [X] T036 [P] [US1] Cover the approval while on, the refusal and its log while off, other payloads passed on, the donation log line, the silent notice and its content (the chat ID when `getChat` fails), and no notice without an admin chat, in `tests/BotFarm.Core.UnitTests/Payments/PaymentUpdateHandlerPaymentTests.cs`.
- [X] T037 [US1] Add the webhook flow (Donate press in a group, pre-checkout, successful payment, then the same with donations off) against `FakeTelegramApi` in `tests/BotFarm.IntegrationTests/Bots/TestBot/DonationWebhookTests.cs`, with TestBot receiving the press and the payment updates with no change to TestBot.

**Checkpoint**: User Story 1 works on its own: fixed-amount donations are shown, approved and announced.

---

## Phase 4: User Story 2 - Donate any amount (Priority: P1)

**Goal**: A member replies to the donation message with a whole number and gets a payment button for
that amount; replies to other messages and ordinary group messages are not donation amounts.

**Independent Test**: After a Donate press, send an ephemeral reply with "7" and check that only the
replier gets a "Donate 7" button; send "abc" and "0" and check the range hint; send a reply that
answers another bot message and a number without `ephemeral_message_id` and check that both reach the
bot's update service.

### Implementation for User Story 2

- [X] T038 [P] [US2] Add `DonationReplies` in `BotFarm.Core/Payments/DonationReplies.cs`: classifies a message as answering the donation flow, unlabelled or other. Only messages whose text does not start with `/` and that have an `ephemeral_message_id` or come from a private chat qualify. A message answers the donation flow when its replied-to message is from this bot with an invoice-link URL button (`https://t.me/$`); it is unlabelled when it has an `ephemeral_message_id` and no `reply_to_message`. It also parses a whole number in range. It logs the Debug line of contracts/payments-service.md (reply present, keyboard present, rule matched).
- [X] T039 [US2] Add the number-reply branch to `BotFarm.Core/Payments/PaymentUpdateHandler.cs`, following the table in contracts/telegram-flows.md: a whole number in range on a message that answers the donation flow or is unlabelled gets, while donations are on, an ephemeral reply with one "Donate {amount}" URL button from a new invoice link (a link failure gets the "Could not create a payment link" reply); any other text on a message that answers the donation flow gets the range hint; donations off or a settings read failure gets "Donations are not available"; everything else, including commands and unlabelled text that is not a whole number, is passed on.

### Tests for User Story 2

- [X] T040 [P] [US2] Cover each rule of `DonationReplies`: no replied-to message, the invoice-button message, a reply to another bot message, a reply to a message from someone else, a plain group message, an ephemeral command with and without a replied-to message, a private-chat reply to the invoice-button message, a private-chat message with no replied-to message, and non-numeric, zero, negative and above-range numbers, in `tests/BotFarm.Core.UnitTests/Payments/DonationRepliesTests.cs`.
- [X] T041 [P] [US2] Cover the button reply, the range hint on a reply to the donation flow, no range hint and a passed-on message for unlabelled text and for an ephemeral `/terms`, the donations-off reply, the link failure, and in a private chat an ordinary message with the button, the range hint and a passed-on bare number in `tests/BotFarm.Core.UnitTests/Payments/PaymentUpdateHandlerReplyTests.cs`.
- [X] T042 [US2] Extend `tests/BotFarm.IntegrationTests/Bots/TestBot/DonationWebhookTests.cs` with the number-reply flow and a reply to another message reaching TestBot's update service.

**Checkpoint**: User Stories 1 and 2 both work: fixed and any-amount donations.

---

## Phase 5: User Story 3 - Turn donations on and set the amounts (Priority: P1)

**Goal**: An administrator turns donations on or off and sets the fixed amounts from a Payments card
and its dialog on the bot's dashboard page, effective without a restart.

**Independent Test**: Open a bot's dashboard page, see donations off with 10, 50 and 100, save an
invalid amount list and see the rejection with the saved settings unchanged. Turning donations on
needs the support contact from User Story 4: once Phase 6 is in, turn them on with a support
contact and amounts 10, 50 and 100, save, and see the Donate flow offer them.

### Implementation for User Story 3

- [X] T043 [P] [US3] Add the English, Russian and Ukrainian admin strings for the Payments card (title, donations on and off, amounts, edit, settings could not be loaded, retry) and the dialog (donations switch, amount list, add and remove, unsaved-changes prompt, and one message per problem kind of `PaymentSettingsSaveResult`) to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`, with the same keys in all three.
- [X] T044 [US3] Add `PaymentSettingsDialog` in `BotFarm.Shared/Components/PaymentSettingsDialog.razor` and `PaymentSettingsDialog.razor.cs`: a donations switch and an amount list (add and remove, one to six entries), saving through `IPaymentsService.SaveAsync` with the signed-in administrator's name, showing each rejection next to its field, saving nothing while any field is rejected, after an accepted save of an enabled bot (`IBotControlService.CanProcessUpdates`) calling `IBotWebhookInitializer.RegisterCommandMenusAsync` with the bot's `IBotService` from `IBotRegistry`, and asking before closing with unsaved changes. Follow `BotSettingsDialog` for structure. The payment support fields are added in User Story 4.
- [X] T045 [US3] Add the card `DashboardPayments` in `BotFarm.Shared/Components/DashboardPayments.razor` and `DashboardPayments.razor.cs`, derived from `DashboardComponentBase`: donations on or off with the amounts, and an Edit button that opens the dialog and reloads the card after a save; when the settings cannot be read, "Could not load the payment settings" with a retry and no Edit button (depends on T044).
- [X] T046 [US3] Show `DashboardPayments` after the Settings card in `BotFarm.Shared/Components/BotDashboard.razor`.

### Tests for User Story 3

- [X] T047 [P] [US3] Cover the default view (off, 10, 50, 100), the saved view, and a settings read failure showing the message and retry without an Edit button, in `tests/BotFarm.Shared.UnitTests/Components/DashboardPaymentsTests.cs`.
- [X] T048 [P] [US3] Cover adding and removing amounts within one to six, each rejection shown next to its field with nothing saved, a successful save registering the command menu for an enabled bot and not for a disabled one, and the unsaved-changes prompt, in `tests/BotFarm.Shared.UnitTests/Components/PaymentSettingsDialogTests.cs`.
- [X] T049 [US3] Cover the card appearing on the dashboard after the Settings card in `tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs`.

**Checkpoint**: Administrators set the donation amounts from the dashboard; turning donations on needs the support contact from User Story 4.

---

## Phase 6: User Story 4 - Offer payment support (Priority: P1)

**Goal**: An administrator turns payment support on, sets the support contact and the terms; the bot
offers `/terms`, `/support` and `/paysupport` privately, and donations cannot be on without them.

**Independent Test**: With donations off, turn payment support on with the contact
"support@example.com" and an English terms text; check the three commands in the bot's command menu,
that each answer is ephemeral and shows the contact or the terms, that a language without terms gets
the default terms, and that with payment support off the commands are neither listed nor answered.

### Implementation for User Story 4

- [X] T050 [P] [US4] Add `TermsCommandHandler` in `BotFarm.Core/Payments/TermsCommandHandler.cs` (`/terms`, ephemeral, available while `GetCachedSettings` shows payment support on): answers with the terms for the chat language, else the default entry, else the shared default terms with the support contact filled in. The command description key comes from the shared texts.
- [X] T051 [P] [US4] Add `SupportCommandHandler` in `BotFarm.Core/Payments/SupportCommandHandler.cs`, one class taking the command (`/support` or `/paysupport`), ephemeral, available while `GetCachedSettings` shows payment support on: `/support` answers with the support contact, `/paysupport` with the contact and the note that payment questions and refund requests go there. `PaymentReplies.SendToSenderAsync` answers a message sent on behalf of a chat (`sender_chat` set: an anonymous group administrator or a member posting as a channel) with an ordinary group message, for the three commands and number replies.
- [X] T052 [US4] Register `TermsCommandHandler` and two `SupportCommandHandler` instances for each bot in `AddBotPayments` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs` (depends on T050, T051).
- [X] T053 [P] [US4] Add the English, Russian and Ukrainian admin strings for the payment support card rows and dialog fields (payment support switch and its locked state, support contact, terms language picker, character count, the shared-default-terms note) to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T054 [US4] Extend `PaymentSettingsDialog` in `BotFarm.Shared/Components/PaymentSettingsDialog.razor` and `PaymentSettingsDialog.razor.cs` with the payment support switch (switched on and locked while donations are on), the support contact, and the terms editor with a language picker listing the default entry and each language from `ILocalizationService.GetAvailableLanguages(botName)` and a count against 4096 characters.
- [X] T055 [US4] Extend `DashboardPayments` in `BotFarm.Shared/Components/DashboardPayments.razor` and `DashboardPayments.razor.cs` with payment support on or off, the support contact, which terms are set, and the note that the shared default terms are in use.

### Tests for User Story 4

- [X] T056 [P] [US4] Cover the terms lookup (language, default entry, shared default with the contact), the ephemeral answer, availability following the settings and the command description in `tests/BotFarm.Core.UnitTests/Payments/TermsCommandHandlerTests.cs`.
- [X] T057 [P] [US4] Cover both commands' answers, ephemeral replies, the ordinary group message for an anonymous administrator and for a member posting as a channel, and availability in `tests/BotFarm.Core.UnitTests/Payments/SupportCommandHandlerTests.cs`.
- [X] T058 [P] [US4] Cover the payment support fields, the locked switch while donations are on, the terms picker and counter, and the rejection of a missing or over-long contact in `tests/BotFarm.Shared.UnitTests/Components/PaymentSettingsDialogTests.cs`.
- [X] T059 [P] [US4] Cover the payment support rows and the shared-default-terms note in `tests/BotFarm.Shared.UnitTests/Components/DashboardPaymentsTests.cs`.
- [X] T060 [US4] Cover the command menu with payment support on (three ephemeral commands with descriptions) and off (none), and the bot not answering the commands while off, against `FakeTelegramApi`, in `tests/BotFarm.IntegrationTests/Bots/TestBot/PaymentSupportWebhookTests.cs`.

**Checkpoint**: Payment support works with donations off and is required while donations are on.

---

## Phase 7: User Story 5 - Refund a donation (Priority: P2)

**Goal**: An administrator refunds a donation from its notice in the admin chat after confirming.

**Independent Test**: Send a successful payment update, press Refund on the notice, cancel and check
the notice is unchanged, press Refund and confirm, and check the notice names the refunding
administrator and loses its button; make Telegram refuse and check the failure reply and the restored
button.

### Implementation for User Story 5

- [X] T061 [US5] Add the Refund button (callback `pay-refund:<donorId>:<amount>`) to the notice sent in `BotFarm.Core/Payments/PaymentUpdateHandler.cs`.
- [X] T062 [US5] Add `RefundCallbackHandler` in `BotFarm.Core/Payments/RefundCallbackHandler.cs` for `pay-refund`, `pay-refund-yes` and `pay-refund-no`: acts only in the bot's admin chat; Refund swaps the keyboard for Confirm and Cancel; Cancel restores the Refund button; Confirm reads the donor and amount from the callback data and the charge ID from the notice's `code` entity and calls `refundStarPayment` for the donor, then on success edits the notice to name who refunded it with no keyboard and logs the refund, on Telegram's `CHARGE_ALREADY_REFUNDED` error edits the notice to say it was already refunded with no keyboard and logs the refused refund, and on any other failure replies to the notice with "Refund failed" and Telegram's description, restores the Refund button and logs a warning with the exception. Each callback query is answered.
- [X] T063 [US5] Register `RefundCallbackHandler` for its three callback keys for each bot in `AddBotPayments` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`.

### Tests for User Story 5

- [X] T064 [P] [US5] Cover the notice carrying the Refund button with the donor and amount in its data in `tests/BotFarm.Core.UnitTests/Payments/PaymentUpdateHandlerPaymentTests.cs`.
- [X] T065 [P] [US5] Cover Refund, Cancel, a successful Confirm, a Confirm refused as already refunded marking the notice refunded and logged, a Confirm refused for another reason with Telegram's description in the reply, a callback from another chat doing nothing, and the logs in `tests/BotFarm.Core.UnitTests/Payments/RefundCallbackHandlerTests.cs`.
- [X] T066 [US5] Extend `tests/BotFarm.IntegrationTests/Bots/TestBot/DonationWebhookTests.cs` with the refund flow from the notice.

**Checkpoint**: Donations can be refunded from Telegram alone.

---

## Phase 8: User Story 6 - Add the Donate button to a bot's message (Priority: P2)

**Goal**: A bot developer adds the Donate button with one call, and TestBot shows it with a `/donate`
demo command.

**Independent Test**: In TestBot, send `/donate` in a group and check the reply carries the Donate
button while donations are on and not while they are off; the whole flow of User Stories 1 and 2 then
works with no payment code in TestBot.

### Implementation for User Story 6

- [X] T067 [P] [US6] Add `DonateCommandHandler` in `TestBot/Handlers/Commands/DonateCommandHandler.cs` that sends a message with a keyboard holding `IPaymentsService.CreateDonateButtonAsync(Constants.Name, language)` when it is not null, and add the `/donate` constant in `TestBot/Constants.cs`.
- [X] T068 [US6] Register `DonateCommandHandler` in `TestBot/Extensions/ServiceCollectionExtensions.cs`.
- [X] T069 [P] [US6] Add the `/donate` command description and the demo message text to `TestBot/Languages/TestBot/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T070 [P] [US6] Document the Donate button call, that no other payment code is needed, and that a bot selling goods through its own code gets `/terms`, `/support` and `/paysupport` by turning payment support on, and that a bot must not register its own `/terms`, `/support` or `/paysupport` handler, in `docs/creating-a-bot.md`.

### Tests for User Story 6

- [X] T071 [P] [US6] Cover the message with the button while on and without it while off in `tests/TestBot.UnitTests/Handlers/Commands/DonateCommandHandlerTests.cs`.
- [X] T072 [US6] Cover `/donate` through the webhook in `tests/BotFarm.IntegrationTests/Bots/TestBot/TestBotWebhookTests.cs`.

**Checkpoint**: A bot adopts donations by adding the button; the reference bot shows how.

---

## Phase 9: User Story 7 - See the bot's Star balance (Priority: P3)

**Goal**: The bot's dashboard page shows its Star balance as Telegram reports it, with a reload.

**Independent Test**: Open a configured bot's dashboard page and see the balance; make Telegram fail
and see the "could not be loaded" message with a retry; open a bot that is not configured and see the
balance unavailable.

### Implementation for User Story 7

- [X] T073 [US7] Add `GetStarBalanceAsync` to `BotFarm.Core/Services/PaymentsService.cs`: calls `getMyStarBalance` through the bot's client and returns the whole Stars (ignoring the fractional part), `NotConfigured` when the bot has no usable token, and `Failed` when the call fails, logged with the exception and without any token.
- [X] T074 [P] [US7] Add the English, Russian and Ukrainian admin strings for the balance row (label, reload, unavailable until the bot is configured, could not be loaded, retry) to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T075 [US7] Show the balance row with a reload button, the "unavailable" and "could not be loaded" states in `BotFarm.Shared/Components/DashboardPayments.razor` and `DashboardPayments.razor.cs`, loading it without blocking the rest of the card.

### Tests for User Story 7

- [X] T076 [P] [US7] Cover the loaded amount, the not-configured result and a Telegram failure with the exception logged and no token in the log, in `tests/BotFarm.Core.UnitTests/Services/PaymentsServiceBalanceTests.cs`.
- [X] T077 [P] [US7] Cover the balance, the reload, the failure with retry and the not-configured state in `tests/BotFarm.Shared.UnitTests/Components/DashboardPaymentsTests.cs`.

**Checkpoint**: All user stories are complete.

---

## Phase 10: Polish and Cross-Cutting Concerns

- [X] T078 [P] Document the Payments card (donations, payment support, terms, the Star balance), refunds from the admin chat, and the group privacy mode result recorded in quickstart step 5 in `README.md`.
- [X] T079 [P] Review the doc comments of every new public type and member for summaries of one or two sentences that state purpose only, in `BotFarm.Core/Payments/`, `BotFarm.Core/Abstractions/IPaymentsService.cs`, `BotFarm.Core/Abstractions/IPaymentSettingsStore.cs` and `BotFarm.Core/Services/PaymentsService.cs`.
- [X] T080 Run the narrowest checks: `dotnet build BotFarm.sln`, then `dotnet test` for `tests/BotFarm.Core.UnitTests`, `tests/BotFarm.Shared.UnitTests`, `tests/TestBot.UnitTests`, `tests/BotFarm.UnitTests` and `tests/BotFarm.IntegrationTests`, including the language key parity and key usage tests, and fix failures.
- [X] T081 Run the manual checks of quickstart.md against a real Telegram bot and group, and record the privacy mode result for T078.

---

## Phase 11: `/donate` for every bot (FR-019)

**Goal**: Every bot offers `/donate` while donations are on and answers it with the donation message, shown only to the sender in groups; TestBot's own demo command goes.

**Independent Test**: With donations on, send `/donate` in a group: only the sender sees the donation message with the amount buttons. With donations off, `/donate` is not in the menu and gets no answer.

### Implementation

- [X] T082 [US1] Add `DonateCommandHandler` in `BotFarm.Core/Payments/DonateCommandHandler.cs`: `/donate`, description key `DonateCommandDescription`, available while the cached settings have donations on, `IsEphemeral`. It answers through `PaymentReplies.SendToSenderAsync` with the same outcomes as `DonateCallbackHandler` (donations off, the donation message, link failure), sharing that logic with it so the two cannot drift.
- [X] T083 [US1] Register `DonateCommandHandler` for every bot next to the other payment commands in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`, so `/donate` comes first of the four in the menu.
- [X] T084 [P] [US1] Add `DonateCommandDescription` in English, Russian and Ukrainian to `BotFarm.Core/Languages/Shared/*.json`.
- [X] T085 [US6] Remove TestBot's `/donate`: `TestBot/Handlers/Commands/DonateCommandHandler.cs`, `Constants.Commands.Donate`, its registration in `TestBot/Extensions/ServiceCollectionExtensions.cs`, the `DonateCommandDescription` and `DonateDemoMessage` strings in `TestBot/Languages/TestBot/*.json`, and the tests of that handler.
- [X] T086 [P] [US6] Document in `docs/creating-a-bot.md` section 11 that every bot offers `/donate` while donations are on, that the Donate button is an optional way to offer donations on a bot's own messages (keep the code sample, drop the link to TestBot's handler), and that a bot must not define its own `/donate`, as with `/terms`. Update the Payments section of `README.md` to match.

### Tests

- [X] T087 [P] [US1] Cover availability following the donations setting, `IsEphemeral`, the group reply only to the sender with the amount keyboard, the private chat, a sender posting as a chat, donations found off on the fresh read, and a link failure, in `tests/BotFarm.Core.UnitTests/Payments/DonateCommandHandlerTests.cs`.
- [X] T088 [US1] Cover `/donate` through the webhook in a group with donations on and off, and the menus listing `/donate` first, `is_ephemeral` in group menus, only while donations are on, in `tests/BotFarm.IntegrationTests/`. Replace the TestBot `/donate` cases in `tests/BotFarm.IntegrationTests/Bots/TestBot/TestBotWebhookTests.cs` and update the expected menus in `tests/BotFarm.UnitTests/WebApplicationExtensionsTests.cs`.
- [X] T089 Run `dotnet build BotFarm.sln -warnaserror` and `dotnet test BotFarm.sln`.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: no dependencies.
- **Foundational (Phase 2)**: depends on Setup; blocks every user story.
- **User Story 1 (Phase 3)**: depends on Foundational.
- **User Story 2 (Phase 4)**: depends on User Story 1 (the payment update handler and the invoice links).
- **User Story 3 (Phase 5)**: depends on Foundational only; its tests do not need User Story 1. Turning donations on in a running bot needs the support contact of User Story 4.
- **User Story 4 (Phase 6)**: depends on Foundational and on the dialog and card of User Story 3.
- **User Story 5 (Phase 7)**: depends on User Story 1 (the notice).
- **User Story 6 (Phase 8)**: depends on User Story 1 (`CreateDonateButtonAsync`); the `/donate` flow tests use User Story 1 and 2.
- **User Story 7 (Phase 9)**: depends on User Story 3 (the card).
- **Polish (Phase 10)**: depends on all stories.
- **`/donate` for every bot (Phase 11)**: depends on User Story 1 (the donation message), User Story 6 (TestBot's command it replaces) and the command menus of User Story 4.

### Within Each User Story

- Types and constants, then services, then handlers, then registration, then the tests that cover them.
- Tasks that edit the same file (`PaymentsService.cs`, `PaymentUpdateHandler.cs`, `ServiceCollectionExtensions.cs`, the three language files, `DashboardPayments`, `PaymentSettingsDialog`, `DonationWebhookTests.cs`) never run in parallel.

### Parallel Opportunities

- Setup: T001 to T005 together; T006 after T002 to T004.
- Foundational: T007 to T008, T009 to T010 and T014 are independent chains; T012 and T013 run together after T011; T015, T017 and T018 run together after T016; T020 and T023 and T025 each run beside other tests; T026 follows T024, because the initializer needs the registered `IPaymentsService`, and T027 follows T026.
- User Story 1: T028 beside T029; T033 to T036 together.
- User Story 2: T040 and T041 together.
- User Story 3: T043 beside T044; T047 and T048 together.
- User Story 4: T050, T051 and T053 together; T056 to T059 together.
- After User Story 1: User Story 3, User Story 5 and User Story 6 can proceed in parallel (different files, except the shared registration file and language files).

### Parallel Example: User Story 1 tests

```text
Task: "Cover one link per amount ... in tests/BotFarm.Core.UnitTests/Payments/DonationMessagesTests.cs"
Task: "Cover the button present ... in tests/BotFarm.Core.UnitTests/Services/PaymentsServiceDonateButtonTests.cs"
Task: "Cover the on, off and link failure cases ... in tests/BotFarm.Core.UnitTests/Payments/DonateCallbackHandlerTests.cs"
Task: "Cover the approval while on ... in tests/BotFarm.Core.UnitTests/Payments/PaymentUpdateHandlerPaymentTests.cs"
```

---

## Implementation Strategy

### MVP First (User Stories 1 to 4)

The spec marks User Stories 1 to 4 as P1, and donations cannot be turned on without payment support
and the dashboard settings. The smallest increment that can be tried end to end is:

1. Complete Phase 1 and Phase 2.
2. Complete Phase 3 (User Story 1) and stop to validate the Donate press, the approval and the admin notice with settings saved through the service.
3. Add Phase 5 (User Story 3) so an administrator can turn donations on from the dashboard, then Phase 6 (User Story 4) so payment support, required for donations, can be set.
4. Add Phase 4 (User Story 2) for any-amount donations.

### Incremental Delivery

1. Setup and Foundational: the seams and the settings service.
2. User Story 1: fixed-amount donations (first demo).
3. User Stories 3 and 4: dashboard control and payment support (usable by administrators).
4. User Story 2: any amount.
5. User Story 5: refunds. User Story 6: TestBot demo and developer documentation. User Story 7: balance.
6. Polish: documentation, build and full test run, manual quickstart.

---

## Notes

- [P] tasks touch different files and depend on no incomplete task.
- Every test task uses substitutes for Telegram and MongoDB, or `FakeTelegramApi` and the test MongoDB of the integration project; none calls a live service.
- Do not add code for states reachable only by hand-edited data, tampering or misuse.
- Logs and dashboard messages never contain a token; refund failures show Telegram's description only.
