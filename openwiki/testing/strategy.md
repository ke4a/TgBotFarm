---
type: testing
title: Testing Strategy
description: Maps BotFarm's NUnit test projects, the shared TestKit helpers, how to run tests locally and in CI, and the focused tests that pin down bot modules, configuration validation, webhook delivery, lifecycle control, hosted services, and backups.
tags: [testing, nunit, ci]
sources:
  - id: openwiki-source-164e2da859b5277df81c7d94
    resource: repo://.github/workflows/ci.yml
  - id: openwiki-source-9ea84f99b1a810626d82a3a4
    resource: repo://BotFarm.sln
  - id: openwiki-source-1601dc4304e3854313f15d32
    resource: repo://Directory.Build.props
  - id: openwiki-source-ded4995a1847efcad19b2be1
    resource: repo://Directory.Packages.props
  - id: openwiki-source-7ed252a56ded721677ba50a4
    resource: repo://templates/BotFarm.Bot/tests/BotTemplate.UnitTests/BotTemplate.UnitTests.csproj
  - id: openwiki-source-bc9ca3951ca5835042ce7347
    resource: repo://templates/BotFarm.Bot/tests/BotTemplate.UnitTests/BotTemplateModuleTests.cs
  - id: openwiki-source-cd1e88747b6a70de13f4ba8f
    resource: repo://tests/BotFarm.Core.UnitTests/BotFarm.Core.UnitTests.csproj
  - id: openwiki-source-e78abac2f575fb255596329c
    resource: repo://tests/BotFarm.Core.UnitTests/Extensions/BotConfigRegistrationTests.cs
  - id: openwiki-source-84fd40ef616413cb117d41e1
    resource: repo://tests/BotFarm.Core.UnitTests/Helpers/TgUserAuthorizationHelperTests.cs
  - id: openwiki-source-28b96d7707a581693978046f
    resource: repo://tests/BotFarm.Core.UnitTests/Services/BotControlCoordinatorInitializationTests.cs
  - id: openwiki-source-d0f413eb6f380ffa2d995247
    resource: repo://tests/BotFarm.Core.UnitTests/Services/BotControlCoordinatorTests.cs
  - id: openwiki-source-c8127523d71a771d2c7d35c1
    resource: repo://tests/BotFarm.Core.UnitTests/Services/BotModuleDiscoveryTests.cs
  - id: openwiki-source-87c5f84a91fd30f5c467624e
    resource: repo://tests/BotFarm.Core.UnitTests/Services/BotWebhookInitializerServiceTests.cs
  - id: openwiki-source-f896498653cf290f8d5a0b13
    resource: repo://tests/BotFarm.Core.UnitTests/Services/JsonLocalizationServiceTests.cs
  - id: openwiki-source-e4864af8f73998a08072c392
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoAdminHistoryTests.cs
  - id: openwiki-source-3a8c43e08d5c8e303fca443f
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoBotControlStateStoreTests.cs
  - id: openwiki-source-8e270948a1f32961a4a6e0c7
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoChatSettingsRepositoryTests.cs
  - id: openwiki-source-2dae7d6c8c6c0c7b1c6b4e43
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoDbBackupServiceTests.cs
  - id: openwiki-source-994de5f20c7946d212aa2b30
    resource: repo://tests/BotFarm.Core.UnitTests/Services/MongoDbDatabaseServiceTests.cs
  - id: openwiki-source-d988d86839a044a50ddca023
    resource: repo://tests/BotFarm.Core.UnitTests/Services/TelegramClientExceptionTests.cs
  - id: openwiki-source-11421126453da56cc0a38591
    resource: repo://tests/BotFarm.Core.UnitTests/Services/TelegramNotificationServiceTests.cs
  - id: openwiki-source-fdf959d5f24404f773962876
    resource: repo://tests/BotFarm.Core.UnitTests/Services/UpdateDeliveryGuardTests.cs
  - id: openwiki-source-2e24eb17d0d649cf91303988
    resource: repo://tests/BotFarm.Core.UnitTests/Services/UpdateServiceTests.cs
  - id: openwiki-source-0af78b0c4e674c4b4fc43406
    resource: repo://tests/BotFarm.IntegrationTests/Backups/SftpBackupStoreTests.cs
  - id: openwiki-source-7d87d35d931649b4389328bc
    resource: repo://tests/BotFarm.IntegrationTests/BotFarm.IntegrationTests.csproj
  - id: openwiki-source-0118e05eafc2657fac85dbb5
    resource: repo://tests/BotFarm.IntegrationTests/Bots/TestBot/DonationWebhookTests.cs
  - id: openwiki-source-bd92a34192f3b668a4be4701
    resource: repo://tests/BotFarm.IntegrationTests/Bots/TestBot/PaymentSupportWebhookTests.cs
  - id: openwiki-source-dd27294dadd3f5db7a753cb3
    resource: repo://tests/BotFarm.IntegrationTests/Host/BotProfileTests.cs
  - id: openwiki-source-fcc059e4886fbb1f5ce54ac0
    resource: repo://tests/BotFarm.IntegrationTests/Host/BotSettingsSecretExposureTests.cs
  - id: openwiki-source-6f1539190d9d3c8d7e230b3f
    resource: repo://tests/BotFarm.IntegrationTests/Host/LogLevelStartupTests.cs
  - id: openwiki-source-315cc4ff52ead14c063c2e1d
    resource: repo://tests/BotFarm.IntegrationTests/MongoServer.cs
  - id: openwiki-source-506eb56b71c305a3c6d895e7
    resource: repo://tests/BotFarm.IntegrationTests/Persistence/AppSettingsEncryptionTests.cs
  - id: openwiki-source-bc862e4f91b66c527282f907
    resource: repo://tests/BotFarm.IntegrationTests/Persistence/MongoAdminHistoryTests.cs
  - id: openwiki-source-4bf9d30b5b0d5c6b1abe4da1
    resource: repo://tests/BotFarm.IntegrationTests/Persistence/MongoPaymentSettingsStoreTests.cs
  - id: openwiki-source-56fdcf3dbb80942bd58d7d19
    resource: repo://tests/BotFarm.IntegrationTests/Support/BotFarmAppFactory.cs
  - id: openwiki-source-de2851c8e41b16a09251a624
    resource: repo://tests/BotFarm.IntegrationTests/Support/FakeTelegramApi.cs
  - id: openwiki-source-fbe7280ec5a660af9d6284f1
    resource: repo://tests/BotFarm.Shared.UnitTests/BotFarm.Shared.UnitTests.csproj
  - id: openwiki-source-77307a8a18c3819d94233421
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/BotDashboardRenderTests.cs
  - id: openwiki-source-762a1b8edbdee0cefbc132ce
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/BotEnabledControlTests.cs
  - id: openwiki-source-1dd0fcf7126fd856fea9af12
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/ChatInfoDialogTests.cs
  - id: openwiki-source-3af48019bf47409f851d1595
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardBackupsTests.cs
  - id: openwiki-source-ce353ad31c6c84b65b161081
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardChatsRenderTests.cs
  - id: openwiki-source-b1f2fc86ee9cc2aabfa4426b
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardChatsTests.cs
  - id: openwiki-source-76e4e2b325737f1e50dd8331
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DashboardStatsRenderTests.cs
  - id: openwiki-source-04d3badd64e8f5986a83f681
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/DeleteBackupDialogTests.cs
  - id: openwiki-source-fdbfab24f89c92932bc42300
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/SendMessageDialogRenderTests.cs
  - id: openwiki-source-f23f343abbb569284d6fa0b1
    resource: repo://tests/BotFarm.Shared.UnitTests/Components/WaitForNUnitAssertionTests.cs
  - id: openwiki-source-f6698f132c6f37f801d47599
    resource: repo://tests/BotFarm.Shared.UnitTests/Utilities/FormatUtilsTests.cs
  - id: openwiki-source-0a8643d8c85968ba761a4182
    resource: repo://tests/BotFarm.TestKit/AdminUiTestFixture.cs
  - id: openwiki-source-ec31cadb5f92a10c4ed31059
    resource: repo://tests/BotFarm.TestKit/BackupAssert.cs
  - id: openwiki-source-563b9547b63a8cc131a316f3
    resource: repo://tests/BotFarm.TestKit/BackupCatalogBuilder.cs
  - id: openwiki-source-d9771a9b18b4f184d7986345
    resource: repo://tests/BotFarm.TestKit/BackupTestData.cs
  - id: openwiki-source-a8ab47feb2838969804ee63a
    resource: repo://tests/BotFarm.TestKit/FakeHttpMessageHandler.cs
  - id: openwiki-source-ab6c3b5a5ac1bf6c095fd2bc
    resource: repo://tests/BotFarm.TestKit/HybridCacheScope.cs
  - id: openwiki-source-d0d2a6102ccd7afd5a634df3
    resource: repo://tests/BotFarm.TestKit/LoggerSubstituteExtensions.cs
  - id: openwiki-source-c290bd58b9a341e85a0bbbd7
    resource: repo://tests/BotFarm.TestKit/ManualTimeProvider.cs
  - id: openwiki-source-b5dacd86e32373650ec6203f
    resource: repo://tests/BotFarm.TestKit/RenderedComponentAssertExtensions.cs
  - id: openwiki-source-dfbc51617658d4d819503545
    resource: repo://tests/BotFarm.TestKit/TelegramBotClientFactory.cs
  - id: openwiki-source-a4cbd582baf6076937714cb6
    resource: repo://tests/BotFarm.TestKit/TelegramMessageFactory.cs
  - id: openwiki-source-522c50916b08a50ad5220ab6
    resource: repo://tests/BotFarm.TestKit/TelegramRequestAssertHelpers.cs
  - id: openwiki-source-b9ab1357786a324a34ea7168
    resource: repo://tests/BotFarm.TestKit/TempDirectoryScope.cs
  - id: openwiki-source-80a4fec7d08f8b6165a8012c
    resource: repo://tests/BotFarm.TestKit/TestMetrics.cs
  - id: openwiki-source-48d49e75f15b9b856c565a3c
    resource: repo://tests/BotFarm.UnitTests/Authentication/HealthApiKeyAuthenticationHandlerTests.cs
  - id: openwiki-source-589566a8335d3d25db40fe52
    resource: repo://tests/BotFarm.UnitTests/Authentication/SetupCodeServiceTests.cs
  - id: openwiki-source-889e09924fd5ec44035c4b38
    resource: repo://tests/BotFarm.UnitTests/BotFarm.UnitTests.csproj
  - id: openwiki-source-683e202b7779e762b0d5ffb8
    resource: repo://tests/BotFarm.UnitTests/Components/HealthChecksDialogTests.cs
  - id: openwiki-source-0c298d7d4c7ed8653df4a5d2
    resource: repo://tests/BotFarm.UnitTests/Components/LogViewerDialogRenderTests.cs
  - id: openwiki-source-2511e6ab8dc171aa6dc5c17e
    resource: repo://tests/BotFarm.UnitTests/Extensions/HealthEndpointAuthorizationTests.cs
  - id: openwiki-source-2f71b48c886c5210178a34da
    resource: repo://tests/BotFarm.UnitTests/HostedServices/AppSettingsStartupServiceTests.cs
  - id: openwiki-source-2e5d2bc4f5af7a376352e2ea
    resource: repo://tests/BotFarm.UnitTests/HostedServices/NightlyBackupServiceTests.cs
  - id: openwiki-source-0a864b3b845dda89285151c9
    resource: repo://tests/BotFarm.UnitTests/HostedServices/PeriodicShutdownServiceTests.cs
  - id: openwiki-source-f9d237f273312da8da639aa1
    resource: repo://tests/BotFarm.UnitTests/HostedServices/ScheduledJobsOptionsTests.cs
  - id: openwiki-source-a1afafc6c31904d5b8db18f6
    resource: repo://tests/BotFarm.UnitTests/HostedServices/SetupAnnouncementHostedServiceTests.cs
  - id: openwiki-source-6ffc7f57afc091b2b3f1eea5
    resource: repo://tests/BotFarm.UnitTests/Localization/AdminLanguageFileKeyParityTests.cs
  - id: openwiki-source-173284f4cbd21f83bdb77406
    resource: repo://tests/BotFarm.UnitTests/Localization/LanguageFileKeyParityTests.cs
  - id: openwiki-source-e51b414e83409129399ecf54
    resource: repo://tests/BotFarm.UnitTests/Logging/LogLevelControllerTests.cs
  - id: openwiki-source-a9825a65f9f1dcaadd450586
    resource: repo://tests/BotFarm.UnitTests/Pages/Account/LoginModelTests.cs
  - id: openwiki-source-300ed746cad3a604192471a5
    resource: repo://tests/BotFarm.UnitTests/Pages/Account/LogoutModelTests.cs
  - id: openwiki-source-f58a8af365797e8a1d53e668
    resource: repo://tests/BotFarm.UnitTests/Pages/Account/SetupModelTests.cs
  - id: openwiki-source-da330f2afaa355bea566a169
    resource: repo://tests/BotFarm.UnitTests/Pages/AdminHistoryCsvTests.cs
  - id: openwiki-source-6e74009d79e0c5bf04d65a80
    resource: repo://tests/BotFarm.UnitTests/Pages/DashboardMemoryRenderTests.cs
  - id: openwiki-source-1738120bbe96204f177c2286
    resource: repo://tests/BotFarm.UnitTests/Pages/HistoryDashboardRenderTests.cs
  - id: openwiki-source-e2012c4a08961c92b5c9c92c
    resource: repo://tests/TestBot.UnitTests/Controllers/UpdateControllerTests.cs
  - id: openwiki-source-6a6e69b2f93c70aea3f45fde
    resource: repo://tests/TestBot.UnitTests/Handlers/Callbacks/ClearChatDataCallbackHandlerTests.cs
  - id: openwiki-source-cdcda05bbe88e211d4871ce7
    resource: repo://tests/TestBot.UnitTests/Health/TestBotStatsHealthCheckTests.cs
  - id: openwiki-source-1aa36b0f627137c2408dc39b
    resource: repo://tests/TestBot.UnitTests/Services/TestBotDatabaseServiceTests.cs
  - id: openwiki-source-9e4b45c38f8f8e4a834849f1
    resource: repo://tests/TestBot.UnitTests/TestBot.UnitTests.csproj
