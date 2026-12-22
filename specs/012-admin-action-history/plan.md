# Implementation Plan: Admin Action History

**Branch**: `[master]` | **Date**: 2026-12-22 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/012-admin-action-history/spec.md`

## Summary

A singleton `IAdminHistory` in BotFarm.Core stores one entry per administrator action in a new
`AdminHistory` collection of the control database, where a TTL index removes it after 90 days. Each action is
recorded where both the administrator and the outcome are already known: in the four services that save
settings and profiles, in the dashboard components for the other actions, in the sign-in and setup pages, and
in the refund handler. Recording never throws and gives up after 5 seconds, so it cannot fail an action.

A new History page in the host lists the entries with server-side paging and three filters, and
downloads the matching ones as CSV with a separator that follows the browser's locale. Entries hold codes,
which the page translates and the file prints. Research decisions are in [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`net10.0`).

**Primary Dependencies**: ASP.NET Core and Blazor Server, MudBlazor 9.14, MongoDB.Driver,
Telegram.Bot 22.10.5.1. No new packages.

**Storage**: MongoDB `BotFarmControl` database, new collection `AdminHistory`
([data-model.md](data-model.md)).

**Testing**:
- NUnit with NSubstitute in `BotFarm.Core.UnitTests`: what the four services and the refund handler record,
  including nothing for rejected, refused and unchanged saves; the exception-to-reason mapping; that no
  setting value, secret or profile text reaches an entry.
- bUnit in `BotFarm.Shared.UnitTests`: what each component records for success, failure, refusal and
  cancellation; the History link on bot dashboards.
- `BotFarm.UnitTests`: the History page (filters, address, empty and error states), the CSV writer, sign-in,
  setup and shutdown entries, and a text in every language for each code.
- `BotFarm.IntegrationTests` with the test MongoDB: storing, filtering, paging, the TTL index, and entries
  surviving a restore.
- No test calls Telegram.

**Target Platform**: Linux container (non-root) and local development on macOS or Windows.

**Project Type**: Web service with a Blazor admin UI, plus bot plugin projects.

**Performance Goals**: One insert per action. The page reads one page of entries and a count.

**Constraints**:
- No public service interface changes its signature, and bots need no change.
- An action's outcome is shown at most 5 seconds later when the history cannot be written.
- Entries contain no secret, setting value, message or profile text, or unrecognized user name.

**Scale/Scope**:
- A few administrators; some thousands of entries in 90 days. Repeated failed sign-ins by an outsider can add
  more. This is accepted: the page reads one page at a time, and the action type filter keeps them out of the
  list and the file, which is built in memory.
- 23 action codes, recorded in 13 classes.
- About 750 lines of production code, a third of it the page, plus about 130 texts in each of 3 languages.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment | Status |
|-----------|------------|--------|
| I. Layered ownership | The history and its codes live in BotFarm.Core; components in BotFarm.Shared record through the interface; the page and the CSV writer are in the host next to the Health page. No new project references. | Pass |
| II. Secure configuration and access | The page requires sign-in like the other dashboard pages, and the download goes through it, with no new endpoint. Secrets are recorded only as replaced or cleared; an unrecognized user name is never passed to the history. | Pass |
| III. Behavior-focused tests | Tests with substitutes cover each recording place, the page and the file; integration tests cover the store. | Pass |
| IV. Isolate and protect persistent data | Entries are control data about operations on bots and go to BotFarmControl, outside per-bot backups. Of a bot's data they hold only what identifies a target: a chat's ID and name, or a donor's user ID, for at most 90 days. | Pass |
| V. Operable and recoverable services | A failed write is logged as an error with the action, bot, target and result. Existing log entries, health checks and shutdown stay as they are; the shutdown entry is written before the stop begins. | Pass |
| VI. Simplest design | See below. | Pass |
| Development workflow: persisted data | New collection only; no migration. Rolling back leaves it unused, and it keeps expiring. | Pass |

**Simplest design notes**:
- One interface with one class; no separate store, background queue or cleanup job (R2, R3, R7).
- Recording in the components keeps automatic backups out without a flag and without new parameters (R1).
- One details shape for all actions, with one renderer for the page and one for the file (R5).
- The action type is part of the action code, not a second field (R4).
- One addition beyond the minimum: names of changed settings are translated, about 35 texts per language,
  so that the page does not show property names such as `KeepOnServer`. It needs no code of its own.

**Post-design re-check**: Pass. No item in Complexity Tracking.

## Behavior changes outside the history

- `IBroadcastService.Broadcast` throws `BotControlBusyException` instead of a plain
  `InvalidOperationException` while another broadcast of the bot runs. It derives from the same type, so
  existing callers keep working (R6).
- `LoginModel` looks the user up before signing in, as the sign-in manager did inside the call (R12).

## Project Structure

### Documentation (this feature)

```text
specs/012-admin-action-history/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── recording.md      # IAdminHistory, action, detail, result and reason codes
│   └── history-page.md   # page, filters, CSV file
├── checklists/
│   └── requirements.md
└── tasks.md              # /speckit-tasks
```

### Source Code (repository root)

```text
BotFarm.Core/
├── Abstractions/IAdminHistory.cs           # new
├── Models/AdminHistoryEntry.cs             # new: entry, detail, result, filter, page
├── Models/AdminActions.cs                  # new: action codes and types
├── Models/AppSettingsDocuments.cs          # + names of the settings that differ
├── Services/
│   ├── MongoAdminHistory.cs                # new
│   ├── AdminHistoryFailure.cs              # new: exception to reason, or refused
│   ├── MongoClassMaps.cs                   # + entry map
│   ├── AppSettingsService.cs               # records saves and resets
│   ├── PaymentsService.cs                  # records saves
│   ├── BotControlCoordinator.cs            # records settings saves
│   ├── BotProfileService.cs                # records profile changes
│   └── TelegramBroadcastService.cs         # busy exception
├── Payments/RefundCallbackHandler.cs       # records refunds
└── Extensions/ServiceCollectionExtensions.cs # registers the history

