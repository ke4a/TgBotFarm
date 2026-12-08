# Research: Bot Profile Editing

## Repository Findings

- Each bot's dashboard page is `BotDashboard` in BotFarm.Shared. Its narrow column holds the
  Settings, Webhook and Stats cards. The Settings and Webhook cards share a key built from
  `_settingsVersion`, so both are recreated after a settings save.
- `DashboardBotSettings` shows `BotSettingsView`: bot ID, Telegram username, admin chat, emoji,
  webhook secret kind and last change. The bot ID row is the only sign that a token is stored.
  `BotSettingsView.TelegramUsername` is filled by `BotControlCoordinator` from the running bot's
  `Me` and has no reader other than this card. `BotSettingsView.TelegramBotId` is the numeric part
  of the stored token and is known without calling Telegram.
- Dashboard components reach Telegram through `IBotService.Client`, resolved by bot name from
  `IBotRegistry`. `Client` throws `BotNotConfiguredException` while the bot has no usable token.
  It works whether the bot is on or off, because turning a bot off only removes its webhook.
- `ChatInfoDialog` downloads a chat photo with `GetInfoAndDownloadFile` and shows it as a
  `data:image/jpeg;base64,` URL.
- `DashboardComponentBase` provides `LogTelegramFailure` and `GetTelegramFailureMessage`. Dashboard
  messages for failed Telegram calls carry at most the Telegram error code, never exception text;
  the full exception goes to the log.
- `ILocalizationService.GetAvailableLanguages(botName)` lists the bot's language files as locales
  such as `uk-UA`. `BotCommandMenu` registers command menus under the two-letter code
  (`ToLanguageCode`, private) plus one list without a language code.
- `TelegramBotClientFactory` creates clients with default `TelegramBotClientOptions` and a
  25-second request timeout. With default options the client waits and retries by itself when
  Telegram answers "Too Many Requests" with a short wait, and throws `ApiRequestException` (error
  code 429, `Parameters.RetryAfter`) for a longer one.
- Nothing in the dashboard uploads a file from the browser yet. `BrowserFile` and
  `browserFile.js` only stream downloads to the browser.
- `MainLayout` shows a small round logo in the app bar from the `LogoSection` section. `Routes`
  fills it with `img/logo.png` for every page, and `BotDashboard` replaces it with the bot's
  `LogoSrc` image: `img/testbot_logo.png` in TestBot and `img/bottemplate_logo.svg` in the bot
  template. The new-bot scripts tell the developer to replace that file, and the README documents
  `LogoSrc`. The sign-in and setup pages show `img/logo.png` next to the BotFarm name; nothing
  else uses that file. The browser tab icon is a separate file, `img/fav.png`.
- Admin UI strings live in `BotFarm.Shared/AdminLanguages/BotFarm.Shared/{en-US,ru-RU,uk-UA}.json`.
- Tests: bUnit component tests in `tests/BotFarm.Shared.UnitTests/Components`, Core unit tests with
  `FakeHttpMessageHandler` and the TestKit `TelegramBotClientFactory`, and
  `tests/BotFarm.IntegrationTests` with `FakeTelegramApi`, which answers `true` to any method it
  does not model.

## Telegram Bot API Findings

Checked against the documentation shipped with Telegram.Bot 22.10.5.1, the version the solution
references. Every method below is available in that version.

| Purpose | Method | Limits |
|---|---|---|
| Read and set the name | `GetMyName`, `SetMyName` | 0-64 characters |
| Read and set the description | `GetMyDescription`, `SetMyDescription` | 0-512 characters |
| Read and set the short description | `GetMyShortDescription`, `SetMyShortDescription` | 0-120 characters |
| Set and remove the photo | `SetMyProfilePhoto`, `RemoveMyProfilePhoto` | `InputProfilePhotoStatic` takes an image that is uploaded as a new file |
| Read the photo | `GetUserProfilePhotos` with the bot's own ID | Returns sizes to download with `GetInfoAndDownloadFile` |
| Read the ID, username and behaviour settings | `GetMe` | Returns `BotFullInfo` with `CanJoinGroups`, `CanReadAllGroupMessages` and `SupportsInlineQueries` |
| Change the behaviour settings | `SetMySettings` | Settings that are not passed stay as they are |

