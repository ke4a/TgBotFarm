---

description: "Task list for Bot Profile Editing"
---

# Tasks: Bot Profile Editing

**Input**: Design documents from `/specs/007-bot-profile-editing/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/bot-profile.md](./contracts/bot-profile.md), [quickstart.md](./quickstart.md)

**Tests**: Included. Constitution principle III requires focused behavior tests for every change.
Unit tests answer Telegram requests with the TestKit `FakeHttpMessageHandler`; component tests use
bUnit with a substitute `IBotProfileService`; the host test uses `FakeTelegramApi`. No test calls
Telegram. Each test task follows the implementation it covers, so the solution builds after every
task.

**Organization**: Tasks are grouped by user story. User Story 1 delivers the card and the editor
for the default texts. User Stories 2 and 3 each extend that card and editor and do not depend on
each other. User Story 4 removes the logo and does not depend on the profile service.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: Which user story the task belongs to (US1–US4)

## Path Conventions

The repository's own layout: `BotFarm.Core/`, `BotFarm.Shared/`, `BotFarm/` (host), `tests/<project>/`.

## Component Map

- `BotProfileService` (`IBotProfileService`): every Telegram call for the profile, through the
  bot's own `IBotService.Client` resolved from `IBotRegistry`. It keeps no state between calls.
- `BotProfileRules`: the length limits, trimming, validation, the language list, the fallback rule
  and the photo checks. Pure functions, no I/O.
- `DashboardBotProfile`: the Profile card on each bot's dashboard page.
- `BotProfileDialog`: the editor, with the photo upload through a Blazor file input.
- `DashboardBotSettings`: loses the bot ID and username rows and gains a Token row.
- `MainLayout`, `Routes` and `BotDashboard`: lose the app bar logo (`LogoSection`, `LogoSrc`). The
  sign-in and setup pages lose theirs.

---

## Phase 1: Setup (Types and Contract)

- [X] T001 [P] Add `BotProfileLanguage(Code)`, `BotProfileText(Value, IsFallback)` and `BotProfileView` (fields from data-model.md) as records in `BotFarm.Core/Models/BotProfileView.cs`.
- [X] T002 [P] Add `BotProfileFailureKind` (`RateLimited`, `RefusedByTelegram`, `Unreachable`, `TimedOut`), `BotProfileFailure(Kind, ErrorCode, RetryAfter)`, `BotProfileField` (`Name`, `ShortDescription`, `Description`, `Photo`) and `BotProfileFieldOutcome(Field, Saved, Failure)` in `BotFarm.Core/Models/BotProfileFailure.cs`.
- [X] T003 [P] Add `BotProfileLoadResult` as a closed record hierarchy (`Loaded(View)`, `NotConfigured`, `Unavailable(TelegramBotId, Failure)`), following the private-constructor pattern of `TelegramTokenVerification`, in `BotFarm.Core/Models/BotProfileLoadResult.cs`.
- [X] T004 [P] Add `BotProfileTextChange` (`LanguageCode`, nullable `Name`, `ShortDescription`, `Description`, `ChangedBy`), `BotProfileProblemKind` (`TooLong`, `NameRequired`, `UnknownLanguage`), `BotProfileProblem(Field, Kind)` and the closed hierarchy `BotProfileSaveResult` (`Rejected(Problems)`, `NotConfigured`, `Completed(Outcomes, Profile)`) in `BotFarm.Core/Models/BotProfileSaveResult.cs`.
- [X] T005 Add `IBotProfileService` with `GetLanguages` and `LoadAsync` as specified in contracts/bot-profile.md, in `BotFarm.Core/Abstractions/IBotProfileService.cs`. Doc comments state the contract only.

---

## Phase 2: Foundational (Loading the Profile)

**Purpose**: The rules and the service that reads a profile. Every user story builds on them.

- [X] T006 Add `BotProfileRules` in `BotFarm.Core/Services/BotProfileRules.cs`: the limits `MaxNameLength = 64`, `MaxShortDescriptionLength = 120`, `MaxDescriptionLength = 512`; `Normalize` that trims a text; and `Validate(change, languages)` that returns a `BotProfileProblem` for each text longer than its limit after trimming, measured with `string.Length`, for an empty default-entry name, and for a `LanguageCode` not in `languages`.
- [X] T007 [P] Add `tests/BotFarm.Core.UnitTests/Services/BotProfileRulesTests.cs`: a text at its limit passes and one character more is `TooLong` for each field; trimming happens before the length check; an empty or blank default name is `NameRequired`; an empty language name is allowed; an unlisted language code is `UnknownLanguage`; a change with no texts set has no problems.
- [X] T008 Add `BotProfileService` in `BotFarm.Core/Services/BotProfileService.cs` implementing `IBotProfileService`. `GetLanguages` returns only the default entry (empty code). `LoadAsync` rejects a code that is not in `GetLanguages` with `ArgumentException`, returns `NotConfigured` when `IBotService.Client` throws `BotNotConfiguredException`, and otherwise runs `GetMe`, `GetMyName`, `GetMyShortDescription` and `GetMyDescription` in parallel and returns `Loaded`. Any failed request gives `Unavailable` with `IBotSettingsService.GetView(botName).TelegramBotId` and a `BotProfileFailure` mapped in one private method: `ApiRequestException` with error code 429 is `RateLimited` with `Parameters.RetryAfter` as a duration, any other `ApiRequestException` is `RefusedByTelegram` with its error code, and `RequestException`, `HttpRequestException` and a request timeout are `Unreachable`. A failed load is logged as an error with the bot name, the error code and the exception.
- [X] T009 Register `BotProfileService` as the singleton `IBotProfileService` next to `IBroadcastService` in `BotFarm.Core/Extensions/ServiceCollectionExtensions.cs`.
- [X] T010 Add `tests/BotFarm.Core.UnitTests/Services/BotProfileServiceLoadTests.cs`: a load returns the ID and username from `getMe` and the three texts; the four requests use an empty language code; a bot without a token gives `NotConfigured` and sends nothing; a network failure gives `Unavailable` with the stored bot ID and `Unreachable`; a Telegram error gives `RefusedByTelegram` with its code; error 429 gives `RateLimited` with the wait; a failed load logs the exception; a second load requests Telegram again, so nothing is cached; no request changes the webhook.

**Checkpoint**: The service resolves from DI and loads a bot's default profile.

---

## Phase 3: User Story 1 - Edit the bot's texts (Priority: P1) 🎯 MVP

**Goal**: A Profile card shows the bot's ID, @username, name, short description and description,
and an editor changes the three texts. The Settings card shows only stored settings.

**Independent Test**: Open a configured bot's dashboard page, change its short description, save,
and verify the bot's profile in a Telegram client shows the new text and the card still shows it
after the page is reloaded.

- [X] T011 [US1] Add `SaveTextsAsync` to `BotFarm.Core/Abstractions/IBotProfileService.cs` as specified in contracts/bot-profile.md and implement it in `BotFarm.Core/Services/BotProfileService.cs`: return `NotConfigured` for a bot without a token; validate with `BotProfileRules` and return `Rejected` without sending; send only the texts set in the change, trimmed, in the order name, short description, description, with `SetMyName`, `SetMyShortDescription` and `SetMyDescription`; continue after a refusal; give every text a `BotProfileFieldOutcome`; put the write requests under one 30-second deadline with a linked `CancellationTokenSource` and report texts not sent or not answered before it as `TimedOut`; then call `LoadAsync` with the caller's token, outside that deadline, and return `Completed`. Log accepted texts as information and refused or unsent ones as a warning with the exception, each with the bot name, the field names, the language code and `ChangedBy`; log a rejection as a warning. Never log a text value.
- [X] T012 [US1] Add `tests/BotFarm.Core.UnitTests/Services/BotProfileServiceSaveTests.cs`: only changed texts are sent, trimmed, in order; an invalid change sends nothing and returns the problems; a refused name does not stop the description from being saved, and the result reports one refused and one saved; error 429 on the name gives `RateLimited` with the wait; the returned profile is what Telegram reports after the save, not what was submitted; a change with no texts sends no write request; a passed deadline reports the remaining texts as `TimedOut` and the profile is still reloaded; accepted and refused changes are logged with bot, fields, language and administrator and without text values; the log contains no token; no request changes the webhook.
- [X] T013 [P] [US1] Add `BotProfileFailureText` in `BotFarm.Shared/Utilities/BotProfileFailureText.cs`: turns a `BotProfileFailure` into the localized message of contracts/bot-profile.md ("changed too often" with the wait as hours and minutes when given, "Telegram refused the value" with the error code, "Telegram could not be reached" for `Unreachable` and `TimedOut`), and add its tests in `tests/BotFarm.Shared.UnitTests/Utilities/BotProfileFailureTextTests.cs`.
- [X] T014 [US1] Add the `BotProfile.*`, `BotProfileDialog.*` and `BotSettings.Token*` strings (card title, field labels, the note on where each text appears, not configured, unavailable, retry, copy actions, show more and less, editor title, counters, saved and not-saved messages, the failure messages, discard confirmation, "Set" and "Not set") to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T015 [US1] Add the card `BotFarm.Shared/Components/DashboardBotProfile.razor` and `.razor.cs`, deriving from `DashboardComponentBase`. Loaded: name, @username and bot ID with copy buttons, short description, and the description shortened to three lines with show more and less. Not configured: the unavailable message and no actions. Unavailable: the failure message from `BotProfileFailureText`, the bot ID and a retry. A refresh button reloads from Telegram; a pencil button opens `BotProfileDialog` and reloads when it closes. Starting a load cancels the one in progress, and requests are cancelled when the card is disposed.
- [X] T016 [US1] Add the editor `BotFarm.Shared/Components/BotProfileDialog.razor` and `.razor.cs` with a static `ShowAsync` like `BotSettingsDialog`. Three fields filled from the loaded view, each with its note on where users see the text and a counter against 64, 120 and 512. Save is disabled while a field is over its limit, the default name is empty, or nothing changed. Save sends only changed fields with the administrator's name from `AuthenticationStateProvider.GetUserNameAsync`. After a save, each text is reported as saved or not saved; a refused text keeps the typed input and shows its failure message; saved texts show what Telegram reports; when every changed text was saved, the dialog closes and a snackbar names the saved texts; otherwise it stays open. Closing with unsaved changes asks whether to discard them.
- [X] T017 [US1] In `BotFarm.Shared/Components/BotDashboard.razor`, add `DashboardBotProfile` as the first card of the narrow column with the key `(nameof(DashboardBotProfile), _settingsVersion)`, so it is recreated after a settings save.
- [X] T018 [US1] In `BotFarm.Shared/Components/DashboardBotSettings.razor`, remove the bot ID and username rows and add a Token row that shows "Set" or "Not set" from `View.HasToken`. Remove `TelegramUsername` from `BotFarm.Core/Models/BotSettingsView.cs` and stop filling it in `BotFarm.Core/Services/BotControlCoordinator.cs`. Remove the `BotSettings.BotId` and `BotSettings.Username` strings from the three files in `BotFarm.Shared/AdminLanguages/BotFarm.Shared/` when no reader is left. In the same task, update the tests that use the removed rows or property, so every project builds: `tests/BotFarm.Shared.UnitTests/Components/DashboardBotSettingsTests.cs` (Token row, no ID or username), `tests/BotFarm.Core.UnitTests/Services/BotControlCoordinatorSettingsTests.cs`, `tests/BotFarm.Core.UnitTests/Services/BotSettingsProviderTests.cs` and `tests/BotFarm.IntegrationTests/Host/BotSettingsStartupTests.cs` (no `TelegramUsername` on the view; the save result still carries the verified username).
- [X] T019 [P] [US1] Add the Profile card and editor styles (header with avatar placeholder, note text, clamped description, counters) to `BotFarm/wwwroot/css/site.css`.
- [X] T020 [P] [US1] Add `tests/BotFarm.Shared.UnitTests/Components/DashboardBotProfileTests.cs`: the loaded card shows ID, username and the three texts, and no notes; not configured shows the message and no actions; unavailable shows the reason, the bot ID and a retry, and no texts; retry and refresh load again; the card reloads after the dialog closes.
- [X] T021 [P] [US1] Add `tests/BotFarm.Shared.UnitTests/Components/BotProfileDialogTests.cs`: fields start with the loaded texts and show their notes; a text over its limit shows the count and disables Save; an empty default name disables Save; nothing changed disables Save; only changed fields are submitted, with the administrator's name; a fully saved change closes the dialog and a snackbar names the saved texts; a partly refused save keeps the dialog open, keeps the refused input and names saved and refused texts; closing with unsaved changes asks first.
- [X] T022 [US1] Update `tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs`: the Profile card is the first card of the narrow column and is recreated after a settings save.

**Checkpoint**: The default texts can be viewed and edited from the dashboard. This is the MVP.

---

## Phase 4: User Story 2 - Give each language its own texts (Priority: P1)

**Goal**: The card and editor work per language, with texts that fall back to the default entry.

**Independent Test**: For a bot with English, Russian and Ukrainian language files, set a Ukrainian
short description, then verify a Telegram client set to Ukrainian shows it and a client set to a
language without its own text shows the default one.

- [X] T023 [US2] Make `ToLanguageCode` internal in `BotFarm.Core/Services/BotCommandMenu.cs`. In `BotFarm.Core/Services/BotProfileRules.cs`, add `GetLanguages(locales)` that returns the default entry followed by one entry per distinct two-letter code, in input order; `ToText(own, defaultText)` that marks a language text as fallback when it is empty or equal to the default text; and `ToStoredValue(text, defaultText)` that returns an empty string for a language text that is empty or equal to the default text.
- [X] T024 [US2] In `BotFarm.Core/Services/BotProfileService.cs`, make `GetLanguages` use `ILocalizationService.GetAvailableLanguages(botName)` and `BotProfileRules.GetLanguages`. For a language entry, `LoadAsync` reads the default texts and the language's texts in parallel and builds each `BotProfileText` with `ToText`; `SaveTextsAsync` reads the default texts first and sends `ToStoredValue` for each changed text with the language code. When the default texts cannot be read, nothing is sent and every changed text is reported as not saved with that failure.
- [X] T025 [US2] Extend `tests/BotFarm.Core.UnitTests/Services/BotProfileRulesTests.cs`, `BotProfileServiceLoadTests.cs` and `BotProfileServiceSaveTests.cs`: `en-US`, `ru-RU`, `uk-UA` give default, `en`, `ru`, `uk`; two locales with one code give one entry; a language text is fallback when Telegram returns an empty value and also when it returns the default text; a different text is the language's own; a language load requests both the empty code and the language code; saving a language text equal to the default sends an empty value; clearing a language name is allowed and sends an empty value; saving for an unlisted code is rejected; when the default texts cannot be read, a language save sends nothing and reports every text as not saved.
- [X] T026 [US2] Add the language strings (selector label, "Default", "Uses the default text", the discard question for switching language) to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T027 [US2] In `BotFarm.Shared/Components/DashboardBotProfile.razor` and `.razor.cs`, add a language selector in the card header listing `GetLanguages`, with the default entry first and each language named by `CultureInfo.DisplayName` of its two-letter code in the admin's language, without a region. Choosing an entry cancels a load in progress and loads the texts for it; an answer for an entry that is no longer selected is ignored. A text with `IsFallback` true is marked as using the default text. The selector is hidden when the bot is not configured.
- [X] T028 [US2] In `BotFarm.Shared/Components/BotProfileDialog.razor` and `.razor.cs`, open for the card's selected entry and add the same selector. For a language entry, a field whose text falls back starts empty with the default text as placeholder, and an empty name is allowed. Switching the entry with unsaved changes asks whether to discard them, then loads the chosen entry.
- [X] T029 [P] [US2] Extend `tests/BotFarm.Shared.UnitTests/Components/DashboardBotProfileTests.cs`: the selector lists default then the bot's languages; choosing a language loads that entry; choosing a second language before the first has loaded shows only the second language's texts; fallback texts are marked and own texts are not; no selector when not configured.
- [X] T030 [P] [US2] Extend `tests/BotFarm.Shared.UnitTests/Components/BotProfileDialogTests.cs`: the dialog opens for the card's entry; a fallback field is empty with the default as placeholder; a language entry can be saved with an empty name; the change carries the language code; switching entry with unsaved changes asks first and keeps the entry when declined.

**Checkpoint**: Texts can be set and cleared per language, and fallback is visible.

---

## Phase 5: User Story 3 - Change the profile photo (Priority: P2)

**Goal**: The card shows the bot's photo, and the editor uploads a new one or removes it.

**Independent Test**: Upload a square image for a configured bot and verify a Telegram client shows
it as the bot's photo; then remove it and verify the client shows the default placeholder.

- [X] T031 [US3] With a test bot's token, call `getUserProfilePhotos` with the bot's own ID and confirm it returns the bot's photo. Record the result in `specs/007-bot-profile-editing/research.md` under Telegram Bot API Findings. If no photo is returned, stop and revise User Story 3, scenario 1, in `specs/007-bot-profile-editing/spec.md` before continuing.
- [X] T032 [US3] Add `BotProfilePhoto(Jpeg)`, `BotProfilePhotoProblem` (`UnsupportedFormat`, `TooLarge`) and the closed hierarchy `BotProfilePhotoResult` (`Completed(Outcome)`, `NotConfigured`, `Rejected(Problem)`) in `BotFarm.Core/Models/BotProfilePhoto.cs`.
- [X] T033 [US3] In `BotFarm.Core/Services/BotProfileRules.cs`, add `MaxPhotoBytes` (10 MB), `IsSupportedPhoto` (the bytes start with the JPEG signature `FF D8 FF` or the PNG signature `89 50 4E 47 0D 0A 1A 0A`) and `PickPhotoSize` (the smallest size at least 160 pixels wide, else the largest). Add `LoadPhotoAsync`, `SetPhotoAsync` and `RemovePhotoAsync` to `BotFarm.Core/Abstractions/IBotProfileService.cs` as specified in contracts/bot-profile.md, and in `BotFarm.Core/Services/BotProfileService.cs` implement `LoadPhotoAsync` with `GetUserProfilePhotos(botId, limit: 1)` and `GetInfoAndDownloadFile`, returning nothing when there is no photo or a request fails (logged as a warning with the exception); `SetPhotoAsync`, which rejects bytes that are not a JPEG or PNG or exceed the limit before any request and otherwise passes them unchanged to `SetMyProfilePhoto` in an `InputProfilePhotoStatic`; and `RemovePhotoAsync` with `RemoveMyProfilePhoto`. Both changes return the `Photo` outcome with the failure mapping of T008 and are logged like text changes.
- [X] T034 [US3] Add `tests/BotFarm.Core.UnitTests/Services/BotProfileServicePhotoTests.cs` and extend `BotProfileRulesTests.cs`: the size picker chooses the smallest size of at least 160 pixels and the largest when none is; a bot without a photo and a failed download both give no photo and do not throw; bytes that are neither JPEG nor PNG, and bytes over 10 MB, are rejected without a request; a JPEG and a PNG are each uploaded unchanged as a new file; a refusal and error 429 are reported in the outcome; a bot without a token gives `NotConfigured`; changes are logged with the administrator.
- [X] T035 [US3] Add the photo strings (choose, upload, remove, the accepted formats and size message, the removal confirmation saying the dashboard cannot bring the photo back, saved and removed messages) to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`.
- [X] T036 [US3] In `BotFarm.Shared/Components/BotProfileDialog.razor` and `.razor.cs`, add a photo section: an `InputFile` accepting JPEG and PNG, the chosen file's name and size, an upload action, and a remove action. A file whose content type is not `image/jpeg` or `image/png`, or whose size is over 10 MB, shows the formats and size message and starts no upload. Upload opens the file's stream with a 10 MB limit and calls `SetPhotoAsync` with the administrator's name; remove confirms first and calls `RemovePhotoAsync`. A rejected or failed change shows its message. After an accepted change the dialog shows the photo from `LoadPhotoAsync`.
- [X] T037 [US3] In `BotFarm.Shared/Components/DashboardBotProfile.razor` and `.razor.cs`, load the photo with `LoadPhotoAsync` separately from the texts and show it in the header as a `data:image/jpeg;base64,` avatar, or the placeholder with the name's first letter. A slow or missing photo does not delay the texts. The photo reloads on refresh and after the dialog closes.
- [X] T038 [P] [US3] Extend `tests/BotFarm.Shared.UnitTests/Components/DashboardBotProfileTests.cs` and `BotProfileDialogTests.cs`: the card shows the photo when there is one and the placeholder otherwise, and shows texts before the photo arrives; a file of another content type and a file over 10 MB each show the formats and size message and call no service; a JPEG and a PNG are uploaded with the administrator's name; a refused upload shows the failure message; after an accepted upload the dialog shows the reloaded photo; remove asks first and does nothing when declined.

