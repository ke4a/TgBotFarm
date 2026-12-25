# Quickstart: Validating Admin-Managed App Settings

This guide shows the feature working end to end. Stored fields, defaults and rules are in
[data-model.md](data-model.md). The service, options, dashboard, logs and configuration are in
[contracts/app-settings.md](contracts/app-settings.md).

## Prerequisites

- .NET 10 SDK.
- Docker, for MongoDB, the integration tests and a local SFTP server.
- MongoDB running for local development, a signed-in dashboard administrator, and TestBot configured.

## 1. Automated checks

Unit tests cover validation, defaults, the provider's snapshot and change signals, the options setups, the SFTP
secret protection, and retention and SFTP reading current values.

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

These cover the nightly backup and shutdown rescheduling, the startup service, the cards and dialogs, the log level
controller, and the NLog rules following the log level.

```bash
dotnet test tests/BotFarm.UnitTests
```

Integration tests cover the settings store, version conflicts, encryption at rest, host startup with leftover
configuration keys ignored, and the log level applied from the local copy at startup. They start containers in Docker.

```bash
dotnet test tests/BotFarm.IntegrationTests
```

## 2. Defaults and ignored configuration

1. Set `Backups__KeepOnServer=3` and `Sftp__Host=example.org` in the environment and start the app with an empty
   `AppSettings` collection.
2. Open `/dashboard`. Expect the Backup copies card to show Nightly backup "05:00 UTC", keep 7 on the server and 30
   remote, copies not configured; the Application card to show Restarts every "Off"; the Logs card to show the level from
   `Logging:LogLevel:Default`, not highlighted.

## 3. Backup schedule, retention and the off switch

1. Open Backup settings from the pencil on the Backup copies card. Expect every value marked "Default".
2. Enter `25:00` as the time and `400` as keep on server, then save. Expect both fields rejected with their allowed
   values and nothing changed.
3. Set the time two minutes ahead in your time zone, keep on server 2, and save. Expect the card to show the new
   time and count, the log to show the newly scheduled run, and the backup to run at that time with at most two
   archives kept per bot.
4. Turn the nightly backup off. Expect a confirmation naming the consequence; after confirming, expect a
   highlighted "Off" on the card and no backup at the scheduled time. Expect a manual backup from TestBot's
   dashboard to still work.
5. In the Schedule and retention section choose Reset section and confirm. Expect defaults again, all marked "Default", the dialog still open, and the SFTP section unchanged.

## 4. SFTP connection and secrets

1. Start a local SFTP server, for example with the `atmoz/sftp` image.
2. In Backup settings, enter host, port, user name, host key fingerprint and password, and save. Expect the card
   to show the target, and Check connection to succeed.
3. Reopen the dialog. Expect the password field to show "Stored" with Replace and Clear, not the value.
4. Back up TestBot from its dashboard. Expect the copy on the SFTP server.
5. Save with a host but no host key fingerprint. Expect the save rejected naming that field.
6. Read the `sftp` document in `BotFarmControl.AppSettings` with `mongosh`, and search the log files for the
   password. Expect only protected values in the document, and no match in the logs.
7. In the SFTP connection section choose Reset section and confirm (the confirmation names the stored credentials). Expect copies shown as not configured, the dialog still open, the schedule section unchanged, and the `sftp` document gone.

## 5. Memory threshold and restart interval

1. Open App settings from the Application card. Save a memory threshold below current use. Expect the memory bar and the
   Health checks dialog to report it as exceeded without a restart.
2. Save a restart interval of 1 hour. Expect the card to show "Restarts every 1 h" and the app to stop one hour
   after the save.
3. Save 0. Expect "Off" and no further stops.

## 6. Log level

Start the app with the environment variable `Logging__LogLevel__Default=Information`, because the Development
settings file sets Debug, and keep it set for every restart below.

1. Open Log settings from the Logs card, choose Debug and save. Expect Debug lines in `nlog-all.log` right away,
   the card row highlighted, and `<data>/settings/log-level.json` containing `Debug`.
2. Restart the app. Expect Debug lines from the first lines of the new run, before the MongoDB connection messages.
3. Stop MongoDB and restart the app. Expect Debug lines still, and the dialogs to show that saved settings could
   not be read. Start MongoDB again and expect the settings to load without a restart.
4. Reset to default. Expect Debug lines to stop, the row no longer highlighted, and the local file removed.

## 7. Concurrent edits

Open App settings in two browser tabs, save in one, then save in the other. Expect the second save to be rejected
with a message that the settings changed, and the dialog to show the current values.

## Validation notes

- Section 1: `BotFarm.Core.UnitTests` (1352), `BotFarm.UnitTests` (502), `BotFarm.Shared.UnitTests` (649),
  `TestBot.UnitTests` (84) and `BotFarm.IntegrationTests` (144) pass, and `dotnet build BotFarm.sln` has no warnings.
- Sections 2 to 7 were run by hand against a throwaway MongoDB container, an `atmoz/sftp` container and a throwaway
  data folder, and behave as described, with these limits:
  - Section 5: the stop one hour after saving a 1 h interval was not waited for; the card text and the saves were
    checked, and the timing is covered by `PeriodicShutdownServiceTests`.
  - Section 6, step 3: MongoDB came back before the driver's connection timeout, so the load-failure warning was not
    logged; the dialogs showed that saved settings could not be read, and the settings loaded once MongoDB was back.
  - Section 6, step 2: the app logs few Debug messages of its own, so the first Debug line comes with the first
    request rather than at host start; the startup order is covered by `LogLevelStartupTests`.
- At startup "Next nightly backup is scheduled" is logged three times: once at start and once for each settings group
  the first load signals.