- Each text method takes a two-letter ISO 639-1 language code. An empty code addresses the value
  shown to users whose language has no dedicated value. An empty text removes the dedicated value
  of the given language.
- The length limits in FR-005 (64, 120, 512) match the library documentation.
- The documentation describes a static profile photo as a JPEG. A PNG uploaded to
  `setMyProfilePhoto` with a real bot was accepted, so Telegram takes both formats.
- The documentation does not say whether `GetMyName` and its siblings return an empty value or the
  default value for a language without a dedicated one. The design below gives the same result in
  both cases, and [quickstart.md](quickstart.md) includes a manual check.
- `GetUserProfilePhotos` called with a real bot's own ID returned the bot's photo in three sizes,
  160, 320 and 640 pixels wide, so a bot can read its own photo.
- `SetMySettings` takes nullable values, among them `canJoinGroups`, `canReadAllGroupMessages` and
  `supportsInlineQueries`. A value that is passed is sent, `false` included, so a setting can be
  switched off; a value that is not passed is left out of the request, and Telegram keeps that
  setting as it is. `canReadAllGroupMessages` is the opposite of group privacy mode: `true` turns
  privacy mode off.
- `SetMySettings` called with a real bot changed all three settings, and `GetMe` reported the new
  values. @BotFather kept showing the earlier values until another setting was changed in @BotFather
  itself, and then showed all of them correctly. `GetMe`, which the editor reads, is the check
  that a change was applied.

## Decisions

### A profile service in BotFarm.Core

**Decision**: Add `IBotProfileService` in BotFarm.Core. It loads the profile, validates and saves
text changes, sets and removes the photo, and writes the audit log. The card and dialog in
BotFarm.Shared only call it. See [contracts/bot-profile.md](contracts/bot-profile.md).

**Rationale**: A save is several Telegram calls with a result per text, validation, a reload and
an audit log. Keeping that in one service makes it testable with a fake HTTP handler and keeps
the components thin, which matches how settings are split between `IBotSettingsService` and its
card.

**Alternatives considered**:

- Calling `IBotService.Client` from the components, as `ChatInfoDialog` does for read-only data:
  rejected because validation, partial results and audit logging would live in UI code and could
  only be tested through bUnit.
- Adding the operations to `BotControlCoordinator`: rejected because profile changes do not touch
  a bot's desired state or its per-bot operation lock, and the coordinator is already large.

### Telegram is the only store

**Decision**: The service stores nothing: no database collection, and no cache of the texts or the
behaviour settings. Every card load reads from Telegram, and every save ends with a reload whose
result is what the card shows. Only the last photo read for each bot is kept, in memory (see the
next decision).

**Rationale**: FR-009 forbids presenting a stored copy as current and re-applying values. Reading
after writing also makes the card show what Telegram actually has when a save is partly refused
(FR-008, SC-003).

**Alternatives considered**:

- Storing the profile in `BotFarmControl` and applying it when a bot is turned on: rejected
  because it would overwrite changes made in @BotFather and add control data without need.
- A short-lived cache of the texts per bot: rejected because a load is a handful of requests
  started only when an administrator opens or refreshes the card.

### The last photo is kept in memory

**Decision**: The service keeps, per bot, the last photo it read together with the Telegram
account it was read for and Telegram's `file_unique_id` of its file. `GetKnownPhoto` gives it
without a request, and the card and the dialog show it while they read the photo again. A read
still asks Telegram which photo the bot has (`GetUserProfilePhotos`) and downloads the file only
when its `file_unique_id` differs from the kept one. A read that finds no photo, and a photo set
or removed through the service, leave nothing kept. A read that fails returns the kept photo. A
photo kept for another Telegram account than the bot's current token is not given.

**Rationale**: Without it the avatar shows the first letter of the name on every page load until
up to three requests have answered, and then switches to the photo. The photo is public, a few
kilobytes per bot, and still checked against Telegram on every load, so a photo changed in
@BotFather replaces the kept one in the same load.