**Checkpoint**: The whole profile can be managed from the dashboard.

---

## Phase 6: User Story 4 - One picture of the bot (Priority: P3)

**Goal**: No page shows a logo, and a bot needs no logo file.

**Independent Test**: Open the main dashboard, the health page and a bot's page and verify the top
bar shows the page title and no logo; open the sign-in page and verify it shows the BotFarm name
and no logo; create a bot from the template and verify no logo file is created or asked for.

- [X] T039 [US4] Remove the `MudAvatar` with the `LogoSection` outlet from `BotFarm.Shared/MainLayout.razor`, the `LogoSection` content from `BotFarm/Routes.razor`, the `Routes.LogoAlt` string from `BotFarm/AdminLanguages/BotFarm/en-US.json`, `ru-RU.json` and `uk-UA.json`, and the `.app-logo` rule from `BotFarm/wwwroot/css/site.css`.
- [X] T040 [US4] Extend `tests/BotFarm.Shared.UnitTests/Components/MainLayoutTests.cs`: the app bar renders the title and its actions and no image.
- [X] T041 [US4] Remove the `LogoSrc` parameter, its `LogoSection` content and the logo mention in the `BotName` comment from `BotFarm.Shared/Components/BotDashboard.razor`. In the same task, so every project builds: drop `LogoSrc` from `TestBot/Pages/TestBotDashboard.razor`, delete `TestBot/wwwroot/img/testbot_logo.png` and its `Content` item in `TestBot/TestBot.csproj`; drop `LogoSrc` from `templates/BotFarm.Bot/BotTemplate/Pages/BotTemplateDashboard.razor` and delete `templates/BotFarm.Bot/BotTemplate/wwwroot/img/bottemplate_logo.svg` with any reference to it in `templates/BotFarm.Bot/BotTemplate/BotTemplate.csproj` and `templates/BotFarm.Bot/.template.config/template.json`; and remove the logo cases and the logo outlet from `tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs` and `tests/TestBot.UnitTests/Pages/TestBotDashboardTests.cs`.
- [X] T042 [P] [US4] Remove the "replace the logo" step from the instructions printed by `scripts/new-bot.sh` and `scripts/new-bot.ps1`, and renumber the steps that follow it.
- [X] T043 [US4] Remove the logo image from the `account-brand` block of `BotFarm/Pages/Account/Login.cshtml` and `BotFarm/Pages/Account/Setup.cshtml`, keeping the BotFarm name; remove the `.account-brand img` rule from `BotFarm/wwwroot/css/account.css`; and delete `BotFarm/wwwroot/img/logo.png`, which nothing uses after T039. Keep `BotFarm/wwwroot/img/fav.png`. Extend `tests/BotFarm.IntegrationTests/Host/AdminSignInTests.cs` and `tests/BotFarm.IntegrationTests/Host/InitialSetupTests.cs`: each page shows the BotFarm name and contains no image.

