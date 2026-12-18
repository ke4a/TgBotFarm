# Contract: Config Toggles

Builds on [specs/010-config-dialog/contracts/config-dialog.md](../../010-config-dialog/contracts/config-dialog.md).

## IConfigToggle

```csharp
/// <summary>A config button that switches an on/off chat setting and shows its state on the main screen.</summary>
public interface IConfigToggle : IConfigButton
{
    /// <summary>Whether the setting is on in the chat.</summary>
    Task<bool> IsOn(long chatId);

    /// <summary>Saves the setting's state for the chat.</summary>
    Task SetOn(long chatId, bool on);

    Task ICallbackHandler.Handle(string callbackId, Message message, User user, string parameter, string language)
        => Task.CompletedTask;
}
```

Bots register a toggle as a keyed `ICallbackHandler`, like other config buttons. Its key must leave room for
`:1` within Telegram's 64-byte callback data limit.

## IMarkupService

```csharp
/// <summary>
/// Creates the keyboard of the config dialog's main screen: Language and the available buttons in the given
/// order, two per row except that a long label gets a row of its own, then Close on a row of its own. A toggle's
/// label starts with its state from <paramref name="toggleStates"/>, keyed by callback key.
/// </summary>
InlineKeyboardMarkup GenerateConfigMarkup(
    string language, IEnumerable<IConfigButton> buttons, IReadOnlyDictionary<string, bool> toggleStates);
```

`toggleStates` must hold the state of every available toggle in `buttons`.

## Update flows

| Press or command | Result |
|---|---|
| `/config` (anyone) | States of available toggles read with the chat's ID; main screen sent as today, toggles labeled with ✅/❌. A failure reading a state sends nothing and is logged by the update controller. |
| `<toggle key>:1` / `:0`, permitted user | `SetOn(chatId, target)`; info log with user, chat, key, new state; main screen edited in place with fresh states; callback answered. |
| `<toggle key>:<other or empty>` | Callback answered; warning logged; nothing saved or edited. |
| `<toggle key>:…`, toggle unavailable | Callback answered silently; nothing saved. |
| `<toggle key>:…`, admin-only, non-admin in a group | Administrators-only alert; nothing saved. |
| `config` (Back to the main screen) | Main screen with fresh toggle states. |

Language, Close and bot buttons that are not toggles behave as in spec 010.
