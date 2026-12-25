# Monitoring

## Health endpoint

- `/health` runs every health check and returns the results as JSON. A signed-in admin can open it, and so can an uptime monitor that sends the health API key. Without either it answers `401`. The **Health checks** button on the dashboard's Application card shows the same checks, and they also run in the background every 5 minutes.
- `/healthz` is an anonymous liveness probe used by the Docker health check. It answers `Healthy` whenever the app is running, without running any checks or showing any details.

To let an uptime monitor (Uptime Kuma, Gatus and similar) read `/health` without signing in, set `HealthChecks:ApiKey` (env `HealthChecks__ApiKey`, or `HEALTH_API_KEY` in `.env` for docker-compose) to a random secret of at least 32 characters. The app refuses to start if the key is set but shorter. Leave it empty to turn key access off. You can generate a key with:

```bash
openssl rand -hex 32
```

The monitor sends the key in the `Authorization` header. Replace `<key>` with your key and `<host>` with the app's address:

```bash
curl -H "Authorization: Bearer <key>" https://<host>/health
```

- The response is `200` when every check is healthy or degraded, and `503` when any check is unhealthy, so a monitor can alert on the status code alone.
- A missing or wrong key gets `401`.
- The key only opens `/health`. It gives no access to the admin UI.
- Send the key over HTTPS only, and never put it in the URL.

The memory check reports unhealthy, and warns the admin in Telegram, once the app's memory use (its private memory on Windows, its working set on other systems) reaches the memory threshold. The dashboard's memory gauge fills up toward this value.

## Application settings

Choose the pencil on the Application card of the main dashboard to open the App settings dialog. Changes apply without a restart. A value that is not saved uses its default and is marked "Default"; the undo button next to a saved one sets it back and **Reset to default** resets both.

| Field                 | Default   | Allowed values                            |
|-----------------------|-----------|-------------------------------------------|
| Memory threshold (MB) | `400`     | A whole number from 1 to 1048576          |
| Restart every (hours) | `0` (off) | `0`, or a whole number from 1 to 720      |

With a restart interval set, the app stops that many hours after it starts, or after a save that changes the interval. It only stops the process, so run it under something that restarts it, such as Docker's `restart: unless-stopped` policy. The Application card shows the interval, or "Off".

## Log level

