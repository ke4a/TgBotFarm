---
type: workflow
title: Adding a Bot Module
description: Step-by-step guide to adding a Telegram bot to the BotFarm host, from scaffolding with scripts/new-bot.sh or new-bot.ps1 and the botfarm-bot template to the module contract, covering discovery, naming, stored settings, the keyed services the host expects, the update controller, health checks, pages, and tests, with TestBot as the reference.
tags: [workflow, bots, modules, extension]
sources:
  - id: openwiki-source-4236d4bb95f416e69dc8cc45
    resource: repo://BotFarm.Core/Abstractions/IBotModule.cs
  - id: openwiki-source-e001cba704267f13f505ac68
    resource: repo://BotFarm.Core/Abstractions/IBotRegistry.cs
  - id: openwiki-source-f7b5276387c414e43cea1d68
    resource: repo://BotFarm.Core/Abstractions/ICommandHandler.cs
  - id: openwiki-source-387fc65a1a4bda06ed95922a
    resource: repo://BotFarm.Core/Abstractions/IConfigButton.cs
  - id: openwiki-source-d6c65d65e7204bd4fbd4d0c4
    resource: repo://BotFarm.Core/Abstractions/IConfigToggle.cs
  - id: openwiki-source-d150e8d260bda8b7c7d64ae2
    resource: repo://BotFarm.Core/Base/BotModuleAttribute.cs
  - id: openwiki-source-c20f310ef0f21eb05cbaa2d6
    resource: repo://BotFarm.Core/Base/MongoDbDatabaseService.cs
  - id: openwiki-source-60145f991035e51f8a6872fc
    resource: repo://BotFarm.Core/Base/UpdateService.cs
  - id: openwiki-source-4f8eb3642edddaf7956b6d05
    resource: repo://BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-ef49977dd991e45175722186
    resource: repo://BotFarm.Core/Health/BotStatsHealthCheckBuilderExtensions.cs
  - id: openwiki-source-2205625e9661a61732854cc7
    resource: repo://BotFarm.Core/Services/BotCommandMenu.cs
  - id: openwiki-source-69c16ef7b489cc9e0c8f29d0
    resource: repo://BotFarm.Core/Services/BotModuleDiscovery.cs
  - id: openwiki-source-946d75c27177bf361d033b02
    resource: repo://BotFarm.Core/Services/BotRegistry.cs
  - id: openwiki-source-1d926748a20c3e7b9c558fe5
    resource: repo://BotFarm.Core/Services/BotWebhookInitializerService.cs
  - id: openwiki-source-32d040660ba266e85195778b
    resource: repo://BotFarm.Core/Services/JsonLocalizationService.cs
  - id: openwiki-source-521b7ec6533b55f968fffc9c
    resource: repo://BotFarm.Core/Services/PaymentsService.cs
  - id: openwiki-source-b4d82fa7a6133507fa36a6e9
    resource: repo://BotFarm.Shared/Components/BotDashboard.razor
  - id: openwiki-source-5328901543edbdcc02b894c1
    resource: repo://BotFarm.Shared/MainLayout.razor
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-8d63e54e0d7de66b89571f22
    resource: repo://docs/creating-a-bot.md
  - id: openwiki-source-7cf80f43b7adbaefc9a638c2
    resource: repo://scripts/new-bot.ps1
  - id: openwiki-source-b44ec18a3b072cd326f72a45
    resource: repo://scripts/new-bot.sh
  - id: openwiki-source-6f14174db8a735fbc4fe0e7d
    resource: repo://templates/BotFarm.Bot/.template.config/template.json
  - id: openwiki-source-edd7baf97b47abd1e0301d31
    resource: repo://templates/BotFarm.Bot/BotTemplate/AdminLanguages/BotTemplate/en-US.json
  - id: openwiki-source-a1e0fd57e9011c8f461629a7
    resource: repo://templates/BotFarm.Bot/BotTemplate/BotTemplateModule.cs
  - id: openwiki-source-fed6ea130f0d83ea0ffac32d
    resource: repo://templates/BotFarm.Bot/BotTemplate/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-ceee3ef0e7a6273e996e6b7c
    resource: repo://templates/BotFarm.Bot/BotTemplate/Pages/BotTemplateDashboard.razor
  - id: openwiki-source-e7d412fca391eeb140b4b1e7
    resource: repo://templates/BotFarm.Bot/BotTemplate/Services/BotTemplateDatabaseService.cs
  - id: openwiki-source-e0346d6fbdae4a400fb47b91
    resource: repo://templates/BotFarm.Bot/tests/BotFarm.IntegrationTests/Bots/BotTemplate/BotTemplateTests.cs
  - id: openwiki-source-254c9b517d5aa3409beaff97
    resource: repo://TestBot/Controllers/UpdateController.cs
  - id: openwiki-source-b273e7de5ce8bb6689e05057
    resource: repo://TestBot/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-7f1ffe359debc4d1ba6e1788
    resource: repo://TestBot/Models/GifData.cs
  - id: openwiki-source-66cfed0bff7015b74aadf547
    resource: repo://TestBot/Pages/TestBotDashboard.razor
  - id: openwiki-source-4cf4590d989180df848e74b8
    resource: repo://TestBot/Services/TestBotDatabaseService.cs
  - id: openwiki-source-f9f5e32d1481d29435f8e1e0
    resource: repo://TestBot/TestBotModule.cs
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-23T15:45:10.934Z
---

