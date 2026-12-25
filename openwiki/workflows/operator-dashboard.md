---
type: workflow
title: Operator Dashboard and Administration
description: Covers first-run admin setup with a one-time setup code, sign-in, the dashboard layout and theme preference, per-bot dashboards including backups stored on the server and the SFTP server and the chat info dialog, the host dashboard with its backup copies card and shutdown API, bot lifecycle controls, the Health checks dialog, and the /health access boundary.
tags: [workflow, dashboard, authentication, operations]
sources:
  - id: openwiki-source-b4d82fa7a6133507fa36a6e9
    resource: repo://BotFarm.Shared/Components/BotDashboard.razor
  - id: openwiki-source-2ddb7b937e2b26cdeda7f71c
    resource: repo://BotFarm.Shared/Components/BotEnabledControl.razor
  - id: openwiki-source-ca4d5d5321987a1bf79ec003
    resource: repo://BotFarm.Shared/Components/BotEnabledControl.razor.cs
  - id: openwiki-source-f282f544f1bdea404e6a9b7d
    resource: repo://BotFarm.Shared/Components/ChatInfoDialog.razor
  - id: openwiki-source-560235f1b8a0faa6641ec916
    resource: repo://BotFarm.Shared/Components/ChatInfoDialog.razor.cs
  - id: openwiki-source-cba947be3bcfc1b9a50791ff
    resource: repo://BotFarm.Shared/Components/DashboardBackups.razor
  - id: openwiki-source-52e40ce88db44179582646ea
    resource: repo://BotFarm.Shared/Components/DashboardBackups.razor.cs
  - id: openwiki-source-270750611cbb0c677d77dc08
    resource: repo://BotFarm.Shared/Components/DashboardBotProfile.razor
  - id: openwiki-source-8ab85582f73c963609b8a327
    resource: repo://BotFarm.Shared/Components/DashboardBotProfile.razor.cs
  - id: openwiki-source-56523336c90dc40da54525c1
    resource: repo://BotFarm.Shared/Components/DashboardBotSettings.razor.cs
  - id: openwiki-source-275e8e00b391221890338e88
    resource: repo://BotFarm.Shared/Components/DashboardChats.razor
  - id: openwiki-source-13bd16102154f92ecad49925
    resource: repo://BotFarm.Shared/Components/DashboardChats.razor.cs
  - id: openwiki-source-daee624c64922a1cc47dbc41
    resource: repo://BotFarm.Shared/Components/DashboardPayments.razor
  - id: openwiki-source-eedfe88d28cbc7aa320b09d8
    resource: repo://BotFarm.Shared/Components/DashboardPayments.razor.cs
  - id: openwiki-source-3bb3ee01439ecb022196aa18
    resource: repo://BotFarm.Shared/Components/DashboardStats.razor
  - id: openwiki-source-87ef5f674550fa49f8b06ee4
    resource: repo://BotFarm.Shared/Components/DashboardStats.razor.cs
  - id: openwiki-source-01852889bc7b895b7c5e196a
    resource: repo://BotFarm.Shared/Components/DashboardWebhook.razor.cs
  - id: openwiki-source-d7233b32b08c8c8d4c5f600b
    resource: repo://BotFarm.Shared/Components/DeleteBackupDialog.razor.cs
  - id: openwiki-source-48fc33ae87ba94d3e4523aba
    resource: repo://BotFarm.Shared/Components/SendMessageDialog.razor.cs
  - id: openwiki-source-dc25091fe31bca5c52af6e0a
    resource: repo://BotFarm.Shared/Components/SendMessageDialog.razor.js
  - id: openwiki-source-626ea3bf1fa6f205c1f7b020
    resource: repo://BotFarm.Shared/DisplayTimeZone.cs
  - id: openwiki-source-5328901543edbdcc02b894c1
    resource: repo://BotFarm.Shared/MainLayout.razor
  - id: openwiki-source-8a8fc7855cb8c13e5c134c88
    resource: repo://BotFarm.Shared/MainLayout.razor.cs
  - id: openwiki-source-429a62cef9fd3fe2ef7af266
    resource: repo://BotFarm.Shared/Utilities/BrowserFile.cs
  - id: openwiki-source-4358a3bcbab503d08d5efac7
    resource: repo://BotFarm.Shared/Utilities/FailureMessages.cs
  - id: openwiki-source-c96ad697daff4f9b905211c2
    resource: repo://BotFarm.Shared/Utilities/FormatUtils.cs
  - id: openwiki-source-2ff440470ca408899cd20656
    resource: repo://BotFarm.Shared/wwwroot/js/browserFile.js
  - id: openwiki-source-61077e32741b30cd2c00b401
    resource: repo://BotFarm/App.razor
  - id: openwiki-source-fea3c9751b25c983e22882a4
    resource: repo://BotFarm/Authentication/DevelopmentAuthenticationHandler.cs
  - id: openwiki-source-7c9899e41ca0257a23907b10
    resource: repo://BotFarm/Authentication/HealthApiKeyAuthenticationHandler.cs
  - id: openwiki-source-3166064184e0fbde998ec99f
    resource: repo://BotFarm/Authentication/SetupCodeService.cs
  - id: openwiki-source-204278fa90b4849ed398b5aa
    resource: repo://BotFarm/Authentication/UserManagerExtensions.cs
  - id: openwiki-source-f5f4691587ff315df9445269
    resource: repo://BotFarm/Components/BackupCopiesCard.razor
  - id: openwiki-source-d6003cb2a1c67c478f0d7e55
    resource: repo://BotFarm/Components/BackupCopiesCard.razor.cs
  - id: openwiki-source-e3a88f7a343c510557716997
    resource: repo://BotFarm/Components/HealthChecksDialog.razor
  - id: openwiki-source-bda3ae321bad64cf0ea4f31e
    resource: repo://BotFarm/Components/HealthChecksDialog.razor.cs
  - id: openwiki-source-c1d3ffd0707fec403fc0206f
    resource: repo://BotFarm/Components/LogViewerDialog.razor
  - id: openwiki-source-b9749a4f6389f176785ce4b1
    resource: repo://BotFarm/Components/LogViewerDialog.razor.cs
  - id: openwiki-source-16cd45085d0d6ec961432a0a
    resource: repo://BotFarm/Extensions/HealthCheckExtensions.cs
  - id: openwiki-source-5a536b1d1238628d18b1fa5c
    resource: repo://BotFarm/Extensions/WebApplicationExtensions.cs
  - id: openwiki-source-8f7039ecdaca4e666f599833
    resource: repo://BotFarm/HostedServices/SetupAnnouncementHostedService.cs
  - id: openwiki-source-12245c66c70c78d95c593000
    resource: repo://BotFarm/Logging/LogFileTail.cs
  - id: openwiki-source-d7a307bf5764d5ffcff4415d
    resource: repo://BotFarm/Pages/Account/Login.cshtml.cs
  - id: openwiki-source-edde3993c06ab7f73e84221a
    resource: repo://BotFarm/Pages/Account/Logout.cshtml.cs
  - id: openwiki-source-54f57d8ffb92cfc1015f6a01
    resource: repo://BotFarm/Pages/Account/Setup.cshtml.cs
  - id: openwiki-source-1590161f1d234ac12e5e01f0
    resource: repo://BotFarm/Pages/Dashboard.razor
  - id: openwiki-source-0e78ef6b98d18c9d1f8bff7e
    resource: repo://BotFarm/Pages/Dashboard.razor.cs
  - id: openwiki-source-a61e82dab10c3e351821866a
    resource: repo://BotFarm/Pages/Index.razor
  - id: openwiki-source-f1ddfbc7325e9c927245d0bd
    resource: repo://BotFarm/wwwroot/css/site.css
  - id: openwiki-source-a3b4865d98b1944fc830276a
    resource: repo://BotFarm/wwwroot/js/city.js
  - id: openwiki-source-cd0c76fca10dd801c7c05182
    resource: repo://BotFarm/wwwroot/js/site.js
  - id: openwiki-source-3588174063ece69f3cd8ebb9
    resource: repo://BotFarm/wwwroot/js/uptime.js
  - id: openwiki-source-66cfed0bff7015b74aadf547
    resource: repo://TestBot/Pages/TestBotDashboard.razor
  - id: openwiki-source-4f1e6eff7e16ac72fe115447
    resource: repo://tests/BotFarm.IntegrationTests/Host/DashboardFirstRenderTests.cs
  - id: openwiki-source-77307a8a18c3819d94233421
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs
  - id: openwiki-source-762a1b8edbdee0cefbc132ce
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/BotEnabledControlTests.cs
  - id: openwiki-source-30ca50b1d215a429a3f0bc29
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardBackupsRenderTests.cs
  - id: openwiki-source-3af48019bf47409f851d1595
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardBackupsTests.cs
  - id: openwiki-source-b1f2fc86ee9cc2aabfa4426b
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardChatsTests.cs
  - id: openwiki-source-76e4e2b325737f1e50dd8331
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardStatsRenderTests.cs
  - id: openwiki-source-55443d04a10e8ae9a579c4ce
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardWebhookRenderTests.cs
  - id: openwiki-source-04d3badd64e8f5986a83f681
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DeleteBackupDialogTests.cs
  - id: openwiki-source-589566a8335d3d25db40fe52
    resource: repo://tests/BotFarm.UnitTests/Authentication/SetupCodeServiceTests.cs
  - id: openwiki-source-6feef20ee7948470333f1de9
    resource: repo://tests/BotFarm.UnitTests/Components/BackupCopiesCardTests.cs
  - id: openwiki-source-683e202b7779e762b0d5ffb8
    resource: repo://tests/BotFarm.UnitTests/Components/HealthChecksDialogTests.cs
  - id: openwiki-source-a1afafc6c31904d5b8db18f6
    resource: repo://tests/BotFarm.UnitTests/HostedServices/SetupAnnouncementHostedServiceTests.cs
  - id: openwiki-source-a9825a65f9f1dcaadd450586
    resource: repo://tests/BotFarm.UnitTests/Pages/Account/LoginModelTests.cs
  - id: openwiki-source-f58a8af365797e8a1d53e668
    resource: repo://tests/BotFarm.UnitTests/Pages/Account/SetupModelTests.cs
  - id: openwiki-source-6e74009d79e0c5bf04d65a80
    resource: repo://tests/BotFarm.UnitTests/Pages/DashboardMemoryRenderTests.cs