**Checkpoint**: No page shows a logo, and bots carry no image file.

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T044 In `tests/BotFarm.IntegrationTests/Support/FakeTelegramApi.cs`, model the profile methods per bot: `getMyName`, `getMyShortDescription` and `getMyDescription` return the value stored for the requested language code, `setMyName`, `setMyShortDescription` and `setMyDescription` store it, `getUserProfilePhotos` returns the stored photo or none, and `setMyProfilePhoto` and `removeMyProfilePhoto` change it.
- [X] T045 Add `tests/BotFarm.IntegrationTests/Host/BotProfileTests.cs`: `IBotProfileService` resolved from the running host lists the default entry and TestBot's languages; a saved default text and a saved language text are read back; a bot without settings gives `NotConfigured`; the bot's enabled state and webhook requests are unchanged after a load and a save.
- [X] T046 [P] Update `README.md`: describe the Profile card in the bot settings section (what each text is for, how languages fall back to the default texts, the photo formats, what still has to be changed in @BotFather), remove the placeholder logo, the "Replace the logo" step and the `LogoSrc` parameter from the bot creation and `BotDashboard` sections, and correct the Getting Started steps and the settings text that say the settings card shows the bot's Telegram username.
- [X] T047 Run `dotnet test tests/BotFarm.Core.UnitTests`, `dotnet test tests/BotFarm.Shared.UnitTests`, `dotnet test tests/BotFarm.UnitTests`, `dotnet test tests/TestBot.UnitTests` and `dotnet test tests/BotFarm.IntegrationTests`, and fix what fails.
- [ ] T048 Run the manual validation in `specs/007-bot-profile-editing/quickstart.md`, sections 2 to 8. Record in `specs/007-bot-profile-editing/research.md`, under Telegram Bot API Findings, what Telegram returns for a language without its own text.

