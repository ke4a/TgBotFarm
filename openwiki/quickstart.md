---
type: guide
title: Quickstart
description: Orients contributors to the .NET solution, the settings a local run needs (including optional SFTP backup copies) and how they are validated, run and test commands, the first-run setup code, and the wiki pages for deeper system guidance.
tags: [quickstart, development, dotnet]
sources:
  - id: openwiki-source-5f5b95b3d6a215fa02ceb945
    resource: repo://.env.example
  - id: openwiki-source-60145f991035e51f8a6872fc
    resource: repo://BotFarm.Core/Base/UpdateService.cs
  - id: openwiki-source-4f8eb3642edddaf7956b6d05
    resource: repo://BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-659f4d3ce5056ce4d3bd3ad2
    resource: repo://BotFarm.Core/Services/AppSettingsDefaults.cs
  - id: openwiki-source-eac1d06e4926176426695fe7
    resource: repo://BotFarm.Core/Services/BotControlCoordinator.cs
  - id: openwiki-source-5328901543edbdcc02b894c1
    resource: repo://BotFarm.Shared/MainLayout.razor
  - id: openwiki-source-9ea84f99b1a810626d82a3a4
    resource: repo://BotFarm.sln
  - id: openwiki-source-9c5d9834a017d20667677a34
    resource: repo://BotFarm/appsettings.json
  - id: openwiki-source-1ec73b08b7d229c529b32a43
    resource: repo://BotFarm/BotFarm.csproj
  - id: openwiki-source-8e7e36dadb3658bf71310d7d
    resource: repo://BotFarm/Dockerfile
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-8f7039ecdaca4e666f599833
    resource: repo://BotFarm/HostedServices/SetupAnnouncementHostedService.cs
  - id: openwiki-source-eb904619a071eca6885b5c45
    resource: repo://BotFarm/Pages/Account/_LanguagePicker.cshtml
  - id: openwiki-source-d7a307bf5764d5ffcff4415d
    resource: repo://BotFarm/Pages/Account/Login.cshtml.cs
  - id: openwiki-source-54f57d8ffb92cfc1015f6a01
    resource: repo://BotFarm/Pages/Account/Setup.cshtml.cs
  - id: openwiki-source-7b43f8d2fe7b509c09f79842
    resource: repo://docker-compose.override.yml
  - id: openwiki-source-b79fbbd921df689b4bbdc82f
    resource: repo://docker-compose.yml
  - id: openwiki-source-23775c3de52f3ab95a13cb8b
    resource: repo://README.md
  - id: openwiki-source-b44ec18a3b072cd326f72a45
    resource: repo://scripts/new-bot.sh
  - id: openwiki-source-cd1e88747b6a70de13f4ba8f
    resource: repo://tests/BotFarm.Core.UnitTests/BotFarm.Core.UnitTests.csproj
  - id: openwiki-source-0af78b0c4e674c4b4fc43406
    resource: repo://tests/BotFarm.IntegrationTests/Backups/SftpBackupStoreTests.cs
  - id: openwiki-source-7d87d35d931649b4389328bc
    resource: repo://tests/BotFarm.IntegrationTests/BotFarm.IntegrationTests.csproj
  - id: openwiki-source-fbe7280ec5a660af9d6284f1
    resource: repo://tests/BotFarm.Shared.UnitTests/BotFarm.Shared.UnitTests.csproj
  - id: openwiki-source-889e09924fd5ec44035c4b38
    resource: repo://tests/BotFarm.UnitTests/BotFarm.UnitTests.csproj
  - id: openwiki-source-9e4b45c38f8f8e4a834849f1
    resource: repo://tests/TestBot.UnitTests/TestBot.UnitTests.csproj