# Adding a Bot Module

A bot is a separate Razor class library that the host finds when it starts. The library contributes one `IBotModule`; the host never names bots in code. The fastest start is the scaffolding script, which generates a working skeleton from a `dotnet new` template; `TestBot` remains the reference for complete commands, callbacks, and bot data.

## Scaffolding a bot

Run `scripts/new-bot.sh <BotName>` (Bash) or `scripts/new-bot.ps1 <BotName>` (PowerShell 7+); both need `dotnet`. `<BotName>` must be PascalCase letters and digits. Before changing anything, the script refuses to run if `<BotName>/`, `tests/<BotName>.UnitTests/` or `tests/BotFarm.IntegrationTests/Bots/<BotName>/` already exists. It then:

1. installs `templates/BotFarm.Bot` with `dotnet new install --force` and runs `dotnet new botfarm-bot --name <BotName>` at the repository root, which also writes the bot's integration tests into the existing `tests/BotFarm.IntegrationTests` project;
2. adds the bot project and its unit test project (in the `tests` solution folder) to `BotFarm.sln`;
3. adds a project reference from `BotFarm/BotFarm.csproj`;
4. builds the solution and prints the next steps.

The scripts do not touch any settings file: bot settings are not configuration.

The template's source name `BotTemplate` becomes the bot name, and `bottemplate` becomes its lowercase form in the dashboard route. The generated project contains:

- `<BotName>Module` declared with `[assembly: BotModule]`, adding the bot's services;
- `Constants` with the bot name and empty `Commands` and `Callbacks` structs to fill in;
- `ServiceCollectionExtensions` registering the bot's markup service, keyed update service, keyed bot service, and one database service exposed as keyed `IDatabaseService` and `IMongoDbDatabaseService` plus the bot's own interface;
- an update service deriving from `UpdateService<<BotName>ChatSettings>` with an empty `OnUpdate`, an update controller, a bot service, and a database service deriving from `MongoDbDatabaseService`;
- a dashboard page at `/<botname>/dashboard` rendering the shared `BotDashboard` layout and reading its own texts from an admin translation set, `en-US`, `ru-RU`, and `uk-UA` chat-message translations under `Languages/<BotName>/` (including the `/start` menu description), and matching admin UI translations under `AdminLanguages/<BotName>/`;
- `tests/<BotName>.UnitTests` with module tests for discovery and keyed registrations;
- `tests/BotFarm.IntegrationTests/Bots/<BotName>/<BotName>Tests.cs`, which starts the whole app with `BotFarmAppFactory` and checks that `/start` replies with the welcome from the bot's translations and that its database service gives a new chat the default language. The shared platform tests under `Host/` already cover every referenced bot, so this file is for the bot's own commands and queries.