---

## Phase 8: Behaviour settings

**Goal**: The editor shows and changes whether the bot can be added to groups, its group privacy mode and its inline mode.

**Independent Test**: Change each of the three settings in the editor and verify it after the card is refreshed and the editor reopened; change one in @BotFather and verify the editor shows it after the card is refreshed and the editor reopened (quickstart.md section 8).

- [X] T049 Set Telegram.Bot to 22.10.5.1 in `Directory.Packages.props`, whose `SetMySettings` takes nullable values, and confirm with a scratch program that a setting passed as `false` is sent and a setting that is not passed is left out of the request.
- [X] T050 Add `BotFarm.Core/Models/BotProfileSettings.cs` with `BotProfileSettings`, `BotProfileSettingsChange` and `BotProfileSettingsResult`, add `Settings` to `BotProfileView` in `BotFarm.Core/Models/BotProfileView.cs` and the `Settings` value to `BotProfileField` in `BotFarm.Core/Models/BotProfileFailure.cs`.
- [X] T051 In `BotFarm.Core/Abstractions/IBotProfileService.cs` and `BotFarm.Core/Services/BotProfileService.cs`, fill the view's settings from the `GetMe` answer of `LoadAsync` and add `SaveSettingsAsync`: one `SetMySettings` request with only the values set in the change, nothing sent for an empty change or a bot that is not configured, the failure in the outcome, and an audit log entry with the bot, the administrator and the changed settings with their new values.
- [X] T052 [P] Add `tests/BotFarm.Core.UnitTests/Services/BotProfileServiceSettingsTests.cs`: a load carries the three values from `getMe`, a missing one as false; only changed values are sent, in one request, and a value switched off is sent as `false`; an empty change sends nothing; refusal, error 429 and an unreachable Telegram are reported in the outcome; not configured sends nothing; accepted and refused changes are logged with the settings, the exception on refusal and no token; a caller's cancellation throws and logs nothing; no request changes the webhook. Give the views expected in `BotProfileServiceLoadTests.cs` and `BotProfileServiceSaveTests.cs` their settings.
- [X] T053 In `BotFarm.Shared/Components/BotProfileDialog.razor` and `.razor.cs`, add the "Behaviour settings" section below the text fields: three checkboxes with notes, filled from the opened profile, privacy mode as the opposite of `CanReadAllGroupMessages`, kept when the language is switched and disabled while the dialog is busy. Save sends the changed texts and then the changed settings, reports the settings as one item, keeps the ticks when they are refused, and closes only when every changed text and the changed settings were saved. Closing with unsaved settings asks before discarding.
- [X] T054 [P] Add the `BotProfileDialog.Settings*` strings to `BotFarm.Shared/AdminLanguages/BotFarm.Shared/en-US.json`, `ru-RU.json` and `uk-UA.json`, and the styles of the section to `BotFarm/wwwroot/css/site.css`.
- [X] T055 [P] In `tests/BotFarm.Shared.UnitTests/Components/BotProfileDialogTests.cs`, cover the checkboxes: starting values with privacy mode inverted, Save enabled by a tick, only changed settings submitted with the administrator's name and privacy mode inverted, texts and settings saved together, refused settings, not configured, a failing save, the discard question on closing, ticks kept when the language is switched, and disabled while busy. In `tests/BotFarm.Shared.UnitTests/Components/DashboardBotProfileTests.cs`, check that the card shows none of the three settings.
- [X] T056 In `tests/BotFarm.IntegrationTests/Support/FakeTelegramApi.cs`, make `getMe` report the three settings per bot and `setMySettings` store the ones it is given; in `tests/BotFarm.IntegrationTests/Host/BotProfileTests.cs`, check that a saved setting is read back and the settings not in the change stay as they are.
- [X] T057 [P] Update `README.md`, section "Bot profile": the three settings in the editor, the note on group privacy mode and groups the bot is already in, and the list of what is changed in @BotFather only.
- [X] T058 Update `specs/007-bot-profile-editing/spec.md`, `plan.md`, `research.md`, `data-model.md`, `contracts/bot-profile.md` and `quickstart.md` for the behaviour settings.
- [X] T059 Run `dotnet build BotFarm.sln`, `dotnet test tests/BotFarm.Core.UnitTests`, `dotnet test tests/BotFarm.Shared.UnitTests`, `dotnet test tests/BotFarm.UnitTests`, `dotnet test tests/TestBot.UnitTests` and `dotnet test tests/BotFarm.IntegrationTests`, and fix what fails.

