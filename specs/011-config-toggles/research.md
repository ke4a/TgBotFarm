# Research: Config Toggles

## R1. A toggle is a config button with a state

**Decision**: Add `IConfigToggle : IConfigButton` in `BotFarm.Core.Abstractions` with
`Task<bool> IsOn(long chatId)` and `Task SetOn(long chatId, bool on)`. It gives `ICallbackHandler.Handle`
a default implementation that does nothing, because the platform handles every toggle press itself. A bot
registers a toggle like any config button: `AddKeyedScoped<ICallbackHandler, MyToggle>(Constants.Name)`.

**Rationale**: The update service already collects config buttons from the registered callback handlers,
in registration order, and runs the availability and admin checks for their keys. A toggle that is a config
button gets all of that, plus the key-clash check at startup, without new registrations or constructor
parameters. The state lives in the bot's own storage, so the toggle reads and writes it itself.

**Alternatives considered**:
- A separate `IConfigToggle` collection injected next to the callback handlers: bots would need a second
  registration and constructor changes, and the order between toggles and other buttons would be lost.
- A `bool`-valued chat setting the platform reads and writes by name: the platform does not own bot
  settings, and each bot stores them in its own way.

## R2. The button carries the target state

**Decision**: A toggle's callback data is `<CallbackKey>:1` when the button turns it on (shown off) and
`<CallbackKey>:0` when it turns it off (shown on). Any other parameter is refused: the press is
acknowledged and a warning logged, the way an unsupported language is.

**Rationale**: Saving the carried state is idempotent. Two dialogs that both show "off" both ask for "on",
so the second press cannot flip the setting back. It also makes a Telegram redelivery of the same update
safe: the update controller asks Telegram to redeliver after a transient failure, and applying the same
target again changes nothing.

**Alternatives considered**: Reading the state and flipping it: a stale or redelivered press would undo
the previous one.

**Callback data limit**: Telegram allows 64 bytes, so a toggle key leaves 2 bytes for `:1`. The guide
says so; no runtime check is added, as for other keys.

## R3. Resolving states before the keyboard is built

**Decision**: `UpdateService` gets a private helper that reads `IsOn(chatId)` for every available toggle,
one after another, and builds the main-screen keyboard with those states. `OpenConfig` and `ShowConfig`
both use it. An exception from `IsOn` is not caught.

**Rationale**: The markup service stays synchronous and knows nothing about chats. Letting the exception
propagate means no message is sent or edited, and `UpdateControllerBase` logs it and alerts the operator
like any other handler error (FR-011). Bots have a handful of toggles at most, so reading them in sequence
is simplest.

**Alternatives considered**: Reading the states in parallel: no measurable gain for a few reads, and
scoped services such as a database service are not guaranteed to be safe for concurrent use.

## R4. Markup signature

**Decision**: `GenerateConfigMarkup(string language, IEnumerable<IConfigButton> buttons,
IReadOnlyDictionary<string, bool> toggleStates)`. The dictionary maps each available toggle's callback key
to its state. For a toggle, the markup service builds the label as `"✅ " + text` or `"❌ " + text` and
the callback data as described in R2; other buttons are unchanged. The markers are private constants of
`MarkupService`. The labels then go through the existing pairing rule, marker included (`✅` and `❌`
count as one text element each, so the marker adds 2).

**Rationale**: One new parameter is the smallest change to the public contract. Its only implementation is
the abstract `MarkupService`, which bots inherit without overriding this method, so bots need no change.

**Alternatives considered**:
- Resolved "button views" (label text plus callback data): moves label building out of the markup service
  and changes more of the contract.
- A `Func<IConfigToggle, bool>` lookup: the same information, harder to set up in tests.

## R5. Routing a toggle press

**Decision**: In `ProcessUpdate`, after the existing availability check and `IsRefusedAsAdminOnly`, a press
whose handler is an `IConfigToggle` goes to a new private `SwitchToggle`. It parses the target, calls
`SetOn(chatId, target)`, logs the switch (user, chat, callback key, new state) and calls `ShowConfig`, which
redraws the main screen with fresh states and answers the callback. Other keys keep their routing.

**Rationale**: Both checks already run for every config button key before routing, so toggles reuse them
unchanged and nothing is duplicated. Saving before drawing means a failed save leaves the message as it was.

**Known behavior**: A double press on the same dialog makes the second redraw identical to the first, and
Telegram rejects an edit that changes nothing. This is the same accepted behavior as double presses on
other dialog buttons; the setting is correct either way.

## R6. Writing a bool chat setting in a bot

**Decision**: The guide's example adds a `bool` property to the bot's chat settings class and two methods
to its database service, built on the existing protected `MongoDbDatabaseService.GetChatSettings<TSettings>`
and `UpdateChatSettings<TSettings>`. The toggle calls those methods.

**Rationale**: It is how bots already keep per-chat data; the platform gets no generic setting store.

## R7. TestBot and the template

**Decision**: TestBot gets no sample toggle: `TestBotChatSettings` has no on/off setting, and inventing one
would add a feature only for the example. The template's `ServiceCollectionExtensions` comment names
`IConfigToggle` next to `IConfigButton`.