Choose the pencil on the Logs card of the main dashboard to open the Log settings dialog and set the minimum log level: Trace, Debug, Information, Warning, Error or Critical. A saved level applies at once to the console, the log files and the log export, and is highlighted on the card. A copy is kept in `settings/log-level.json` in the [data folder](../README.md#data-folder), so the level applies from the first log line after a restart, even while MongoDB is down. **Reset to default** removes the saved level and the copy.

Without a saved level, `Logging:LogLevel:Default` in the settings files applies (`appsettings.json`, overridden by `appsettings.Development.json` in development), and `Information` when it is not set. Category levels under `Logging:LogLevel` and `Logging:OpenTelemetry:LogLevel` apply only to the log export. `Microsoft.*` and `System.*` messages at Debug and below are never written to the console or log files.

## Metrics

The app exports each bot's metrics (updates handled, errors, handling time, command usage and memory use) over OpenTelemetry (OTLP). A Grafana dashboard shows their history, with markers where a bot's backup was created, uploaded to the SFTP server or restored (or creating or restoring it failed), where it was turned on or off or had its pending updates dropped, and where the app restarted, and the admin dashboards link to it once `Telemetry:DashboardUrl` is set. The app's logs go to the same endpoint (see [Logs](#logs)).

### Local development

`monitoring/docker-compose.yml` runs a local monitoring stack (an OpenTelemetry collector, metrics storage and Grafana in one container) with the BotFarm dashboard already loaded. `docker-compose.override.yml` includes it, so `docker compose up` and the IDE's Docker Compose run start it with the other development services.

When you run the app another way, such as `dotnet run`, start the stack on its own from the repository root:

```bash
docker compose -f monitoring/docker-compose.yml up -d
```

Then run the app in development as usual. `appsettings.Development.json` and `docker-compose.override.yml` already send metrics to the stack. Open the dashboard at `http://localhost:3000/d/botfarm/botfarm`; no sign-in is needed, because every port is bound to `127.0.0.1`. A bot shows up in the dashboard's bot selector within about a minute.

Stop a stack started on its own with:

```bash
docker compose -f monitoring/docker-compose.yml down
```

The metrics history is kept in the `botfarm-otel-lgtm-data` volume, which both ways of starting the stack share. Add `-v` to the `down` command to delete it too. Only one copy of the stack can run at a time, so stop the standalone one before running `docker compose up`.

The app does not need the stack. While the stack is down, the app keeps working and logs one warning that metrics export failed, then one line when export recovers.

To turn export off, clear `Telemetry:OtlpEndpoint` in your own settings, for example with user secrets:

```bash
dotnet user-secrets set "Telemetry:OtlpEndpoint" "" --project BotFarm
```

Setting the environment variable `Telemetry__OtlpEndpoint` to an empty value works too. With no endpoint set (and no `OTEL_EXPORTER_OTLP_ENDPOINT`), nothing is exported and no export warnings are logged. Clear `Telemetry:DashboardUrl` the same way to hide the Metrics links.

### Production (Grafana Cloud)

1. In your Grafana Cloud stack, open **Connections → OpenTelemetry (OTLP)**. Note the OTLP endpoint (it ends in `/otlp`) and the instance ID, and create a token there.
2. Build the export header value `Authorization=Basic <base64 of instanceID:token>`. Replace `<instance ID>` and `<token>` with your values to print the base64 part:

   ```bash
   printf '%s' '<instance ID>:<token>' | base64
   ```

   The header value is then `Authorization=Basic <output>`.
3. Set these variables in `.env` or your secrets manager. `docker-compose.yml` passes them to the app:
   - `OTLP_ENDPOINT`: the OTLP endpoint, e.g. `https://otlp-gateway-<region>.grafana.net/otlp` (becomes `Telemetry__OtlpEndpoint`).
   - `OTLP_HEADERS`: the header value from step 2, e.g. `Authorization=Basic <base64 value>` (becomes `Telemetry__OtlpHeaders`).
   - `GRAFANA_DASHBOARD_URL`: the dashboard address from step 5 (becomes `Telemetry__DashboardUrl`).
4. Start the app and wait a couple of minutes. In Grafana, open **Explore**, choose the stack's Prometheus datasource and query `botfarm_updates_total`; series labelled `bot` and `kind` should appear. If the metric names differ (for example the stack keeps dots in names), adjust the dashboard's queries before importing it.
5. Import `monitoring/grafana/dashboards/botfarm-dashboard.json` through **Dashboards → New → Import** and choose the stack's Prometheus datasource. Copy the imported dashboard's URL (it ends in `/d/botfarm/botfarm`) into `GRAFANA_DASHBOARD_URL` and restart the app, so the admin Metrics links open it.

With no endpoint set, export is off. That is the default: `OTLP_ENDPOINT` and `GRAFANA_DASHBOARD_URL` are empty, so no telemetry is sent and the admin dashboards show no Metrics links. Export depends only on the endpoint (`OTLP_ENDPOINT`, or `OTEL_EXPORTER_OTLP_ENDPOINT` when that is empty), and the links depend only on `GRAFANA_DASHBOARD_URL`.

The token in `OTLP_HEADERS` is a secret. Keep it in the environment or a secrets store, and never put it in `appsettings.json`, `docker-compose.yml` or any other tracked file.

Grafana Cloud's free plan keeps metrics for 14 days, so older history is not available there.

### Logs

When export is on, the app also sends its logs to the same endpoint, with the same headers. Console and file logs stay as they are, so `docker logs` and the `logs/` folder keep working while export is off or the endpoint is down.

Exported logs follow the [log level](#log-level). A `Default` set under `Logging:OpenTelemetry:LogLevel` takes precedence for the export. ASP.NET Core's per-request lines (health checks, page and asset requests) are left out of the export by `Logging:OpenTelemetry:LogLevel` in `appsettings.json`, because the metrics already count requests. Change that section to export more or less, for example:

```bash
dotnet user-secrets set "Logging:OpenTelemetry:LogLevel:Default" "Warning" --project BotFarm
```

To read them, open **Explore** in Grafana, choose the Loki datasource (in Grafana Cloud, the stack's logs datasource) and query `{service_name="BotFarm"}`. In Grafana Cloud, the token from step 1 must be allowed to write logs as well as metrics; the token the OTLP page creates is. The free plan keeps logs for 14 days.

When the app is told to stop, it logs `Application is stopping after …` with its uptime and memory use. A restart without that line before it means the process crashed or was killed.

Log lines can include Telegram user names and chat titles (for example when a chat's language is changed), but never message contents.

