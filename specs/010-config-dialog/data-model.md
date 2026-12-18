# Data Model: Config Dialog

Nothing is persisted that isn't already. The chat language stays in each bot's chat settings, through
`IDatabaseService.SetChatLanguage<TChatSettings>`. Everything below exists only in code and in
Telegram messages.

## Config button (`IConfigButton`)

| Member | Meaning | Rules |
|---|---|---|
| `CallbackKey` (from `ICallbackHandler`) | Prefix of every press of the button and its nested screens | Unique among the bot's callback keys; not a built-in key (research R7); `key:parameter` fits 64 bytes |
| `LabelKey` | Language-file key of the button label | Resolved per chat language, with the shared fallback |
| `AdminOnly` | Only administrators may press it or anything on its screens | Checked by the platform on every press of `CallbackKey` |
| `IsAvailable` | Whether the button exists right now | Default `true`; when false, the button is hidden and its presses are ignored |
| `Handle(...)` (from `ICallbackHandler`) | The bot's handling of a press | Called only after the access and availability checks pass |

Order on the main screen: the language button, then the bot's buttons in registration order, then
Close.

## Built-in callback keys

| Key | Parameter | Who may press it | Effect |
|---|---|---|---|
| `config` | none | anyone | Shows the main screen in the chat's current language |
| `config-language` | none | admins | Shows the language list with Back |
| `language-set` | locale, e.g. `uk-UA` | admins | Saves the language; shows `NowISpeak` in it with Back |
| `config-close` | none | admins | Deletes the dialog, or removes its keyboard if it can't be deleted |

## Screen states

```text
/config ──► Main ──Language──► Language list ──pick──► Confirmation
             ▲  │                  │ Back                 │ Back
             │  │                  ▼                      ▼
             └──┼──────────────── Main ◄──────────────── Main (new language)
                ├──Bot button──► Bot screen(s) ──Back──► Main or the screen the bot names
                └──Close──────► deleted (or keyboard removed)
```

A refused press (non-admin on an admin-only key) or an ignored press (unavailable button) leaves the
screen as it is.
