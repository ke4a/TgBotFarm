# Quickstart: Config Dialog

This guide checks the feature end to end. For the contract, see [config-dialog.md](contracts/config-dialog.md); for the screens, see
[data-model.md](data-model.md).

## Prerequisites

- The application running locally with a public webhook URL (for example through ngrok), and TestBot
  configured with a token.
- TestBot added to a test group whose members are you (an administrator) and a second account that is not
  an administrator.

## Automated checks

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

```bash
dotnet test tests/TestBot.UnitTests
```

```bash
dotnet test tests/BotFarm.UnitTests
```

Expected: all tests pass, and none of them calls Telegram.

## Manual checks

1. **Menu**: in the group and in a private chat, the command menu lists `/config` and no
   `/changelanguage` or `/clearchatdata`. You may need to reopen the chat to see the change.
2. **Main screen**: as the second account, send `/config@<TestBot>`. The reply shows Language, Clear
   chat data and Close, with no marks on the labels.
3. **Refusal**: as the second account, press Language, Clear chat data and Close. Each press shows the
   "only administrators" alert, and the message stays as it was.
4. **Language**: as the administrator, press Language. The same message lists the languages and shows a Back button.
   Pick Українська. The message now confirms the change in Ukrainian and shows Back. Press Back. The main
   screen appears in Ukrainian.
5. **Navigation by anyone**: as the administrator, open Clear chat data. As the second account, press
   Back. The main screen returns.
6. **Bot screen**: as the administrator, press Clear chat data, then Yes. The message confirms the
   clear and shows Back. Press Back, then Close. The message is deleted.
7. **Old language list**: press a language button on a language list sent before the upgrade. As the
   administrator, the language changes; as the second account, the alert appears.
8. **Private chat**: in a private chat with TestBot, go through `/config`, Language and Close. Every
   step works without an alert.
9. **Clash**: temporarily register a TestBot callback handler with the key `config` and enable the bot.
   Enabling fails, the dashboard shows the bot in Error, and the log names the `config` key. Remove the
   handler afterwards.