**Checkpoint**: The three settings can be read and changed in the editor, and the card is unchanged.

---

## Phase 9: Photo kept in memory

**Goal**: The card and the editor show a bot's photo at once on every load after the first, and the photo file is downloaded only when Telegram reports another one.

**Independent Test**: Reload a bot's page and verify the photo is there without the placeholder showing first; change the photo in @BotFather, reload, and verify the new photo replaces the earlier one (quickstart.md section 4).

- [X] T060 In `BotFarm.Core/Abstractions/IBotProfileService.cs`, add `GetKnownPhoto(botName)` and say in the contract of `LoadPhotoAsync` that a failed read gives the known photo.
- [X] T061 In `BotFarm.Core/Services/BotProfileService.cs`, keep the last photo read per bot in memory with the Telegram account and the file's `file_unique_id`; skip the download when Telegram reports the same file; drop the kept photo when a read finds none and when a photo is set or removed; return the kept photo when a read fails; never give a photo kept for another Telegram account.
- [X] T062 [P] In `tests/BotFarm.Core.UnitTests/Services/BotProfileServicePhotoTests.cs`, cover: the same photo is not downloaded again, another photo is, a failed read returns the photo read before, and what `GetKnownPhoto` gives before a read, after a read, after a read without a photo, after an accepted and a refused change, for another account's token and without a usable token.
- [X] T063 In `BotFarm.Shared/Components/DashboardBotProfile.razor.cs` and `BotProfileDialog.razor.cs`, show the known photo while the photo is read and then what Telegram reports, with tests in `tests/BotFarm.Shared.UnitTests/Components/DashboardBotProfileTests.cs` and `BotProfileDialogTests.cs`.
- [X] T064 Update `README.md` and `specs/007-bot-profile-editing/spec.md`, `plan.md`, `research.md`, `data-model.md`, `contracts/bot-profile.md` and `quickstart.md` for the kept photo, then run the build and all five test projects.

