# Implementation Plan: Bot Profile Editing

**Branch**: `[master]` | **Date**: 2026-12-07 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/007-bot-profile-editing/spec.md`

## Summary

Each bot's dashboard page gets a Profile card above the Settings card. It shows the bot's Telegram
ID, @username, photo, name, short description and description, read from Telegram every time it
loads, with a language selector for the default entry and each of the bot's languages. An edit
dialog changes the three texts for the selected language, uploads or removes the photo, and
changes three behaviour settings: whether the bot can be added to groups, group privacy mode and
inline mode.

A new `IBotProfileService` in BotFarm.Core does the Telegram calls through the bot's existing
client, validates changes, reports a result per text and one for the behaviour settings, and
writes the audit log. Nothing is stored:
Telegram is the only store, and every save ends with a reload; only the last photo read for each
bot is kept, in memory, so the card can show it at once. JPEG and PNG photos are uploaded as
they are, since Telegram accepts both. The Settings card stops showing the bot ID and username and
shows whether a token is stored. The app bar and the sign-in pages lose their logo, so
`BotDashboard` no longer takes a logo and bots need no image file. Research decisions are in
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`). No new script.

**Primary Dependencies**:
- Existing: ASP.NET Core and Blazor Server, MudBlazor 9.14, Telegram.Bot 22.10.5.1.
- No new packages.

**Storage**: None. The profile lives in Telegram; the application stores no copy and keeps only the
last photo read for each bot in memory.

**Testing**:
- NUnit 5 with NSubstitute and the TestKit `FakeHttpMessageHandler` for the profile service.
- bUnit 2.15 for the Profile card, the edit dialog, the Settings card and `BotDashboard`.
- `BotFarm.IntegrationTests` with `FakeTelegramApi` for the service resolved from the running host.
- No test calls Telegram.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service with a Blazor admin UI, plus bot plugin projects.

**Performance Goals**:
- A card load makes at most 8 Telegram requests, started in parallel: `getMe`, three texts for the
  default entry, three for the selected language, and the photo list. Showing the photo adds a
  file lookup and one download.
- A save makes at most 3 write requests and one reload.

**Constraints**:
- Loading and saving never change a bot's enabled state or its webhook (FR-011, SC-005).
- The card never shows a value Telegram does not have (FR-008, FR-009, SC-003).
- Dashboard messages for Telegram failures carry at most the error code and wait time, never
  exception text; no log or message contains the token.
- Uploaded bytes are checked on the server before they reach Telegram.
- Single application instance.

**Scale/Scope**:
- A handful of bots, each with a default entry and a few languages.
- 1 service with its models, 1 card, 1 dialog, changes to the Settings card
  and `BotDashboard`, translations in 3 languages, a README section.
- Removal of the logo from `MainLayout`, `Routes`, `BotDashboard`, the sign-in and setup pages,
  TestBot, the bot template, the new-bot scripts and the README.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | The profile service, its models and validation live in BotFarm.Core. The card and dialog live in BotFarm.Shared. The service reaches each bot through `IBotRegistry`, so one bot's client is never used for another. No new project references. TestBot and the bot template only lose the logo parameter and image. | Pass |
| II. Secure configuration and access | No new settings or secrets. The service uses the bot's existing client and never handles the token. Editing uses the existing authenticated dashboard access. Dashboard messages contain no exception text. Uploaded files are size-limited and checked before use. | Pass |
| III. Behavior-focused tests | Unit tests with a fake HTTP handler cover loading, fallback detection, validation, partial saves, refusals and photo checks. bUnit tests cover the card states, the dialog with its file checks, and the Settings card. One host test covers the service against `FakeTelegramApi`. No test uses live Telegram. | Pass |
| IV. Isolate and protect persistent data | Nothing is persisted. Bot databases, `BotFarmControl`, backups and restores are untouched. | Pass |
| V. Operable and recoverable services | Not configured, unavailable and refused states are visible on the card with a retry. Changes and refusals are logged with the bot, fields, language and administrator. Bot lifecycle, health checks and shutdown are unaffected. | Pass |
| Development workflow: persisted data and external contracts | No stored data changes. `BotSettingsView` loses `TelegramUsername`; every reader is in this repository. | Pass |
| Additional constraints: runtime dependencies | None added. Photos are passed to Telegram unchanged, so no image library is needed. | Pass |

**Post-design re-check (after Phase 1)**: Still passing. The design changes these shared contracts,
all within BotFarm.Core and with every caller in this repository:
- `IBotProfileService` and its models are new;
- `BotSettingsView` loses `TelegramUsername`;
- `BotCommandMenu.ToLanguageCode` becomes internal so the profile uses the same language codes;
- `BotDashboard` loses its `LogoSrc` parameter, and `MainLayout` no longer has a `LogoSection`.

## Compatibility and Rollback