generated: { by: "claude-code", at: "2026-12-25T10:08:50.044Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# Testing Strategy

## Test projects

The solution targets .NET 10 and has four NUnit unit test projects, which use NSubstitute for substitutes, plus the `BotFarm.IntegrationTests` project described below. The host and Shared test projects also reference bUnit to render Blazor components and click through them, and the host tests use `Microsoft.AspNetCore.TestHost` to run the localization pipeline in memory. Run the whole suite from the repository root:

```sh
dotnet test BotFarm.sln
```

That includes the integration tests, which need Docker. To run only the unit tests, exclude them by name:

```sh
dotnet test BotFarm.sln --filter "FullyQualifiedName!~BotFarm.IntegrationTests"
```

For a focused run, pass one project, optionally with a filter:

```sh
dotnet test tests/BotFarm.Core.UnitTests/BotFarm.Core.UnitTests.csproj --filter "FullyQualifiedName~UpdateDeliveryGuard"
```

| Project | Main coverage |
| --- | --- |
| `BotFarm.Core.UnitTests` | Module discovery and registry, setting validation, stored bot settings (provider, protector, save flow and audit logging), app settings (provider, service, validator, protector, store, options and audit logging), the bot profile service and its rules, Telegram Star payments (settings service and store, donation messages and replies, the payment update handler, the payment commands and the donate and refund callbacks), token verification, bot control and state store, webhook initializer, URL resolvers and secrets, the delivery guard and transient-error classification, chat reachability, update routing, MongoDB services and class maps, backups (archive names, the backup lock, retention settings, checksums, the merged catalog, the copy worker, the remote archive downloader, remote copy status, SFTP settings and secrets), broadcasts, data paths, bot and admin localization, markup, and notifications. |
| `BotFarm.UnitTests` | Host composition (`WebApplicationExtensionsTests`), authentication handlers, the setup code and account pages (in English and Russian), the bot-control panel (including bUnit render tests), the App Settings dialogs and their fields, the log viewer, the Logs card and `LogFileTail`, the log level controller, sign-out, the admin localization pipeline, cookie, switch endpoint and Identity describer, bot and admin language-file key parity and admin keys used in the sources, hosted services and the scheduled-jobs options filled from app settings, health checks, the backup copies card, and NLog configuration. |
| `BotFarm.Shared.UnitTests` | Dashboard components (including bUnit render tests of the shared `BotDashboard` layout, the settings card and dialog, the profile card and dialog, the Payments card and payment settings dialog, the send-message dialog, chats table, the chat info dialog, webhook card, stats card, backups and the delete-backup dialog), the bot on/off control, viewer time-zone display, the language picker, the MudBlazor localizer, the component base class, the main layout, and formatting utilities. |
| `TestBot.UnitTests` | The TestBot module, update controller, update service, handlers, markup, database service, the stats health check against TestBot's database service, and the localized dashboard page. |
| `BotFarm.IntegrationTests` | The whole app in memory against a real MongoDB container and a fake Telegram API: host pipeline, initial setup and admin sign-in, webhook delivery, bot settings startup, storage, encryption and secret exposure, app settings storage and encryption, payment settings storage, the bot profile, the saved log level at startup, the dashboard's first render, telemetry export, backups, the SFTP store against a real SFTP container, SFTP startup and secret exposure, chat-settings, copy-status and admin-history storage, and each bot's own tests under `Bots/<BotName>/`. |
| `<BotName>.UnitTests` (generated) | Created by the bot template from `templates/BotFarm.Bot/tests/BotTemplate.UnitTests`: module discovery and keyed service registration (the host adds the stats health check). The template's own copy is not in `BotFarm.sln`. |

`BotFarm.TestKit` is a support library shared by the test projects. It also has `TestMetrics`, which creates `UpdateMetrics` and `BotEventMetrics` on a meter factory of their own for tests that need one as a dependency but do not check what it records. It provides Telegram client and message factories, outgoing-request assertions, a fake HTTP handler, Mongo cursor and async-enumerable factories, a `HybridCache` scope, temporary-directory scopes, MongoDB driver errors (`MongoErrorFactory`), backup helpers (`BackupTestData` for remote copies, `BackupCatalogBuilder`, which wires a `BackupCatalog` or `RemoteArchiveDownloader` with defaults for the dependencies a test does not set, and `BackupAssert` for operations that must fail with a given `BackupException` reason), a bot-registry factory, admin localization helpers, `ManualTimeProvider`, `TestOptionsMonitor`, an in-memory bot control state store, a test app-settings protector, test SFTP keys and host key fingerprints, and `RepositoryRoot` for tests that read repository files. `LoggerSubstituteExtensions` (`LoggedEntries()`) reads the entries written through a substitute `ILogger` (level, exception, structured values, formatted message) so tests can check what is logged and that no entry contains a secret. `AddAdminLocalizationForTests` registers the real admin localizer over the translation files copied to the test output, `CreateAdminLocalizer<T>()` gives a localizer without a service provider, `CultureScope` switches the current culture and UI culture and restores them on dispose, and `AdminUiTestFixture` is a base fixture that runs every test in `en-US` so English text and formatting assertions hold on any machine; tests that check another language switch inside the test. `WaitForNUnitAssertion` (in `RenderedComponentAssertExtensions`) is the bUnit wait to use with NUnit assertions: it re-runs the assertion after each render until it passes or times out (after 10 seconds by default, because bUnit's one second is too short on busy CI runners), running every attempt in an isolated NUnit context. bUnit's own `WaitForAssertion` would let an early failed attempt fail the test, because NUnit records a failed assertion on the test result before it throws. The `ManualTimeProvider` clock lets tests fire timers and delays deterministically with `Advance`, which the hosted-service, delivery-guard, and alert-throttle tests rely on. Package versions are centrally declared in `Directory.Packages.props`. `Directory.Build.props` treats `CS4014` (an unawaited call) as an error.

CI (`.github/workflows/ci.yml`) restores and builds in Release on every push to `master` and on every pull request, runs the unit tests with the integration tests filtered out, then runs the integration test project as its own step, after an optional Docker Hub login and with Testcontainers' Ryuk container turned off. Every test project, and the bot template's unit test project, references `GitHubActionsTestLogger`, and both CI steps pass `--logger GitHubActions`, so test results appear in the job summary; see [Configuration and Operations](../operations/deployment.md).

## Integration tests

`BotFarm.IntegrationTests` references the host and `BotFarm.TestKit` and uses `Microsoft.AspNetCore.Mvc.Testing`, `Testcontainers`, `Testcontainers.MongoDb` and `Microsoft.Extensions.Diagnostics.Testing`.

- **MongoDB.** `MongoServer` is an assembly-level `[SetUpFixture]` that starts one `mongo:8.3.11` container (the image `docker-compose.yml` runs) for every test and shares a client. It sets `GLIBC_TUNABLES=glibc.pthread.rseq=1` because MongoDB 8 otherwise refuses to start on the Linux 6.19+ kernels GitHub's runners ship. Tests stay apart by using their own databases or by dropping the databases they use first.
- **The app.** `BotFarmAppFactory` (a `WebApplicationFactory<Program>`) runs the whole app in memory, configured as in production, in the `IntegrationTest` environment (it also reads `BotFarm/appsettings.IntegrationTest.json` when present, for bots that need extra settings). By default every referenced bot gets a fake token and admin chat stored as its settings, and is enabled, before the app applies bot states (a test can start without seeded settings), requests reach it through the public host `botfarm.test` as if forwarded by the HTTPS proxy, and it supplies fixed setup-code and health-key values. The app uses fixed database names, so creating a factory drops every database on the test server first, and only one app may run at a time. Disposing the factory stops the app and then waits (up to 30 seconds) until the app's service container has disposed its services, so work done during disposal, such as the final metrics export, has finished before the test goes on: the app's own `Main` disposes the host on its own thread, and the base class can return while that is still under way. The wait is signalled by a log provider that logs nothing, registered by the factory, which the container disposes after the services the host started.
- **SFTP.** `SftpBackupStoreTests` start an `atmoz/sftp:alpine` container of their own for the fixture, with one user that signs in by password or by an ed25519 key generated in the container and a read-only folder, and run `SftpBackupStore` against it, reading the server's host key fingerprint so the store can verify it.
- **OTLP.** `FakeOtlpEndpoint` is a local receiver that records the metric and log exports the app sends.
- **Telegram.** `FakeTelegramApi` replaces `ITelegramBotClientFactory`: bot clients' requests are recorded in `Calls` and answered locally (including `getMe`, files, chat members, messages, invoice links and each bot's profile texts and photo) instead of reaching Telegram. `TelegramUpdates` builds incoming updates.
- **Bot databases without the app.** `BotDatabaseScope` creates a bot database service on a database of its own and drops it on dispose; `PlatformDatabaseService` is an empty bot database service for testing the storage every bot inherits from `MongoDbDatabaseService`.

Coverage: `HostPipelineTests` (anonymous liveness, `/health` with and without the key, HSTS only for forwarded HTTPS, sign-in redirect for a signed-out dashboard request), `InitialSetupTests` and `AdminSignInTests` (setup with the code, sign-in, local-only return URLs, antiforgery on sign-out), `WebhookPipelineTests` (webhook registration, secret rejection, duplicates, group addressing, update metrics), `TelemetryExportTests` (OTLP metric and log export to a fake receiver), `BotSettingsStartupTests` (a bot without settings stays gated until configured and enabled), `BotSettingsSecretExposureTests` (a saved token and webhook secret appear in neither `/health`, telemetry nor logs), `BotProfileTests` (profile texts per language and the photo read back, without touching the on/off state or webhook), `DashboardFirstRenderTests` (dashboard pages served without asking Telegram anything), `LogLevelStartupTests` (a saved Debug level applies from the first log lines), `Persistence/AppSettingsEncryptionTests` and `Persistence/MongoAppSettingsStoreTests` (app settings secrets stored only encrypted, unreadable under another key ring, removed on reset), `Persistence/MongoPaymentSettingsStoreTests`, `Backups/MongoDbBackupServiceTests` (restoring documents, indexes, chat settings and empty or multi-batch collections; bot settings neither changed nor archived; history entries made before a restore kept), `Persistence/MongoAdminHistoryTests` (newest first, paging without repeats or gaps, filters, the 90-day index), `Backups/SftpBackupStoreTests` (upload with checksum, replace, listing, download, delete, the access check, password and key sign-in, host-key mismatch, rejected access, unreachable server), `SftpStartupTests` (SFTP configuration values are ignored; without saved SFTP settings copies are off and no server is contacted), `SftpSecretExposureTests` (SFTP passwords and key text appear in neither the status view, `/health`, telemetry, logs nor alerts), `Persistence/MongoRemoteCopyStatusStoreTests`, `Persistence/ChatSettingsStorageTests`, `MongoBotControlStateStoreTests`, `MongoBotSettingsStoreTests` and `BotSettingsEncryptionTests` (secrets stored only encrypted, unreadable under another key ring), and `Bots/TestBot` (GIF storage, webhook flows, and the donation and payment support flows through the webhook). The bot template adds `Bots/<BotName>/<BotName>Tests.cs` here for each new bot; see [Adding a Bot Module](../workflows/adding-a-bot.md).

## Bot modules and configuration

- `BotModuleDiscoveryTests` cover creating each declared module once, skipping assemblies without the attribute, invalid module types, name ordering, rejecting duplicate names that differ only in case, and distinct component assemblies. `BotRegistryTests` cover keyed lookups and module-order enumeration. `TestBotModuleTests` and `WebApplicationExtensionsTests` check that the host finds TestBot and registers its services keyed by name; `WebApplicationExtensionsTests` also check that every bot module gets a stats health check on its keyed database service. `BotStatsHealthCheckTests` cover the check's results and its registration against the bot's keyed database service. See [Adding a Bot Module](../workflows/adding-a-bot.md).
- `BotConfigValidatorTests` cover token format and the Telegram bot ID inside it, webhook-secret rules, the admin chat ID and emoji length; `BotConfigRegistrationTests` check that `AddBotConfig` fills the named options from the settings provider, does not bind the `Bots` configuration section, and lets the host start without bot settings.

## Bot settings

- `BotSettingsProviderTests` cover the settings states, keeping loaded settings through a store outage, unreadable secrets named without values, change tokens, and persisting on top of current settings. `BotSettingsProtectorTests` check that a value protected for one bot cannot be read for another.
- `BotControlCoordinatorSettingsTests` cover validation, token verification outcomes, duplicate accounts, account-change confirmation, busy and store-unavailable rejections, gating before a token or secret write and restoring on failure, re-applying enabled, disabled, failed and not configured bots, and saved-but-failed applies. `BotSettingsAuditLogTests` check the information and warning entries and that no value is logged.
- `TelegramTokenVerifierTests` cover verified, rejected (401/404) and unreachable outcomes; `TelegramClientExceptionTests` check that Telegram client exceptions for refused connections, timeouts, HTML error pages, malformed JSON and Telegram errors never contain the token, and that the client factory takes no `IHttpClientFactory`. `TelegramBotClientFactoryTests` cover the shared handler.
- `DashboardBotSettingsTests` and `BotSettingsDialogTests` cover the card's view and warnings and the dialog's write-only secret inputs, emoji picker, required replacements for unreadable secrets, account-change confirmation and rejection messages. See [Bot Settings](../architecture/bot-settings.md).

## Webhook delivery

- `UpdateControllerTests` cover metrics recording for each delivery outcome and processed kind, rejecting a wrong secret before the readiness check, the 503 gate (also for a bot with no token), duplicate suppression, redelivery after 401/503, transient retries up to the drop limit, failure-count reset, permanent Telegram rejections, and alerts throttled to one per minute. Alert send failures are not tested here, because the notification service never throws. `UpdateDeliveryGuardTests`, `WebhookSecretProviderTests`, and `TransientErrorsTests` cover the guard's windows and capacity, configured and derived secrets, and error classification. See [Telegram Webhook Integration](../integrations/telegram-webhooks.md).
- `BotWebhookInitializerServiceTests` and the resolver tests cover enable/disable order, resolver precedence, missing resolvers, HTTPS validation, environment variables, ngrok retries, building the update service before the webhook is set (a failure there stops the enable), and command-menu registration (after the webhook, deleting empty lists, reporting failures without failing enable). `BotCommandMenuTests` cover the per-language scopes, visibility, missing descriptions and Telegram's limits.

## Bot lifecycle control

- `BotControlCoordinatorInitializationTests` cover loading settings before control state, seeding missing state disabled, saved state taking precedence, concurrent seeding, `NotConfigured` bots (saved desired state kept, enable, webhook info and drop refused, Retry reloading settings, shutdown and maintenance skipping the pause), a settings read failure keeping the bot `Unknown`, unknown and gated status when the store is unavailable, retry after recovery, and cancellation. `BotControlCoordinatorTests` cover persistence before apply, writes whose answer is lost (the bot stays `Unknown` until a retry), per-bot serialization, gating, retry exhaustion, maintenance pauses, dropping pending updates without changing state (and refusing while a transition runs), and sanitized failures. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md).
- `MongoBotControlStateStoreTests` cover insert, read, and upsert, failures wrapped in `PersistenceException`, lazy database creation that retries after a factory failure, and deserializing records that contain unknown fields.
- `BotControlStartupServiceTests` cover waiting for application start. `BotEnabledControlTests` cover the shared on/off switch: explicit targets, the applying state, retryable errors without provider detail, the busy notice, retry, switches disabled until state is known, and a not configured bot (switch disabled, a link that opens the settings dialog, status reloaded after a save). `DashboardBotControlTests` check that the dashboard keeps unknown, applied and error statuses and lists log files from the data folder; `DashboardBotControlRenderTests` render the panel with bUnit and check the applying state while a toggle runs, retry buttons for failed or unconfirmed bots, and the empty message. `DashboardControllerTests` check that bots are paused before the host stops when requested.

