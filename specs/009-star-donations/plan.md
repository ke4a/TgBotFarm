# Implementation Plan: Star Donations and Payment Support

**Branch**: `[master]` | **Date**: 2026-12-15 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/009-star-donations/spec.md`

## Summary

Every bot gets donations in Telegram Stars and the payment support commands from BotFarm.Core,
with no payment code of its own. A bot adds the Donate button to any keyboard through
`IPaymentsService.CreateDonateButtonAsync`. Pressing it shows the presser an ephemeral message with one
invoice link per fixed amount; an ephemeral number reply gets a link for that amount. The core
approves donation payments, posts a silent notice with a Refund button to the bot's admin chat and
refunds on confirmation. `/terms`, `/support` and `/paysupport` are ephemeral commands that show the
bot's terms and support contact.

A Payments card on each bot's dashboard page shows the Star balance and edits the payment
settings: donations on or off, the fixed amounts, payment support on or off, the support contact
and the terms per language. Settings live in a new `BotPaymentSettings` collection in
BotFarmControl, cached in memory. The core reaches every bot through keyed command and callback
handlers registered by the host and a payment update handler injected into the update controller,
so existing bots need no changes. User texts ship in shared language files that bots may override.
Research decisions are in [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`).

**Primary Dependencies**:
- Existing: ASP.NET Core and Blazor Server, MudBlazor 9.14, Telegram.Bot 22.10.5.1 (ephemeral
  messages, `IsEphemeral` commands, Stars invoices, `refundStarPayment`, `getMyStarBalance`),
  MongoDB.Driver.
- No new packages.

**Storage**: MongoDB `BotFarmControl` database, new collection `BotPaymentSettings`, one document
per bot ([data-model.md](data-model.md)). Donations are not stored.

**Testing**:
- NUnit with NSubstitute and the TestKit `FakeHttpMessageHandler` for the payments service and
  handlers.
- bUnit for the Payments card and its dialog.
- `BotFarm.IntegrationTests` with `FakeTelegramApi` and the test MongoDB for the store, the webhook
  flow (Donate press, number reply, pre-checkout, successful payment, refund) and the command menu.
- No test calls Telegram.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service with a Blazor admin UI, plus bot plugin projects.

**Performance Goals**:
- A Donate press makes at most six `createInvoiceLink` calls, in parallel, and one `sendMessage`,
  within Telegram's 15-second limit for ephemeral replies.
- A pre-checkout query is answered from cached settings, with no database read.

**Constraints**:
- No change to existing bots' code; TestBot only gains the demo command (FR-019).
- Every message of the donation flow and the payment support commands is ephemeral in groups.
- Callback data stays within Telegram's 64 bytes; payloads within 128 bytes.
- Logs and dashboard messages contain no token; refund failures show Telegram's description only.
- Single application instance (the settings cache is in-process).

**Scale/Scope**:
- A handful of bots, each with up to six fixed amounts and terms for a default entry and a few
  languages.
- 1 service, 1 store, 4 command and callback handlers plus 1 update handler, 1 card, 1 dialog,
  shared user texts and admin texts in 3 languages, documentation in README and
  `docs/creating-a-bot.md`.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | Donation and payment support logic, settings and handlers live in BotFarm.Core; the card and dialog in BotFarm.Shared; the host registers the core handlers per bot, keyed by the bot's name, so one bot's settings and client never serve another. Bots only call `CreateDonateButton`. The payment settings dialog asks the core to register the command menu again after a save, because the initializer depends on `IPaymentsService` (research R12). No new project references. | Pass |
| II. Secure configuration and access | No secrets are added; the support contact and terms are public texts. Editing uses the existing authenticated dashboard. Refunds are limited to the bot's admin chat, whose members are already trusted with admin alerts. No token in logs or messages. | Pass |
| III. Behavior-focused tests | Unit tests cover settings validation, the menu, localization fallback, each handler and the update routing with a fake HTTP handler; bUnit covers the card and dialog; integration tests cover the store and the webhook flow against `FakeTelegramApi`. No live Telegram. | Pass |
| IV. Isolate and protect persistent data | Payment settings are control data about the bot and go to BotFarmControl, outside per-bot backups. No bot business data is added there, and donations are not stored. | Pass |
| V. Operable and recoverable services | Donations, refunds, refused refunds and settings changes are logged with bot, amount, donor, chat, charge ID and administrator. A settings read failure is logged, turns payments off for that update rather than failing it, and makes the dashboard card show the failure without an Edit button. Bot lifecycle and health checks are unchanged. | Pass |
| VI. Simplest design | See below. | Pass |
| Development workflow: persisted data and external contracts | New collection only; no migration. `ICommandHandler` and `IUpdateService` gain members with default or base-class implementations, so existing bots compile unchanged. | Pass |

**Simplest design**: The design adds three things beyond the minimum a single bot would need:
- **Shared language files** (R11), so bots outside this repository get the texts without copying
  about 25 keys into each language file.
- **Keyed handlers registered by the host and an action-injected update handler** (R9), because
  adding a constructor parameter to `UpdateService` or `UpdateControllerBase` would break every
  existing bot.
- **A separate settings collection** (R10), because `BotSettings` saves go through token
  verification and bot re-apply, which a text edit should not trigger.

**Post-design re-check (after Phase 1)**: Still passing. Shared contracts that change, all with
callers only in this repository or with defaults:
- `ICommandHandler` gains `IsAvailable` and `IsEphemeral` with defaults;
- `IUpdateService` gains `GetChatLanguage`, implemented by `UpdateService<TChatSettings>`;
- `UpdateControllerBase.Post` gains an action-injected `PaymentUpdateHandler`, public with a public
  constructor for dependency injection, so `DonationMessages`, which it takes, is public too;
