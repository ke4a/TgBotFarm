# Creating a bot by hand

The scripts in [Creating a New Bot](../README.md#-creating-a-new-bot) generate everything described here. Read this
guide to understand the generated code, to extend it, or to add a bot without the scripts.

A bot is a Razor class library project (`Microsoft.NET.Sdk.Razor`) referencing `BotFarm.Core` and `BotFarm.Shared`.
Adding a bot needs no changes to the host's code: implement and declare `IBotModule` in the bot project (step 6),
add a `ProjectReference` to `BotFarm.csproj` (step 7) and enter the bot's settings on the dashboard (step 10).

## 1. Create Bot Service

```csharp
public class TestBotService : BotService
{
    public TestBotService(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        ITelegramBotClientFactory clientFactory,
        ILogger<TestBotService> logger,
        IOptionsMonitor<BotConfig> botConfigs,
        IWebhookSecretProvider webhookSecretProvider,
        IAppDataPaths dataPaths)
        : base(identity, clientFactory, logger, botConfigs, webhookSecretProvider, dataPaths)
    {
    }

    public override async Task Initialize(CancellationToken cancellationToken = default)
    {
        // Bot-specific initialization
        await base.Initialize(cancellationToken);
    }
}
```

`ITelegramBotClientFactory` and `IAppDataPaths` are registered by `AddCoreServices` and resolved automatically by DI.

`BotIdentity` carries the bot's name into the base class, so `Name` and the log prefix are derived
from it automatically. The host registers each bot's `BotIdentity` from its module's `Name` (step 6),
keyed by the bot name: bot classes take it from DI with `[FromKeyedServices(Constants.Name)] BotIdentity identity`.

## 2. Create update handler service

Derive from `UpdateService<TChatSettings>`, passing your bot's chat settings type. The base class
already routes bot commands (in private chats, or addressed as `/command@your_bot_username` in groups),
callback queries, and the bot being added to a chat. All other updates are passed to `OnUpdate`,
where you implement your bot's own behavior:

```csharp
public class TestBotUpdateService : UpdateService<TestBotChatSettings>
{
    public TestBotUpdateService(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        [FromKeyedServices(Constants.Name)] IBotService botService,
        IBotControlService botControlService,
        ILogger<TestBotUpdateService> logger,
        IDatabaseService databaseService,
        ILocalizationService localizationService,
        IMarkupService markupService,
        [FromKeyedServices(Constants.Name)] IEnumerable<ICommandHandler> commandHandlers,
        [FromKeyedServices(Constants.Name)] IEnumerable<ICallbackHandler> callbackHandlers
        /* Inject other required services */)
        : base(identity, botService, botControlService, logger, databaseService,
            localizationService, markupService, commandHandlers, callbackHandlers)
    {
    }

    protected override async Task OnUpdate(Update update)
    {
        // Handle bot-specific update types, e.g. GIF messages:
        if (update.Message?.Type == MessageType.Animation)
        {
            /* ... */
        }
    }
}
```

If a bot needs different routing, it can override `ProcessUpdate` entirely and reuse the protected
helpers (`HandleCommand`, `HandleCallback`, `TryParseCallbackData`, `Welcome`, `OpenConfig`, `ShowConfig`,
`ShowLanguages`, `CloseConfig`, `SetLanguage`). An override should pass callback queries to
`base.ProcessUpdate`: the platform's availability and admin checks for config buttons (see
[Config dialog](#config-dialog)), the handling of toggle presses and the built-in Language, Close and language-set
callbacks run there. `HandleCallback` alone does not handle a toggle press: it reaches the toggle's empty `Handle`,
which saves nothing and never answers the press.

Implement bot-specific commands/callbacks as separate classes. Each command handler implements `ICommandHandler`
(`string Command { get; }`, `Task Handle(Message message, string language)`);
each callback handler implements `ICallbackHandler`
(`string CallbackKey { get; }`, `Task Handle(string callbackId, Message message, User user, string parameter, string language)`).
Register them as keyed services under your bot's name, and the base class will dispatch to the
matching handler:

```csharp
public class GetLastGifCommandHandler : ICommandHandler
{
    public string Command => Constants.Commands.GetLastGif;

    public GetLastGifCommandHandler(/* only the dependencies this command needs */) { }

    public async Task Handle(Message message, string language) { /* ... */ }
}
```

```csharp
services.AddKeyedScoped<ICommandHandler, GetLastGifCommandHandler>(Constants.Name);
```

The two shared framework commands (`/start`, `/config`) and the callbacks of the config dialog and the
language list are built in via the protected helpers on `UpdateService<TChatSettings>` - no handler class needed
for those. Their keys are reserved (see [Config dialog](#config-dialog)).

### Config dialog

`/config` opens the bot's settings dialog, one message whose buttons are laid out two per row: the built-in
**Language** button, then the bot's own config buttons in registration order, and **Close** on a row of its own. A
label longer than 15 characters in the chat's language gets a full-width row of its own, so Telegram does not cut it
on narrow phone screens; shorter labels share a row. Language lists the bot's languages and switches the
chat to the one pressed; Close deletes the dialog message, or removes its keyboard when Telegram no longer lets the
bot delete it. The Language and Close buttons are for the chat's administrators (and anyone in a private chat). The labels and
texts of the main screen, the Back, Close and Language buttons and the alert come from the shared language files, which
a bot can override in its own. The language screen uses the `ChooseLanguage`, `NowISpeak` and `Language` keys (the
last is each language's own name), which the bot's own `Languages/<BotName>/*.json` files must provide.

A bot adds a button to the dialog with a callback handler that implements `IConfigButton`, an `ICallbackHandler`
with three more members:

- `LabelKey` - the key of the button's label in the bot's `Languages/<BotName>/<locale>.json` files. The key must
  be in every language file of the bot. A language without it shows the `en-US` label; when there is no text anywhere,
  the dialog fails to open.
- `AdminOnly` - `true` when only administrators (and anyone in a private chat) may press the button and the buttons
  on its screens. Other users get an alert "Only administrators can do this."
- `IsAvailable` - `true` by default. While it is `false`, the button is left out of the dialog, and pressing it or a
  button on its screens does nothing.

Register it like any callback handler, as a keyed `ICallbackHandler`. Nothing else is needed for the button to appear:

```csharp
services.AddKeyedScoped<ICallbackHandler, ClearChatDataCallbackHandler>(Constants.Name);
```

The button's `CallbackKey` is the callback data its press sends. TestBot's button asks for confirmation before it
clears the chat's data:

```csharp
public class ClearChatDataCallbackHandler : IConfigButton
{
    public ClearChatDataCallbackHandler(/* only the dependencies this button needs */) { }

    public string CallbackKey => Constants.Callbacks.ChatDataClear;

    public string LabelKey => "ClearChatDataButton";

    public bool AdminOnly => true;

    public async Task Handle(string callbackId, Message message, User user, string parameter, string language)
    {
        if (parameter == "yes")
        {
            await _databaseService.ClearChatData(message.Chat.Id);
            await _botService.Client.EditMessageText(
                message.Chat.Id,
                message.MessageId,
                _localizationService.GetLocalizedString(_identity.Name, "DataCleared", language),
                replyMarkup: _markupService.AddConfigBackButton(new InlineKeyboardMarkup(), language));
        }
        else
        {
            await _botService.Client.EditMessageText(
                message.Chat.Id,
                message.MessageId,
                _localizationService.GetLocalizedString(_identity.Name, "AreYouSureClear", language),
                replyMarkup: _markupService.GenerateClearChatDataMarkup(language));
        }

        await _botService.Client.TryAnswerCallbackQuery(callbackId, _logger);
    }
}
```

A button's screens are shown by editing the dialog message in place: call `EditMessageText` on the callback's
`message`, not `SendMessage`, so the dialog stays one message. Give the screen's buttons callback data with the same
key and a parameter (`chatdata-clear:yes`), so the platform's checks below apply to them.

`MarkupService.AddConfigBackButton(keyboard, language, backCallbackData)` adds a localized **Back** button as the
keyboard's last row. Without `backCallbackData` it leads to the dialog's main screen; for a deeper screen, pass the
callback data of the screen above it. TestBot's confirmation keyboard sends **No** to the main screen
(`Constants.Callbacks.Config` from `BotFarm.Core`), and adds Back:

```csharp
public InlineKeyboardMarkup GenerateClearChatDataMarkup(string language)
{
    var keyboard = new InlineKeyboardMarkup()
        .AddButton(
            LocalizationService.GetLocalizedString(Name, "Yes", language),
            $"{Constants.Callbacks.ChatDataClear}:yes")
        .AddButton(
            LocalizationService.GetLocalizedString(Name, "No", language),
            BotFarm.Core.Constants.Callbacks.Config);
    return AddConfigBackButton(keyboard, language);
}
```

For every press of a config button's key, `UpdateService` checks availability and, for `AdminOnly` buttons, admin
rights, before it calls the handler, so `Handle` does not repeat them. Presses of any other callback key reach the
handler without a check: a handler that is not an `IConfigButton`, or a button's screen that uses another key, checks
permissions itself.

Command and callback keys must be unique among the bot's handlers. A handler that registers the same key as another
handler, or one of the keys the platform reserves (`/start`, `/config`, `config`, `config-language`, `config-close`,
`language-set`), makes enabling the bot fail, which shows as Error. The clash is found when the bot is enabled, not
when the first update arrives.

#### Toggle buttons

A toggle is a config button for one on/off chat setting. The bot says only how to read and save the setting; the
platform shows the state, handles the press and redraws the dialog. A toggle implements `IConfigToggle`, which is an
`IConfigButton` (with `LabelKey`, `AdminOnly` and `IsAvailable` as above) plus two methods:

- `IsOn(long chatId)` - whether the setting is on in the chat.
- `SetOn(long chatId, bool on)` - saves the setting for the chat.

There is no `Handle` to write: the platform handles the press in `base.ProcessUpdate`. The main screen shows the toggle's label as `✅ <text>` when the setting is on and
`❌ <text>` when it is off, the same in every bot; the text is the `LabelKey` text in the chat's language. A press
saves the opposite state and redraws the main screen in place. The button carries the state it switches to
(`<CallbackKey>:1` or `<CallbackKey>:0`), so two near-simultaneous presses on the same dialog leave the setting in
the state both buttons showed instead of flipping it back. The availability and admin checks above apply to a toggle
as to any config button.

The example is a hypothetical previews setting of a bot called MyBot (TestBot has no toggle). It keeps the
setting in the bot's chat settings. Add a `bool` property to the bot's chat settings class (a chat without a
settings document reads as off):

```csharp
public class MyBotChatSettings : ChatSettings
{
    public bool PreviewsEnabled { get; set; }
}
```

Add two methods to the bot's database service, built on the protected `GetChatSettings<TSettings>` (which returns
`null` when the chat has no settings yet) and `UpdateChatSettings<TSettings>` (which creates the settings when they are
missing), and declare them on the bot's database service interface:

```csharp
public class MyBotDatabaseService : MongoDbDatabaseService, IMyBotDatabaseService
{
    // constructor and the rest of the bot's database operations

    public async Task<bool> GetPreviewsEnabled(long chatId)
    {
        var settings = await GetChatSettings<MyBotChatSettings>(chatId);
        return settings?.PreviewsEnabled ?? false;
    }

    public async Task SetPreviewsEnabled(long chatId, bool enabled)
    {
        await UpdateChatSettings(
            chatId,
            Builders<MyBotChatSettings>.Update.Set(x => x.PreviewsEnabled, enabled));
    }
}
```

The toggle calls them:

```csharp
public class PreviewsToggle : IConfigToggle
{
    private readonly IMyBotDatabaseService _databaseService;

    public PreviewsToggle(IMyBotDatabaseService databaseService)
    {
        _databaseService = databaseService;
    }

    public string CallbackKey => Constants.Callbacks.Previews;

    public string LabelKey => "PreviewsButton";

    public bool AdminOnly => true;

    public Task<bool> IsOn(long chatId) => _databaseService.GetPreviewsEnabled(chatId);

    public Task SetOn(long chatId, bool on) => _databaseService.SetPreviewsEnabled(chatId, on);
}
```

Register it like any config button, as a keyed `ICallbackHandler`. Toggles and other buttons can be mixed; they
appear in registration order:

```csharp
services.AddKeyedScoped<ICallbackHandler, PreviewsToggle>(Constants.Name);
```

Things to keep in mind:

- Telegram allows 64 bytes of callback data, and a press sends `<CallbackKey>:1` or `<CallbackKey>:0`, so the key
  must leave 2 bytes free. Toggle keys follow the same uniqueness rules as other callback keys.
- The `LabelKey` text must be in every language file of the bot, as for other config buttons. The marker and its
  space count toward the 15-character limit for sharing a row, so a text of 14 characters or more gets a row of its
  own.
- `IsOn` runs for every available toggle each time the main screen is drawn, so keep it cheap. When it throws, the
  dialog is not drawn.

Use a toggle when the setting has exactly two values and a press needs no confirmation. Use a button with nested
screens when the setting has more than two values, needs input, or is an action that should ask for confirmation, as
TestBot's clear-data button does.

### Command menu

Each time a bot is enabled, BotFarm registers its Telegram command menu (the "/" button and command suggestions)
with `setMyCommands`. A command handler takes part by setting two optional members:

- `DescriptionKey` - the key of the command's description in the bot's `Languages/<BotName>/<locale>.json` files.
  Commands without a key, or whose key has no text, stay out of the menu.
- `Visibility` - who sees the command: `CommandVisibility.Everyone` (the default), `GroupAdmins` (group
  administrators and private chats) or `PrivateChats`. This only affects the menu; the handler still checks
  permissions itself.

For example, a handler for a made-up `/stats` command that only group administrators see:

```csharp
public string DescriptionKey => "StatsCommandDescription";

public CommandVisibility Visibility => CommandVisibility.GroupAdmins;
```

The shared commands read their descriptions from the `StartCommandDescription` key in the bot's language files
(private chats only) and from the `ConfigCommandDescription` key in the shared language files (everyone). The menu
is registered for each language file, under the language's two-letter code, and once without a language code using the
`en-US` texts. Command names must be 1-32 lowercase letters, digits or underscores, descriptions at most 256
characters, and each menu at most 100 commands; `BotCommandMenu.Build` throws when a bot breaks these limits, so a
unit test that builds the bot's menus catches it. If registration fails at runtime, the bot keeps running and an
error alert is sent to its admin chat.

## 3. Create update controller

The route must be "api/bot_name/[controller]". Derive from `UpdateControllerBase`, which checks the
webhook secret, waits until the bot is ready, skips updates Telegram has already delivered, and logs and
alerts admins (at most once a minute per bot) when processing an update fails. After a temporary failure
(for example, MongoDB or Telegram unreachable) it answers 503 so Telegram delivers the update again, and
drops the update after 5 such attempts; other failures are acknowledged so later updates are not blocked.

```csharp
[ApiController]
[Route("api/TestBot/[controller]")]
public class UpdateController : UpdateControllerBase
{
    public UpdateController(
        [FromKeyedServices(Constants.Name)] IUpdateService updateService,
        IWebhookSecretProvider webhookSecretProvider,
        IUpdateDeliveryGuard deliveryGuard,
        INotificationService notificationService,
        ILogger<UpdateController> logger)
        : base(updateService, webhookSecretProvider, deliveryGuard, notificationService, logger)
    {
    }
}
```

## 4. Register Bot Services

Create an extension method to register your bot services (see
[TestBot/Extensions/ServiceCollectionExtensions.cs](../TestBot/Extensions/ServiceCollectionExtensions.cs) for the full version).
Register the shared bot services (`IBotService`, `IUpdateService`, `IDatabaseService`, `IMongoDbDatabaseService`, handlers)
keyed by the bot's name only. The host finds every bot through its module (step 6) and resolves these keyed services
by bot name for the control coordinator, dashboards, notifications and backups. The host also registers the bot's
`BotIdentity` and its `BotConfig` (the bot's stored settings, served as `IOptionsMonitor<BotConfig>`), so the bot
does not register them.

```csharp
public static IServiceCollection AddTestBotServices(this IServiceCollection services)
{
    // Bot, update handling, commands and callbacks
    services.AddKeyedSingleton<IBotService, TestBotService>(Constants.Name)
            .AddKeyedScoped<IUpdateService, TestBotUpdateService>(Constants.Name)
            .AddKeyedScoped<ICommandHandler, GetLastGifCommandHandler>(Constants.Name)
            .AddKeyedScoped<ICallbackHandler, ClearChatDataCallbackHandler>(Constants.Name)
            .AddScoped<ITestBotMarkupService, TestBotMarkupService>();

    // Database service, exposed as the keyed IDatabaseService and IMongoDbDatabaseService used by backups and dashboards
    services.AddSingleton<TestBotDatabaseService>()
            .AddKeyedSingleton<IDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<TestBotDatabaseService>())
            .AddKeyedSingleton<IMongoDbDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<TestBotDatabaseService>())
            .AddSingleton<ITestBotDatabaseService>(s => s.GetRequiredService<TestBotDatabaseService>());

    return services;
}
```

## 5. Store bot data

Keep each kind of bot data in one collection, with the chat (and user) it belongs to as the document `_id`,
the way TestBot stores `GifData`. Creating a collection per chat is not recommended.

```csharp
public class GifData
{
    [BsonId]
    public GifDataKey Id { get; set; } = new();
    public string FileId { get; set; } = string.Empty;
}

public class GifDataKey
{
    [BsonElement(Order = 1)]
    public long ChatId { get; set; }

    [BsonElement(Order = 2)]
    public long UserId { get; set; }
}
```

Uniqueness lives in `_id` rather than in a unique index: backups store documents only, and a restore recreates
the collections without secondary indexes, but `_id` is always unique.

To read or delete everything for one chat, query an `_id` range with `ChatId` fixed and `UserId` from `MinKey`
to `MaxKey` (see `ChatRangeFilter` in [TestBot/Services/TestBotDatabaseService.cs](../TestBot/Services/TestBotDatabaseService.cs)).
This only works if the key class serializes `ChatId` first.

```csharp
new BsonDocument("_id", new BsonDocument
{
    { "$gte", new BsonDocument { { "ChatId", chatId }, { "UserId", BsonMinKey.Value } } },
    { "$lte", new BsonDocument { { "ChatId", chatId }, { "UserId", BsonMaxKey.Value } } }
});
```

When a group becomes a supergroup, Core moves the chat's `ChatSettings` to the new chat ID automatically.
If your bot stores other per-chat data, override `MigrateBotChatData(long fromChatId, long toChatId)` in your
`MongoDbDatabaseService` subclass (see TestBot's override in
[TestBot/Services/TestBotDatabaseService.cs](../TestBot/Services/TestBotDatabaseService.cs)). The override must:

1. touch only the bot's own database;
2. keep the data already stored under the new chat ID when both chats have a record;
3. be safe to run more than once.

The dashboard can delete a chat from the bot, one at a time or for every chat the bot can no longer reach
(the bot was kicked or blocked, or the chat no longer exists). Core deletes the chat's `ChatSettings`.
If your bot stores other per-chat data, also override `DeleteBotChatData(long chatId)` to delete it
(TestBot's override clears the chat's GIF records). The override must touch only the bot's own database and
be safe to run more than once. It runs before the settings are deleted, so if it fails the chat stays listed
and the deletion can be retried.

For one-time side effects, such as a message to the upgraded chat, override `OnChatMigrated` in your
`UpdateService` subclass. It runs once per upgrade, after the data has moved. The old group no longer accepts
messages, so send to the new chat ID it receives.

## 6. Implement the bot module

Add a class implementing `IBotModule` and declare it with an assembly attribute
(see [TestBot/TestBotModule.cs](../TestBot/TestBotModule.cs)). At startup the host creates the declared module,
registers its services and health checks, and makes the Razor pages in its assembly routable. The class needs
a public parameterless constructor, and its `Name` must be unique: it is the key of the bot's stored settings, its
routes and its keyed services.

```csharp
[assembly: BotModule(typeof(TestBotModule))]

public sealed class TestBotModule : IBotModule
{
    public string Name => Constants.Name;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddTestBotServices();
    }
}
```

For every bot, the host adds a `{Name}Stats` health check that reports the chat count of the bot's keyed
`IDatabaseService`. Override `AddHealthChecks` only to add health checks of the bot's own.

Pages are taken from the module's own assembly; override `ComponentsAssembly` if they live elsewhere.

## 7. Reference the bot from the host

Add the bot project to [`BotFarm.csproj`](../BotFarm/BotFarm.csproj):

```xml
<ProjectReference Include="..\TestBot\TestBot.csproj" />
```

The host finds the bot through this reference: because the bot project contains an MVC controller (its update
controller), the build lists it among the host's application parts, and the host loads its `BotModule` from there.
The Docker build copies every project file automatically, so the Dockerfile needs no changes.

## 8. Add a dashboard page

The navigation menu links each bot to `/<BotName>/dashboard`. Add a Razor page with that route to your bot
project (see [TestBot/Pages/TestBotDashboard.razor](../TestBot/Pages/TestBotDashboard.razor)) and render the
`BotDashboard` component from `BotFarm.Shared` in it:

```razor
@page "/mybot/dashboard"
@attribute [Authorize]
@inject IStringLocalizer<MyBotDashboard> L

<PageTitle>@L["Page.Title"]</PageTitle>
<h1 class="mud-sr-only">@L["Page.Heading"]</h1>

<BotDashboard BotName="@Constants.Name">
    <SideExtra><MyCustomCard /></SideExtra>
    <Footer>@L["Page.Footer"]</Footer>
</BotDashboard>
```

`BotDashboard` lays out the standard cards (backups, chats, profile, settings, webhook and stats) and shows the bot
name as the app bar title. Cards added to `BotFarm.Shared` later appear on every bot's dashboard without changes to
the bot. All parameters except `BotName` are optional:

- `Footer` - the page footer content.
- `Stats` - a replacement for the standard stats card, e.g. a `DashboardStats` subclass that overrides
  `LoadAdditionalStats` to show bot-specific values. Pass it the bot name:
  `<Stats><MyBotStats BotName="@Constants.Name" /></Stats>`.
- `MainExtra` - extra cards below the standard cards in the wide column.
- `SideExtra` - extra cards below the standard cards in the narrow column.
- Child content - extra grid items after both columns, e.g. a full-width `<MudItem xs="12">`.

## 9. Add translations

A bot has two translation sets, both copied to the app's output folder and loaded at startup without any
registration:

- **Bot messages** - one JSON file per language in `Languages/<BotName>/<locale>.json` in your bot project
  (e.g. `Languages/TestBot/en-US.json`). These are the texts the bot sends to its chats.
- **Dashboard page** - one JSON file per admin UI language in `AdminLanguages/<BotName>/<locale>.json`
  (e.g. `AdminLanguages/TestBot/ru-RU.json`). These are the texts of the bot's dashboard page, read in the page
  with `@inject IStringLocalizer<YourDashboardPage> L` and `@L["Page.Title"]`.

Each dashboard file is a flat JSON object with the same keys in every language, and `en-US.json` is required.
A key or language missing from the set falls back to English. A bot may provide fewer languages than the admin
UI, but no others (see [Admin UI languages](../README.md#-admin-ui-languages)).

The bot template already ships both sets with `en-US`, `ru-RU` and `uk-UA` files.

## 10. Configure the bot

The bot needs no configuration file entries. The host reads the bot's settings from the database (step 4), and the
bot starts "Not configured" and disabled. Start the app, enter the bot's token, admin chat and optional webhook
secret and emoji in its settings card on the dashboard, save, and turn it on with its switch. See
[Bot settings](../README.md#bot-settings).

## 11. Add the Donate button (optional)

Every bot offers `/donate` while an administrator has donations on in the Payments card on the bot's dashboard page. It
answers with the donation message and is listed in the bot's command menu only while donations are on. A bot can also
offer donations on a message of its own by adding one button to a keyboard it already sends. Inject `IPaymentsService`
and ask for the button with the bot's name and the chat's language:

```csharp
var donate = await _payments.CreateDonateButtonAsync(Constants.Name, language);
if (donate is not null)
{
    markup.AddNewRow(donate);
}
```

The button is `null` while donations are off for the bot, so the keyboard stays as it was. Nothing else is needed in
the bot: BotFarm handles `/donate`, the button press, the amounts, the payment approval, the admin chat notice and
refunds.

A bot that sells goods through its own code needs neither `/donate` nor the Donate button. It offers `/terms`,
`/support` and `/paysupport` once an administrator turns payment support on in the same card and sets a support
contact. Donations also need payment support, so turning them on turns it on.

`/donate`, `/terms`, `/support` and `/paysupport` are reserved. Don't register your own handler for any of them: the
bot then has two handlers for one command and cannot handle any update.
