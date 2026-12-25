---
type: operations
title: Configuration and Operations
description: Lists BotFarm's configuration keys and startup validation, the container image and Compose setup with its persistent data volume, liveness and health endpoints with the uptime-monitor API key, scheduled backup and shutdown services, logging, and CI.
tags: [operations, deployment, configuration, docker]
sources:
  - id: openwiki-source-715dace563ef484b6e8bd1e2
    resource: repo://.dockerignore
  - id: openwiki-source-164e2da859b5277df81c7d94
    resource: repo://.github/workflows/ci.yml
  - id: openwiki-source-4f8eb3642edddaf7956b6d05
    resource: repo://BotFarm.Core/Extensions/ServiceCollectionExtensions.cs
  - id: openwiki-source-a8ad2bd5db955bd1890a707c
    resource: repo://BotFarm.Core/Health/BotStatsHealthCheck.cs
  - id: openwiki-source-ef49977dd991e45175722186
    resource: repo://BotFarm.Core/Health/BotStatsHealthCheckBuilderExtensions.cs
  - id: openwiki-source-554d6aed4058b870daf58f39
    resource: repo://BotFarm.Core/Services/AppDataPaths.cs
  - id: openwiki-source-659f4d3ce5056ce4d3bd3ad2
    resource: repo://BotFarm.Core/Services/AppSettingsDefaults.cs
  - id: openwiki-source-eac1d06e4926176426695fe7
    resource: repo://BotFarm.Core/Services/BotControlCoordinator.cs
  - id: openwiki-source-a3807d7afe9ffbf489fc915f
    resource: repo://BotFarm.Core/Services/ControlDatabase.cs
  - id: openwiki-source-480fc983c32a8ad500166592
    resource: repo://BotFarm.Core/Services/LocalBackupHelperService.cs
  - id: openwiki-source-fda3ca8d1dc7d40f51b3c1ea
    resource: repo://BotFarm.Core/Services/MongoDbBackupService.cs
  - id: openwiki-source-9c5d9834a017d20667677a34
    resource: repo://BotFarm/appsettings.json
  - id: openwiki-source-7c9899e41ca0257a23907b10
    resource: repo://BotFarm/Authentication/HealthApiKeyAuthenticationHandler.cs
  - id: openwiki-source-1ec73b08b7d229c529b32a43
    resource: repo://BotFarm/BotFarm.csproj
  - id: openwiki-source-8e7e36dadb3658bf71310d7d
    resource: repo://BotFarm/Dockerfile
  - id: openwiki-source-16cd45085d0d6ec961432a0a
    resource: repo://BotFarm/Extensions/HealthCheckExtensions.cs
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-e06afb7b22f39e1c736cd659
    resource: repo://BotFarm/Health/HealthReportJsonWriter.cs
  - id: openwiki-source-e03d7648563c7e6185aa4542
    resource: repo://BotFarm/Health/HealthReportLogPublisher.cs
  - id: openwiki-source-81baeca6a1a40fc83cf91310
    resource: repo://BotFarm/Health/MemoryHealthCheck.cs
  - id: openwiki-source-9b521df7952225de495bb343
    resource: repo://BotFarm/Health/ProcessMemory.cs
  - id: openwiki-source-3264aa3406d15ad227cba0d7
    resource: repo://BotFarm/HostedServices/AppSettingsStartupService.cs
  - id: openwiki-source-e5ee530d12cdb4cc0ab3552a
    resource: repo://BotFarm/HostedServices/BotControlStartupService.cs
  - id: openwiki-source-ba5787d8ab87ddac16dd9cbc
    resource: repo://BotFarm/HostedServices/NightlyBackupService.cs
  - id: openwiki-source-b413e9982e938bb3f4abe4ab
    resource: repo://BotFarm/HostedServices/PeriodicShutdownService.cs
  - id: openwiki-source-3e5fb2992c261a428803ef0a
    resource: repo://BotFarm/HostedServices/ScheduledJobsOptions.cs
  - id: openwiki-source-12245c66c70c78d95c593000
    resource: repo://BotFarm/Logging/LogFileTail.cs
  - id: openwiki-source-28081e19fa0768d84d8b5007
    resource: repo://BotFarm/nlog.config
  - id: openwiki-source-ded4995a1847efcad19b2be1
    resource: repo://Directory.Packages.props
  - id: openwiki-source-7b43f8d2fe7b509c09f79842
    resource: repo://docker-compose.override.yml
  - id: openwiki-source-b79fbbd921df689b4bbdc82f
    resource: repo://docker-compose.yml
  - id: openwiki-source-9800a2c7d60399bc3b13ea79
    resource: repo://docs/monitoring.md
  - id: openwiki-source-e1156789781fa335de5dbb66
    resource: repo://monitoring/docker-compose.yml
  - id: openwiki-source-0462ca98740d7aaa01d663ad
    resource: repo://tests/BotFarm.Core.UnitTests/Health/BotStatsHealthCheckTests.cs
  - id: openwiki-source-4bfbd4fa3f322f7823f69219
    resource: repo://tests/BotFarm.IntegrationTests/Host/TelemetryExportTests.cs
  - id: openwiki-source-2e5d2bc4f5af7a376352e2ea
    resource: repo://tests/BotFarm.UnitTests/HostedServices/NightlyBackupServiceTests.cs
  - id: openwiki-source-dfa4e728c57a4277aefefaf2
    resource: repo://tests/BotFarm.UnitTests/Logging/LogFileTailTests.cs
  - id: openwiki-source-9d620e927295728ff40c40a5
    resource: repo://tests/BotFarm.UnitTests/Logging/NLogConfigTests.cs