**Alternatives considered**:

- Serving the photo from its own address so the browser caches it: rejected because it needs a
  new endpoint behind the admin sign-in, and the server would still have to ask Telegram, or keep
  its own copy, to know whether the photo changed.
- Storing the photo in the database: rejected because the profile is not application data, and a
  memory copy is rebuilt by the first load after a restart.

### Language entries

**Decision**: The entries are the default entry (empty language code) followed by the distinct
two-letter codes of `GetAvailableLanguages(botName)`, in that order. `BotCommandMenu.ToLanguageCode`
becomes internal and is reused, so the profile and the command menu address the same codes. Each
entry is labelled with the language's name in the admin's language.

**Rationale**: Users then see the profile in the same languages as the bot's messages and command
menu (FR-003).

**Alternatives considered**:

- Letting the administrator type any language code: rejected because texts could be set for
  languages the bot does not speak, with no entry to find them again.

### Fallback detection and what a save sends

**Decision**: A load reads the default entry and, for another entry, that language's values. A
language text counts as its own when it is not empty and differs from the default text; otherwise
it is shown as falling back to the default. A save sends only the texts the administrator changed.
For a language entry, a text that is empty or equal to the default text is sent as empty, which
removes the dedicated value.

**Rationale**: This gives the same display and the same stored result whether Telegram returns an
empty value or the default value for a language without a dedicated one. Sending only changed
texts keeps a language from silently getting dedicated copies of the default texts, which would
stop it from following later changes to the default.

**Alternatives considered**:

- Treating any non-empty value read for a language as its own: rejected because it is wrong if
  Telegram returns the default value for such a language.
- Sending all three texts on every save: rejected because it spends Telegram's name-change
  allowance on unchanged names and can create the dedicated copies described above.

### Save results and refusals

**Decision**: Texts are sent one after another. Each gets its own outcome: saved, refused by
Telegram with the error code and the wait time when Telegram gives one, or not sent because
Telegram could not be reached. A save has one deadline for its write requests; texts not sent
before it passes are reported as not saved. The dashboard shows localized messages: "changed too
often, try again in ..." for error 429, "Telegram refused the value (error N)" otherwise, and
"Telegram could not be reached". The full exception is logged.

**Rationale**: FR-008 needs a result per text. Messages built from the error code and wait time
follow the existing rule that dashboard messages never contain exception text. The deadline bounds
the client's own waiting on short flood limits, so a save cannot hang for minutes.

**Alternatives considered**:

- Showing Telegram's error description: rejected to keep one rule for every Telegram failure on
  the dashboard. The description is in the log.
- Sending the texts in parallel: rejected because results are easier to report in a fixed order
  and three sequential requests are fast enough.
- A dedicated client without automatic retries: rejected because it needs the token outside
  `IBotService`, and the deadline gives the same bound.

### Photo upload

**Decision**: The edit dialog has a Blazor file input. The dialog accepts a file whose content type
is `image/jpeg` or `image/png` and whose size is at most 10 MB, and streams it to the profile
service unchanged. The service checks that the bytes start with the JPEG or PNG signature and are
at most 10 MB before passing them to Telegram. There is no preview before the upload: after it, the
card shows the photo Telegram reports. Removing the photo is a separate confirmed action.

**Rationale**: Telegram accepts both formats, so the file needs no conversion and no script. The
checks are C# code covered by component and unit tests. An image Telegram refuses for another
reason, such as its dimensions, is reported like any other refusal.

**Alternatives considered**:

- Converting the image to JPEG in the browser or on the server: rejected because Telegram accepts
  PNG as it is. Browser conversion would be script without automated tests, and server conversion
  would add an image library.
- Showing a preview before the upload: rejected because it needs script or sends the image back to
  the browser as text, for a step that the photo shown after the upload already covers.
- Trusting the browser's content type alone: rejected because the server must not forward
  arbitrary uploaded bytes.

### Reading the current photo

