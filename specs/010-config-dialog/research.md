# Research: Config Dialog

## R1 - Where the built-in dialog lives

- **Decision**: `UpdateService<TChatSettings>` handles `/config` and the built-in callbacks (`config`,
  `config-language`, `config-close`, `language-set`), as it handles `/start` and the language today.
- **Rationale**: Saving the language needs `TChatSettings`, which only the update service knows. Keeping
  the built-ins next to `/start` adds no new type and no new registration.
- **Alternatives considered**: Core handler classes registered per bot, like the payment handlers. They
  cannot call `SetChatLanguage<TChatSettings>` without a new generic indirection.

## R2 - How a bot adds a button

- **Decision**: A new interface `IConfigButton : ICallbackHandler` adds `LabelKey`, `AdminOnly` and
  `IsAvailable`. A bot registers the button as a keyed `ICallbackHandler`, like any callback handler.
  The update service picks the config buttons out of its callback handlers, in registration order.
- **Rationale**: The button and its handling share one callback key, so a single class can't
  register them differently. Bots need no change to their update service constructors, and the
  existing callback routing stays as it is.
- **Alternatives considered**: A separate `IEnumerable<IConfigButton>` constructor parameter. That
  changes every bot's update service and the template for no benefit. A button record that points to a
  separate handler splits one concept across two registrations.

## R3 - Permission check

- **Decision**: `ProcessUpdate` checks every callback key before it routes the press to a built-in or
  to `HandleCallback`. If the handler is an `IConfigButton` with `AdminOnly`, or the key is one of the
  admin-only built-ins (`config-language`, `language-set`, `config-close`), it calls
  `TgUserAuthorizationHelper.IsFromAdminOrPrivate(message, BotService, Logger, user)` with the user who
  pressed. On refusal it answers the callback with the shared `OnlyAdmins` text as an alert, and nothing
  else happens. Every press of the key is checked, whatever the parameter, so nested screens that reuse
  the key are covered. A bot that overrides `ProcessUpdate` passes callback queries to the base method,
  or checks admin rights itself.
- **Rationale**: One check, in the one place every press passes through; built-in keys never reach
  `HandleCallback`. The helper counts the private-chat user as an administrator. A press always carries
  the real user, and Telegram's administrator list includes anonymous administrators with their user
  IDs, so they pass the ordinary check (FR-009).
- **Alternatives considered**: Leaving the check to each handler. The spec requires the platform to do
  it. Checking in each protected helper, to cover bots that override `ProcessUpdate`: no bot does, and
  the guide tells those that do what to keep.

## R4 - Unavailable buttons

- **Decision**: The main screen leaves out buttons whose `IsAvailable` is false. A press of an
  unavailable button's key is answered with no text, and its handler is not called. `ProcessUpdate`
  checks availability before the permission check (R3), so an unavailable button never shows the alert.
- **Rationale**: This mirrors `ICommandHandler.IsAvailable` and is the cheapest way to make presses on
  older dialogs do nothing.

## R5 - Back button and nested screens

- **Decision**: `IMarkupService` gains
  `InlineKeyboardMarkup AddConfigBackButton(InlineKeyboardMarkup keyboard, string language, string? backCallbackData = null)`.
  It adds a last row with the localized `ConfigBackButton` label, leading to `config` (the main screen)
  unless the bot passes other callback data. A bot shows a screen with the regular `EditMessageText`
  call on `message`, using that keyboard.
- **Rationale**: Every bot already has a markup service derived from `MarkupService`, which knows the
  bot's name and localization. Editing is an ordinary Telegram call, because the dialog is an ordinary
  message, so the only thing the platform has to provide is the button.
- **Alternatives considered**: A helper that also does the editing. It would wrap one Telegram call
  and need the bot client injected into the markup service.

## R6 - Closing the dialog

- **Decision**: `config-close` (admin-only) deletes the message. If Telegram refuses with an
  `ApiRequestException`, it removes the message's keyboard instead and logs the refusal.
- **Rationale**: Telegram stops bots from deleting messages older than 48 hours in some chats, and a
  dialog left open for two days happens in normal use.

## R7 - Clashes fail the bot's start

- **Decision**: The `UpdateService` constructor throws an `InvalidOperationException` naming the key
  when command or callback keys are duplicated, or when one equals a built-in (`/start`, `/config`,
  `config`, `config-language`, `config-close`, `language-set`). `BotWebhookInitializerService.InitializeAsync`
  resolves the bot's keyed `IUpdateService` in a scope before it sets the webhook. A clash therefore
  fails enabling the bot: the coordinator marks it as Error, and the log names the clash.
- **Rationale**: The constructor already builds the key dictionaries, and duplicates already throw
  there today, just with a vague `ArgumentException` and only once updates arrive. Resolving the
  service once at startup moves that failure to the moment the bot is enabled.
- **Alternatives considered**: Checking inside `BotCommandMenu.Build`. It covers commands only, and its
  failures are logged without stopping the bot.

## R8 - Texts

- **Decision**: New keys go in `BotFarm.Core/Languages/Shared/*.json`: `ConfigCommandDescription`,
  `ConfigPrompt`, `ConfigLanguageButton`, `ConfigBackButton`, `ConfigCloseButton` and `OnlyAdmins`.
  Each bot's `ChooseLanguage`, `NowISpeak` and `Language` keys stay as they are.
  `ChangeLanguageCommandDescription` is removed from TestBot and the template.
- **Rationale**: Bots fall back to the shared files and may override a key. Shared keys are covered
  by the existing key-parity tests.

## R9 - TestBot as the example

- **Decision**: TestBot's "clear chat data" becomes an admin-only config button. Pressing it shows the
  confirmation screen (Yes / No, plus Back); Yes clears and shows `DataCleared` with Back; No returns to
  the main screen. The `/clearchatdata` command and its handler's own admin check are removed.
- **Rationale**: This is a real setting-style action that already uses an admin check and a nested
  confirmation, so it exercises every part of User Story 3. Keeping the command too would give one
  callback two meanings for No: delete the message, or go back.
- **Alternatives considered**: Adding a separate demo button. That leaves the example artificial and
  keeps two ways to do the same thing.

## R10 - Callback data size

- **Decision**: Built-in keys are at most 15 bytes, and `language-set:<locale>` is at most 18 bytes.
  Bot keys keep their existing form `key:parameter` and must fit Telegram's 64 bytes, as today.
- **Rationale**: No new constraint is introduced.