generated: { by: "claude-code", at: "2026-12-25T10:08:50.044Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# Quickstart

BotFarm is a .NET 10 solution. `BotFarm.sln` contains the web host (`BotFarm`), the reusable libraries (`BotFarm.Core`, `BotFarm.Shared`), the reference bot module (`TestBot`), four NUnit unit test projects (two also use bUnit for Blazor component rendering), the `BotFarm.IntegrationTests` project (the in-memory app against MongoDB in Docker, and the SFTP store against an SFTP server container), and `BotFarm.TestKit`. The host needs MongoDB and at least one configured bot. Keep credentials in environment variables, user secrets, or `.env`, never in committed files.

## Configure a local run

The host uses the standard `WebApplication` configuration sources (JSON settings, environment variables, command line). Provide:

- `ConnectionStrings:MongoDb` — required.
- `WebHookUrl` — an absolute HTTPS base URL, or a tunnel keyword in Development. See [Telegram Webhook Integration](./integrations/telegram-webhooks.md).
- Optional: `DataPath` (runtime data folder, including the `dpkeys` key ring that encrypts stored secrets), `Setup:Code` (fixed first-run setup code, at least 16 characters), `HealthChecks:ApiKey` (the `/health` key for uptime monitors), and `Telemetry:*` (OTLP metrics and log export and the Grafana link; off when empty, see [Metrics and Observability](./operations/observability.md)). See [Configuration and Operations](./operations/deployment.md) for the full key map.

The backup schedule and retention, SFTP backup copies, the memory threshold, the periodic restart interval and the minimum log level are not configuration either: they are set on the main dashboard (the edit buttons on the Backup copies, App and Logs cards), stored in `BotFarmControl`, and apply without a restart. Until saved, the defaults apply: a nightly backup at 05:00 UTC, 7 backups kept per bot on the server and 30 on the SFTP server, copies off, a 400 MB memory threshold, no periodic restart, and Information logging. See [App Settings](./architecture/app-settings.md).

Bot settings are not configuration. Each bot's token, admin chat, optional webhook secret and emoji are entered on its settings card in the dashboard and stored encrypted in the `BotFarmControl` MongoDB database; a `Bots` section in configuration has no effect. Until they are saved the bot is "Not configured" (gated, webhook answers 503), and a bot without a saved on/off state starts off, so turn it on with its switch after saving. See [Bot Settings](./architecture/bot-settings.md).

Then run the host:

```sh
dotnet run --project BotFarm/BotFarm.csproj
```

With Docker Compose locally, `docker-compose.override.yml` adds MongoDB 8.3.11 and a webhook tunnel (localtunnel by default; set `WEBHOOK_MODE=ngrok` and `NGROK_AUTHTOKEN` in `.env` for ngrok; see `.env.example`). It also mounts host `logs` and `backups` folders into the app's `/app/data`, and starts the local monitoring stack (Grafana at `http://localhost:3000`) that the app exports metrics and logs to. Production uses `docker-compose.yml` alone, which persists `/app/data` in a named volume and needs an externally supplied MongoDB and webhook URL (bot settings are entered in the dashboard), plus a TLS-terminating proxy in front that sends `X-Forwarded-Proto: https` (the sign-in cookie is HTTPS-only outside Development). Setting `HEALTH_API_KEY` (at least 32 characters) lets an uptime monitor read `/health` with `Authorization: Bearer <key>`; `OTLP_ENDPOINT`, `OTLP_HEADERS` and `GRAFANA_DASHBOARD_URL` turn on metrics and log export (for example to Grafana Cloud) and the admin Metrics links. Backup copies and retention are set on the dashboard, not in `.env`.

## Build and test

From the repository root:

```sh
dotnet build BotFarm.sln
```

```sh
dotnet test BotFarm.sln
```

The full run includes the integration tests, which need Docker for MongoDB and the SFTP server. To skip them, filter by name:

```sh
dotnet test BotFarm.sln --filter "FullyQualifiedName!~BotFarm.IntegrationTests"
```

To run one test project:

```sh
dotnet test tests/BotFarm.Core.UnitTests/BotFarm.Core.UnitTests.csproj
```

CI builds in Release and runs the unit tests and then the integration tests on every push to `master` and on every pull request. See [Testing Strategy](./testing/strategy.md).

## Create a new bot

Scaffold a bot from the `templates/BotFarm.Bot` template (needs `dotnet`):

```sh
./scripts/new-bot.sh WeatherBot
```

On any OS with PowerShell 7+:

```sh
./scripts/new-bot.ps1 WeatherBot
```

The script creates the bot, its unit test project and its integration tests (in `tests/BotFarm.IntegrationTests/Bots/WeatherBot`), adds the projects to the solution, references the bot from the host, and builds. Then start BotFarm, enter the bot's token, admin chat and emoji on its dashboard settings card, turn it on, and add handlers (give a handler a `DescriptionKey` to list it in Telegram's command menu). Every bot already has `/config`, a settings dialog with the chat language to which the bot can add its own buttons and on/off toggles, and `/donate` and the payment support commands, which an administrator turns on in its Payments card. See [Adding a Bot Module](./workflows/adding-a-bot.md).

## First dashboard visit