- **Bots and template**: Bots get the card through `BotDashboard`. A bot page must stop passing
  `LogoSrc`; TestBot, the template and the new-bot scripts are updated, and their logo files are
  deleted.
- **Data**: None stored, so there is nothing to migrate. Rolling back removes the card; profile
  values already saved stay in Telegram and can be changed in @BotFather.
- **Settings card**: The bot ID and username move to the Profile card. The settings save
  confirmation still names the verified username.

## Project Structure

### Documentation (this feature)

```text
specs/007-bot-profile-editing/
├── plan.md              # This file
├── research.md          # Phase 0 findings and decisions
├── data-model.md        # Profile view, language entries, changes and results
├── quickstart.md        # Validation guide
├── contracts/
│   └── bot-profile.md   # Profile service, dashboard and log contract
├── checklists/
│   └── requirements.md  # Spec quality checklist
└── tasks.md             # Phase 2 output (/speckit-tasks)
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/
│   └── IBotProfileService.cs          # new: languages, load, photo, save texts, set and remove photo,
│                                      # save behaviour settings
├── Extensions/
│   └── ServiceCollectionExtensions.cs # registers the profile service
├── Models/
│   ├── BotProfile*.cs                 # new: view, language entry, text change, load and save results,
│   │                                  # behaviour settings, their change and result
│   └── BotSettingsView.cs             # TelegramUsername removed
└── Services/
    ├── BotCommandMenu.cs              # ToLanguageCode made internal
    ├── BotControlCoordinator.cs       # no longer fills TelegramUsername
    ├── BotProfileRules.cs             # new: length limits, trimming, fallback rule, photo checks
    └── BotProfileService.cs           # new

BotFarm.Shared/
├── AdminLanguages/BotFarm.Shared/     # en-US, ru-RU, uk-UA strings
├── Utilities/BotProfileFailureText.cs # new: localized messages for failed changes
└── Components/
    ├── BotDashboard.razor             # adds the Profile card above Settings, keyed like it
    ├── DashboardBotProfile.razor(.cs) # new card
    ├── BotProfileDialog.razor(.cs)    # new edit dialog with the photo upload and the behaviour settings
    └── DashboardBotSettings.razor     # Token row instead of bot ID and username

BotFarm.Shared/MainLayout.razor        # app bar without the logo

BotFarm/
├── Routes.razor                       # no logo section
├── Pages/Account/Login.cshtml, Setup.cshtml  # BotFarm name without the logo
├── AdminLanguages/BotFarm/            # Routes.LogoAlt removed from en-US, ru-RU, uk-UA
└── wwwroot/
    ├── css/site.css                   # card and dialog styles; .app-logo removed
    ├── css/account.css                # logo rule removed
    └── img/logo.png                   # deleted

TestBot/
├── Pages/TestBotDashboard.razor       # no LogoSrc
├── TestBot.csproj                     # logo content item removed
└── wwwroot/img/testbot_logo.png       # deleted

templates/BotFarm.Bot/BotTemplate/
├── Pages/BotTemplateDashboard.razor   # no LogoSrc
└── wwwroot/img/bottemplate_logo.svg   # deleted

scripts/new-bot.sh, scripts/new-bot.ps1 # no logo step in the printed instructions
README.md                              # Profile card, language fallback, what stays in @BotFather;
                                       # no logo in the bot creation and BotDashboard sections

tests/
├── BotFarm.Core.UnitTests/Services/
│   ├── BotProfileRulesTests.cs
│   ├── BotProfileServiceLoadTests.cs, BotProfileServiceSaveTests.cs, BotProfileServicePhotoTests.cs
│   ├── BotProfileServiceSettingsTests.cs
│   └── BotControlCoordinatorSettingsTests.cs, BotSettingsProviderTests.cs  # username removed
├── BotFarm.Shared.UnitTests/Components/
│   ├── DashboardBotProfileTests.cs
│   ├── BotProfileDialogTests.cs
│   ├── MainLayoutTests.cs             # no logo in the app bar
│   └── DashboardBotSettingsTests.cs, BotDashboardRenderTests.cs
├── BotFarm.Shared.UnitTests/Utilities/BotProfileFailureTextTests.cs
├── TestBot.UnitTests/Pages/TestBotDashboardTests.cs  # no logo
├── BotFarm.IntegrationTests/Host/AdminSignInTests.cs, InitialSetupTests.cs  # no logo
└── BotFarm.IntegrationTests/
    ├── Support/FakeTelegramApi.cs     # profile methods and behaviour settings
    ├── Host/BotProfileTests.cs        # service from the host
    └── Host/BotSettingsStartupTests.cs # settings view without username
```

**Structure Decision**: Follow the existing layering. Profile logic sits in BotFarm.Core next to
the other Telegram-facing services, UI in BotFarm.Shared next to the other dashboard cards. No new
projects. The host changes only in styles, the logo of `Routes` and of the sign-in and setup pages, and the README.

## Complexity Tracking

No constitution violations to justify.
