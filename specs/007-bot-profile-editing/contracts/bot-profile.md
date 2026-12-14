# Bot Profile Interaction Contract

## Profile Service

`IBotProfileService` (in `BotFarm.Core.Abstractions`) is the only way the dashboard reads and
changes a bot's profile and behaviour settings. Every call is limited to registered bots and uses that bot's own Telegram
client. No call changes whether the bot is enabled, its webhook or any stored data. Models are in
[data-model.md](../data-model.md).

| Operation | Result |
|---|---|
| `GetLanguages(botName)` | The default entry followed by the bot's languages. Makes no Telegram request. |
| `LoadAsync(botName, languageCode, cancellationToken)` | `BotProfileLoadResult`: `Loaded` with the view for that entry, `NotConfigured`, or `Unavailable` with the bot ID and the failure. |
| `LoadPhotoAsync(botName, cancellationToken)` | The current `BotProfilePhoto`, or nothing when the bot has no photo. When it could not be loaded, what `GetKnownPhoto` gives. Never throws for a Telegram failure. |
| `GetKnownPhoto(botName)` | The `BotProfilePhoto` that `LoadPhotoAsync` last read for the bot's Telegram account, or nothing when none is known. Makes no Telegram request. |
| `SaveTextsAsync(botName, change, cancellationToken)` | `BotProfileSaveResult`: `Rejected` with the problems and nothing sent, `NotConfigured`, or `Completed` with an outcome per changed text and the reloaded profile. |
| `SetPhotoAsync(botName, photo, changedBy, cancellationToken)` | `BotProfileChangeResult`: `Completed` with the outcome for `Photo`, `NotConfigured`, or `Rejected` without a Telegram request when the bytes are not a JPEG or PNG or exceed 10 MB. |
| `RemovePhotoAsync(botName, changedBy, cancellationToken)` | `BotProfileChangeResult`: `Completed` with the outcome for `Photo`, or `NotConfigured`. |
| `SaveSettingsAsync(botName, change, cancellationToken)` | `BotProfileChangeResult`: `NotConfigured` with nothing sent, or `Completed` with the outcome for `Settings`. |

Behavior the callers can rely on:

- `SaveTextsAsync` sends only the texts set in the change, in the order name, short description,
  description, and keeps going after a refusal, so one refused text does not block the others.
- A text that Telegram refused or that was not sent is reported with `Saved` false. The profile in
  a `Completed` result is read from Telegram after the last request, so it never contains a value
  Telegram does not have.
- One deadline covers the write requests of a save. Texts not sent before it passes are reported
  as `TimedOut`. The reload that follows is not under that deadline.
- A save for a language first reads the default texts. When they cannot be read, nothing is sent
  and every changed text is reported as not saved.
- A change with no texts set is `Completed` with no outcomes and makes no write request.
- `LoadAsync` carries the three behaviour settings in the view, from the same `getMe` answer that
  gives the ID and username. A setting that answer does not carry is off.
- `SaveSettingsAsync` sends one request with only the settings set in the change, so the settings
  that are not in the change stay as Telegram has them. A setting switched off is sent as `false`.
  The settings of one change are accepted or refused together and have one outcome.
- A settings change with no setting set is `Completed` as saved, makes no request and is not
  logged.
- `SaveSettingsAsync` has no deadline of its own and does not read the profile again. A refused or
  unsent change is reported in the outcome with the same failures as a text. A caller's
  cancellation is passed on.

## Dashboard

### Profile card

- Each bot's dashboard page shows the Profile card at the top of the narrow column, above the
  Settings card, to the existing authenticated dashboard users.
- While the texts are being read, the card shows placeholders in the shape of a loaded profile: a
  round one for the photo, three lines for the name, @username and bot ID, and the "Short
  description" and "Description" labels with one and three lines under them. The card then keeps
  about the height of a loaded profile, so the cards below it do not move when the texts arrive.
- While the photo is being read, the card and the edit dialog show the photo `GetKnownPhoto`
  gives, and then the one Telegram reports, so a known photo is not replaced by the placeholder on
  each load.
- Loaded: the photo or a placeholder, the name, @username and bot ID, the short description, and
  the description shortened to a few lines with a way to show all of it. The ID and @username can
  be copied and cannot be edited. The card does not show the behaviour settings.