## Hosted services, setup, and operations

- `NightlyBackupServiceTests` cover next-run calculation across time zones and daylight-saving transitions, continuing after one bot fails (with one alert), a `BackupException` logged as a warning without an alert, cancellation, replanning when the time, zone or on/off switch changes (a running backup is never cancelled), and settings that load after the service started. `ScheduledJobsOptionsTests` cover the defaults before settings load, saved values, change notifications and ignoring the configuration sections. `AppSettingsStartupServiceTests` cover the load at start and retries with doubling delays from 5 seconds to 5 minutes. `PeriodicShutdownServiceTests` cover the interval and stopping early.
- `SetupCodeServiceTests` cover generated and configured codes, case-sensitive verification, invalidating the code after success, and one admin from concurrent attempts. `SetupAnnouncementHostedServiceTests` cover logging the code without revealing a configured value and surviving an unreachable identity store. `SetupModelTests` and `LoginModelTests` cover the first-run redirects (driven by the asynchronous admin-account check, so their `OnGet` tests are async) and sign-in, and that validation, lockout and setup-code errors are returned in Russian when the UI culture is Russian (the setup-code failure is still logged in English). `LogoutModelTests` check that a GET only redirects home, a POST signs out, and the page does not opt out of antiforgery validation. See [Operator Dashboard and Administration](../workflows/operator-dashboard.md).
- `NLogConfigTests` and `AppDataPathsTests` cover the data-folder layout. `LanguageFileKeyParityTests` read every bot directory under the copied `Languages` folder and fail when a locale misses a key another locale defines or has an empty value. `AdminLanguageFileKeyParityTests` do the same for every set under `AdminLanguages`, and also require the host and shared sets, an English file in every set, exactly the shared languages in the host set, only shared languages in the other sets (so a bot set may cover just English), and a `LanguageName` in each shared file. The admin localization tests are described in [Admin UI Localization](../architecture/admin-localization.md). `MemoryHealthCheckTests` and `AppStatsHealthCheckTests` cover health data, and `MemoryCheckOptionsTests` cover binding the threshold and refusing a non-positive one.
- `HealthApiKeyAuthenticationHandlerTests` cover no result without a bearer token or without a configured key, failure on a wrong key, success with the configured key (case-insensitive `Bearer` prefix), and the validator that accepts an empty key or one of at least 32 characters. `HealthEndpointAuthorizationTests` start a test server with the admin cookie, `AnswerHealthWithUnauthorized` and `AddHealthApiKey` wired as the host wires them: `/health` with the key is allowed, a missing or wrong key gets `401` rather than a sign-in redirect, any token is rejected when no key is configured, an admin page still redirects to sign-in when the key is sent, and a too-short key stops startup. `HealthReportJsonWriterTests` check the JSON body's overall status and per-check entries. `HealthChecksDialogTests` open the Health checks dialog with bUnit and check that every check is listed with its status, data (such as the memory check's `UsedBytes`) and error, that Refresh runs the checks again, and that a failed run shows a translated error without exception text. `MemoryHealthCheckTests` cover the memory threshold and the reported data. See [Configuration and Operations](../operations/deployment.md).

