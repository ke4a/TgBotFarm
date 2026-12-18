# Quickstart: Config Toggles

Validates spec 011 end to end. TestBot has no toggle, so the manual check uses a bot that adds one, or a
temporary toggle added to TestBot locally and not committed.

## Automated

```bash
dotnet build BotFarm.sln -warnaserror
```

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

```bash
dotnet test tests/TestBot.UnitTests
```

The Core tests cover the markers, mixed order, pairing with markers, the press flow, stale and repeated
presses, refused and invalid presses, unavailable toggles, and the chat ID passed to `IsOn`.

## Manual (in Telegram)

1. In a group, as an administrator, send `/config@<bot>`. The toggle's label starts with ✅ or ❌ matching
   the setting.
2. Press it. The same message shows the opposite marker; the log has a line naming you, the chat, the
   toggle and the new state.
3. Send `/config@<bot>` again so two dialogs show the same state. Press the toggle on the older dialog,
   then on the newer one. The setting ends in the state both buttons offered.
4. As a member who is not an administrator, press an admin-only toggle. The administrators-only alert
   appears and the marker does not change.
5. In a private chat with the bot, press the toggle. It switches.
