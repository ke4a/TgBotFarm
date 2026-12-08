# BotFarm.IntegrationTests

These tests run against a real MongoDB server (`mongo:8.3.11`) that is started once in Docker with Testcontainers, and test the SFTP backup store against an SFTP server container (`atmoz/sftp:alpine`), so Docker must be running. They also start the whole app in memory with a fake Telegram Bot API. Every bot the app references is enabled with a fake token and admin chat, and every database on the test server is dropped before the app starts.

- `Host/`, `Persistence/` and `Backups/` test the platform: health endpoints, admin setup and sign-in, chat settings storage, backup and restore. The webhook tests in `Host/` run once for every bot, so a new bot is covered without changes.
- `Bots/<BotName>/` holds each bot's own tests, such as its commands and database queries. The bot scripts create a starting fixture there.
- `Support/` has the helpers: `BotFarmAppFactory` starts the app and sends updates to a bot's webhook, `TelegramUpdates` builds updates, `FakeTelegramApi` records what the bots sent to Telegram and keeps each bot's profile texts and photo, and `BotDatabaseScope` runs a bot's database service on a database of its own.

The app runs in the `IntegrationTest` environment, so a bot that needs configuration values of its own can get them from `BotFarm/appsettings.IntegrationTest.json`.

Run only these tests from the repository root with:

```bash
dotnet test tests/BotFarm.IntegrationTests
```