- `JsonLocalizationService` falls back to the shared language files;
- `IBotWebhookInitializer` gains `RegisterCommandMenusAsync`, the existing menu registration made
  public.

## Compatibility and Rollback

- **Bots**: Existing bots get payment support and the dashboard card with no code change. Their
  command menus gain the three commands only when an administrator turns payment support on. A bot
  that already defines `/terms`, `/support` or `/paysupport` itself must drop or rename its handler;
  duplicate commands fail menu building, as they do today.
- **Bot-own payments**: Pre-checkout queries and `successful_payment` messages whose payload does
  not start with `donation:` still reach the bot's update service.
- **Data**: A new collection; a bot without a document has everything off. Rolling back leaves the
  collection unused, and the commands disappear from the menu when a bot is next enabled.
- **TestBot**: Gains a `/donate` demo command that uses the core Donate button.

## Project Structure

### Documentation (this feature)

```text
specs/009-star-donations/
├── plan.md              # This file
├── research.md          # Phase 0 findings and decisions
├── data-model.md        # Payment settings, donation flow state, payloads and callback data
├── quickstart.md        # Validation guide
├── contracts/
│   ├── payments-service.md   # IPaymentsService, settings validation, dashboard and logs
│   └── telegram-flows.md     # Commands, callbacks, payloads, messages the bot sends
├── checklists/
│   └── requirements.md  # Spec quality checklist
└── tasks.md             # Phase 2 output (/speckit-tasks)
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/
│   ├── IBotWebhookInitializer.cs     # + RegisterCommandMenusAsync
│   ├── ICommandHandler.cs            # + IsAvailable, IsEphemeral (defaults)
│   ├── IUpdateService.cs             # + GetChatLanguage
│   ├── IPaymentsService.cs           # new: settings, save, balance, Donate button
│   └── IPaymentSettingsStore.cs      # new
├── Base/
│   └── UpdateService.cs              # implements GetChatLanguage
├── Controllers/
│   └── UpdateControllerBase.cs       # Post passes payment updates to PaymentUpdateHandler first
├── Extensions/
│   └── ServiceCollectionExtensions.cs # registers the service and store; AddBotPayments(botName)
├── Languages/Shared/                 # new: en-US, ru-RU, uk-UA user texts, copied to output
├── Models/
│   ├── PaymentSettings.cs            # new: stored settings
│   ├── PaymentSettingsChange.cs      # new
│   ├── PaymentSettingsSaveResult.cs  # new
│   └── StarBalanceResult.cs          # new
├── Payments/                         # new
│   ├── PaymentLimits.cs              # amount, contact and terms limits
│   ├── PaymentCallbacks.cs           # callback keys and payload prefix
│   ├── PaymentReplies.cs             # sends ordinary or ephemeral replies
│   ├── DonationMessages.cs           # builds the donation message and invoice links
│   ├── DonationReplies.cs            # decides whether an ephemeral reply is a donation amount
│   ├── TermsCommandHandler.cs
│   ├── SupportCommandHandler.cs      # /support and /paysupport
│   ├── DonateCallbackHandler.cs
│   ├── RefundCallbackHandler.cs      # Refund, Confirm, Cancel
│   └── PaymentUpdateHandler.cs       # pre-checkout, successful payment, number replies
└── Services/
    ├── BotCommandMenu.cs             # skips unavailable commands, copies IsEphemeral into group menus
    ├── BotWebhookInitializerService.cs # menu registration made public, loads payment settings first
    ├── JsonLocalizationService.cs    # shared-file fallback
    ├── MongoPaymentSettingsStore.cs  # new
    └── PaymentsService.cs            # new

BotFarm.Shared/
├── AdminLanguages/BotFarm.Shared/    # en-US, ru-RU, uk-UA strings for the card and dialog
└── Components/
    ├── BotDashboard.razor            # adds the Payments card after Settings
    ├── DashboardPayments.razor(.cs)  # new card: balance, settings summary, Edit
    └── PaymentSettingsDialog.razor(.cs) # new: donations, amounts, payment support, contact,
                                      # terms per language

BotFarm/
└── Extensions/WebApplicationExtensions.cs # calls AddBotPayments for each bot module

TestBot/
├── Constants.cs                      # + /donate
├── Extensions/ServiceCollectionExtensions.cs
├── Handlers/Commands/DonateCommandHandler.cs # new demo command using CreateDonateButtonAsync
└── Languages/TestBot/*.json          # /donate description

docs/creating-a-bot.md                # Donate button and payment support for bots that sell goods
README.md                             # Payments card, refunds, privacy-mode note

tests/
├── BotFarm.Core.UnitTests/Payments/  # handlers, routing, limits
├── BotFarm.Core.UnitTests/Services/  # PaymentsService, BotCommandMenu, localization fallback
├── BotFarm.Shared.UnitTests/         # Payments card and dialog
├── BotFarm.IntegrationTests/         # store, webhook flows, menu registration
└── TestBot.UnitTests/                # /donate command
```

**Structure Decision**: The feature is a core capability every bot shares, so its logic sits in a
new `BotFarm.Core/Payments` folder next to the existing `Base` and `Services`, its UI in
BotFarm.Shared beside the other dashboard cards, and only the per-bot registration call in the host.

## Complexity Tracking

No constitution violations. The three additions beyond the simplest single-bot design are justified
under **Simplest design** above.