generated: { by: "claude-code", at: "2026-12-25T10:08:50.044Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# Configuration and Operations

## Configuration inputs

The host uses the standard `WebApplication` configuration sources: `appsettings.json`, `appsettings.<Environment>.json`, environment variables (use `__` for `:`), and command-line arguments. Supply credentials through deployment secrets or environment variables; never commit live values or put them in this wiki.

| Setting | Purpose |
| --- | --- |
| `ConnectionStrings:MongoDb` | MongoDB connection for bot databases, the `BotFarmControl` control database (bot on/off state, bot settings, payment settings, app settings, the backup copy status and the admin action history), and the `BotFarmIdentity` Identity store. Required. |
| `WebHookUrl` | Absolute HTTPS base URL, or a tunnel keyword (`devtunnel`, `localtunnel`, `ngrok`) in Development. Read through `WebhookOptions` at the root of configuration. |
| `DataPath` | Folder for runtime data (`backups`, `logs`, `tmp`, `dpkeys`). Empty means the app folder; relative paths resolve against it. The container image sets `/app/data`. |
| `Setup:Code` | Optional first-run admin setup code, at least 16 characters. When empty, a random code is generated and logged at startup. |
| `HealthChecks:ApiKey` | Optional key an uptime monitor sends as `Authorization: Bearer <key>` to read `/health`. Empty turns key access off; a non-empty key shorter than 32 characters stops startup. |
| `Telemetry:OtlpEndpoint` | Optional OTLP/HTTP base URL that metrics and logs are exported to (for example Grafana Cloud's `.../otlp`); `/v1/metrics` and `/v1/logs` are appended. Empty falls back to `OTEL_EXPORTER_OTLP_ENDPOINT`; with neither, export is off. |
| `Telemetry:OtlpHeaders` | Optional OTLP export headers (`key=value` pairs, such as an `Authorization` header for Grafana Cloud). Empty falls back to `OTEL_EXPORTER_OTLP_HEADERS`. Never logged. |
| `Telemetry:DashboardUrl` | Optional Grafana dashboard address the admin "Metrics" links open; empty hides the links. See [Metrics and Observability](./observability.md). |
| `Logging:OpenTelemetry:LogLevel` | Log levels for the OTLP log export alone (`appsettings.json` lowers `Microsoft.AspNetCore` to `Warning` there). |
| `ASPNETCORE_ENVIRONMENT` | Development enables the development auth handler and tunnel resolvers. |

Bot settings are not configuration. Each bot's token, admin chat, optional webhook secret and optional emoji are stored in the `BotSettings` collection of `BotFarmControl` and entered on the bot's dashboard settings card; a `Bots` section in configuration has no effect, and there is no `Enabled` flag. A bot without a usable token and admin chat starts as "Not configured": the host still starts, the bot cannot be turned on, and its webhook answers 503. A bot with no stored on/off state starts off. See [Bot Settings](../architecture/bot-settings.md).

Operational settings are not configuration either. The backup schedule and retention, the SFTP server for backup copies, the memory threshold, the periodic restart interval and the minimum log level are saved on the dashboard's App Settings page in the `AppSettings` collection of `BotFarmControl`, and apply without a restart; `Backups`, `Sftp`, `ScheduledJobs` and `HealthChecks:Memory` sections in configuration have no effect. Until a group is saved, its defaults apply (nightly backup at `05:00` UTC, 7 backups kept on the server and 30 remotely, SFTP copies off, memory threshold 400 MB, no periodic restart). See [App Settings](../architecture/app-settings.md).

The token and webhook secret are encrypted with the Data Protection key ring in `<DataPath>/dpkeys`, the same keys that protect sign-in cookies. Keep that folder (the `botfarm-data` volume in Compose) together with `BotFarmControl`: with another or a lost key ring the secrets cannot be decrypted, each affected bot shows as not configured with its unreadable settings named, and they must be entered again.

The token, webhook secret and SFTP secrets are encrypted with keys from the same key ring, so the same rule applies to the saved SFTP password, private key and passphrase.

## Container deployment

`BotFarm/Dockerfile` is a multi-stage Alpine build. It restores from every `*.csproj` (copied with `--parents`, so newly referenced bot projects are picked up; `.dockerignore` excludes the `templates` folder so the bot template's projects are not, and keeps tests, test output, specs, docs, the wiki, logs and backups out of the build context), publishes the host (including every admin translation set under `AdminLanguages`), installs `tzdata` (IANA time zones for the backup time zone and the viewer-local dashboard times) and ICU (`icu-libs`, `icu-data-full`), and sets `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false` so the admin UI's `en-US`, `ru-RU` and `uk-UA` cultures exist and dates and numbers follow the chosen language, runs as the non-root `farmer` user, listens on port `5000`, and sets `DataPath=/app/data`. The data folder is created and owned by `farmer`, so a new named volume mounted there inherits writable ownership.

The production `docker-compose.yml` maps host port `9090` to `5000`, runs in Production with the `unless-stopped` restart policy, and passes `ConnectionStrings__MongoDb`, `WebHookUrl`, an optional `Setup__Code`, an optional `HealthChecks__ApiKey` (`HEALTH_API_KEY`), and the optional telemetry settings `Telemetry__OtlpEndpoint` (`OTLP_ENDPOINT`), `Telemetry__OtlpHeaders` (`OTLP_HEADERS`) and `Telemetry__DashboardUrl` (`GRAFANA_DASHBOARD_URL`) from `.env` substitutions. With the telemetry values empty, no metrics or logs are exported and no dashboard links are shown. It mounts the named volume `botfarm-data` at `/app/data`, so backups, logs, temporary files, and data-protection (sign-in) keys survive container replacement. Bot settings, payment settings and app settings (backups, SFTP, memory threshold, restart interval, log level) are entered on the dashboard after the first start, not passed to the container.

The app itself serves plain HTTP and expects a TLS-terminating proxy (another container or a tunnel) in front of it. It trusts `X-Forwarded-For` and `X-Forwarded-Proto` from any address, because the proxy's address is not known in advance; these headers only set the request's scheme and client IP and grant no access. Outside Development the app sends HSTS and marks the sign-in cookie `Secure`, so the admin pages work only when the proxy forwards `X-Forwarded-Proto: https`. See [System Overview](../architecture/system-overview.md).

The development `docker-compose.override.yml` builds Debug and runs Development. It includes `monitoring/docker-compose.yml`, so the local Grafana and OTLP receiver (`otel-lgtm`) start with the other services; the app depends on it, exports metrics and logs to `http://host.docker.internal:4318`, and links to `http://localhost:3000/d/botfarm/botfarm` (see [Metrics and Observability](./observability.md)). It adds MongoDB 8.3.11 with data/config volumes and a health check, and a tunnel container that bundles localtunnel and ngrok. The app waits for a healthy MongoDB, and host `./logs` and `./backups` are mounted into `/app/data`. `WEBHOOK_MODE` (from `.env`, default `localtunnel`) selects both the tunnel client and the app's `WebHookUrl`; ngrok also needs `NGROK_AUTHTOKEN`. `.env.example` documents these variables, `SETUP_CODE` and `HEALTH_API_KEY`. Treat the override's MongoDB credentials as local-only. The override does not force globalization-invariant mode, so the app container uses the image's ICU; with invariant mode on, startup fails because the admin languages cannot be created (see [Admin UI Localization](../architecture/admin-localization.md)).

## Health checks and logs

`/healthz` is an anonymous liveness probe that runs no checks and reveals no details; the Dockerfile `HEALTHCHECK` and the production Compose health check call it with `wget`. `/health` runs every check and returns the results as JSON (`HealthReportJsonWriter`: overall status and total duration, and per check its status, description, duration, data, tags and exception message). It answers `200` when every check is healthy or degraded and `503` when any is unhealthy, so a monitor can alert on the status code. It requires the `HealthReader` policy: a signed-in admin, or a request carrying the health API key.

To let an uptime monitor read `/health`, set `HealthChecks:ApiKey` (`HEALTH_API_KEY` in `.env` for Compose) to a random secret of at least 32 characters, for example from `openssl rand -hex 32`. The monitor sends it as `Authorization: Bearer <key>`. `HealthApiKeyAuthenticationHandler` compares SHA-256 hashes of the sent and configured keys in constant time. With no key configured or no bearer header it does not authenticate; a wrong key fails. A signed-out request to `/health` gets `401` instead of the admin cookie's redirect to the sign-in page, so a monitor with a bad key never sees the login page as "up". The key's identity satisfies only the `HealthReader` policy, so it opens no admin page. Send it over HTTPS only and never in the URL. Admins see the same results in the Health checks dialog on the dashboard; see [Operator Dashboard and Administration](../workflows/operator-dashboard.md).

A health-check publisher runs every registered check every five minutes; `HealthReportLogPublisher` logs a healthy result at Information level and otherwise logs a warning naming each failing check. That keeps checks with side effects running when nobody reads `/health`. The health checks report process memory and uptime. The memory check reports the memory the app uses (`UsedBytes`), the configured threshold, the GC heap size measured at the last collection (which shows steady growth without uncollected garbage), and the collection counts per generation. `ProcessMemory` reads the used memory: private memory on Windows, where the system can trim the working set of a running process to almost nothing, and the working set elsewhere, because .NET's private memory is unusable on Linux and macOS. Use at or above the memory threshold from App Settings (default 400 MB) reports unhealthy and sends a warning notification. The host adds a `{Name}Stats` check for every bot, which reports its chat count and is unhealthy if the query fails; a bot module can add more checks.

NLog writes logs at or above the minimum level to the console and to `nlog-all.log` and `nlog-own.log` in `<DataPath>/logs` (or the app folder's `logs` when `DataPath` is empty). The minimum level comes from the NLog global diagnostics value `minLevel` (Information when empty), which the app sets from the log level saved on the App Settings page, so a change applies without a restart. The files archive daily, keeping up to seven archives. The dashboard's log viewer reads these files through `LogFileTail`, which groups continuation lines (such as stack traces) with their entry, filters by level, and, for a file still being written, follows appended lines; it consumes only complete lines and starts over when the file shrinks after a roll-over. `NLogConfigTests` verify the log folder for absolute and relative data paths. `LogFileTailTests` cover entry grouping, level parsing, tailing and roll-over.

## Scheduled work and shutdown

Scheduled work runs as hosted services:

- `AppSettingsStartupService` loads the saved app settings after startup, retrying while the control database is unreachable; until then the defaults apply. See [App Settings](../architecture/app-settings.md).
- `NightlyBackupService` runs while the nightly backup is on, computes the next run in the configured time zone and logs it, and replans whenever the settings change; a change never cancels a running backup. Its `GetNextRun` handles daylight-saving transitions: a time skipped when clocks move forward runs just after the jump, and a repeated time runs only once. At each run it backs up every bot module in turn. A `BackupException` is logged as a warning with its reason (the backup service sends its own alerts). Any other exception is logged and alerted, and the remaining bots still run. Each successful backup also queues its archive for the SFTP server when copies are set up. Stopping the host cancels a running backup. The process is not restarted after backups.
- `PeriodicShutdownService` stops the application once after the restart interval from App Settings when it is positive; a new interval counts from the moment it changes, so an external supervisor (such as Compose `unless-stopped`) can restart it.
- `BotControlStartupService` loads each bot's settings and applies its saved enabled state after startup. A bot whose settings store cannot be read or whose transition fails stays gated in `Unknown` or `Error`, and a bot without usable settings in `NotConfigured`, while the host stays available for an operator retry or settings save; see [Bot Runtime Lifecycle](../architecture/bot-runtime.md).

Whenever the host is told to stop (the dashboard's stop button, the restart interval, or the supervisor, such as an IIS recycle), it logs the warning `Application is stopping after …` with its uptime (`d.hh:mm:ss`) and memory use in MB. A restart without that line before it means the process crashed or was killed. When log export is on, the line is exported before the process exits.

The host allows 25 seconds for graceful shutdown; stopping cancels a running SFTP upload, which then counts as neither copied nor failed. Archive format, restore, and retention are in [Persistence and Backups](../architecture/persistence-and-backups.md). Bot archives cover each bot database, not `BotFarmControl` or `BotFarmIdentity`. Include those in any MongoDB-level backup that must preserve operator-selected bot state, bot settings and accounts, and keep the `dpkeys` folder with them.

## Continuous integration

`.github/workflows/ci.yml` runs on pushes to `master`, pull requests, and manual dispatch. It uses .NET 10 on Ubuntu, restores, and builds `BotFarm.sln` in Release, with a 15-minute timeout. It then runs the unit tests (every test project except `BotFarm.IntegrationTests`, excluded by a name filter) and, as a separate step, the integration tests, which start MongoDB and SFTP servers in Docker on the runner. Before them, the job logs in to Docker Hub with the `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` secrets, so image pulls do not share the runner IP's anonymous rate limit; the login is skipped where the secrets are unavailable, such as pull requests from forks. Testcontainers' Ryuk clean-up container is turned off for this step because the runner is discarded anyway. Both test steps pass `--logger GitHubActions`, so the `GitHubActionsTestLogger` package referenced by every test project reports the test results in the job summary and marks failures on the run. Concurrent runs for the same ref are cancelled. See [Testing Strategy](../testing/strategy.md).