After scaffolding, start BotFarm, open the new bot's settings card on its dashboard page, enter its token, admin chat and emoji, save, and turn the bot on with its switch (a new bot starts "Not configured" and, once configured, off). Then add command and callback handlers registered as keyed services. The template folder is not in the solution and is excluded from the Docker build context, so its placeholder projects are never built with the host.

The sections below describe the contract the generated code follows, and are what to check when setting up a bot by hand.

## How the host finds a module

1. **Reference the project from the host.** Add a `ProjectReference` to `BotFarm/BotFarm.csproj`. The Dockerfile copies every `*.csproj` with `--parents`, so container builds pick up the new project without changes.
2. **Have an MVC controller.** At build time, the SDK writes an `ApplicationPartAttribute` onto the host assembly for each referenced project that contains controllers. `BotModuleDiscovery.Discover` reads those attributes, so the bot's update controller is what puts the project on the list.
3. **Declare the module.** Exactly one `[assembly: BotModule(typeof(MyBotModule))]` per project. The type must implement `IBotModule`, be concrete and non-generic, and have a public parameterless constructor. Otherwise startup fails with a message that names the type and the declaring assembly.
4. **Pick a unique name.** `IBotModule.Name` is the bot's identity everywhere: its stored settings and on/off state, the DI key for its services, its database name, and its webhook route. Modules are ordered by name. Two names that match ignoring case stop startup with both type names in the error.