generated: { by: "claude-code", at: "2026-12-25T10:08:50.044Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# Operator Dashboard and Administration

## First-run setup

Razor Pages under `/Account` are anonymous; every other page and the Razor components require an authenticated user. `LoginModel` redirects to `/Account/Setup` while no Identity user exists, and setup redirects back to login once one does. Every "does an admin exist?" check (login, setup, setup completion, and the startup announcement) goes through `UserManagerExtensions.HasAnyUserAsync`, which awaits MongoDB's async `AnyAsync` instead of blocking a request thread; for a non-MongoDB user store, such as an in-memory test list, it falls back to a synchronous `Any`.

Creating the first admin requires a **setup code**. `SetupCodeService` holds it in memory only. It takes the code from `Setup:Code` (env `Setup__Code`, at least 16 characters, otherwise startup fails without echoing the value) or generates a random 16-byte base64url code each time the process starts. `SetupAnnouncementHostedService` checks the identity store at startup. When no user exists, it logs a warning with the generated code, or, for a configured code, a reminder naming the setting without its value. Read the code from the container or host log. If the identity database is unreachable, the service logs a warning without the code and does not block startup.

`SetupModel.OnPost` verifies the code first, so a visitor without it learns nothing about the other fields, and logs a rejected attempt without the submitted value. Then it checks that the username and password are present and that the confirmation matches. `CompleteSetupAsync` serializes attempts: inside a lock it re-checks that no user exists and verifies the code again. It creates the user and then erases the code, so concurrent or repeated requests cannot create a second admin. Identity validation errors are shown on the page, and the code stays valid. The creation is recorded in the [Admin Action History](../architecture/admin-history.md), then the new user is signed in persistently and sent to `/`.

The sign-in and setup pages are shown in the operator's language, with a row of language links at the top; validation, lockout, setup-code and Identity password errors are translated too, while log messages stay in English. See [Admin UI Localization](../architecture/admin-localization.md).

## Sign-in and sessions

In Production, the Identity application cookie authenticates interactive requests. It lasts 14 days with sliding expiration, is always marked `Secure` (the admin pages are reached through the HTTPS proxy, whose forwarded scheme the app trusts; see [System Overview](../architecture/system-overview.md)), and login, logout, and access-denied all go to the account pages. Signing out happens only on an antiforgery-validated `POST /Account/Logout`, sent by the layout's sign-out button; a `GET` of that page just redirects home, so links or embedded resources cannot end the session. Passwords need at least eight characters with an uppercase and a non-alphanumeric character, and five failed attempts lock the account for 15 minutes. Login shows a generic error for bad credentials and a lockout message when locked out, and only redirects to local return URLs. Every attempt with both fields filled in is recorded in the [Admin Action History](../architecture/admin-history.md), under the stored user name only: an unknown user name is not kept. In Development, a development authentication handler supplies a synthetic identity. There is no role-based access: any signed-in user is an operator. Data-protection keys persist under the data folder's `dpkeys`, so cookies stay valid across restarts when that folder is persisted.

## Home page

The home page `/` shows an animated city scene instead of a static image: night in the dark theme and daytime in the light theme. Each night color in `city.js` carries a daylight counterpart that a generated stylesheet applies under the layout's `.light-theme` class, and `city.css` fades between them when the theme is toggled. `Index.razor` renders an empty container with a localized `aria-label` (the scene itself is `aria-hidden`), then after the first render imports `js/city.js` and calls `mount` with each bot module's name, stored emoji (a robot when none is set) and dashboard URL, plus the server's uptime and its localized label. The script draws an isometric SVG street with a billboard and an LED uptime panel on a tower, and spawns each bot as an emoji car driving along four lanes; clicking a car navigates to that bot's dashboard through Blazor. On screens narrower than the scene, a `ResizeObserver` crops the view around the tower and billboard. With `prefers-reduced-motion`, three cars are placed once and nothing animates. The page disposes the scene (cancelling the animation frame, stopping the clock and observer) when it is left, ignoring a disconnected circuit. Styles are in `css/city.css`, loaded only on this page.

## Layout and bot dashboards

The shared `MainLayout` has a dense app bar (menu toggle, page title, language picker, dark-mode toggle, and sign-out button) and a responsive drawer linking to Home, the host Dashboard, the History page, and, under a Bots label, one page per registered bot module (`/<BotName>/dashboard`, with the bot's stored emoji or a robot icon). Pages fill the app bar's `TitleSection` and `ActionsSection` outlets (the last sits before the language picker and holds page actions such as the History and Metrics links) and set a browser `PageTitle`; each page also has a visually hidden `h1`. The layout's `MudTheme` defines light and dark palettes with a single violet accent, Inter typography, and 10px rounded corners; `site.css` styles the cards, tables, and editor toolbar to match. The dark-mode preference is kept in a `darkModePreference` cookie: `App.razor` reads it server-side so the first render uses the right theme. Without the cookie, the layout asks the browser for its system preference after the first render and stores it. The toggle updates the cookie. The language picker lists the supported languages, marks the current one, and switches by reloading the page through `/culture/set`, which stores the choice in a cookie; `App.razor` sets the page's `lang` attribute to the current UI language. All layout, dashboard, card and dialog texts, including MudBlazor's built-in texts such as the table pager, follow that language.

The layout renders the page body only once the interactive (live) connection runs, so the first server response is the layout alone: no card loads data or asks Telegram anything before the browser is connected. Cards then show placeholders (for example placeholder rows in the backups table) until their data arrives.

Dates and times on the dashboard are shown in the viewer's browser time zone. After the first render the layout calls `getBrowserTimeZone` (in `site.js`), which reads the IANA zone from `Intl` and stores it in a `timeZone` cookie; `App.razor` passes that cookie to the layout, so later page loads render in the right zone from the start. The layout cascades a `DisplayTimeZone` (the server's own zone until the browser's is known, or for an unknown ID) that dashboard components and pages use to convert and format stored UTC times, such as backup dates, the settings card's last-update time, log file times and the time of a health-check run. The runtime image installs `tzdata` so these zones resolve in the container.

A bot's dashboard (TestBot's is `/testbot/dashboard`) renders the shared `BotDashboard` layout with the bot's name, so every bot gets the same `BotFarm.Shared` cards, which resolve that bot's services from `IBotRegistry` by name: backups and chats in the wide column, the profile, settings, payments, webhook and stats cards in the narrow one. `BotDashboard` also shows the bot name as the app bar title, an optional footer, a **History** button in the app bar that opens the History page filtered to this bot, and, when `Telemetry:DashboardUrl` is set, a **Metrics** button after it that opens the Grafana dashboard filtered to this bot in a new tab (see [Metrics and Observability](../operations/observability.md)). A bot can swap the stats card for its own through `Stats`, append cards to either column through `MainExtra` and `SideExtra`, and add full-width grid items as child content; see [Adding a Bot Module](adding-a-bot.md).

What an administrator does on these cards is recorded in the [Admin Action History](../architecture/admin-history.md), by the card itself or by the service it calls.

- **Backups** (`DashboardBackups`) lists the bot's backups from `IBackupCatalog`, from the server and, when SFTP copies are set up, from the SFTP server, newest first in a paged table (10 rows by default) with a row number, name, date, size and a **Stored in** column: on the server and SFTP, server only, copying, copy failed (with the reason), or SFTP only. A note appears when the SFTP server could not be read; the server's backups are still listed. Create, delete, restore, download and **Copy now** are row and header actions. While creating, the create button's label changes and duplicate requests are ignored; while any action runs, the row actions are disabled. **Copy now** appears only where the catalog allows a copy and queues the archive on `IBackupCopyQueue`; the card listens for `CopyFinished` and reloads the list, in the page's language, when a copy of this bot's backup finishes. Restore asks for confirmation; for an SFTP-only backup the confirmation names the SFTP server and the backup is downloaded to the server and restored as the signed-in administrator. **Download** streams a server archive to the browser; for an SFTP-only backup it first downloads the copy to the server as the signed-in administrator, then streams it, and the archive stays on the server. **Delete** opens `DeleteBackupDialog`: for a backup in both places it offers *from the server* and *from the SFTP server*, both ticked, and cannot be confirmed with neither; for a backup in one place it asks a plain confirmation naming that place. The card then deletes the chosen places as the signed-in administrator and warns, with the reason, about any copy that remains. Failures with a known reason show its localized text through `FailureMessages.ReasonText` (the `BackupFailure.*` keys, falling back to the unexpected-error text); other errors are logged with the exception and shown as a generic error. Browser downloads, here and for log files, go through `BrowserFile.DownloadAsync`, which streams the file (readable while another process writes it) to the `browserFile.js` module of `BotFarm.Shared`, which saves it under the given name; an overload takes a stream, for content made in memory such as the history CSV. Backup and restore pause the bot through the coordinator; see [Persistence and Backups](../architecture/persistence-and-backups.md) and [SFTP Backup Copies](../integrations/sftp-backup-copies.md).
- **Chats** loads the list of known chat IDs from the bot database once (and again on Refresh), then pages through it with a server-side table (10 rows by default; 10, 25, 50, or 100 per page). Telegram chat details are fetched only for rows on the current page whose names are not cached yet, at most five at a time; rows keep their order and numbering whatever order the fetches finish in. Fetched names are cached until Refresh clears them. A failed lookup is logged with the exception and shown as an "Unavailable" row with its send action disabled, while the rest of the page still loads; it is not cached, so it is retried on the next load. A cancelled page request returns no rows. Names longer than 45 user-perceived characters (`MaxNameLength`) are cut with an ellipsis by `FormatUtils.Truncate`, which never splits an emoji, and the full name appears in a tooltip. Hovering a name or ID cell reveals a button that copies the value to the clipboard (always visible on touch devices); copying a shortened name copies the full name. Unavailable chats have no name copy button. The name itself is a link-styled button that opens the chat info dialog, also for an unavailable chat.
- **Chat info** (`ChatInfoDialog`) shows what is known about one chat. Its header has the chat's photo or the first letter of its name, the name (the loaded name, else the name from the list, else the ID; cut as in the list), the chat type and a forum mark, and the ID with a copy button. On opening, the dialog loads two things at once: the settings the bot stores for the chat, through `IDatabaseService.GetChatSettingValues` (see [Persistence and Backups](../architecture/persistence-and-backups.md#chat-settings-and-cache)), and the chat from Telegram. Once the chat is loaded it fetches the photo and, for anything but a private chat, the member count, the bot's own membership and the administrators, each as its own request, so a slow or failed one leaves the other parts usable and shows its own message. The sections are: **the bot** (its status and what it may do: its administrator rights, its own restrictions when restricted, or the chat's default member permissions when it is an ordinary group member; rights are chosen by chat type, such as post and edit for channels and topics for forums), **details** (username as a `t.me` link, other usernames, member count, description or bio, linked chat, slow mode, protected content), **stored settings** (every stored field by name, or a note that there are none), and **administrators** (owner first, then people, then bots, each by name, with username link, owner and bot marks and custom title). The photo is downloaded through the bot and embedded as a data URL, so the browser never needs the bot token; a failed download leaves the letter avatar. When the bot cannot reach the chat (`ChatReachability`), a warning gives the reason picked from Telegram's answer (chat not found, kicked, blocked, deactivated account, not a member, or the error code), and the stored settings are still shown. Other Telegram failures show only the error code or that Telegram could not be reached, a not configured bot gets its own text, and the exception is logged. Closing the dialog cancels the requests still running. The footer has **Send message** (disabled until the chat is loaded) and **Delete**: the dialog closes with the chosen action and the name it knows, and the Chats card then opens the message dialog with that name or starts the confirmed deletion described below.
- **Delete chat** (per row) asks for confirmation, then calls `IDatabaseService.DeleteChat`, which removes the chat's settings and the bot's own data for it, and reloads the list. **Clean up** (card header) checks every known chat with Telegram, five at a time with a progress bar, and counts the chats the bot can no longer reach (kicked, blocked, or deleted chats, per `ChatReachability`). If there are any, it asks for confirmation naming how many of how many chats will go, then deletes them one by one and reports full or partial success. Chats whose check failed for another reason are kept and mentioned in the messages. See [Persistence and Backups](../architecture/persistence-and-backups.md#chat-deletion).
- **Send message** opens `SendMessageDialog` for one chat. **Send to all** (card header) opens the same editor titled with the chat count; its Send asks for a second confirmation before the dialog closes. The message then goes out through `IBroadcastService` with Telegram-friendly pacing and a progress bar, and the result reports how many chats received it and how many were unreachable or failed. A second broadcast for the same bot is refused while one runs. Once started, a broadcast finishes even if the page is closed; only the progress and result display are dropped. See [Telegram Webhook Integration](../integrations/telegram-webhooks.md#outbound-broadcasts-and-chat-reachability). The dialog imports its own JS module, which creates a Quill editor restricted to formats Telegram HTML supports (bold, italic, underline, strikethrough, link, and a `tg-spoiler` spoiler). On Send, the module turns the content into Telegram-compatible HTML (paragraphs become newlines), and the dialog sends it through `INotificationService`, or, when a caller passes a `SubmitHandler` (as Send to all does), hands it to the handler and closes with the message only if the handler accepts. An empty message shows a warning and a failed send shows an error (the Telegram error code, or that Telegram could not be reached, never the exception text, which is logged instead; a not configured bot gets its own warning), both leaving the dialog open; a second Send is ignored while one is in flight, and the buttons show progress. The module is disposed with the dialog.
- **Profile** (`DashboardBotProfile`) shows the bot's profile as Telegram reports it: photo, bot ID and username with copy buttons, and the name, short description and description for the default entry or a chosen language (marking texts that fall back to the default; long descriptions are shortened with a Show more). Its edit button opens `BotProfileDialog`, which edits the texts per language, the photo and the group, privacy and inline settings, and works whether the bot is on or off. See [Bot Settings](../architecture/bot-settings.md#telegram-profile).
- **Payments** (`DashboardPayments`) shows the bot's Star balance with a reload button (unavailable until the bot has a token) and whether donations and payment support are on; its edit button opens `PaymentSettingsDialog` for the amounts, the support contact and per-language terms. See [Telegram Star Payments](../integrations/telegram-stars-payments.md).
- **Settings** (`DashboardBotSettings`) shows the bot's stored settings without any secret: the Telegram bot ID and username, the admin chat, whether a custom or derived webhook secret is used, the emoji, who saved last and when, and which stored secrets could not be decrypted. A warning icon appears when the bot is not configured (amber when incomplete, red when the store could not be read or a secret could not be decrypted). The edit button opens `BotSettingsDialog`: the token and webhook secret are write-only inputs that start empty (empty keeps the stored value), the emoji is picked from `emoji-picker-element` (vendored in `BotFarm.Shared` with Quill and recorded in its `libman.json`) or cleared, and saving shows each rejection as a localized message. A token of a different Telegram bot asks for confirmation before it is saved. After a save the settings and webhook cards are recreated so both show the current state. See [Bot Settings](../architecture/bot-settings.md).
- **Webhook** shows the bot's on/off switch (the same `BotEnabledControl` as on the host dashboard) and Telegram's webhook info: the URL with a copy button, the pending update count, and the last delivery error. If the info cannot be read, the card says so, or that the bot is not configured. **Drop pending updates** is enabled only when updates are queued and the bot is not applying a change; after confirmation it calls `IBotControlService.DropPendingUpdatesAsync`, shows a busy notice if another operation holds the bot, and reloads the info. Turning the bot on or off from the card reloads the info when the command finishes, since that registers or removes the webhook. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md#webhook-inspection-and-pending-updates).
- **Stats** loads the chat count, database statistics, chats by language and any bot-specific extra stats concurrently, reports load errors, and always clears its loading state. Database statistics and the language counts come from a five-minute cache when the card opens; its Refresh button re-reads them from the database (see [Persistence and Backups](../architecture/persistence-and-backups.md#chat-settings-and-cache)). **Chats by language** lists languages largest first, each with its chat count, its share of all chats (`<1%` for tiny non-zero shares) and a bar; chats without a language appear as "Not set". Up to five languages are named; when there are more than six, the rest are folded into one "Other (n)" row. The breakdown is hidden when there are no chats.

## Host dashboard and shutdown

`/dashboard` has a Logs card, an App card, the bot list and the backup copies card. The App card shows memory and uptime from the health checks and the periodic restart interval; its header buttons are, in order, **Metrics** (only when `Telemetry:DashboardUrl` is set; it opens the Grafana dashboard's App memory panel in a new tab), **Health checks** (opens the [Health checks dialog](#health-checks-dialog-and-health-access)), refresh, edit (opens `AppSettingsDialog` for the memory threshold and restart interval) and stop, which shuts the app down. The Logs card shows the minimum log level (highlighted when one is saved) with an edit button that opens `LogSettingsDialog`. See [App Settings](../architecture/app-settings.md). The memory row shows the memory the app uses (as the memory check measures it, see [Configuration and Operations](../operations/deployment.md#health-checks-and-logs)) and, when the check reports its threshold, a gauge and a caption with that use as a percentage of the threshold ("n% of the X warning threshold"); the gauge is green below 75%, amber up to the threshold, and red once it is reached. The page also lists log files from the data folder's `logs` directory, newest first with a row number, which can be viewed or downloaded. The uptime ticks live in the browser: after the first render the page imports `js/uptime.js` and starts a one-second timer from the server's uptime at that moment, writing into the text node Blazor rendered (which serves as the fallback), so the clock costs no server renders or circuit traffic. The same module drives the home page's uptime panel and formats uptime as `dd.hh:mm:ss`, matching the health check. The page is `IAsyncDisposable` and stops the ticker when left, including when it is left while the module is still loading or the timer is still starting. The log viewer shows a loading line and marks its panel `aria-busy` until the file has been read (or failed to read), and groups multi-line entries such as stack traces, highlights entries by level, filters to all entries, warnings and above, or errors only, and renders at most the newest 5,000 matching entries, saying how many older ones are hidden. For a current (not archived) log file it follows new entries every three seconds and keeps the view pinned to the bottom; the live tail can be paused. The App card's stop button asks for confirmation, records the shutdown in the history while the app still runs, and then stops the host through `IHostApplicationLifetime.StopApplication`, without pausing webhooks; Telegram redelivers updates once the app is back.

Below the bot list, `BackupCopiesCard` shows whether backups are copied to an SFTP server. When copies are not set up (no SFTP host saved), it says so and points to the backup settings; when they are, it shows the last successful copy, and the latest failure with its bot, archive and reason, and a **Check connection** button appears in the card header that checks access as the signed-in administrator and reports success or the failure's reason. It also shows the nightly backup schedule (or that it is off) and both retention limits, which are always shown even when the status cannot be read; Refresh reloads it, and its edit button opens `BackupSettingsDialog` for the schedule, retention and SFTP connection. See [SFTP Backup Copies](../integrations/sftp-backup-copies.md#status-and-connection-check).

Scheduled restarts are in [Configuration and Operations](../operations/deployment.md).

## Bot lifecycle controls

The host dashboard lists each bot with the shared `BotEnabledControl`, which shows the desired target and runtime status; the bot webhook card reuses it. The switch sends an explicit enabled/disabled target to `IBotControlService.SetEnabledAsync`. It is disabled while the bot is busy or its state is unknown, pending, errored, not configured, or has no confirmed desired value, and a pending action shows an applying indicator. A not configured bot shows "Not configured" with a button that opens its settings dialog; after a save the control reloads the status, since the bot may now be configured.

Unknown or error states offer **Retry**. Unknown with a desired value means saving the command was not confirmed, so Retry saves and applies it. Unknown without a desired value reloads and applies the saved state. Error means the saved state could not be applied after several attempts. A maintenance pause whose resume fails also ends in Error and sends an admin alert. A second click while a command runs is ignored. Action failures are logged with the bot name and the full exception, and the control shows an explanatory message rather than exception details; the message stays until the reloaded status is known again. A concurrent operation on the same bot shows a busy notice, while different bots stay independent. The control tells its parent when a command starts and when it finishes, so the parent reloads the status. Desired state is durable in MongoDB; status is per process. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md).

## History page

`/dashboard/history` (the drawer's History link, or the History button on a bot's page) lists what administrators did, newest first: when, who, on which bot or the app, the action with its target and details, and the result. It can be filtered by bot, action type and problems only, and the filtered entries can be downloaded as CSV. See [Admin Action History](../architecture/admin-history.md#history-page).

## Health checks dialog and /health access

`HealthChecksDialog`, opened by the App card's **Health checks** button, is the admin view of the health checks. On opening and on Refresh it runs every registered health check through `HealthCheckService` and shows the overall status, the time of the run, and a table with each check's name, status, description, duration, data and exception message, sorted by name. A failure to run the checks is logged, and the dialog shows a translated error without the exception text in place of the table. Its texts are in the host's admin language files. The dialog runs checks only on request; the five-minute background run is separate (see [Configuration and Operations](../operations/deployment.md#health-checks-and-logs)).

`/health` returns the same results as JSON and requires the `HealthReader` policy: an authenticated user via the admin scheme (the Identity cookie, or the development scheme in Development) or the `HealthApiKey` scheme. The key comes from `HealthChecks:ApiKey`, is sent as `Authorization: Bearer <key>` by an uptime monitor, and is not a login credential: admin pages and components require the default admin scheme, so the key opens nothing else. A signed-out `/health` request gets `401` instead of a redirect to the sign-in page. `/healthz` is the anonymous liveness probe and reveals no details.

## Focused tests

`SetupCodeServiceTests`, `SetupAnnouncementHostedServiceTests`, and `SetupModelTests` cover code generation and configuration, checking the code first, invalidating it after use, concurrent setup, and existing-user redirects. `LoginModelTests` cover the first-run redirect, return URLs, invalid credentials, and lockout, and both account models return Russian errors when the UI is Russian; `LogoutModelTests` cover POST-only sign-out. `BotEnabledControlTests`, `DashboardBotControlTests` and the bUnit `DashboardBotControlRenderTests` cover status feedback, toggles, retries, switch availability and the not configured state. `DashboardBotSettingsTests` and `BotSettingsDialogTests` cover the settings card and dialog, and `DisplayTimeZoneTests` the time-zone conversion. `DashboardBackupsTests` and `DashboardBackupsRenderTests` cover the backups card through its rendered UI: listing through the catalog, locations, Copy now, the remote-unavailable note, reloading on finished copies, per-place delete warnings, and restoring and downloading SFTP-only backups; `DeleteBackupDialogTests` cover the place choice and `BackupCopiesCardTests` the copies card. `DashboardBotProfileTests` and `BotProfileDialogTests` cover the profile card and dialog, `DashboardPaymentsTests` and `PaymentSettingsDialogTests` the payments card and dialog, and `AppSettingsDialogTests`, `BackupSettingsDialogTests`, `LogSettingsDialogTests` and `DashboardLogsRenderTests` the App Settings dialogs and the Logs card. `DashboardFirstRenderTests` check that the first response is the layout without cards. `ChatInfoDialogTests` cover the chat info dialog's sections, permissions by membership, partial and failed loads, and its send, delete and close results. The shared component and `MainLayoutTests` cover chats (including name caching, opening the chat info dialog and acting on its choice, deletion, clean-up and broadcasts), the webhook card, the send-message dialog, stats, the language picker, translated layout labels, and the cookie-based theme. `LogViewerDialogRenderTests` cover the log viewer's highlighting, filter, live tail, and entry cap, waiting for its loading state to clear. `DashboardMemoryRenderTests` cover the memory gauge and caption, the App card's buttons and memory Metrics link, and the recorded shutdown, `HistoryDashboardRenderTests` the History page, `MetricsLinkRenderTests` the Metrics button, `DashboardStatsRenderTests` the language breakdown, `HealthChecksDialogTests` the Health checks dialog, and `HealthEndpointAuthorizationTests` the `/health` access boundary. See [Testing Strategy](../testing/strategy.md).