## App settings, payments and profiles

- `AppSettingsProviderTests`, `AppSettingsServiceTests`, `AppSettingsValidatorTests`, `AppSettingsProtectorTests`, `AppSettingsOptionsTests`, `AppSettingsAuditLogTests` and `MongoAppSettingsStoreTests` cover loading and change notifications, saving and resetting results, validation limits, secret protection, the options filled from each group, and audit entries without values. `LogLevelControllerTests` cover the local copy, the fallback levels and following saved changes. `AppSettingsDialogTests`, `BackupSettingsDialogTests`, `LogSettingsDialogTests`, `SettingsFieldTests` and `DashboardLogsRenderTests` cover the dashboard side. See [App Settings](../architecture/app-settings.md).
- The `Payments` tests in `BotFarm.Core.UnitTests` and the `PaymentsService*Tests` cover the donation and refund flows, payment support commands, settings validation and caching, the Star balance and the Donate button; `DashboardPaymentsTests` and `PaymentSettingsDialogTests` cover the card and dialog. See [Telegram Star Payments](../integrations/telegram-stars-payments.md).
- `BotProfileRulesTests` and the `BotProfileService*Tests` cover the profile limits, loading per language, saving texts and the photo; `DashboardBotProfileTests`, `BotProfileDialogTests` and `BotProfileFailureTextTests` cover the card, dialog and failure texts. See [Bot Settings](../architecture/bot-settings.md).