**Checkpoint**: A known photo is shown without the placeholder first, and a changed photo still appears in the same load.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: T001–T004 in parallel, then T005.
- **Foundational (Phase 2)**: after Phase 1. T006 before T007 and T008; T008 before T009 and T010.
- **User Story 1 (Phase 3)**: after Phase 2.
- **User Story 2 (Phase 4)** and **User Story 3 (Phase 5)**: each after Phase 3, in either order.
  Both edit `BotProfileService.cs`, `BotProfileRules.cs`, the card, the dialog and the three
  language files, so do them one after the other, not at the same time.
- **User Story 4 (Phase 6)**: after Phase 3, because T041 edits `BotDashboard.razor` and
  `BotDashboardRenderTests.cs`, which User Story 1 also edits. It does not depend on User Stories 2
  and 3.
- **Polish (Phase 7)**: T044–T045 after the stories they cover; T046 after the stories it
  describes; T047 and T048 last.
- **Behaviour settings (Phase 8)**: after Phase 5, because it edits the service, the dialog and
  the fake Telegram API that User Stories 1 to 3 build. T049 → T050 → T051; T053 follows T051;
  T052 and T055 follow the code they cover; T056 follows T051; T057 and T058 follow T053; T059
  last.

### Within Each Story

- **US1**: T011 → T012. T014 before T015 and T016. T015 and T016 before T017. T018 is independent
  of T015–T017. T020 follows T015, T021 follows T016, T022 follows T017.
