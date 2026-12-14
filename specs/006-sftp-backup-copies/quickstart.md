# Quickstart: Validating SFTP Backup Copies

This guide shows the feature working end to end. Stored fields, locations and rules are in
[data-model.md](data-model.md). Services, configuration, the dashboard and logs are in
[contracts/sftp-backup-copies.md](contracts/sftp-backup-copies.md).

## Prerequisites

- .NET 10 SDK.
- Docker, for MongoDB, the integration tests and a local SFTP server.
- MongoDB running for local development, and a configured TestBot with an admin chat.

## 1. Automated checks

Unit tests cover archive names, retention, the catalog, the copy worker, the status service, the
downloader and the restore from the SFTP server.

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

These cover the backup list and the delete dialog.

```bash
dotnet test tests/BotFarm.Shared.UnitTests
```

These cover the backup copies card and the startup warning for invalid retention.

```bash
dotnet test tests/BotFarm.UnitTests
```

Integration tests cover the SFTP store against an SFTP server container, the copy status store, and
host startup without SFTP settings. They start containers in Docker.

```bash
dotnet test tests/BotFarm.IntegrationTests
```

Expected: every test passes.

## 2. Start a local SFTP server

Run a disposable SFTP server on port 2222 with user `botfarm`, password `botfarm` and a writable
`upload` folder:

```bash
docker run -d --name botfarm-sftp -p 2222:22 atmoz/sftp:alpine botfarm:botfarm:::upload
```

Save its host key, then print the fingerprint to use in the settings:

```bash
ssh-keyscan -p 2222 localhost > /tmp/botfarm-sftp-host-key
```

```bash
ssh-keygen -lf /tmp/botfarm-sftp-host-key
```

`ssh-keygen` prints one line per key type. Use the `SHA256:...` value of the `ED25519` line, the key the app is offered first.

Store the settings as user secrets for the host, running each command from the repository root:

```bash
dotnet user-secrets set "Sftp:Host" "localhost" --project BotFarm
```

```bash
dotnet user-secrets set "Sftp:Port" "2222" --project BotFarm
```

```bash
dotnet user-secrets set "Sftp:UserName" "botfarm" --project BotFarm
```

```bash
dotnet user-secrets set "Sftp:Password" "botfarm" --project BotFarm
```

```bash
dotnet user-secrets set "Sftp:HostKeyFingerprint" "<SHA256:... of the ED25519 line>" --project BotFarm
```

```bash
dotnet user-secrets set "Sftp:RemoteFolder" "upload/botfarm" --project BotFarm
```

To check retention, also set the server limit to 2:

```bash
dotnet user-secrets set "Backups:KeepOnServer" "2" --project BotFarm
```

Start the host and sign in to the dashboard.

## 3. Scenarios

| # | Steps | Expected |
|---|-------|----------|
| 1 | Start without `Sftp:Host`. Open the main dashboard and create a TestBot backup. | The backup copies card says copies are not set up, says the SFTP host is missing and to enter the SFTP connection in the backup settings, and shows both limits. The backup is created and listed as "Server". (US1-1, FR-016) |
| 2 | With the settings above, open the main dashboard and choose **Check connection**. | The card shows `botfarm@localhost:2222/upload/botfarm` and reports success. No password appears on the page. (US1-2, US1-3) |
| 3 | Set `Sftp:HostKeyFingerprint` to another value, restart, and choose **Check connection**. | It fails with "host key does not match", and the log says so. Restore the right value afterwards. (US1-4, FR-003) |
| 4 | Create a backup on TestBot's dashboard. | The backup is created at once; within moments its row shows "Server · SFTP". On the server, `upload/botfarm/TestBot/` holds the archive and its `.md5` file. (US2-1, US2-2, FR-007) |
| 5 | Stop the SFTP container, create a backup, start the container again and choose **Copy now**. | The first copy fails with "Copy failed" and a reason, plus an alert in the admin chat. After **Copy now**, the row shows "Server · SFTP". (US2-3, US2-4) |
| 6 | Create backups until the server limit of 2 is passed. | The server keeps 2 archives; older ones show as "SFTP only". (FR-014, US3-1) |
| 7 | Restore an "SFTP only" backup. | The confirmation names the SFTP server; the bot's data matches the backup; the row shows "Server · SFTP". (US3-2, US3-3) |
| 8 | Download an "SFTP only" backup. | The browser receives the archive, and the log shows the download. (US3-5) |
| 9 | Delete a backup stored in both places with both boxes ticked; another with only "From the server"; a third with only "From the SFTP server", then create a new backup. | The first is gone from both; the second shows as "SFTP only"; the third shows as "Server" and is not copied again. (US5-1, US5-5) |
| 10 | Set `Backups:KeepRemote` to `abc`, then restart. | The app starts; a warning names the setting, the value, the range and the default 30; the card shows 30. (FR-014) |
| 11 | Set `Sftp:Password` to a wrong value, restart, and create two backups. | The card shows the failure; the admin chat gets one sign-in alert, not two. Fix the password, restart, create a backup: it is copied, and the failed ones stay "Copy failed" until **Copy now**. (US4-1, US4-3) |
| 12 | Delete `upload/botfarm/TestBot` on the SFTP server, then create a backup. | The folder is created again and the backup is copied. (Edge cases) |
| 13 | Check that the secret exposure tests pass, then search the logs and the dashboard page source for the SFTP password. | Nothing is found. (SC-004) |

## 4. Recovery on a fresh installation

1. Stop the host and move the data folder's `backups/TestBot` aside.
2. Start the host with the same `Sftp` settings.
3. Open TestBot's backups. Every copy is listed as "SFTP only".
4. Restore the newest one.

Expected: the restore succeeds, and the steps match the README's recovery section (SC-006).

Remove the test server when done:

```bash
docker rm -f botfarm-sftp
```
