# TgBotFarm

A multi-bot management platform for hosting and managing Telegram bots in one application, built with .NET 10, Blazor and MongoDB.

![Dashboard](./screenshots/dashboard.png)
![Bot](./screenshots/bot.png)
![Bot profile editor](./screenshots/profile.png)

## 🎯 Features

- **Many bots, one app** - each bot is a project the host finds by reference, with its own database, settings and dashboard page
- **Admin dashboard** - turn bots on and off, edit their settings and Telegram profile, view logs, health and stats, and see the history of administrator actions
- **Star donations** - a `/donate` command for every bot and a Donate button any bot can add to its messages, with the amounts, payment support and refunds managed from the dashboard and the admin chat
- **Backups** - nightly database backups with create, download, restore and delete from the dashboard, and optional copies on an SFTP server
- **Monitoring** - health endpoint for uptime monitors, metrics and logs over OpenTelemetry, Telegram alerts to the admin

## 🏗️ Project Structure

- **BotFarm** - the ASP.NET Core host with the Blazor dashboard, authentication and health checks
- **BotFarm.Core** - base classes and services bots are built from: update routing, MongoDB storage, backups, localization, notifications
- **BotFarm.Shared** - shared Blazor components: the per-bot dashboard cards and the layout
- **TestBot** - an example bot and the reference for new ones
- **templates/BotFarm.Bot**, **scripts/** - the `dotnet new` template and scripts that scaffold a bot (see [Creating a New Bot](#-creating-a-new-bot))
- **tests/** - NUnit + NSubstitute unit tests for each project, integration tests, and `BotFarm.TestKit` with shared test helpers

## 🚀 Getting Started

Requirements: .NET 10 SDK and Docker (or your own MongoDB instance).

1. Copy `.env.example` to `.env` and adjust it if needed.
2. Run `docker compose up`. This starts MongoDB, the tunnel container, the local monitoring stack and the app in the `Development` environment; the dashboard is available at `http://localhost:9090`.
3. Open a bot's page. Every bot starts "Not configured" and disabled.
4. In the bot's settings card, enter the token from @BotFather and the admin chat ID, and save. The app checks the token with Telegram before storing it.
5. Turn the bot on with its switch. It starts receiving updates without a restart.

Logs and backups are mounted to the `./logs` and `./backups` folders.

For production, `docker-compose.yml` alone runs only the app container; provide `MONGODB_CONNECTION_STRING`, `WEBHOOK_URL` (a public HTTPS base URL) and optionally `SETUP_CODE` via `.env` or your secrets manager. Runtime data is kept in the `botfarm-data` named volume (see [Data folder](#data-folder)), so it survives recreating the container.

## 🧪 Tests

Run every test:

```bash
dotnet test
```

The integration tests start MongoDB and an SFTP server in Docker, so Docker must be running (see [tests/BotFarm.IntegrationTests](tests/BotFarm.IntegrationTests/README.md)). To run everything except them:

```bash
dotnet test --filter "FullyQualifiedName!~BotFarm.IntegrationTests"
```

## ⚙️ Configuration

### App settings

Set these in `appsettings.json`, as environment variables (`:` written as `__`), or in `.env` for docker-compose.

| Setting                            | `.env` (docker-compose)     | Default | Purpose                                                              |
|------------------------------------|-----------------------------|---------|----------------------------------------------------------------------|
| `ConnectionStrings:MongoDb`        | `MONGODB_CONNECTION_STRING` | -       | MongoDB connection string                                            |
| `WebHookUrl`                       | `WEBHOOK_URL`               | -       | Base URL for webhook registration (see [Webhook URL](#webhook-url))  |
| `DataPath`                         | -                           | -       | Where runtime data is kept (see [Data folder](#data-folder))         |
| `Setup:Code`                       | `SETUP_CODE`                | -       | Fixed first-run setup code (see [Authentication](#-authentication))  |
| `HealthChecks:*`, `Telemetry:*`    | see the guide               |         | Health API key, metrics and logs export ([docs/monitoring.md](docs/monitoring.md)) |

Backup schedule, retention and SFTP copies, the memory limit, the restart interval and the log level are set on the main dashboard, from the pencil buttons on the Backup copies, Application and Logs cards, and take effect without a restart. See [docs/backups.md](docs/backups.md) and [docs/monitoring.md](docs/monitoring.md).

### Bot settings

Each bot's settings are stored in the `BotSettings` collection of the `BotFarmControl` MongoDB database and edited in the bot's settings card on the dashboard. They are never read from configuration. The card accepts:

- `Token` - Telegram bot token from @BotFather. The app verifies it with Telegram before storing it, and rejects a token whose bot is already used by another bot in the farm.
- `AdminChatId` - non-zero Telegram chat ID for admin notifications.
- `WebhookSecret` - optional webhook secret (`A-Z a-z 0-9 _ -`, 1-256 characters). Without one, a secret derived from the token is used.
- `Emoji` - optional single emoji shown next to the bot's name.

The token and webhook secret are encrypted with the app's data protection keys (see [Data folder](#data-folder)) and are never shown, logged or included in backups. Changes take effect without a restart. A bot without a usable token and admin chat is shown as "Not configured", cannot be turned on, and answers its webhook with HTTP 503.

### Bot profile

The Profile card on each bot's page reads the bot's profile from Telegram and edits its name, short description and description per language, its profile photo (JPEG or PNG, up to 10 MB), and three behaviour settings: whether it can be added to groups, group privacy mode and inline mode. The app stores no copy of the profile, so it is not part of the bot's backups. Editing the profile works whether the bot is on or off.

These parts of a bot are changed in @BotFather only:

- the username;
- revoking the token (enter the new token on the settings card afterwards);
- the picture shown above the description;
- the menu button;
- the default administrator rights for groups and channels;
- the other behaviour settings, such as business connection, topics in private chats, and the inline placeholder, location and feedback;
- an animated profile photo.

The command menu is generated from the bot's commands and language files each time the bot is enabled and when its payment settings are saved (see [Command menu](docs/creating-a-bot.md#command-menu)), so it is not edited on the card or in @BotFather.

### Payments

The Payments card on each bot's page shows the bot's Telegram Star balance with a button to load it again (unavailable until the bot has a token), and whether donations and payment support are on. Its Edit button opens a dialog with all the payment settings. The settings are stored in the `BotPaymentSettings` collection of the `BotFarmControl` database, take effect without a restart, and are not part of the bot's backups.

- **Donations** - off until turned on. Choose one to six distinct amounts of 1 to 10,000 Stars (10, 50 and 100 by default). Every bot then offers `/donate` and lists it in its command menu; while donations are off it neither lists nor answers it. A bot's code can also add the Donate button to a message it already sends (see [Add the Donate button](docs/creating-a-bot.md#11-add-the-donate-button-optional)), left out while donations are off. `/donate` shows only the sender, and pressing the button only the presser, a message with a button for each amount, three to a row, and replying to that message with a whole number of Stars gives them a button for that amount; a reply or a `/donate` from an anonymous administrator or a member posting as a channel is answered in the group for everyone to see. Stars go to the bot's own balance, and no donations are stored. Donations and number replies work whether the bot's group privacy mode is on or off.
- **Payment support** - off until turned on, and always on while donations are on. It adds `/terms`, `/support` and `/paysupport` to the bot's command menu, which Telegram expects from bots that take payments, also for a bot that sells goods through its own code. `/support` and `/paysupport` show the support contact (1 to 256 characters, such as an email address, a website or a Telegram username), where support conversations happen outside the app. In groups, only the sender sees the answers, except for an anonymous administrator or a member posting as a channel, whose answer everyone sees. The commands, like `/donate`, work whether group privacy mode is on or off.
- **Terms** - the text `/terms` shows, up to 4096 characters, written for the default entry and for each language the bot has a language file for. A language without its own text gets the default entry; without a default entry, it gets shared default terms saying that donations are voluntary and refund requests go to the support contact. The dialog's language menu marks each entry that has terms.

Each accepted donation is logged and announced in the bot's admin chat with a silent notice naming the amount, the donor, the chat where it was made and Telegram's payment ID. To refund it, press Refund on the notice and confirm: the Stars return to the donor, and the notice shows who refunded it. If the payment was already refunded, the notice says so; if Telegram refuses for another reason, for example because the bot's balance is too low, the admin chat is told why. Refunds work whether donations are on or off, but only while the bot is enabled.

### Data folder

Backups, log files, temporary files, the saved log level and the keys that protect dashboard sign-in cookies and stored secrets are stored in one data folder, set by the `DataPath` setting:

| Subfolder   | Contents                                   |
|-------------|--------------------------------------------|
| `backups/`  | Backup archives, one subfolder per bot     |
| `logs/`     | NLog files, also listed on the dashboard   |
| `tmp/`      | Temporary files used by backups and bots   |
| `dpkeys/`   | ASP.NET Core data protection key ring      |
| `settings/` | Local copy of the saved log level          |

When `DataPath` is empty, the app folder (where `BotFarm.dll` is) is used. A relative `DataPath` is resolved against the app folder. The Docker image sets `DataPath=/app/data`, and `docker-compose.yml` mounts the `botfarm-data` named volume there. The volume lives on the same host as the app, so it is not an off-site copy.

The key ring in `dpkeys/` is the only way to decrypt the bot tokens, webhook secrets and SFTP credentials stored in MongoDB, so keep it together with the database. If it is lost, the app still starts, but every bot shows "Not configured" until its token (and any custom webhook secret) is entered again in its settings card, and the SFTP connection is entered again in the Backup settings dialog.

### Webhook URL

`WebHookUrl` is either a public HTTPS base URL (e.g. `https://yourdomain.com`) or, in the `Development` environment only, one of:

- **`devtunnel`** - Visual Studio Dev Tunnels (reads the `VS_TUNNEL_URL` environment variable)
- **`localtunnel`** - the docker-compose `tunnel` service running LocalTunnel
- **`ngrok`** - the docker-compose `tunnel` service running ngrok

The `tunnel` service bundles LocalTunnel and ngrok in one image. `WEBHOOK_MODE` in `.env` (default `localtunnel`) sets both the tunnel container's provider and the app's `WebHookUrl`, so they always match. To use ngrok, create a free account at [ngrok.com](https://ngrok.com) and set in `.env`:

```
NGROK_AUTHTOKEN=your_authtoken_here
WEBHOOK_MODE=ngrok
```

## 🔐 Authentication

The dashboard is protected with ASP.NET Core Identity.

- On first run, any request is redirected to `/Account/Setup`, where you create the admin username and password.
- Creating that account requires a one-time **setup code**. By default a random code is generated at each startup and logged as a warning (`No admin account exists. Open /Account/Setup and enter setup code: ...`). Alternatively set `Setup:Code` to a secret of at least 16 characters; its value is never logged. The code stops working once the admin account has been created.
- Afterwards, all requests are redirected to `/Account/Login` until signed in.
- In the `Development` environment, authentication is bypassed (see `DevelopmentAuthenticationHandler`).
- `/health` needs a signed-in admin or the health API key; `/healthz` is an anonymous liveness probe (see [docs/monitoring.md](docs/monitoring.md)).

## 💾 Backups

Every bot's database is backed up once a day to the data folder, and can be backed up, downloaded, restored and deleted from the bot's page. Each backup can also be copied to an SFTP server, so a bot can be restored when the server itself is lost. Retention, SFTP setup and recovery on a new server are described in [docs/backups.md](docs/backups.md).

## 📜 History

The History page, in the main navigation, lists what administrators did, newest first: the time, the administrator, the bot (or "App" for actions that belong to no bot), the action with its target (such as a chat or a backup) and details, and the result. It can be filtered by bot or "App", by action type, and to problems only. The History button on a bot's page opens it filtered to that bot.

These actions are recorded:

- **Settings** - saving bot, payment, backup, app and log settings, and resetting backup, app and log settings to default, with the names of the changed settings
- **Bot control** - turning a bot on or off, retrying, and dropping pending updates
- **Messages** - a broadcast, with the number of chats reached, unreachable and failed, and a message to one chat
- **Chats** - deleting a chat and cleaning up unreachable chats
- **Bot profile** - changing the texts, photo or behaviour settings, and removing the photo
- **Backups** - creating, copying to the SFTP server, downloading, restoring and deleting a backup
- **Access** - successful and failed sign-ins, and creating the admin account
- **Refunds** - refunding a Star donation from the bot's admin chat, under the name and ID of the Telegram user who confirmed it
- **Application** - shutting down from the dashboard

The result is Done, Partial, Failed or Requested, with the reason for a partial or failed one. A shutdown and a backup copy are shown as Requested, because they finish later; the outcome of a copy is shown on the bot's Backups card.

Not recorded:

- actions that never start: a cancelled confirmation, invalid or outdated values, or a refusal because the bot or backup is busy or the bot is not configured; and saves that change nothing;
- automatic work: scheduled restarts, nightly backups and their copies, and the removal of old backups;
- what chat administrators do in a bot's own dialogs;
- viewing pages, logs and chat details, refreshing, checking the SFTP connection, signing out, downloading logs or the history, and changing the language or theme.

An action can also be missing when the database could not be reached or the action was interrupted. An entry that could not be stored leaves an error in the application log.

Entries never hold secrets, setting values, profile texts, or the text of broadcasts and messages. A sign-in with a user name that matches no account is shown as "Unknown", and the entered name is not recorded.

Entries are removed automatically after 90 days and cannot be edited or removed from the dashboard. They are stored in the `AdminHistory` collection of the `BotFarmControl` database, so restoring a bot's backup leaves them in place.

The Download CSV button saves every entry that matches the filters, not only the page shown, for analysis or to keep it longer. The columns are `time`, `admin`, `bot`, `action`, `target`, `result` and `details`, which includes the reason for a partial or failed result. The file is UTF-8, with times in UTC and English wording and codes whatever the interface language. Columns are separated by semicolons when the browser's locale writes decimals with a comma (as in Russian, Ukrainian or German), and by commas otherwise. If your spreadsheet application expects the other separator, open the file with its import function.

## 📈 Monitoring

The app exports each bot's metrics and its logs over OpenTelemetry (OTLP), and ships a Grafana dashboard for them. `docker compose up` starts a local monitoring stack with the dashboard at `http://localhost:3000/d/botfarm/botfarm`. The health endpoint for uptime monitors, the local stack and Grafana Cloud setup are described in [docs/monitoring.md](docs/monitoring.md).

## 🤖 Creating a New Bot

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

- create the `WeatherBot` project (module, services, update controller, dashboard page at `/weatherbot/dashboard` and `en-US`/`ru-RU`/`uk-UA` translations), the `tests/WeatherBot.UnitTests` project and the bot's integration tests in `tests/BotFarm.IntegrationTests/Bots/WeatherBot`;
- add both projects to `BotFarm.sln` and reference the bot from `BotFarm.csproj`;
- build the solution.

Then start the app, enter the bot's token and admin chat in its settings card, and turn it on (see [Bot settings](#bot-settings)). Then add command and callback handlers; [TestBot](TestBot) shows complete examples of each piece, and [docs/creating-a-bot.md](docs/creating-a-bot.md) explains every part of a bot.

## 🌐 Admin UI languages

The dashboard, sign-in and setup pages are available in English, Russian (Русский) and Ukrainian (Українська). The first visit uses the browser's language, and the language picker changes it. The language applies only to the admin UI; bots keep answering in each chat's own language.

Translations live in JSON files under `AdminLanguages/<set>/<locale>.json`, one set per project. To add a language, e.g. `de-DE`:

1. Add `de-DE.json` to `BotFarm/AdminLanguages/BotFarm/` and `BotFarm.Shared/AdminLanguages/BotFarm.Shared/`, with the same keys as `en-US.json` in that folder. The shared file's `LanguageName` key is the name shown in the picker, written in that language (e.g. `Deutsch`).
2. Optionally add `de-DE.json` to each bot's `AdminLanguages/<BotName>/` folder. Bot pages without it show their own texts in English.

The unit tests check that every file in a set has the same keys with non-empty values.

## ❤️ Thanks

- [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot) - Telegram Bot API client
- [MudBlazor](https://github.com/MudBlazor/MudBlazor/) - Material Design component library
- [NLog](https://github.com/NLog/NLog) - Logging framework
- [MongoDB.Driver](https://github.com/mongodb/mongo-csharp-driver) - MongoDB .NET Driver
- [SharpZipLib](https://github.com/icsharpcode/SharpZipLib) - Compression library
- [AspNetCore.Identity.MongoDbCore](https://github.com/alexandre-spieser/AspNetCore.Identity.MongoDbCore) - MongoDB provider for ASP.NET Core Identity.