In Production, while no account exists, `/Account/Login` redirects to `/Account/Setup`. Creating the first admin requires the setup code. That is the value of `Setup:Code` if you set it, otherwise a random code printed as a warning in the startup log, regenerated on every restart. After setup, use the login page. Development signs you in with a synthetic identity. The admin UI starts in the browser's language when it is English, Russian or Ukrainian (otherwise English), and the language links on the account pages or the translate icon in the app bar switch it. The home page shows a city scene (night in the dark theme, daytime in the light theme) where each bot drives by as its emoji (click one to open its page). The drawer links to the history of administrator actions (`/dashboard/history`), and the dashboard shows the logs with the log level, host memory, uptime and the restart interval, a button that runs the health checks, a stop button, bot lifecycle controls, the backup copies card with the backup settings, and each bot's page, where you manage the bot's Telegram profile, settings, payments (Star donations and payment support), backups (on the server and the SFTP server), chats (send, send to all, delete, clean up), the webhook, and stats (including chats by language), with a Metrics button to the Grafana dashboard when one is configured; see [Operator Dashboard and Administration](./workflows/operator-dashboard.md).

## Wiki map

- [System Overview](./architecture/system-overview.md) — project boundaries, `AddBotFarm`/`UseBotFarm` composition, bot-module discovery, keyed services, and the data folder.
- [Adding a Bot Module](./workflows/adding-a-bot.md) — scaffolding a bot with `scripts/new-bot.sh`/`new-bot.ps1`, the module contract the host expects, config buttons and toggles, and storing bot data, with TestBot as the reference.
- [Bot Settings](./architecture/bot-settings.md) — encrypted per-bot token, admin chat, webhook secret and emoji in MongoDB, settings states, validation and Telegram verification on save, applying changes without a restart, the dashboard settings card, and editing the bot's Telegram profile.
- [App Settings](./architecture/app-settings.md) — dashboard-managed backup schedule and retention, SFTP connection, memory threshold, restart interval and log level: storage, encrypted secrets, loading and applying without a restart, validation, and the dialogs.
- [Bot Runtime Lifecycle](./architecture/bot-runtime.md) — durable desired state, the not configured state, lazily created Telegram clients, transitions and retries, Telegram command menus, the `/config` dialog, client timeouts, maintenance and shutdown pauses, the update gate, and update routing, including supergroup chat migration.
- [Admin Action History](./architecture/admin-history.md) — what administrators did, on the dashboard and in the admin chat: what is recorded and by whom, failure reasons, 90-day storage, and the History page with filters and CSV download.
- [Telegram Webhook Integration](./integrations/telegram-webhooks.md) — URL resolvers, the webhook secret, delivery handling, duplicates, retries, dropping pending updates, broadcasts, and chat reachability.
- [Persistence and Backups](./architecture/persistence-and-backups.md) — MongoDB ownership, control-state and bot settings storage, chat settings, bot data layout, chat migration and deletion, and archive behavior including retention, locks, failure reasons, and index backup and restore.
- [Telegram Star Payments](./integrations/telegram-stars-payments.md) — per-bot donations in Telegram Stars, `/donate` and the Donate button, pre-checkout and admin notices, refunds, payment support commands (`/terms`, `/support`, `/paysupport`), and the Payments card.
- [SFTP Backup Copies](./integrations/sftp-backup-copies.md) — copying each new backup to an SFTP server, verification and remote retention, failure alerts, the merged backup list, restoring, downloading and deleting from chosen places, and the connection check.
- [Admin UI Localization](./architecture/admin-localization.md) — translation sets under `AdminLanguages`, how the request language is chosen and stored, the language switch, MudBlazor and Identity texts, ICU in containers, and adding a bot's set.
- [Metrics and Observability](./operations/observability.md) — update, command and bot-event metrics, app memory gauges, the minimum log level, OTLP metric and log export settings and outage logging, the local Grafana stack and dashboard, Grafana Cloud, and the admin Metrics links.
- [Configuration and Operations](./operations/deployment.md) — the remaining configuration keys, the key ring that bot secrets depend on, containers (including ICU and time zones), health probes and the `/health` API key for uptime monitors, scheduled services, logs, and CI.
- [Operator Dashboard and Administration](./workflows/operator-dashboard.md) — setup code, sign-in and sign-out, the home page scene, the layout, theme and language picker, live uptime, the App, Logs and backup copies cards with their settings dialogs, bot dashboards (profile, settings and payments cards, backups with their storage places, chats, broadcasts, chat clean-up, webhook card, stats), viewer-local times, the log viewer, shutdown, bot controls, the History page, the Health checks dialog, and who can read `/health`.
- [Spec-Kit Feature Workflow](./workflows/spec-kit.md) — Claude Code skills and the specification-to-implementation artifact flow.
- [Testing Strategy](./testing/strategy.md) — test-project map, TestKit helpers, integration tests against MongoDB, a fake Telegram API and an SFTP server, and focused coverage.
