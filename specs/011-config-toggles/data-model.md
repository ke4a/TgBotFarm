# Data Model: Config Toggles

No new stored data in the platform. A toggle's state is stored by the bot that adds it, usually as a
`bool` property of the bot's chat settings.

## IConfigToggle (new interface)

| Member | From | Meaning |
|---|---|---|
| `CallbackKey` | `ICallbackHandler` | Key of the toggle's button; callback data is `<CallbackKey>:1` or `<CallbackKey>:0`. |
| `LabelKey` | `IConfigButton` | Language-file key of the label shown after the state marker. |
| `AdminOnly` | `IConfigButton` | Only administrators may switch it. |
| `IsAvailable` | `IConfigButton` | Hidden and inert while `false`; default `true`. |
| `IsOn(chatId)` | new | Reads the state for a chat. |
| `SetOn(chatId, on)` | new | Saves the state for a chat; saving the current state again is allowed. |
| `Handle(...)` | `ICallbackHandler` | Default implementation that does nothing; the platform never calls it. |

## Main screen button (derived, not stored)

| Kind | Label | Callback data |
|---|---|---|
| Config button | localized `LabelKey` text | `CallbackKey` |
| Toggle, on | `✅ ` + localized `LabelKey` text | `CallbackKey:0` |
| Toggle, off | `❌ ` + localized `LabelKey` text | `CallbackKey:1` |

## State transitions

A toggle press with target `t` in chat `c`: availability check → admin check → `SetOn(c, t)` → main screen
redrawn with `IsOn(c)` for every available toggle → callback answered. The resulting state is `t`
whatever it was before.
