# Quickstart: Admin Action History

Validation guide. What is recorded: [contracts/recording.md](contracts/recording.md). Page and file:
[contracts/history-page.md](contracts/history-page.md).

## Prerequisites

- Docker, for the integration tests.
- For the manual checks: the application running with MongoDB, and TestBot configured and added to a test
  group.
- Sign-ins cannot be checked in the `Development` environment, where authentication is bypassed.

## Automated checks

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

```bash
dotnet test tests/BotFarm.Shared.UnitTests
```

```bash
dotnet test tests/BotFarm.UnitTests
```

```bash
dotnet test tests/BotFarm.IntegrationTests
```

Expected: all pass, with no call to Telegram.

## Manual checks

1. **Actions**: create, download and delete a backup of TestBot, send a message to the test group, turn the
   bot off and on, and change its emoji. The History page lists one entry for each, newest first, with
   your name, the bot and the right target.
2. **Refusals**: start a chat delete and cancel it, and save the bot settings without a change. No entry
   appears.
3. **Problem**: remove TestBot from one of two test groups and send a message to all chats. The entry is
   Partial and shows how many chats were reached and how many were unreachable.
4. **Restore**: restore a TestBot backup. All earlier entries are still listed, along with the restore.
5. **Shutdown**: shut down from the dashboard and start again. The shutdown is listed as Requested.
6. **Sign-ins**: outside `Development`, sign in with a wrong password, with an unknown user name, and
   correctly. The unknown one shows "Unknown", and the text you typed is nowhere on the page.
7. **Filters**: combine bot, type and Problems only. On TestBot's dashboard, choose History: the page opens
   filtered to TestBot. Choose History in the main navigation: the filter is cleared.
8. **Language**: switch the interface to Russian. Earlier entries are shown in Russian.
9. **CSV**: download with the browser set to US English and then to Russian. The first file has commas, the
   second semicolons, and the values are the same. Cyrillic names are readable in a spreadsheet
   application.
10. **History unavailable**: open the message dialog for the test group, stop MongoDB, and send. The message arrives and is
    reported as sent, and the log has an error naming `message.send`.
