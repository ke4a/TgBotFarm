# Data Model: Bot Profile Editing

## Storage Boundary

Nothing is persisted. A bot's profile is held by Telegram and read through the bot's own client.
The models below exist only in memory for the length of one call or one card render. Bot databases,
the `BotFarmControl` database and backups never contain profile data.

## Entities

### BotProfileLanguage

One entry of the card's language selector.

| Field | Type | Rules |
|---|---|---|
| `Code` | string | Empty for the default entry; otherwise a two-letter lowercase language code. |

The list for a bot is the default entry followed by the distinct codes of the bot's language files,
in the order `ILocalizationService.GetAvailableLanguages` returns them. Two locales with the same
two-letter code give one entry.

### BotProfileText

One of the three texts for the selected entry.

| Field | Type | Rules |
|---|---|---|
| `Value` | string | The text users of the selected language see: the language's own text, or the default text when it has none. Empty when neither exists. |
| `IsFallback` | bool | True when the selected entry is a language and its text is empty or equal to the default text. Always false for the default entry. |

### BotProfileView

What the card shows after a successful load.

| Field | Type | Source |
|---|---|---|
| `BotName` | string | The registered bot. |
| `TelegramBotId` | long | `getMe`. |
| `Username` | string | `getMe`. |
| `Language` | `BotProfileLanguage` | The entry the texts were loaded for. |
| `Name` | `BotProfileText` | `getMyName` for the entry and for the default entry. |
| `ShortDescription` | `BotProfileText` | `getMyShortDescription`, likewise. |
| `Description` | `BotProfileText` | `getMyDescription`, likewise. |
| `Settings` | `BotProfileSettings` | `getMe`. The same for every entry. |

### BotProfileSettings

The bot's behaviour settings as Telegram reports them. The edit dialog shows them; the card does
not.

| Field | Type | Rules |
|---|---|---|
| `CanJoinGroups` | bool | True when the bot can be added to groups. |
| `CanReadAllGroupMessages` | bool | True when the bot receives every message of its groups. False means group privacy mode is on. |
| `SupportsInlineQueries` | bool | True when inline mode is on. |

A value `getMe` does not carry is false.

### BotProfileLoadResult

| Case | Condition | Carries |
|---|---|---|
| `Loaded` | Every request succeeded. | `BotProfileView` |
| `NotConfigured` | The bot has no usable token. | Nothing |
| `Unavailable` | Telegram could not be reached or refused a request. | `TelegramBotId` from the stored token, and a `BotProfileFailure` |

### BotProfilePhoto

The current photo, loaded separately from the texts.

| Field | Type | Rules |
|---|---|---|
| `Jpeg` | bytes | The smallest available size at least 160 pixels wide, or the largest when none is that wide. |

A bot without a photo, and a photo that could not be loaded when none was read before, are both
represented by no value; the card shows the placeholder.

The service keeps the last photo read for each bot in memory, with the Telegram account it was
read for and Telegram's identifier of its file. It is given without a Telegram request, is not
downloaded again while Telegram reports the same file, and is dropped when a read finds no photo
or the photo is set or removed through the service. Nothing of it is stored.

### BotProfileTextChange

A request to change texts of one entry.

| Field | Type | Rules |
|---|---|---|
| `LanguageCode` | string | Empty for the default entry; otherwise a code from the bot's language list. |
| `Name` | string or null | Null means unchanged. |
| `ShortDescription` | string or null | Null means unchanged. |
| `Description` | string or null | Null means unchanged. |
| `ChangedBy` | string | User name of the administrator, for the audit log. |

Validation, applied before anything is sent:

| Rule | Applies to |
|---|---|
| Leading and trailing white space is removed. | Every text |
| Length after trimming, counted as `string.Length`, is at most 64 / 120 / 512 characters. | Name / short description / description |
| Must not be empty after trimming. | Name of the default entry |
| A text that is empty or equal to the current default text is sent as empty. | Texts of a language entry |

A change that breaks a rule is rejected as a whole and nothing is sent.

### BotProfileSaveResult

| Case | Condition | Carries |
|---|---|---|
| `Rejected` | Validation failed. | One `BotProfileProblem` per broken rule, naming the field |
| `NotConfigured` | The bot has no usable token. | Nothing |
| `Completed` | Requests were sent. | One `BotProfileFieldOutcome` per changed text, and the `BotProfileLoadResult` of the reload that followed |

### BotProfileSettingsChange

A request to change behaviour settings of a bot.

| Field | Type | Rules |
|---|---|---|
| `CanJoinGroups` | bool or null | Null means unchanged. |
| `CanReadAllGroupMessages` | bool or null | Null means unchanged. False turns group privacy mode on. |
| `SupportsInlineQueries` | bool or null | Null means unchanged. |
| `ChangedBy` | string | User name of the administrator, for the audit log. |

Only the values that are set are sent, in one request. There is nothing to validate.

### BotProfileChangeResult

The result of changing the photo or the behaviour settings.

| Case | Condition | Carries |
|---|---|---|
| `NotConfigured` | The bot has no usable token. | Nothing |
| `Rejected` | The photo is not a JPEG or PNG file or exceeds 10 MB. Never given for settings. | Nothing; the reason is logged |
| `Completed` | The change was handled. | One `BotProfileFieldOutcome` for `Photo` or `Settings`; settings are saved without a request when no value was set |

### BotProfileFieldOutcome

| Field | Type | Rules |
|---|---|---|
| `Field` | `Name`, `ShortDescription`, `Description`, `Photo` or `Settings` | `Settings` stands for the behaviour settings of one change together. |
| `Saved` | bool | True when Telegram accepted the value. |
| `Failure` | `BotProfileFailure` or null | Set when `Saved` is false. |

### BotProfileFailure

| Field | Type | Rules |
|---|---|---|
| `Kind` | `RateLimited`, `RefusedByTelegram`, `Unreachable` or `TimedOut` | `RateLimited` is Telegram error 429. `TimedOut` means the save's deadline passed before the request was sent or answered. |
| `ErrorCode` | int or null | Telegram's error code, when Telegram answered. |
| `RetryAfter` | duration or null | The wait Telegram gave, when it gave one. |

### Photo upload

| Rule | Where checked |
|---|---|
| The chosen file's content type is `image/jpeg` or `image/png` and its size is at most 10 MB. | Edit dialog, before the upload starts |
| The received bytes start with the JPEG or PNG signature and are at most 10 MB. | Profile service, before the Telegram request |

The file is passed to Telegram unchanged.

Setting and removing the photo each return a `BotProfileChangeResult`: a `BotProfileFieldOutcome`
for `Photo`, or a report that the bot is not configured or that the upload was rejected.

## Changes to Existing Models

### BotSettingsView

`TelegramUsername` is removed. `HasToken` drives the Settings card's Token row. `TelegramBotId`
stays and supplies the bot ID of `BotProfileLoadResult.Unavailable`.