BotFarm.Shared/
├── AdminLanguages/BotFarm.Shared/          # History link and navigation texts
├── MainLayout.razor                        # navigation link
├── Utilities/BrowserFile.cs                # stream overload
└── Components/
    ├── BotDashboard.razor                  # History link in the app bar
    ├── BotEnabledControl.razor.cs          # on, off, retry
    ├── DashboardBackups.razor.cs           # backup actions
    ├── DashboardChats.razor.cs             # broadcast, delete, cleanup
    ├── DashboardWebhook.razor.cs           # drop pending updates
    └── SendMessageDialog.razor.cs          # single message, with the chat's name

BotFarm/
├── AdminLanguages/BotFarm/                 # page texts and texts for codes
├── Pages/
│   ├── HistoryDashboard.razor(.cs)         # new
│   ├── AdminHistoryCsv.cs                  # new
│   ├── Dashboard.razor.cs                  # shutdown
│   └── Account/{Login,Setup}.cshtml.cs     # sign-in, setup
└── wwwroot/js/site.js                      # decimal comma of the browser's locale

README.md                                   # History section

tests/
├── BotFarm.Core.UnitTests/{Services,Payments}/
├── BotFarm.Shared.UnitTests/Components/
├── BotFarm.UnitTests/{Pages,Localization}/
├── TestBot.UnitTests/Pages/                # registers the history for the bot dashboard
└── BotFarm.IntegrationTests/Persistence/   # store; Backups/ for the restore check
```

**Structure Decision**: The store sits in BotFarm.Core beside the other control database stores, because
services, components and pages all record. The page is app-wide, so it belongs to the host like the Health
page.

## Complexity Tracking

None.
