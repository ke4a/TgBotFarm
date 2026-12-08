# TgBotFarm

A scalable multi-bot management platform for hosting and managing Telegram bots built with .NET 10, Blazor, and MongoDB.

## 🎯 Purpose

BotFarm is designed to host and manage multiple Telegram bots within a single application instance. It provides:

- **Centralized bot management** - Run multiple Telegram bots from one application
- **Web-based dashboard** - Real-time bot monitoring and control: turn bots on/off, view logs, check health
- **Automated backups** - Nightly local database backups, with manual create/download/restore/delete from the dashboard and optional copies on an SFTP server
- **Docker support** - Docker Compose configuration for easy local development
- **Localization** - Multi-language support with JSON-based translations
- **Webhook support** - Multiple webhook configuration options (production domain, Visual Studio Dev Tunnels, LocalTunnel, ngrok)
- **Notification system** - Telegram notifications for critical events
- **Security** - ASP.NET Core Identity login for the admin dashboard; webhook requests authenticated with a secret token

## 🏗️ Project Structure

The solution consists of the following projects:

### Core Projects

- **BotFarm** - Main ASP.NET Core web application with Blazor UI
  - Dashboard for application monitoring (logs, memory, uptime, application shutdown)
  - Bot lifecycle controls (turn a bot on/off, retry after an error)
  - Log viewer
  - Authentication and authorization
  - Health checks (page at `/dashboard/health`, run in the background every 5 minutes)

- **BotFarm.Core** - Shared core library containing:
  - `BotService` - Base class for implementing bot services
  - `UpdateService<TChatSettings>` - Base class that routes Telegram updates
  - `MongoDbDatabaseService` - Base class for MongoDB database operations
  - `MongoDbBackupService` - Database backup service
  - `BotControlCoordinator` - Applies and persists each bot's on/off state
  - `JsonLocalizationService` - Localization support
  - `TelegramNotificationService` - Telegram notification service
  - `MarkupService` - Base class for building reply markup
  - `UpdateControllerBase` - Base class for bot webhook update controllers
  - Shared models

- **BotFarm.Shared** - Shared Blazor components (per-bot dashboard widgets for stats, chats and backups) and layout

### Bot Projects

- **TestBot** - Example bot implementation demonstrating the framework. Serves as the reference for new bots. Features:
  - Change bot language on `/changelanguage` command
  - Remember last GIF sent by user
  - Show welcome message on `/start` command
  - Send last GIF on `/getlastgif` command
  - Clear saved data on `/clearchatdata` command
  - Bot dashboard page at `/testbot/dashboard`