For each module, the host registers the module as an `IBotModule` singleton and a `BotIdentity(Name)` singleton keyed by the name. It registers the bot's settings with `AddBotConfig(Name)` and then calls `AddServices(services, configuration)`. On the health-check builder it adds a `{Name}Stats` check with `AddBotStatsHealthCheck(Name)` and then calls `AddHealthChecks(healthChecks)`, which adds nothing by default. In the request pipeline it adds the module's `ComponentsAssembly` (by default the module's own assembly) to the Razor component routes. See [System Overview](../architecture/system-overview.md).

## Configuration

The host calls `services.AddBotConfig(Name)` for every module before `AddServices`, so a module does not register its settings itself. It registers the bot's named `BotConfig` options, filled from the settings stored for the bot and refreshed whenever they are loaded or saved; configuration is not bound. The settings are entered on the bot's dashboard settings card:

| Setting | Rule |
| --- | --- |
| `Token` | Required; `<digits>:<secret>`, verified with Telegram, and not used by another bot in the farm. |
| `AdminChatId` | Required (non-zero); receives the bot's admin alerts. |
| `WebhookSecret` | Optional; 1–256 of `A-Z a-z 0-9 _ -`. When empty, a secret is derived from the token. |
| `Emoji` | Optional single emoji; shown next to the bot name in the dashboard. |

Until a token and admin chat are saved the bot is "Not configured": it cannot be turned on and its webhook answers 503. Bot code reads its settings through `IOptionsMonitor<BotConfig>.Get(name)` at use time (as `BotService` does for its client) rather than caching them, since they can change without a restart. See [Bot Settings](../architecture/bot-settings.md).

## Services the host expects

Register bot-scoped services **keyed by the bot name**. The host's coordinator, backups, dashboards, and notifications resolve them through `IBotRegistry`, and `GetServicesForAllBots` throws if any bot lacks one. TestBot registers:

- `IBotService` → a class deriving from `BotService`, keyed singleton. It owns the Telegram client (created from the current token on first use and dropped by `ReloadClient` when the token changes) and webhook calls. `GetMe` runs in `Initialize`, and the bot-specific setup goes in an override.
- `IUpdateService` → a class deriving from `UpdateService<TChatSettings>`, keyed scoped. The base class already routes `/start`, `/config` and its dialog, the bot-joined welcome, and supergroup chat migration. Override `OnUpdate` for the bot's own behavior, `OnChatMigrated` for one-time side effects after a chat's data has moved to its new supergroup ID (the default does nothing; send any message to the new ID, because the old group no longer accepts messages), or `ProcessUpdate` for entirely different routing (pass callback queries on to the base method, because it makes the config dialog's availability and administrator checks, which `HandleCallback` alone does not).
- `ICommandHandler` / `ICallbackHandler` implementations, keyed scoped. A command handler may also set `IsAvailable` (when `false` the command is left out of the menu and not answered) and `IsEphemeral` (replies only the sender sees). They are injected into the update service with `[FromKeyedServices(name)]` and dispatched by their `Command` or `CallbackKey`, which must be unique within the bot and not reserved (see [Config buttons and toggles](#config-buttons-and-toggles)). To show a command in Telegram's command menu, give its handler a `DescriptionKey` (a key in the bot's `Languages/` files, with text in each language that should list it) and, if needed, a `Visibility` (`Everyone` by default, `GroupAdmins`, or `PrivateChats`); the menus are registered whenever the bot is enabled. Command names must be `/` plus 1–32 lowercase letters, digits or underscores. `/start` uses the bot's `StartCommandDescription` key, and `/config` the shared `ConfigCommandDescription` key, so a bot does not describe it. `/donate`, `/terms`, `/support` and `/paysupport` are registered for every bot by the host; a bot must not register its own handler for them. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md#command-menus).
- `IDatabaseService` and `IMongoDbDatabaseService` → one class deriving from `MongoDbDatabaseService`, registered once as a singleton and exposed under both keyed interfaces (plus any unkeyed bot-specific interface). Its database defaults to the lowercase bot name.

Services receive their identity with `[FromKeyedServices(Constants.Name)] BotIdentity identity`. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md) for what the base classes do and [Persistence and Backups](../architecture/persistence-and-backups.md) for the database base class.

## Config buttons and toggles

Put a bot's chat settings in the `/config` dialog instead of giving each one a command. Register a keyed `ICallbackHandler` that implements one of these; the dialog lists them in registration order:

- `IConfigButton` opens the bot's own screens. It has a `LabelKey` (a key in the bot's language files), `AdminOnly`, and an optional `IsAvailable`. `Handle` gets an empty parameter for the button itself; the buttons on its screens should use the same callback key with a parameter (`<key>:<parameter>`), because the platform's availability and administrator checks go by key. End each screen with `MarkupService.AddConfigBackButton`, and edit the dialog message rather than sending a new one. TestBot's `ClearChatDataCallbackHandler` is the reference.
- `IConfigToggle` is for one on/off chat setting. Implement only `IsOn(chatId)` and `SetOn(chatId, on)`; the platform shows the state, handles the press and redraws the dialog. `IsOn` runs for every available toggle each time the main screen is drawn, so keep it cheap: a field on the bot's chat settings class, read and saved through its database service, is the usual place.

Telegram limits callback data to 64 bytes, including the key. A key used twice, or one of the reserved keys `/start`, `/config`, `config`, `config-language`, `config-close` and `language-set`, makes the update service's constructor throw. Enabling a bot builds that service, so the mistake shows as a failed enable. The dialog's behavior is described in [Bot Runtime Lifecycle](../architecture/bot-runtime.md#config-dialog).

## Storing bot data

Keep each kind of bot data in one collection, with the chat (and user) it belongs to as the document `_id`, as TestBot does with `GifData`. A collection per chat is not recommended. Put uniqueness in the compound `_id` rather than a unique index: backups store documents only and a restore recreates collections without secondary indexes, but `_id` is always unique. To read or delete everything for one chat, query an `_id` range with the chat ID fixed and the second key part from `MinKey` to `MaxKey`; this works only if the key class serializes the chat ID first (TestBot uses `[BsonElement(Order = …)]`).

When a group becomes a supergroup, the base update service calls `MigrateChat` once, from the upgrade notice Telegram posts in the new supergroup, and Core moves the chat's `ChatSettings` to the new chat ID itself. If the bot stores other per-chat data, override `MigrateBotChatData(fromChatId, toChatId)` in the `MongoDbDatabaseService` subclass. The override must touch only the bot's own database, keep data already stored under the new chat ID when both chats have a record, and be safe to repeat: completing it after a partial run must give the same end state. TestBot's override is the reference. See [Persistence and Backups](../architecture/persistence-and-backups.md#chat-migration).

The dashboard can delete a chat, or every chat the bot can no longer reach, through `IDatabaseService.DeleteChat`, which removes the chat's settings. If the bot stores other per-chat data, also override `DeleteBotChatData(chatId)`; it runs before the settings are deleted. It must touch only the bot's own database and be safe to repeat, including for a chat with no data. TestBot's override calls `ClearChatData`. See [Persistence and Backups](../architecture/persistence-and-backups.md#chat-deletion).

## Update controller

Add a controller deriving from `UpdateControllerBase`, with `[ApiController]` and `[Route("api/<Name>/[controller]")]`, named `UpdateController`. It injects the keyed `IUpdateService` together with `IWebhookSecretProvider`, `IUpdateDeliveryGuard`, `INotificationService`, and a logger. The route must match the URL that the webhook initializer registers, `<base>/api/<Name>/update` (routing is case-insensitive). The base class handles secret checks, the readiness gate, duplicates, and retry semantics; see [Telegram Webhook Integration](../integrations/telegram-webhooks.md).

## Health checks, pages, and text

- The host adds every bot's stats check, which reads the chat count through the bot's keyed `IDatabaseService` and is unhealthy when the query fails. Override `AddHealthChecks` only to add the bot's own checks on the shared builder; TestBot and the template add none.
- Routable pages in the module's components assembly are served automatically. The layout links each module to `/<Name>/dashboard` (with the bot's stored emoji, or a robot icon when none is set), so provide a page there. The page sets its own `PageTitle` and renders `BotDashboard` from `BotFarm.Shared` with the bot name. `BotDashboard` fills the layout's `TitleSection` with the bot name and the `ActionsSection` with a link to the History page filtered to the bot and, when `Telemetry:DashboardUrl` is set, a Metrics link to the Grafana dashboard filtered to the bot; it places the backup and chat cards in the wide column and the profile (`DashboardBotProfile`), settings (`DashboardBotSettings`), payments (`DashboardPayments`), webhook (`DashboardWebhook`) and stats cards in the narrow one (a save from the settings or webhook card recreates them so they show the current settings), so cards added to `BotFarm.Shared` later reach every bot unchanged. Optional slots customize it: `Footer` fills the `FooterSection`, `Stats` replaces the stats card (for example a `DashboardStats` subclass that overrides `LoadAdditionalStats`), `MainExtra` and `SideExtra` append cards to the wide and narrow columns, and child content adds grid items after both columns. TestBot's page passes only the footer.
- Text the bot sends to chats is loaded from `Languages/<botName>/<locale>.json` in the app's output folder. `GetLocalizedString` looks in the bot's file for the chat's language, then the shared set `Languages/Shared/` for it (texts every bot uses, such as the payment messages), then the bot's and the shared file for the default language, and returns an empty string only when none has the key. The language chooser only stores languages the bot has a file for, so add a `<locale>.json` per language the bot should offer.
- Text on the bot's dashboard page comes from the admin UI translation set `AdminLanguages/<BotName>/<culture>.json`, named after the bot's assembly. Inject `IStringLocalizer<YourPage>` and use keys such as `Page.Title`, `Page.Heading` and `Page.Footer`, as the template and TestBot do. A set must have an `en-US` file and may use only the languages of the shared set; a key missing in the current language falls back to English. The shared cards are already localized. See [Admin UI Localization](../architecture/admin-localization.md).

## Donations and payment support

Every bot gets `/donate`, `/terms`, `/support` and `/paysupport` from the host; they are answered and listed in the command menu only while an administrator has donations or payment support on in the bot's Payments card. To offer donations on one of the bot's own messages, inject `IPaymentsService` and add the button from `CreateDonateButtonAsync(Constants.Name, language)` to a keyboard the bot already sends; it is `null` while donations are off, so the keyboard stays as it was. The host handles the amounts, payment approval, the admin notice and refunds. See [Telegram Star Payments](../integrations/telegram-stars-payments.md).

## Tests

The scaffolded test project already has the module tests, and the scaffolded integration tests run the bot through the real app against MongoDB in Docker; add the bot's own end-to-end cases there. Otherwise mirror `TestBot.UnitTests`: a module test that discovers the module from its assembly, and checks `AddServices` registrations under the bot name. Add controller tests for the update endpoint and focused tests for handlers and the update service. `WebApplicationExtensionsTests` check that the host registers every referenced module. See [Testing Strategy](../testing/strategy.md).