**Decision**: Load the photo separately from the texts with `GetUserProfilePhotos(botId, limit: 1)`,
download the smallest size that is at least 160 pixels wide, and show it as a data URL. A failed
photo load leaves the texts usable and shows the placeholder.

**Rationale**: It reuses the approach of the chat dialog, and a slow or failed download does not
hold back the rest of the card.

### Card states and the bot ID

**Decision**: A load returns one of three results. Not configured: the bot has no usable token,
and the card says the profile is unavailable and offers no editing (FR-012). Unavailable: Telegram
could not be reached or refused the request, and the card shows the reason, a retry action and the
bot ID from the stored token (FR-016). Loaded: the full profile.

**Rationale**: The bot ID is the numeric part of the token, which `IBotSettingsService` already
exposes without contacting Telegram.

### Settings card

**Decision**: The Settings card drops the bot ID and username rows and gains a Token row that says
whether a token is stored. `BotSettingsView.TelegramUsername` is removed, since no reader is left.
`BotSettingsView.TelegramBotId` stays: the settings dialog uses it for the account-change
confirmation and the profile service uses it for the bot ID. The save confirmation keeps naming
the verified username. `BotDashboard` gives the Profile card the same `_settingsVersion` key as the
Settings and Webhook cards, so it reloads after a token save (FR-015, FR-016).

### Behaviour settings

**Decision**: The edit dialog has three checkboxes: can be added to groups, group privacy mode and
inline mode. A load carries their values in the profile view, from the `GetMe` answer it already
asks for. The dialog's Save sends the changed texts first and then the changed settings through
`SaveSettingsAsync`, which makes one `SetMySettings` request with only the changed values and
reports one outcome for all of them. BotFarm.Core keeps Telegram's meaning,
`CanReadAllGroupMessages`; the dialog turns it into "Group privacy mode" in one place. The
checkboxes are filled when the dialog opens and are not reloaded when the language is switched.
The card does not show the settings.

**Rationale**: The settings belong to the same account as the texts and are changed for the same
reasons, so one editor and one Save keep the administrator in one place. Telegram applies the
request as a whole, so one outcome is all there is to report. Sending only the changed values
leaves a setting changed in @BotFather in the meantime untouched. Privacy mode is the name
administrators know from @BotFather, while the service stays a plain mirror of the Bot API.

**Alternatives considered**:

- Showing the settings on the card: rejected because the card is about what users see of the bot,
  and three more rows would push the Settings card down for values that rarely change.
- A separate save action for the settings, like the photo's: rejected because checkboxes that
  apply at once, or a second Save button, make it unclear what the dialog's Save covers.
- Sending all three values on every save: rejected because it would overwrite a setting changed
  in @BotFather after the dialog was opened.
- Offering every setting `SetMySettings` has: rejected because the others (business connection,
  managed bots, guest and join-request queries, topics and so on) are not used by the bots in the
  farm.

### Audit trail

**Decision**: The service logs an accepted change as information and a refused one as a warning,
each with the bot name, the field names, the language code and the administrator. A change of the
behaviour settings is logged with the changed settings and their new values in place of a language
code. No new metric event is added.

**Rationale**: This matches the settings audit log (FR-013). A profile change does not affect how
a bot runs, so marking it on the monitoring charts adds nothing.

### No logo in the application

**Decision**: Remove the app bar logo: the `LogoSection` outlet in `MainLayout`, its content in
`Routes`, the `LogoSrc` parameter of `BotDashboard`, and the logo images of TestBot and the bot
template. Remove the logo from the sign-in and setup pages, which keep the BotFarm name, and
delete `img/logo.png`. The browser tab icon stays.

**Rationale**: The Profile card shows the bot's real photo right below the app bar, so a second
image kept in the application can only repeat it or differ from it. On the other pages the logo
carries no information. Without it, a bot project needs no image file.

**Alternatives considered**:

- Showing the Telegram photo in the app bar: rejected because the app bar would depend on
  Telegram, need a placeholder and a fallback, and show the same photo twice on one page.
- Keeping the BotFarm logo on every page, or only on the sign-in pages: rejected because it
  serves no purpose there.