- **US2**: T023 → T024 → T025. T026 before T027 and T028. T029 follows T027, T030 follows T028.
- **US3**: T031 first. T032 → T033 → T034. T035 before T036. T037 follows T033. T038 follows T036
  and T037.
- **US4**: T039 → T040. T043 follows T039. T041 and T042 are independent of them.

### Parallel Opportunities

- T001, T002, T003 and T004.
- T007 alongside T008.
- T013 and T019 alongside T011 and T012.
- T020 and T021 once T015 and T016 are done.
- T029 and T030 once T027 and T028 are done.
- T042 alongside T039–T041.
- T046 alongside T044 and T045.

---

## Implementation Strategy

### MVP First (User Story 1)

1. Phase 1 and Phase 2.
2. Phase 3, then stop and validate with quickstart.md section 2.

### Incremental Delivery

1. User Story 1: the default texts, and the Settings card limited to stored settings.
2. User Story 2: languages and fallback. Validate with quickstart.md section 3.
3. User Story 3: the photo. Validate with quickstart.md section 4.
4. User Story 4: no logo anywhere. Validate with quickstart.md section 7.
5. Polish: host test, README, full test run, manual validation.

---

## Notes

- [P] tasks touch different files and have no dependencies on incomplete tasks.
- Doc comments describe purpose and current behavior only. Interface comments state the contract;
  mechanism notes go in the implementation's remarks.
- Pass exceptions to the logger. Never log the token or a profile text value.
- Dashboard messages for Telegram failures carry at most the error code and the wait time, never
  exception text.
- The service stores no profile data: no collection, and no cache of the texts or the behaviour
  settings. Only the last photo read for each bot is kept, in memory.
- Do not hand-edit `openwiki/`.
- Commit only when asked, directly to `master`.