- A language selector lists the default entry and the bot's languages, named in the admin's
  language. Choosing an entry reloads the texts for it; a late answer for an entry that is no longer
  selected is ignored. A text with `IsFallback` true is marked as
  using the default text.
- Not configured: the card says the profile is unavailable until the bot is configured, with no
  actions.
- Unavailable: the card says the profile could not be loaded, shows the bot ID, and offers a retry.
  It shows no texts.
- Refresh reloads the texts and the photo from Telegram.
- The card is recreated after settings are saved from the Settings or Webhook card.

### Edit dialog

- Opens for the entry selected on the card and has the same language selector.
- Three text fields filled with the entry's own texts; a field whose text falls back is empty and
  shows the default text as a hint. Each field has a note on where users see the text, and shows
  its character count against its limit: 64, 120 and 512.
- Below the text fields, a "Behaviour settings" section with three checkboxes, each with a note on
  what it does: "Can be added to groups", "Group privacy mode" and "Inline mode". They start from
  the settings of the profile the dialog opened with. "Group privacy mode" is ticked when
  `CanReadAllGroupMessages` is false, and its note says that the bot then sees only commands,
  replies to it and mentions in groups, and that for a group the bot is already in, a change
  applies after the bot is removed and added again. Below the checkboxes, a note says that
  @BotFather may keep showing the earlier values for some time after a change made here.
- The checkboxes are not per entry: switching the entry keeps what the administrator ticked.
- Save is disabled while a field is over its limit or the default entry's name is empty, and when
  neither a text nor a setting was changed.
- Switching the entry with unsaved texts, or closing the dialog with unsaved texts or settings,
  asks whether to discard them. Unsaved settings alone do not cause the question when the entry is
  switched.
- Save sends the changed texts first, with `SaveTextsAsync`, and then the changed settings, with
  one `SaveSettingsAsync` call that carries only them. The settings are not sent when the text
  change was rejected or the bot is not configured.
- After a save, the dialog reports each text, and the settings as one item, as saved or not saved.
  A refused text keeps the administrator's input in its field and shows the reason; saved texts
  show what Telegram reports. Refused settings keep the administrator's ticks and show the reason
  under the checkboxes. When every changed text and the changed settings were saved, the dialog
  closes and a confirmation names the saved texts and "Behaviour settings"; otherwise it stays
  open and names what was saved and what was not.
- The checkboxes are disabled, like the other inputs, while the dialog saves, loads another entry
  or changes the photo.
- Photo: a file chooser accepting JPEG and PNG up to 10 MB, the chosen file's name and size, and
  an upload action. A file of another type or size is rejected with a message naming the accepted
  formats and size, and no upload starts. After an upload the dialog shows the photo Telegram
  reports. Removing the photo asks for confirmation and says the dashboard cannot bring the photo
  back.

### Failure messages

| Failure | Message |
|---|---|
| `RateLimited` | Changed too often, with the wait time when Telegram gave one. |
| `RefusedByTelegram` | Telegram refused the value, with the error code. |
| `Unreachable`, `TimedOut` | Telegram could not be reached. |

Messages are localized and never contain exception text.

### App bar

- The app bar shows the page title and its actions, and no logo, on every dashboard page.
- `BotDashboard` has no logo parameter. A bot's picture appears only on the Profile card.
- The sign-in and setup pages show the BotFarm name without a logo. The browser tab icon is
  unchanged.

### Settings card

- Shows whether a token is set, the admin chat, the emoji, the webhook secret kind and the last
  change. It does not show the bot ID or the Telegram username.
- The save confirmation of the settings dialog still names the username Telegram reported for a
  verified token.

## Logs

- Accepted change: information log with the bot name, the names of the saved fields, the language
  code and the administrator.
- Refused or unsent change: warning log with the bot name, the field names, the language code, the
  failure kind, the Telegram error code and the administrator, with the exception.
- Accepted settings change: information log with the bot name, the administrator, the field
  `Settings` and the changed settings with their new values, such as `CanJoinGroups=False`.
- Refused or unsent settings change: warning log with the same values, the failure kind and the
  Telegram error code, with the exception.
- Rejected by validation: warning log with the bot name, the field names and the administrator.
- Failed load: error log with the bot name, the Telegram error code and the exception.
- No log contains the bot's token. Text values are not logged. The values of the behaviour
  settings are logged.