## Admin action history

- The two `MongoAdminHistoryTests` cover storage: the unit tests check that a failed or stuck write is logged and never thrown, and that a failed read throws `PersistenceException`; the integration tests check order, paging, filters and the index that removes entries after 90 days. `AdminHistoryFailureTests` cover which exceptions are refusals (not recorded) and which reason a failure gets.
- `HistoryDashboardRenderTests` cover the page: administrators, actions, details and results as text (also in Russian), paging, filters and the bot in the address, loads superseded by a newer one, and the CSV download. `AdminHistoryCsvTests` cover the file format, including names that would run as spreadsheet formulas. `AdminHistoryTextTests` fail when an action, detail or reason code has no text in a shared language.
- What each action records is tested next to the action: the card and dialog tests, `RefundCallbackHandlerTests`, the settings and profile service tests, `LoginModelTests`, `SetupModelTests` and `DashboardMemoryRenderTests` (a shutdown is recorded before the app stops). They also check that refused and cancelled actions record nothing.

See [Admin Action History](../architecture/admin-history.md).

## Config dialog

`UpdateServiceTests` cover the `/config` screens, the administrator check for admin-only buttons and toggles, unavailable buttons, toggles that carry the state to save (so a repeated stale press never switches a setting back), failures while reading or saving a state, and duplicate or reserved handler keys failing construction. `MarkupServiceTests` cover the keyboard layout: button pairs, long labels on rows of their own, on and off markers, and the Back button. See [Bot Runtime Lifecycle](../architecture/bot-runtime.md#config-dialog).

## Telemetry

`UpdateMetricsTests`, `BotEventMetricsTests`, `MetricsLinksTests` and `TelemetryOptionsTests` (Core) and `TelemetryRegistrationTests`, `TelemetryStartupServiceTests`, `AppMemoryMetricsTests`, `ExportFailureLogTests`, `DashboardDefinitionTests` and `LocalStackDefinitionTests` (host) cover instruments and tags, startup zeros, export on/off and endpoint precedence, outage logging, the Grafana dashboard JSON, and the local monitoring stack. `MetricsLinkRenderTests` cover the admin Metrics link, and `DashboardMemoryRenderTests` cover the App card: the memory gauge and share of the threshold, the button order, the Health checks button opening its dialog, and the memory Metrics link, which appears only when a dashboard address is set. `TelemetryExportTests` also check that the line logged when the app stops is exported. See [Metrics and Observability](../operations/observability.md).

## Persistence and UI

- `MongoDbDatabaseServiceTests`, `MongoChatSettingsRepositoryTests`, and `MongoDbBackupServiceTests` cover the estimated chat count, cached chat settings and language defaults, moving chat settings to a new chat ID (missing source, kept existing target, source kept when the insert fails), settings updates that drop the chat-ID list without loading it, deleting chat settings with cache removal, reading a chat's stored fields as display text (stored order, internal fields left out, `null` without writes for an unknown chat), collection-operation failures propagating to the caller and one alert per failed backup or restore, refusal when pausing fails, partial-archive cleanup, saving and restoring each collection's index definitions (and keeping current indexes for archives without them), 500-document restore batches, empty-collection replacement, target preservation when staging, index creation, or rename fails, clearing the bot's cache after a restore, `Busy` while another action holds the backup, and restoring from the SFTP server. `MongoClassMapsTests` cover the storage mappings of the core models. The SFTP copy services are covered as described in [SFTP Backup Copies](../integrations/sftp-backup-copies.md). See [Persistence and Backups](../architecture/persistence-and-backups.md).
- `MongoDbDatabaseServiceTests` cover the `MigrateChat` order (settings before the bot hook), equal chat IDs, and failure propagation, and the `DeleteChat` order (bot data before settings, settings kept when the hook fails); `UpdateServiceTests` check that the new-supergroup notice moves data before calling the hook once, the old-group notice does not migrate, and a failed move is logged, rethrown, and skips the hook; they also check that an unsupported chat language is not saved. `JsonLocalizationServiceTests` cover falling back to the default language for a missing language or key. `TestBotDatabaseServiceTests` and `GifDataSerializationTests` cover the single `GifData` collection: the `ChatId`-first compound key, the duplicate-key save retry, chat-range deletes that never drop a collection, GIF migration that keeps existing target records, and deleting a chat's GIF range with its settings.
- `TelegramNotificationServiceTests` cover HTML escaping and message-length truncation for admin alerts, a failed alert logged as a warning instead of thrown, and `SendMessage` still throwing when sending to a chat fails. `TelegramBroadcastServiceTests` cover pacing, unreachable versus failed chats, rate-limit retries and their limit, progress, cancellation, and one broadcast per bot; `ChatReachabilityTests` cover which Telegram errors mean lost access. `TgUserAuthorizationHelperTests` cover private chats, anonymous administrators posting as the group (but not as another chat, and not for a callback sender), administrator lookup, callback-sender checks, and denials. TestBot's `ClearChatDataCallbackHandlerTests` cover its admin-only config button, the confirmation, and clearing the data.
- Shared component tests work through the rendered UI: they set state through services and parameters, act by clicking, and assert on markup, snackbars and substitute calls; busy states are held open with a `TaskCompletionSource` and checked through disabled buttons and progress indicators. `DashboardBackupsTests` and `DashboardBackupsRenderTests` cover loading through the catalog, translated success and failure-reason texts, progress and disabled actions, the delete dialog's chosen places and warnings for a place that kept the backup, Copy now, restoring and downloading SFTP-only backups as the signed-in user, and the catalog's order and remote status; `DeleteBackupDialogTests` cover the place checkboxes, a plain confirmation for one place, and that neither place cannot be confirmed. `DashboardStatsRenderTests` cover statistics loading (cached on open, re-read from the database on Refresh) and load errors, the chats-by-language breakdown (largest first with count and share, folding the smallest languages into one row, less-than-one-percent shares, hidden with no chats), and the dark-mode preference in the layout. `DashboardChatsTests` cover chat paging that fetches Telegram details only for the requested page, marks unavailable chats and retries them on the next load, reuses cached names until a refresh, and keeps order and numbering when parallel fetches finish out of order; they also cover clipboard copy, opening the send-message dialog, opening the chat info dialog from a chat's name (without a name for an unavailable chat) and acting on its send or delete choice, deleting one chat (confirmed, cancelled, failed), cleaning up only unreachable chats after confirmation, and send-to-all broadcasts (confirming submit handler, no chats, cancelled editor, partial failures, errors, and finishing quietly after the page is closed), plus a not configured bot shown as such instead of an error and Telegram failures logged with the exception but shown only by error code. `ChatInfoDialogTests` render the chat info dialog against a substitute database service and Telegram client: the name, type and ID header (long names cut as in the chat list), chat details, the bot's status with administrator rights, a member's or restricted bot's permissions and channel rights, administrators ordered owner first, then people, then bots, stored settings (shown, none, or failed to load while the chat still shows), a private chat that asks Telegram only for the chat, a failed chat request shown by error code without exception text, a not configured bot, one failed part leaving the others shown, the placeholder while loading, the send, delete and close results, copying the ID, and Russian texts. `DashboardWebhookRenderTests` cover the webhook card: URL, pending count and last error, copying the URL, the unavailable state, confirming or cancelling a drop, the busy notice, and reloading after the bot is turned off. `BotDashboardRenderTests` check that the layout puts the standard cards for the given bot in both columns, places extra content after them, shows the bot's History link in the app bar, followed by the Metrics link only when a dashboard address is set, replaces the stats card when `Stats` is set, shows the bot name as the title and logo alt text with the footer, and leaves the logo and footer outlets empty when they are not given. `LanguagePickerTests`, `AdminMudLocalizerTests`, `AppRenderTests` (the page's `lang` attribute) and the Russian `MainLayoutTests` case cover language switching and translated chrome. `LogViewerDialogRenderTests` wait for the viewer's `aria-busy='false'` loading state before asserting, and cover level highlighting, the errors-only filter, the live tail (appended entries, pausing with an awaited click because the tail's polling keeps the renderer busy, no tail for archives), the newest-entries cap, and an empty file. `DashboardChatsRenderTests` render the table with bUnit and check that names longer than 45 characters are cut with an ellipsis and get a full-name tooltip, short names are shown in full without one, and copying a long name copies the full name. `FormatUtilsTests` cover byte formatting and `Truncate`, which counts user-perceived characters so emoji are never split and trims trailing whitespace before the ellipsis. `SendMessageDialogRenderTests` cover editor module initialization, sending HTML and closing, warnings for an empty message, errors that keep the dialog open, ignoring a second send while one is in flight, a submit handler that accepts (closing with the message instead of sending) or declines, cancel, module disposal, and Telegram rejections, unreachable Telegram and a not configured bot shown without exception text while the dialog stays open. `DisplayTimeZoneTests` cover converting stored times to the viewer's IANA zone, falling back to the server zone for a missing or unknown ID.

The unit tests use substitutes and helpers; the integration tests add real MongoDB and the real host pipeline. Neither replaces checks against real Telegram credentials, container health probes, or public webhook connectivity.
