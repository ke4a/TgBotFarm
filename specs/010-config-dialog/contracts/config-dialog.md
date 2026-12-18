# Contract: Config Dialog for Bots

## `IConfigButton` (BotFarm.Core.Abstractions)

```csharp
/// <summary>A button a bot adds to the main screen of its /config dialog.</summary>
public interface IConfigButton : ICallbackHandler
{
    /// <summary>The language-file key of the button's label.</summary>
    string LabelKey { get; }

    /// <summary>Whether only administrators may press the button and the buttons on its screens.</summary>
    bool AdminOnly { get; }

    /// <summary>Whether the button is shown; presses of it and of the buttons on its screens do nothing while it is unavailable.</summary>
    bool IsAvailable => true;
}
```

Registration, the same as any callback handler:

```csharp
services.AddKeyedScoped<ICallbackHandler, ClearChatDataConfigButton>(Constants.Name);
```

Guarantees to the bot:

- `Handle` is called for every press whose callback data starts with `CallbackKey`, in this form:
  - an empty parameter for the press on the main screen;
  - the bot's own parameter for presses on its screens.
- When `AdminOnly` is set, `Handle` is called only for an administrator, the private-chat user or an
  anonymous administrator. Everyone else gets the `OnlyAdmins` alert.
- `Handle` is not called while `IsAvailable` is false.
- `message` is the dialog message; the bot edits it in place.

The bot must:

- answer the callback query, as callback handlers do today;
- check permissions itself in handlers that use other callback keys.
- when it overrides `ProcessUpdate`, pass callback queries to `base.ProcessUpdate`, or check admin
  rights itself.

## `IMarkupService` additions

```csharp
/// <summary>Adds a localized Back button as the keyboard's last row.</summary>
/// <param name="backCallbackData">Where Back leads; the config main screen when null.</param>
InlineKeyboardMarkup AddConfigBackButton(
    InlineKeyboardMarkup keyboard, string language, string? backCallbackData = null);
```

`GenerateConfigMarkup(string language, IEnumerable<IConfigButton> buttons)` builds the main screen's
keyboard (Language and the given buttons two per row, a label over 15 characters on a row of its own, then Close on its own row), and the update service uses it. `GenerateChangeLanguageMarkup()` becomes `GenerateLanguageMarkup(string language)`. It returns the
language buttons followed by Back.

## Removed

- `Constants.Commands.ChangeLanguage` and `UpdateService.ChangeLanguage(...)`.
- The `/changelanguage` entry in `BotCommandMenu`, and the `ChangeLanguageCommandDescription` language
  key.

## Added constants

`Constants.Commands.Config = "/config"`. `Constants.Callbacks.Config = "config"`,
`ConfigLanguage = "config-language"` and `ConfigClose = "config-close"`. `LanguageSet` stays as it is.

## Telegram flows

| User action | Bot call |
|---|---|
| `/config` (anyone) | `sendMessage` replying to the command: `ConfigPrompt` text; Language and bot buttons two per row (a label over 15 characters alone), then Close on its own row |
| Language (admin) | `editMessageText`: `ChooseLanguage` with the language buttons and Back; `answerCallbackQuery` |
| Language pick (admin) | Chat language saved; `editMessageText`: `NowISpeak` in the new language with Back; `answerCallbackQuery` |
| Back | `editMessageText`: the main screen in the chat's language; `answerCallbackQuery` |
| Close (admin) | `deleteMessage`; if refused, `editMessageReplyMarkup` with no keyboard; `answerCallbackQuery` |
| Admin-only press by a non-admin | `answerCallbackQuery` with the `OnlyAdmins` text, `show_alert` true |
| Press of an unavailable bot button | `answerCallbackQuery` with no text |

## Startup

Enabling a bot fails with `InvalidOperationException` naming the key when:
- two of its commands or two of its callback keys are the same;
- one of them equals `/start`, `/config`, `config`, `config-language`, `config-close` or
  `language-set`.
