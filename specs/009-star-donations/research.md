# Research: Star Donations and Payment Support

Sources: the Telegram Bot API reference (core.telegram.org/bots/api), the Telegram Stars payments
page (core.telegram.org/bots/payments-stars), the bot features page (ephemeral messages), the
Telegram.Bot 22.10.5.1 package, and manual tests in a Telegram group: a Donate button answered with
an ephemeral message holding an invoice link, an ephemeral number reply answered with a link for
that amount, an approved pre-checkout query and a received `successful_payment`.

## R1. Largest donation amount

- **Decision**: Donations are limited to 1–10,000 Stars (`PaymentLimits.MaxDonationStars`). If
  Telegram refuses to create a link for an amount, the user is told the link could not be created.
- **Rationale**: The Bot API documents no minimum or maximum for Stars invoices; 10,000 Stars is
  the cap Telegram documents for Star subscriptions and the highest price seen accepted for invoice
  links. The limit is one constant, and quickstart step 3 checks it against Telegram.
- **Alternatives considered**: No limit and relying on Telegram's refusal (rejected: admins could
  save fixed amounts that never work); asking Telegram at startup (no API for it).

## R2. Private commands in groups

- **Decision**: `/terms`, `/support` and `/paysupport` are registered with
  `BotCommand.is_ephemeral = true` in the group and group-administrator menus, and without it in
  the default (private-chat) menu, because Telegram hides ephemeral commands from the private-chat
  menu. The bot answers an ephemeral command with
  `reply_parameters.ephemeral_message_id` set to the incoming message's `ephemeral_message_id` and
  `ephemeral_message_parameters.receiver_user_id` set to the sender. Telegram also sends a typed
  command as an ephemeral message, as quickstart step 6 confirms. A command that arrives without an
  `ephemeral_message_id` still gets an ephemeral reply to the sender, without `reply_parameters`. In a private chat the reply is
  an ordinary message. A message sent on behalf of a chat (`sender_chat` is set: an anonymous group
  administrator, or a member posting as a channel; `from` is one of Telegram's shared accounts) gets
  an ordinary group message: there is no person to show an ephemeral message to, and the contact and
  terms are not private. A number reply sent this way is answered the same way; anyone who uses the
  resulting button only donates to the bot.
- **Rationale**: The Bot API says an ephemeral command "is received by the target bot but remains
  invisible to all members of the chat". Replies to ephemeral messages must be ephemeral and sent
  within 15 seconds, which the handlers do synchronously.
- **Alternatives considered**: Answering in a private chat (needs the user to have started the
  bot; leaves the group).

## R3. Recognising a reply to the donation message

- **Decision**: An incoming message whose text does not start with `/`, and that has an
  `ephemeral_message_id` or comes from a private chat, is checked against these rules (rule 1 only
  for ephemeral messages, since every private-chat message reaches the bot):
  1. it has no `reply_to_message`: a whole number is a donation amount; any other text is passed on,
     because ephemeral commands and other ephemeral messages to the bot look the same;
  2. its `reply_to_message` is from this bot and has a URL button whose link is an invoice link
     (`https://t.me/$…`), which only messages of the donation flow have.

  Under rule 2 the message answers a message of the donation flow: a whole number is a
  donation amount and any other text gets the range hint. Everything else goes to the bot's update
  service.
- **Rationale**: Manual tests showed that ephemeral replies reach the bot as messages with an
  `ephemeral_message_id`. The Bot API says `reply_to_message` "may be omitted" for replies to
  ephemeral messages, so a missing one counts as a donation reply (FR-007). Checking the replied-to
  message's buttons needs no state and survives restarts. The Bot API does not say whether that
  message carries its keyboard for ephemeral replies; quickstart step 4 checks that it does, and
  also confirms that the links `createInvoiceLink` returns start with `https://t.me/$`. If it does
  not, replies that name the donation message are ignored and this decision is revisited.
- **Alternatives considered**: Recognising the donation message by its text (breaks when texts
  change or are overridden); storing sent donation messages in the database (state the spec rules
  out); remembering the last donation message per user in memory as a fallback for a missing
  keyboard (state for a case not yet seen, lost on restart).

## R4. Ephemeral messages and group privacy mode

- **Decision**: No design change. Quickstart step 5 checks ephemeral commands and replies with
  privacy mode on and off; the result goes in the dashboard documentation.
- **Rationale**: The Bot API does not say how privacy mode treats ephemeral messages. Ephemeral
  commands and replies are addressed to the bot, which privacy mode lets through for ordinary
  messages.

## R5. Where a payment came from

- **Decision**: Every donation invoice link carries the payload `donation:<chatId>`. The pre-checkout
  answer, the admin notice and the log take the chat from the payload and the donor from
  `from`.
- **Rationale**: The Bot API does not say in which chat `successful_payment` arrives for a link
  opened in a group. The payload is the only documented carrier (1–128 bytes; `donation:` plus a
  chat ID fits). Manual tests showed `successful_payment` arrives for link payments.
- **Alternatives considered**: Using the receipt message's chat (undocumented for links).

## R6. Approving payments

- **Decision**: The core answers pre-checkout queries whose payload starts with `donation:`:
  `ok=true` while donations are on, otherwise `ok=false` with the localized "donations are not
  available" text, in the language of the chat in the payload. Other pre-checkout queries and other
  `successful_payment` messages go to the bot's update service unchanged, so a bot that sells goods
  handles its own.
- **Rationale**: Telegram cancels the payment unless the answer arrives within 10 seconds; the
  check reads the cached settings (R10) and needs no Telegram call.

## R7. Silent notice and refunds

- **Decision**: The donation notice is sent to the admin chat with `disable_notification = true`
  and a Refund button whose callback data is `pay-refund:<donorId>:<amount>`. The payment's
  `telegram_payment_charge_id` is shown in the notice as a `code` entity, and the refund handler
  reads it from the message the button belongs to. Refund asks for confirmation by replacing the
  keyboard with Confirm and Cancel (`pay-refund-yes:<donorId>:<amount>`, `pay-refund-no:<donorId>:<amount>`). On
  confirmation the bot calls `refundStarPayment`; on success it edits the notice to name who
  refunded it, with no keyboard; on failure it posts Telegram's error description in the admin chat
  as a reply to the notice and restores the Refund button.
- **Rationale**: `disable_notification` "sends the message silently". Callback data is limited to
  64 bytes and charge IDs are about 120 characters, so the ID cannot travel in the button. The
  notice is the only place the charge ID needs to live, which keeps donations unstored (FR-017).
  Telegram does not document refund error cases, so its own description is shown. The one case the
  bot recognises is `CHARGE_ALREADY_REFUNDED`, Telegram's error for a payment that was already
  refunded: the notice is then marked as refunded instead of offering a Refund that cannot succeed.
  If Telegram sends another text for that case, the bot shows it like any other failure.
- **Alternatives considered**: A short ID in the button and a stored lookup table (a donation
  store the spec rules out); an in-memory lookup (lost on restart, leaving notices that cannot be
  refunded).

## R8. Star balance

- **Decision**: The dashboard calls `getMyStarBalance` and shows `StarAmount.amount` as whole
  Stars, ignoring `nanostar_amount`.
- **Rationale**: Donations are whole Stars; fractions come only from other Telegram features.
  Whether the amount includes Stars still on hold is not documented, so the card shows the number
  as "Balance" without claiming it can be withdrawn.

## R9. Routing payment updates without changing bots

- **Decision**:
  - The core's command handlers (`/terms`, `/support`, `/paysupport`) and callback handlers
    (Donate, Refund, Confirm, Cancel) are registered for every bot by the host, keyed by the bot's
    name, in the same loop that registers each bot module. The bot's `UpdateService` receives them
    through its existing keyed handler lists, so command matching, chat language and metrics work as
    for the bot's own handlers.
  - Pre-checkout queries, `successful_payment` messages and ephemeral number replies reach a core
    `PaymentUpdateHandler`, injected into `UpdateControllerBase.Post` as an action parameter (as
    `UpdateMetrics` already is). It handles the update or passes it on to the bot's update service.
    It reads the chat language through a new `IUpdateService.GetChatLanguage`, implemented by
    `UpdateService<TChatSettings>`.
- **Rationale**: Bots construct `UpdateService` and `UpdateControllerBase` themselves; a new
  constructor parameter would break every bot (SC-003). Keyed registration and action injection
  reach every bot with no change to its code.
- **Alternatives considered**: A new `UpdateService` constructor parameter (breaks bots); a
  service locator in the base class (hides a dependency); routing everything, commands included,
  in the controller (duplicates command matching and metrics).

## R10. Payment settings storage

- **Decision**: A new `BotPaymentSettings` collection in the BotFarmControl database, one document
  per bot, behind `IPaymentSettingsStore`. `PaymentsService` caches each bot's settings in
  memory after the first read and replaces the cached copy on every accepted save. A read failure
  is logged, not cached, and thrown to the caller: bot-side callers treat payments as off for that
  update, and the dashboard shows that the settings could not be loaded and offers no Edit, so a
  save never overwrites settings it could not read.
- **Rationale**: Payment settings are control data about the bot (constitution IV), set from the
  dashboard and read on every Donate press and pre-checkout query. A separate document keeps the
  save path apart from `BotSettings`, whose save verifies tokens and re-applies the bot. Single
  application instance, so an in-memory cache stays correct.
- **Alternatives considered**: New fields on `BotSettings` (couples a text edit to the token save
  and re-apply path); reading the database on every update (pre-checkout must answer in 10 seconds;
  no need).

## R11. Shared user texts

- **Decision**: BotFarm.Core ships `Languages/Shared/<culture>.json` (en-US, ru-RU, uk-UA) with every
  text of this feature, including the three command descriptions. `JsonLocalizationService` falls
  back to the shared file when a bot's file has no value: bot language, shared language, bot
  default language, shared default language. A bot can override any shared text in its own files.
- **Rationale**: Today every shared text (`/start`, `/changelanguage`) is copied into each bot's
  language files. Donations add about 25 texts; copying them into every bot would make SC-003 false
  for bots in other repositories.
- **Alternatives considered**: Copying the texts into TestBot and the bot template (existing bots
  would show empty texts until updated).

## R12. Command menu refresh

- **Decision**: `IBotWebhookInitializer` gains `RegisterCommandMenusAsync(IBotService)`, the menu
  registration `BotWebhookInitializerService` already runs when a bot is enabled, made public. Before
  building the menu it loads the bot's payment settings through `IPaymentsService.GetSettingsAsync`.
  After an accepted payment settings save, the Payments dialog calls it for an enabled bot.
  `ICommandHandler` gains `IsAvailable` (default `true`) and `IsEphemeral` (default `false`); `BotCommandMenu.Build` leaves out unavailable commands and copies `IsEphemeral` into
  `BotCommand`.
- **Rationale**: Turning payment support on or off must change the menu without a restart (FR-001,
  FR-012). Default interface members keep existing handlers unchanged. `IsAvailable` reads
  `IPaymentsService.GetCachedSettings`, which is synchronous and off while nothing is cached; the menu registration loads them first, and a bot registers its menu when it
  is enabled, before it receives updates, so the cache is filled when commands arrive. The dialog, not
  `PaymentsService`, triggers the refresh, because the initializer depends on `IPaymentsService` and
  the reverse dependency would form a cycle.
- **Alternatives considered**: A separate `BotCommandMenuRegistrar` class (a new type for one method
  the initializer already has).

## R13. Donate button for bot developers

- **Decision**: `IPaymentsService.CreateDonateButtonAsync(botName, language)` returns the localized
  Donate callback button, or `null` while donations are off or the settings cannot be read. Bots add it to their keyboard when it
  is not null.
- **Rationale**: A single call satisfies FR-004 and SC-003; `MarkupService` is constructed by each
  bot, so adding a dependency there would break bots.

## R14. Creating links within Telegram's 15-second window

- **Decision**: The Donate handler creates one invoice link per fixed amount (at most six) in
  parallel, then sends the ephemeral donation message, then answers the callback query.
- **Rationale**: An ephemeral reply to a callback must be sent within 15 seconds; six parallel
  `createInvoiceLink` calls take well under that. Links are created per press, so their lifetime
  does not matter.