New bots are scaffolded from the `dotnet new` template in `templates/BotFarm.Bot` by `scripts/new-bot.sh`
(or `scripts/new-bot.ps1`; see [Creating a New Bot](#-creating-a-new-bot)).

### Tests

The `tests/` folder contains NUnit + NSubstitute unit test projects for each project, plus `BotFarm.TestKit` with shared test helpers. Run them with:

```bash
dotnet test
```

`tests/BotFarm.IntegrationTests` runs against a real MongoDB server (`mongo:8.3.11`) that it starts once in Docker with Testcontainers, and tests the SFTP backup store against an SFTP server container (`atmoz/sftp:alpine`), so Docker must be running. It also starts the whole app in memory with a fake Telegram Bot API. Every bot the app references is enabled with a fake token and admin chat, and every database on the test server is dropped before the app starts.

- `Host/`, `Persistence/` and `Backups/` test the platform: health endpoints, admin setup and sign-in, chat settings storage, backup and restore. The webhook tests in `Host/` run once for every bot, so a new bot is covered without changes.
- `Bots/<BotName>/` holds each bot's own tests, such as its commands and database queries. The bot scripts create a starting fixture there.
- `Support/` has the helpers: `BotFarmAppFactory` starts the app and sends updates to a bot's webhook, `TelegramUpdates` builds updates, `FakeTelegramApi` records what the bots sent to Telegram and keeps each bot's profile texts and photo, and `BotDatabaseScope` runs a bot's database service on a database of its own.

The app runs in the `IntegrationTest` environment, so a bot that needs configuration values of its own can get them from `BotFarm/appsettings.IntegrationTest.json`.

Run only the integration tests with:

```bash
dotnet test tests/BotFarm.IntegrationTests
```

To run everything except the integration tests, filter them out:

```bash
dotnet test --filter "FullyQualifiedName!~BotFarm.IntegrationTests"
```

## 🚀 Getting Started

Requirements: .NET 10 SDK and Docker (or your own MongoDB instance).

1. Copy `.env.example` to `.env` and adjust it if needed.
2. Run `docker compose up`. This starts MongoDB, the tunnel container, the local monitoring stack (see [Metrics](#-metrics)) and the app in the `Development` environment; the dashboard is available at `http://localhost:9090`.
3. Sign in to the dashboard (see [Authentication](#-authentication)) and open a bot's page. Every bot starts "Not configured" and disabled.
4. In the bot's settings card, enter the token from @BotFather and the admin chat ID, and save. The app checks the token with Telegram before storing it. The settings card then shows that a token is set, and the Profile card shows the bot's ID and @username.
5. Turn the bot on with its switch. It starts receiving updates without a restart.

Logs and backups are mounted to the `./logs` and `./backups` folders.

For production, `docker-compose.yml` alone runs only the app container; provide `MONGODB_CONNECTION_STRING`, `WEBHOOK_URL` (a public HTTPS base URL) and optionally `SETUP_CODE` via `.env` or your secrets manager. Runtime data is kept in the `botfarm-data` named volume (see [Data folder](#data-folder)), so it survives recreating the container.

## ⚙️ Configuration

### appsettings.json

```json
{
  "ScheduledJobs": {
    "ShutdownEveryHours": 0,  // Optional periodic shutdown (0 = disabled)
    "BackupTime": "05:00",    // Daily backup time (24-hour HH:mm)
    "TimeZone": "UTC"         // IANA time zone for BackupTime, e.g. "Europe/Berlin"
  },
  "Backups": {
    "KeepOnServer": 7,        // Newest archives kept per bot on the server, 1-365 (see Scheduled backups)
    "KeepRemote": 30          // Newest copies kept per bot on the SFTP server, 1-365
  },
  "Sftp": {
    "Host": "",                         // Optional SFTP server for backup copies (see SFTP backup copies)
    "Port": 22,
    "UserName": "",
    "Password": "",                     // Set via environment or user secrets only; or use a private key
    "PrivateKey": "",                   // OpenSSH private key text; set via environment or user secrets only
    "PrivateKeyPath": "",               // Or the path of an OpenSSH private key file
    "PrivateKeyPassphrase": "",         // For an encrypted key; set via environment or user secrets only
    "HostKeyFingerprint": "",           // "SHA256:..." as printed by ssh-keygen -lf
    "RemoteFolder": "botfarm-backups"   // Relative to the SFTP user's home folder unless absolute
  },
  "ConnectionStrings": {
    "MongoDb": "***"  // MongoDB connection string
  },
  "WebHookUrl": "https://***", // Base URL for webhook registration
  "Setup": {
    "Code": ""                 // Optional fixed first-run admin setup code (see Authentication)
  },
  "HealthChecks": {
    "ApiKey": "",              // Optional key for uptime monitors to read /health (see Monitoring health)
    "Memory": {
      "ThresholdMb": 400       // Memory use (working set) in MB at which the admin is warned (see Monitoring health)
    }
  },
  "Telemetry": {
    "OtlpEndpoint": "",        // Optional OTLP/HTTP base URL metrics and logs are exported to; export is off when empty (see Metrics)
    "OtlpHeaders": "",         // Optional export headers holding the Grafana Cloud token; set via environment only
    "DashboardUrl": ""         // Optional Grafana dashboard address the admin Metrics links open; no links when empty
  }
}
```

#### Bot settings

Each bot's token, admin chat, webhook secret and emoji are stored in the `BotSettings` collection of the `BotFarmControl` MongoDB database and edited in the bot's settings card on the dashboard. The card shows what is stored: whether a token is set, the admin chat, the emoji, the kind of webhook secret and the last change. The bot's Telegram ID and @username are on the Profile card (see [Bot profile](#bot-profile)). The token and webhook secret are encrypted with the app's data protection keys (see [Data folder](#data-folder)) and are never shown, logged or included in backups. Changes take effect without a restart: a new admin chat or emoji on its next use, and a new token or webhook secret by re-applying the bot when it is on, or the next time it is turned on. Each bot's on/off state is stored in the same database and changed with the bot's switch. A bot without a usable token and admin chat is shown as "Not configured", cannot be turned on, and answers its webhook with HTTP 503.

The settings card accepts:

- `Token` - Telegram bot token from @BotFather (`<digits>:<secret>`). The app verifies it with Telegram before storing it, and rejects a token whose bot is already used by another bot in the farm. Saving a token for a different Telegram bot asks for confirmation first.
- `AdminChatId` - non-zero Telegram chat ID for admin notifications.
- `WebhookSecret` - optional webhook secret (`A-Z a-z 0-9 _ -`, 1-256 characters). Without one, a secret derived from the token is used.
- `Emoji` - optional single emoji shown next to the bot's name, chosen with the emoji picker.

Bot settings are never read from configuration, so a `Bots` section left from an earlier version has no effect. After upgrading from such a version, every bot is "Not configured" until you enter its token and admin chat on its settings card; a bot without a stored on/off state starts off, so turn it on afterwards.

#### Bot profile

The Profile card on each bot's page shows the bot's Telegram profile: its ID and @username, its photo, and its name, short description and description. The ID and @username are read-only. The card reads the profile from Telegram every time it loads, and its **Refresh** button reads it again. The app stores no copy of the profile, so a change made in @BotFather appears the next time the card loads, and the profile is not part of the bot's backups. Only the last photo read for each bot is kept in memory until the app stops, so the card shows it at once while it asks Telegram for the current one. The profile can be read and changed whether the bot is on or off, and changing it affects neither the bot's on/off state nor its webhook. For a "Not configured" bot the card says the profile is unavailable.

**Edit profile** opens the editor, which changes:

- **Name** - shown in the chat list and at the top of the chat. Up to 64 characters.
- **Short description** - shown on the bot's profile page and in shared links. Up to 120 characters.
- **Description** - shown in an empty chat, before the user starts the bot. Up to 512 characters.
- **Profile photo** - a JPEG or PNG image of up to 10 MB, sent to Telegram as it is. **Remove photo** asks for confirmation, because the dashboard cannot bring a removed photo back; upload the image again to restore it.
- **Behaviour settings** - three checkboxes, shown as Telegram reports them when the editor opens:
  - **Can be added to groups** - whether users can add the bot to groups.
  - **Group privacy mode** - when on, the bot sees only commands, replies to it and mentions in groups; when off, it sees every message. For a group the bot is already in, a change applies after the bot is removed from the group and added again.
  - **Inline mode** - whether users can call the bot from any chat by typing its username.

The three texts are set per language; the photo and the behaviour settings are the same for every language, so switching the language in the editor keeps the checkboxes as they are. The language menu on the card and in the editor lists the **Default** entry, followed by every language the bot has a `Languages/<BotName>/<locale>.json` file for, under its two-letter code. Telegram shows the default texts to users whose language has no text of its own. A language's text that is empty or equal to the default text is marked "Uses the default text" and shows the default text. Clearing a language's text and saving makes that language use the default text. The default name cannot be empty. Spaces at the start and end of a text are removed before it is saved.

**Save** sends the texts that were changed and then the behaviour settings that were changed; settings that were not changed are not sent, so Telegram keeps them as they are. After a save, the editor reports each text, and the behaviour settings as one item, as saved or not saved, with the reason when Telegram refused it, for example because the name was changed too often, and the card shows the values Telegram has. The card itself does not show the behaviour settings. After a change made here, @BotFather can keep showing the earlier values of the behaviour settings until a setting is changed in @BotFather itself; the editor shows what Telegram reports.

These parts of a bot are changed in @BotFather only:

- the username;
- revoking the token (enter the new token on the settings card afterwards);
- the picture shown above the description;
- the menu button;
- the default administrator rights for groups and channels;
- the other behaviour settings, such as business connection, topics in private chats, and the inline placeholder, location and feedback;
- an animated profile photo.

The command menu is generated from the bot's commands and language files each time the bot is enabled (see [Command menu](#command-menu)), so it is not edited on the card or in @BotFather.

#### Rolling back

Versions before admin-managed settings read bot settings only from configuration. Keep each bot's `Bots:<BotName>:BotConfig` values (`Token`, `AdminChatId` and any `WebhookSecret`) in configuration until the upgrade is confirmed, so a rollback finds them. The `BotSettings` collection can stay in the database; older versions ignore it.

`ShutdownEveryHours` stops the process that many hours after startup; it does not restart it. Use it together with something that restarts the app, such as Docker's `restart: unless-stopped` policy.

### Scheduled backups

Every bot's database is backed up once a day at `ScheduledJobs:BackupTime` (default `05:00`) in the `ScheduledJobs:TimeZone` time zone (default `UTC`) to `backups/<BotName>/` in the [data folder](#data-folder) as a zip archive. The app refuses to start if either setting is invalid. Bots are backed up one after another; if one bot's backup fails, the admin is alerted and the remaining bots are still backed up. A backup still running when the app stops is cancelled and its partial archive removed. On days when clocks change, a backup time skipped by the jump forward runs right after it, and a time that occurs twice runs only once. Each bot's MongoDB database is named after the bot in lowercase (e.g. `testbot`). While backup copies are set up, each new archive is also copied to the SFTP server (see [SFTP backup copies](#sftp-backup-copies)).

The `Backups` section sets how many archives are kept per bot, newest first by the date in the archive name:

- `KeepOnServer` (default `7`) - archives kept on the server. Older ones are deleted after each new backup.
- `KeepRemote` (default `30`) - copies kept on the SFTP server, when backup copies are set up (see [SFTP backup copies](#sftp-backup-copies)). Older ones are deleted after each new copy.

Each value is a whole number from 1 to 365. A missing or empty value uses the default. Any other invalid value also uses the default, and the app logs a warning at startup naming the setting, the value found, the allowed range and the default; it does not stop the app. Set them with env `Backups__KeepOnServer` and `Backups__KeepRemote`, or `BACKUPS_KEEP_ON_SERVER` and `BACKUPS_KEEP_REMOTE` in `.env` for docker-compose. The values are read once at startup, so a change takes effect after a restart. A lower server limit uses less disk, and a higher one grows disk use by about one compressed copy of the bot's data per archive; archives removed from the server can still be restored from their SFTP copies.

### Data folder

Backups, log files, temporary files and the keys that protect dashboard sign-in cookies and stored bot secrets are stored in one data folder, set by the `DataPath` setting (environment variable `DataPath`):

| Subfolder  | Contents                                    |
|------------|---------------------------------------------|
| `backups/` | Backup archives, one subfolder per bot      |
| `logs/`    | NLog files, also listed on the dashboard    |
| `tmp/`     | Temporary files used by backups and bots    |
| `dpkeys/`  | ASP.NET Core data protection key ring       |

When `DataPath` is empty, the app folder (where `BotFarm.dll` is) is used. A relative `DataPath` is resolved against the app folder, not the current working directory.

The Docker image sets `DataPath=/app/data`, and `docker-compose.yml` mounts the `botfarm-data` named volume there, so backups, logs, sign-in sessions and the key ring are kept when the container is recreated. The volume lives on the same host as the app, so it is not an off-site copy. To keep copies off the server, set up an SFTP server (see [SFTP backup copies](#sftp-backup-copies)).

The key ring in `dpkeys/` is the only way to decrypt the bot tokens and webhook secrets stored in MongoDB, so keep it together with the database. If the key ring is lost or replaced, the app still starts, but every bot with an encrypted value shows "Not configured", its settings card says "Token must be re-entered", and an error log names the setting. Enter the token (and any custom webhook secret) again in the settings card; the bot then returns to its saved on/off state.

#### Upgrading an existing container

Containers created before the data volume was added keep their data in `/app/backups`, `/app/logs` and `/app/dpkeys` inside the container, which is deleted when the container is recreated. Copy the backups out **before** deploying the new version:

```bash
docker cp app:/app/backups ./backups-old
```

Then deploy, and copy them into the volume's `backups` folder:

```bash
docker compose up -d --build
docker cp ./backups-old/. app:/app/data/backups/
docker exec -u root app chown -R farmer:farmer /app/data/backups
```

`docker cp` creates the copied files as `root`, so the `chown` lets the app clean up and add archives in those folders. Dashboard users have to sign in once more after the upgrade.

### SFTP backup copies

The app can copy every new backup to an SFTP server, so a bot can be restored even when the server and its data volume are lost. Copies are optional: without the SFTP settings, the main dashboard's Backup copies card says the server is not set up for backup copies, names the first missing setting, and backups stay on the server only.

> [!WARNING]
> Keep the SFTP settings, including the password or private key and the host key fingerprint, somewhere off the main server, for example in a password manager. If the server is lost together with its settings, the copies cannot be restored from the dashboard of a new installation.

#### The SFTP server

Any SSH server works, for example a VPS, a NAS or a hosted storage box, as long as it has an account that can create folders and write files in the remote folder. The app connects over SFTP only; plain FTP and FTPS are not supported. One server and remote folder hold the copies of every bot.

#### Host key fingerprint

The app connects only to a server whose host key matches the configured fingerprint, and sends nothing to any other server. It never trusts a key on first use, so a first connection to the wrong host, or a host impersonating it, cannot collect the backups. Read the fingerprint once, from a computer you trust, replacing `<port>` with the server's SSH port and `<host>` with its address. Save the server's host keys to a file:

```bash
ssh-keyscan -p <port> <host> > host_key
```

Then print their fingerprints:

```bash
ssh-keygen -lf host_key
```

Each line shows a `SHA256:...` fingerprint and the key type. Set `HostKeyFingerprint` to the fingerprint of the key the server presents to the app: the `ED25519` one, or `ECDSA` when there is no `ED25519` key, or `RSA` when there is neither. Check it against the fingerprint the server's provider or administrator shows, if available. When the server's host key changes, the copies fail with a host key error until the fingerprint is updated.

#### Configuration

| Setting                     | Environment variable          | `.env` (docker-compose)        | Default           |
|-----------------------------|-------------------------------|--------------------------------|-------------------|
| `Sftp:Host`                 | `Sftp__Host`                  | `SFTP_HOST`                    | required          |
| `Sftp:Port`                 | `Sftp__Port`                  | `SFTP_PORT`                    | `22`              |
| `Sftp:UserName`             | `Sftp__UserName`              | `SFTP_USER_NAME`               | required          |
| `Sftp:Password`             | `Sftp__Password`              | `SFTP_PASSWORD`                | -                 |
| `Sftp:PrivateKey`           | `Sftp__PrivateKey`            | `SFTP_PRIVATE_KEY`             | -                 |
| `Sftp:PrivateKeyPath`       | `Sftp__PrivateKeyPath`        | `SFTP_PRIVATE_KEY_PATH`        | -                 |
| `Sftp:PrivateKeyPassphrase` | `Sftp__PrivateKeyPassphrase`  | `SFTP_PRIVATE_KEY_PASSPHRASE`  | -                 |
| `Sftp:HostKeyFingerprint`   | `Sftp__HostKeyFingerprint`    | `SFTP_HOST_KEY_FINGERPRINT`    | required          |
| `Sftp:RemoteFolder`         | `Sftp__RemoteFolder`          | `SFTP_REMOTE_FOLDER`           | `botfarm-backups` |

Backup copies are set up when the host, the user name, a password or a private key, and the host key fingerprint are all set.

- **Sign-in:** set one of `Password`, `PrivateKey` or `PrivateKeyPath`. `PrivateKey` holds the text of an OpenSSH private key, from `-----BEGIN OPENSSH PRIVATE KEY-----` to the `END` line with its line breaks, for hosts where the settings come from a secrets store and no file can be kept next to the app. `PrivateKeyPath` is the path of a key file instead. When several are set, `PrivateKey` is used first, then `PrivateKeyPath`, then the password. `PrivateKeyPassphrase` is needed only for an encrypted key.
- **Secrets:** the password, the private key and its passphrase are secrets. Keep them in the environment, user secrets, a secrets store or a mounted file, and never in `appsettings.json`, `docker-compose.yml` or any other tracked file. The app never shows them on the dashboard or writes them to logs, telemetry, health output, alerts or bot backups.
- **Remote folder:** `RemoteFolder` is relative to the SFTP user's home folder unless it starts with `/`. Each bot's copies are kept in a subfolder named after the bot, under the same names as the archives on the server, each with a `.md5` file holding its checksum. Other files in these folders are ignored and never deleted.

For local development, store the settings as user secrets of the host, one command per setting, replacing the placeholders with your values. For example, the host:

```bash
dotnet user-secrets set "Sftp:Host" "<host>" --project BotFarm
```

Set `Sftp:Port`, `Sftp:UserName`, `Sftp:Password`, `Sftp:PrivateKey` or `Sftp:PrivateKeyPath`, `Sftp:HostKeyFingerprint` and, if needed, `Sftp:RemoteFolder` the same way.

With docker-compose, set the `.env` names from the table. To sign in with a private key, either set `SFTP_PRIVATE_KEY` to the key's text in double quotes, with each line break written as `\n`, or mount the key file read-only into the app container, as the commented example under `volumes` in `docker-compose.yml` shows, and set `SFTP_PRIVATE_KEY_PATH` to its path inside the container, e.g. `/app/sftp/id_ed25519`. The file must be readable by the container's `farmer` user.

The settings are read at startup, so a change takes effect after a restart. When the settings point to another server or folder, copies are made there and only its copies are listed; files on the previous server are left there.

How many copies are kept is set by `Backups:KeepRemote` (see [Scheduled backups](#scheduled-backups)).

#### Checking the connection

On the main dashboard, the Backup copies card shows whether copies are set up, the SFTP server as `user@host:port/folder`, the last successful copy, the last failed copy with its bot, archive and reason, and how many backups are kept on the server and on the SFTP server.

Choose **Check connection** to test the settings without waiting for a backup. The app signs in, creates the remote folder if it is missing, writes and deletes a small test file, and reports success or the reason it failed.

#### Copies on the backup cards

Each backup created while copies are set up, nightly or with **Create backup**, is copied right after it is created and checked against the archive's size. Copies run one at a time, in the background, so creating a backup does not wait for them. A copy appears under its final name only once it is complete, so an interrupted upload never counts as a copy. After each copy, a bot's oldest copies beyond `Backups:KeepRemote` are deleted from the SFTP server.

The **Stored in** column of each bot's backup card shows:

| Value                   | Meaning                                                                                                               |
|-------------------------|-----------------------------------------------------------------------------------------------------------------------|
| `Server · SFTP`         | The archive is on the server, and the SFTP server has a copy with the same size and checksum.                         |
| `Server`                | The archive is on the server only.                                                                                    |
| `Copying…`              | The archive is waiting to be copied or is being copied.                                                               |
| `Copy failed: <reason>` | The last copy failed for the reason shown.                                                                            |
| `SFTP only`             | The copy is on the SFTP server only, for example after server retention removed the archive.                          |

While copies are set up, **Copy now** is offered on `Server` and `Copy failed` rows. Only the backup just created is copied automatically, so an archive created while copies were not set up, whose copy failed, or whose copy was deleted is copied only with **Copy now**. It is not offered for a backup older than the bot's oldest copy when the bot already has `Backups:KeepRemote` copies, because retention would delete the copy at once.

**Download** and **Restore** also work on `SFTP only` rows. The copy is first downloaded to the server, which needs free disk space of the copy's size plus 10%, and checked against its size and checksum; a copy that does not match is removed and reported as damaged. The restore confirmation says the backup comes from the SFTP server. After either action, the archive stays on the server as a server backup, subject to `Backups:KeepOnServer`.

While copies are not set up, the backup cards list only the backups on the server. When the SFTP server cannot be read, a note above the table says its status is unavailable and only the server's backups are shown.

#### Deleting backups

For a backup stored in both places, the delete dialog has two options, **From the server** and **From the SFTP server**, both ticked. Untick one to keep the backup there; with both unticked, the dialog cannot be confirmed. For a backup stored in one place, the dialog asks to confirm the delete from that place. Each place is deleted on its own, so an SFTP outage does not stop the delete from the server; the card reports any copy that remains. A backup deleted only from the SFTP server stays on the server and is not copied again unless you choose **Copy now**.

#### Alerts

The bot's admin chat is alerted when a copy fails, with the archive and the reason. When the SFTP server rejects the sign-in or presents a host key that does not match the fingerprint, every copy fails the same way, so each bot is alerted only once, telling you to fix the SFTP settings and restart the app, until a copy for that bot succeeds again. Backups whose copy failed meanwhile keep showing `Copy failed` until you choose **Copy now** on their rows.

#### Recovering on a new server

To restore bots on a new installation from their SFTP copies:

1. Set the same `Sftp` settings as on the old server (see the warning above).
2. Start the app, create the admin account (see [Authentication](#-authentication)) and sign in.
3. Open the bot's page. Its copies are listed as `SFTP only`.
4. Choose **Restore** on the newest backup and confirm.
5. A backup holds the bot's own database only, not its settings, so enter the bot's token and admin chat in its settings card and turn it on (see [Bot settings](#bot-settings)).

`Backups:KeepRemote` sets how far back a lost server can be restored: the default of 30 keeps a month of daily backups.

#### Monitoring copies

Each verified copy is counted as a `backup_uploaded` bot event, and the Grafana dashboard marks it with a "Backup uploaded" annotation (see [Metrics](#-metrics)). Failed copies record no event; each is logged as a warning naming the bot, the archive and the reason.

### WebHook URL Options

The `WebHookUrl` setting supports multiple values:

- **Production URL** (e.g., `https://yourdomain.com`) - For production deployments
- **`devtunnel`** - Uses Visual Studio Dev Tunnels (reads from `VS_TUNNEL_URL` environment variable)
- **`localtunnel`** - For Docker Compose with the `tunnel` service running LocalTunnel (reads the static `LOCALTUNNEL_URL` environment variable)
- **`ngrok`** - For Docker Compose with the `tunnel` service running ngrok (queries ngrok's local inspection API at `http://ngrok:4040/api/tunnels` to discover the public URL dynamically)

The `devtunnel`, `localtunnel` and `ngrok` options are only available in the `Development` environment. In any other environment, `WebHookUrl` must be a real URL.

#### Local development tunnel container

The `tunnel` docker-compose service ([`BotFarm/Dockerfile-tunnel`](BotFarm/Dockerfile-tunnel)) bundles both LocalTunnel and ngrok in a single image, switching between them at startup based on the `TUNNEL_PROVIDER` environment variable ([`BotFarm/docker-entrypoint-tunnel.sh`](BotFarm/docker-entrypoint-tunnel.sh)).

The `WEBHOOK_MODE` value in `.env` (default `localtunnel`) sets both the tunnel container's provider and the app's `WebHookUrl`, so they always match.

To use ngrok instead of the default LocalTunnel:

1. Create a free account at [ngrok.com](https://ngrok.com) and copy your authtoken.
2. Set the following in your `.env` file (copy from `.env.example`):
   ```
   NGROK_AUTHTOKEN=your_authtoken_here
   WEBHOOK_MODE=ngrok
   ```

3. Run `docker compose up`.

## 🔐 Authentication

The dashboard is protected with ASP.NET Core Identity.

- On first run, no admin account exists yet, so any request is redirected to `/Account/Setup`, where you create the initial admin username/password.
- Creating that account requires a one-time **setup code**. By default a random code is generated at each startup and logged as a warning (`No admin account exists. Open /Account/Setup and enter setup code: ...`); restarting invalidates the previous code. Alternatively set `Setup:Code` (env `Setup__Code`, or `SETUP_CODE` in `.env` for docker-compose) to a secret of at least 16 characters - its value is never logged. The code stops working once the admin account has been created.
- Afterwards, all requests are redirected to `/Account/Login` until signed in via a secure cookie.
- In the `Development` environment, authentication is bypassed automatically (see `DevelopmentAuthenticationHandler`).
- `/health` runs every health check and returns the results as JSON. A signed-in admin can open it, and so can an uptime monitor that sends the health API key (see [Monitoring health](#monitoring-health)). Without either it answers `401`.
- `/healthz` is an anonymous liveness probe used by the Docker health check. It answers `Healthy` whenever the app is running, without running any checks or showing any details.

### Monitoring health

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

The memory check reports unhealthy, and warns the admin in Telegram, once the app's memory use (its working set) reaches `HealthChecks:Memory:ThresholdMb` megabytes. The default is `400`. Set it with env `HealthChecks__Memory__ThresholdMb`, or `MEMORY_THRESHOLD_MB` in `.env` for docker-compose. The app refuses to start if the value is not a positive whole number. The dashboard's memory gauge fills up toward this value.

## 📈 Metrics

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

Exported logs follow the `Logging` settings: Information and above in production, and Debug in development. ASP.NET Core's per-request lines (health checks, page and asset requests) are left out of the export by `Logging:OpenTelemetry:LogLevel` in `appsettings.json`, because the metrics already count requests. Change that section to export more or less, for example:

```bash
dotnet user-secrets set "Logging:OpenTelemetry:LogLevel:Default" "Warning" --project BotFarm
```

To read them, open **Explore** in Grafana, choose the Loki datasource (in Grafana Cloud, the stack's logs datasource) and query `{service_name="BotFarm"}`. In Grafana Cloud, the token from step 1 must be allowed to write logs as well as metrics; the token the OTLP page creates is. The free plan keeps logs for 14 days.

Log lines can include Telegram user names and chat titles (for example when a chat's language is changed), but never message contents.

## 🤖 Creating a New Bot

### Quick start

Scaffold a bot with one of the scripts.

Bash (macOS, Linux, Git Bash or WSL; requires `dotnet`):

```bash
./scripts/new-bot.sh WeatherBot
```

PowerShell 7+ (any OS; requires `dotnet`):

```powershell
./scripts/new-bot.ps1 WeatherBot
```

The only parameter, `<BotName>` (required), is the PascalCase C# identifier of the bot, e.g. `WeatherBot`.

Both scripts use the `dotnet new` template in [templates/BotFarm.Bot](templates/BotFarm.Bot) to:

- create the `WeatherBot` project (module, services, update controller, dashboard page at `/weatherbot/dashboard`
  and `en-US`/`ru-RU`/`uk-UA` translations), the `tests/WeatherBot.UnitTests` project and the bot's integration
  tests in `tests/BotFarm.IntegrationTests/Bots/WeatherBot`;
- add both projects to `BotFarm.sln` and reference the bot from `BotFarm.csproj`;
- build the solution.

Then start the app, open the bot's settings card on the dashboard, enter its token, admin chat and emoji, save, and
turn the bot on with its switch (see [Bot settings](#bot-settings)). Then add command and callback handlers.
[TestBot](TestBot) shows complete examples of each piece. The bot's name, descriptions and photo are set on its
Profile card (see [Bot profile](#bot-profile)).

### Manual setup

A bot is a Razor class library project (`Microsoft.NET.Sdk.Razor`) referencing `BotFarm.Core` and `BotFarm.Shared`.
Adding a bot needs no changes to the host's code: implement and declare `IBotModule` in the bot project (step 6),
add a `ProjectReference` to `BotFarm.csproj` (step 7) and enter the bot's settings on the dashboard (step 10).

#### 1. Create Bot Service

```csharp
public class TestBotService : BotService
{
    public TestBotService(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        ITelegramBotClientFactory clientFactory,
        ILogger<TestBotService> logger,
        IOptionsMonitor<BotConfig> botConfigs,
        IWebhookSecretProvider webhookSecretProvider,
        IAppDataPaths dataPaths)
        : base(identity, clientFactory, logger, botConfigs, webhookSecretProvider, dataPaths)
    {
    }

    public override async Task Initialize(CancellationToken cancellationToken = default)
    {
        // Bot-specific initialization
        await base.Initialize(cancellationToken);
    }
}
```

`ITelegramBotClientFactory` and `IAppDataPaths` are registered by `AddCoreServices` and resolved automatically by DI.

`BotIdentity` carries the bot's name into the base class, so `Name` and the log prefix are derived
from it automatically. The host registers each bot's `BotIdentity` from its module's `Name` (step 6),
keyed by the bot name: bot classes take it from DI with `[FromKeyedServices(Constants.Name)] BotIdentity identity`.

#### 2. Create update handler service

Derive from `UpdateService<TChatSettings>`, passing your bot's chat settings type. The base class
already routes bot commands (in private chats, or addressed as `/command@your_bot_username` in groups),
callback queries, and the bot being added to a chat. All other updates are passed to `OnUpdate`,
where you implement your bot's own behavior:

```csharp
public class TestBotUpdateService : UpdateService<TestBotChatSettings>
{
    public TestBotUpdateService(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        [FromKeyedServices(Constants.Name)] IBotService botService,
        IBotControlService botControlService,
        ILogger<TestBotUpdateService> logger,
        IDatabaseService databaseService,
        ILocalizationService localizationService,
        IMarkupService markupService,
        [FromKeyedServices(Constants.Name)] IEnumerable<ICommandHandler> commandHandlers,
        [FromKeyedServices(Constants.Name)] IEnumerable<ICallbackHandler> callbackHandlers
        /* Inject other required services */)
        : base(identity, botService, botControlService, logger, databaseService,
            localizationService, markupService, commandHandlers, callbackHandlers)
    {
    }

    protected override async Task OnUpdate(Update update)
    {
        // Handle bot-specific update types, e.g. GIF messages:
        if (update.Message?.Type == MessageType.Animation)
        {
            /* ... */
        }
    }
}
```

If a bot needs different routing, it can override `ProcessUpdate` entirely and reuse the protected
helpers (`HandleCommand`, `HandleCallback`, `TryParseCallbackData`, `Welcome`, `ChangeLanguage`,
`SetLanguage`).

Implement bot-specific commands/callbacks as separate classes. Each command handler implements `ICommandHandler`
(`string Command { get; }`, `Task Handle(Message message, string language)`);
each callback handler implements `ICallbackHandler`
(`string CallbackKey { get; }`, `Task Handle(string callbackId, Message message, User user, string parameter, string language)`).
Register them as keyed services under your bot's name, and the base class will dispatch to the
matching handler:

```csharp
public class GetLastGifCommandHandler : ICommandHandler
{
    public string Command => Constants.Commands.GetLastGif;

    public GetLastGifCommandHandler(/* only the dependencies this command needs */) { }

    public async Task Handle(Message message, string language) { /* ... */ }
}
```

```csharp
services.AddKeyedScoped<ICommandHandler, GetLastGifCommandHandler>(Constants.Name);
```

The two shared framework commands (`/start`, `/changelanguage`) and the
`language-set` callback remain built-in via the protected `Welcome`/`ChangeLanguage`/
`SetLanguage` helpers on `UpdateService<TChatSettings>` — no handler class needed for those.

##### Command menu

Each time a bot is enabled, BotFarm registers its Telegram command menu (the "/" button and command suggestions)
with `setMyCommands`. A command handler takes part by setting two optional members:

- `DescriptionKey` - the key of the command's description in the bot's `Languages/<BotName>/<locale>.json` files.
  Commands without a key, or whose key has no text, stay out of the menu.
- `Visibility` - who sees the command: `CommandVisibility.Everyone` (the default), `GroupAdmins` (group
  administrators and private chats) or `PrivateChats`. This only affects the menu; the handler still checks
  permissions itself.

```csharp
public string DescriptionKey => "ClearChatDataCommandDescription";

public CommandVisibility Visibility => CommandVisibility.GroupAdmins;
```

The shared commands read their descriptions from the `StartCommandDescription` (private chats only) and
`ChangeLanguageCommandDescription` (everyone) keys. The menu is registered for each language file, under the
language's two-letter code, and once without a language code using the `en-US` texts. Command names must be 1-32
lowercase letters, digits or underscores, descriptions at most 256 characters, and each menu at most 100 commands;
`BotCommandMenu.Build` throws when a bot breaks these limits, so a unit test that builds the bot's menus catches it.
If registration fails at runtime, the bot keeps running and an error alert is sent to its admin chat.

#### 3. Create update controller

The route must be "api/bot_name/[controller]". Derive from `UpdateControllerBase`, which checks the
webhook secret, waits until the bot is ready, skips updates Telegram has already delivered, and logs and
alerts admins (at most once a minute per bot) when processing an update fails. After a temporary failure
(for example, MongoDB or Telegram unreachable) it answers 503 so Telegram delivers the update again, and
drops the update after 5 such attempts; other failures are acknowledged so later updates are not blocked.

```csharp
[ApiController]
[Route("api/TestBot/[controller]")]
public class UpdateController : UpdateControllerBase
{
    public UpdateController(
        [FromKeyedServices(Constants.Name)] IUpdateService updateService,
        IWebhookSecretProvider webhookSecretProvider,
        IUpdateDeliveryGuard deliveryGuard,
        INotificationService notificationService,
        ILogger<UpdateController> logger)
        : base(updateService, webhookSecretProvider, deliveryGuard, notificationService, logger)
    {
    }
}
```

#### 4. Register Bot Services

Create an extension method to register your bot services (see
[TestBot/Extensions/ServiceCollectionExtensions.cs](TestBot/Extensions/ServiceCollectionExtensions.cs) for the full version).
Register the shared bot services (`IBotService`, `IUpdateService`, `IDatabaseService`, `IMongoDbDatabaseService`, handlers)
keyed by the bot's name only. The host finds every bot through its module (step 6) and resolves these keyed services
by bot name for the control coordinator, dashboards, notifications and backups. The host also registers the bot's
`BotIdentity` and its `BotConfig` (the bot's stored settings, served as `IOptionsMonitor<BotConfig>`), so the bot
does not register them.

```csharp
public static IServiceCollection AddTestBotServices(this IServiceCollection services)
{
    // Bot, update handling, commands and callbacks
    services.AddKeyedSingleton<IBotService, TestBotService>(Constants.Name)
            .AddKeyedScoped<IUpdateService, TestBotUpdateService>(Constants.Name)
            .AddKeyedScoped<ICommandHandler, GetLastGifCommandHandler>(Constants.Name)
            .AddKeyedScoped<ICallbackHandler, ClearChatDataCallbackHandler>(Constants.Name)
            .AddScoped<ITestBotMarkupService, TestBotMarkupService>();

    // Database service, exposed as the keyed IDatabaseService and IMongoDbDatabaseService used by backups and dashboards
    services.AddSingleton<TestBotDatabaseService>()
            .AddKeyedSingleton<IDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<TestBotDatabaseService>())
            .AddKeyedSingleton<IMongoDbDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<TestBotDatabaseService>())
            .AddSingleton<ITestBotDatabaseService>(s => s.GetRequiredService<TestBotDatabaseService>());

    return services;
}
```

#### 5. Store bot data

Keep each kind of bot data in one collection, with the chat (and user) it belongs to as the document `_id`,
the way TestBot stores `GifData`. Creating a collection per chat is not recommended.

```csharp
public class GifData
{
    [BsonId]
    public GifDataKey Id { get; set; } = new();
    public string FileId { get; set; } = string.Empty;
}

public class GifDataKey
{
    [BsonElement(Order = 1)]
    public long ChatId { get; set; }

    [BsonElement(Order = 2)]
    public long UserId { get; set; }
}
```

Uniqueness lives in `_id` rather than in a unique index: backups store documents only, and a restore recreates
the collections without secondary indexes, but `_id` is always unique.

To read or delete everything for one chat, query an `_id` range with `ChatId` fixed and `UserId` from `MinKey`
to `MaxKey` (see `ChatRangeFilter` in [TestBot/Services/TestBotDatabaseService.cs](TestBot/Services/TestBotDatabaseService.cs)).
This only works if the key class serializes `ChatId` first.

```csharp
new BsonDocument("_id", new BsonDocument
{
    { "$gte", new BsonDocument { { "ChatId", chatId }, { "UserId", BsonMinKey.Value } } },
    { "$lte", new BsonDocument { { "ChatId", chatId }, { "UserId", BsonMaxKey.Value } } }
});
```

When a group becomes a supergroup, Core moves the chat's `ChatSettings` to the new chat ID automatically.
If your bot stores other per-chat data, override `MigrateBotChatData(long fromChatId, long toChatId)` in your
`MongoDbDatabaseService` subclass (see TestBot's override in
[TestBot/Services/TestBotDatabaseService.cs](TestBot/Services/TestBotDatabaseService.cs)). The override must:

1. touch only the bot's own database;
2. keep the data already stored under the new chat ID when both chats have a record;
3. be safe to run more than once.

The dashboard can delete a chat from the bot, one at a time or for every chat the bot can no longer reach
(the bot was kicked or blocked, or the chat no longer exists). Core deletes the chat's `ChatSettings`.
If your bot stores other per-chat data, also override `DeleteBotChatData(long chatId)` to delete it
(TestBot's override clears the chat's GIF records). The override must touch only the bot's own database and
be safe to run more than once. It runs before the settings are deleted, so if it fails the chat stays listed
and the deletion can be retried.

For one-time side effects, such as a message to the upgraded chat, override `OnChatMigrated` in your
`UpdateService` subclass. It runs once per upgrade, after the data has moved. The old group no longer accepts
messages, so send to the new chat ID it receives.

#### 6. Implement the bot module

Add a class implementing `IBotModule` and declare it with an assembly attribute
(see [TestBot/TestBotModule.cs](TestBot/TestBotModule.cs)). At startup the host creates the declared module,
registers its services and health checks, and makes the Razor pages in its assembly routable. The class needs
a public parameterless constructor, and its `Name` must be unique: it is the key of the bot's stored settings, its
routes and its keyed services.

```csharp
[assembly: BotModule(typeof(TestBotModule))]

public sealed class TestBotModule : IBotModule
{
    public string Name => Constants.Name;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddTestBotServices();
    }
}
```

For every bot, the host adds a `{Name}Stats` health check that reports the chat count of the bot's keyed
`IDatabaseService`. Override `AddHealthChecks` only to add health checks of the bot's own.

Pages are taken from the module's own assembly; override `ComponentsAssembly` if they live elsewhere.

#### 7. Reference the bot from the host

Add the bot project to [`BotFarm.csproj`](BotFarm/BotFarm.csproj):

```xml
<ProjectReference Include="..\TestBot\TestBot.csproj" />
```

The host finds the bot through this reference: because the bot project contains an MVC controller (its update
controller), the build lists it among the host's application parts, and the host loads its `BotModule` from there.
The Docker build copies every project file automatically, so the Dockerfile needs no changes.

#### 8. Add a dashboard page

The navigation menu links each bot to `/<BotName>/dashboard`. Add a Razor page with that route to your bot
project (see [TestBot/Pages/TestBotDashboard.razor](TestBot/Pages/TestBotDashboard.razor)) and render the
`BotDashboard` component from `BotFarm.Shared` in it:

```razor
@page "/mybot/dashboard"
@attribute [Authorize]
@inject IStringLocalizer<MyBotDashboard> L

<PageTitle>@L["Page.Title"]</PageTitle>
<h1 class="mud-sr-only">@L["Page.Heading"]</h1>

<BotDashboard BotName="@Constants.Name">
    <SideExtra><MyCustomCard /></SideExtra>
    <Footer>@L["Page.Footer"]</Footer>
</BotDashboard>
```

`BotDashboard` lays out the standard cards (backups, chats, profile, settings, webhook and stats) and shows the bot
name as the app bar title. Cards added to `BotFarm.Shared` later appear on every bot's dashboard without changes to
the bot. All parameters except `BotName` are optional:

- `Footer` - the page footer content.
- `Stats` - a replacement for the standard stats card, e.g. a `DashboardStats` subclass that overrides
  `LoadAdditionalStats` to show bot-specific values. Pass it the bot name:
  `<Stats><MyBotStats BotName="@Constants.Name" /></Stats>`.
- `MainExtra` - extra cards below the standard cards in the wide column.
- `SideExtra` - extra cards below the standard cards in the narrow column.
- Child content - extra grid items after both columns, e.g. a full-width `<MudItem xs="12">`.

#### 9. Add translations

A bot has two translation sets, both copied to the app's output folder and loaded at startup without any
registration:

- **Bot messages** - one JSON file per language in `Languages/<BotName>/<locale>.json` in your bot project
  (e.g. `Languages/TestBot/en-US.json`). These are the texts the bot sends to its chats.
- **Dashboard page** - one JSON file per admin UI language in `AdminLanguages/<BotName>/<locale>.json`
  (e.g. `AdminLanguages/TestBot/ru-RU.json`). These are the texts of the bot's dashboard page, read in the page
  with `@inject IStringLocalizer<YourDashboardPage> L` and `@L["Page.Title"]`.

Each dashboard file is a flat JSON object with the same keys in every language, and `en-US.json` is required.
A key or language missing from the set falls back to English. A bot may provide fewer languages than the admin
UI, but no others (see [Admin UI languages](#-admin-ui-languages)).

The bot template already ships both sets with `en-US`, `ru-RU` and `uk-UA` files.

#### 10. Configure the bot

The bot needs no configuration file entries. The host reads the bot's settings from the database (step 4), and the
bot starts "Not configured" and disabled. Start the app, enter the bot's token, admin chat and optional webhook
secret and emoji in its settings card on the dashboard, save, and turn it on with its switch. See
[Bot settings](#bot-settings).

## 🌐 Admin UI languages

The dashboard, sign-in and setup pages are available in English, Russian (Русский) and Ukrainian (Українська).
The language applies only to the admin UI; bots keep answering in each chat's own language.

How the language is chosen:

- **Language picker** - the language menu in the dashboard's app bar, and the language links on the sign-in and
  setup pages, list every available language. Choosing one reloads the current page in that language.
- **Browser language** - on the first visit, the first language in the browser's preference list that has a
  translation is used, matching the exact language and region first and then the base language alone
  (e.g. `ru-BY` → Russian). When none matches, English is used.
- **Cookie** - the choice is stored in the `.AspNetCore.Culture` cookie for one year, and the year starts again on
  each visit, so the language stays as long as you keep using the dashboard.

Translations live in JSON files under `AdminLanguages/<set>/<locale>.json`, one set per project.
To add a language, e.g. `de-DE`:

1. Add `de-DE.json` to `BotFarm/AdminLanguages/BotFarm/` and `BotFarm.Shared/AdminLanguages/BotFarm.Shared/`,
   with the same keys as `en-US.json` in that folder. The shared file's `LanguageName` key is the name shown in
   the picker, written in that language (e.g. `Deutsch`).
2. Optionally add `de-DE.json` to each bot's `AdminLanguages/<BotName>/` folder. Bot pages without it show their
   own texts in English.

The tests check that every file in a set has the same keys with non-empty values:

```bash
dotnet test tests/BotFarm.UnitTests
```

## 🖼️ Admin page screenshots
![Dashboard](./screenshots/dashboard.png)
![Bot](./screenshots/bot.png)
![Bot profile editor](./screenshots/profile.png)

## ❤️ Thanks

- [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot) - Telegram Bot API client
- [MudBlazor](https://github.com/MudBlazor/MudBlazor/) - Material Design component library
- [NLog](https://github.com/NLog/NLog) - Logging framework
- [MongoDB.Driver](https://github.com/mongodb/mongo-csharp-driver) - MongoDB .NET Driver
- [SharpZipLib](https://github.com/icsharpcode/SharpZipLib) - Compression library
- [AspNetCore.Identity.MongoDbCore](https://github.com/alexandre-spieser/AspNetCore.Identity.MongoDbCore) - MongoDB provider for ASP.NET Core Identity.
