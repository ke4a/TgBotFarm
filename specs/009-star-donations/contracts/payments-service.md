# Contract: Payments Service, Dashboard and Logs

## IPaymentsService (BotFarm.Core)

```csharp
public interface IPaymentsService
{
    // Cached settings; defaults for a bot without stored settings. Throws PersistenceException when
    // the store cannot be read; the failure is not cached.
    Task<PaymentSettings> GetSettingsAsync(string botName, CancellationToken cancellationToken = default);

    // The cached settings without a read; everything off while none are cached. For handlers'
    // IsAvailable.
    PaymentSettings GetCachedSettings(string botName);

    // Validates and stores the change, updates the cache and logs it. A change the store could not
    // confirm may have been stored even though the result says it was not.
    Task<PaymentSettingsSaveResult> SaveAsync(string botName, PaymentSettingsChange change,
        string administrator, CancellationToken cancellationToken = default);

    // The bot's Star balance from Telegram.
    Task<StarBalanceResult> GetStarBalanceAsync(string botName, CancellationToken cancellationToken = default);

    // The localized Donate button, or null while donations are off or the settings cannot be read.
    Task<InlineKeyboardButton?> CreateDonateButtonAsync(string botName, string language);
}
```

**Bot usage** (the whole of a bot's part, FR-004):

```csharp
var donate = await _payments.CreateDonateButtonAsync(Constants.Name, language);
if (donate is not null)
{
    markup.AddNewRow(donate);
}
```

## Settings read failures on the bot side

`GetSettingsAsync` logs a read failure once and throws `PersistenceException`. Bot-side callers (the
Donate button and press, pre-checkout, number replies and the command menu registration) catch it
and treat payments as off for that update, without logging it again.

## Interface additions

- `ICommandHandler.IsAvailable` (default `true`): the menu leaves out unavailable commands, and the
  base update service does not route them.
- `ICommandHandler.IsEphemeral` (default `false`): copied into `BotCommand.is_ephemeral` in the group and
  group-administrator menus; the default (private-chat) menu marks no command ephemeral, because Telegram hides
  ephemeral commands there.
- `IUpdateService.GetChatLanguage(long chatId)`: the chat's language, as the bot's own handlers get
  it.
- `IBotWebhookInitializer.RegisterCommandMenusAsync(IBotService botService)`: loads the bot's payment
  settings, then builds and registers its command menus; failures are logged and reported to the
  admin chat, as on enable.

## Payments card (BotFarm.Shared)

Placed on `BotDashboard` after the Settings card. Shows:
- **Balance**: the Star balance with a reload button; "Unavailable until the bot is configured" for a
  bot that is not configured; "Could not load the balance" with a retry when Telegram fails.
- **Settings read failure**: "Could not load the payment settings" with a retry, and no Edit button,
  so a save never overwrites settings the card could not read.
- **Donations**: on or off, and the fixed amounts.
- **Payment support**: on or off, the support contact, and which terms are set, with a note when
  the shared default terms are in use.
- **Edit** opens the dialog.

**Dialog**: switches for donations and payment support (payment support is switched on and
locked while donations are on, and the service saves it as on), an amount list (add, remove, 1–6 entries), the support contact,
and the terms with a language picker listing the default entry and each language the bot has a
language file for, with a character count against 4096. Save shows each rejection next to its
field; nothing is saved while any field is rejected. After an accepted save of an enabled bot, the
dialog calls `IBotWebhookInitializer.RegisterCommandMenusAsync` so the command menu follows payment
support. Unsaved changes ask before closing.

## Log lines

| Event | Level | Fields |
|-------|-------|--------|
| Settings saved | Information | bot, administrator, changed fields |
| Settings save rejected | Information | bot, administrator, problems |
| Settings read failed | Error (exception attached) | bot |
| Donation accepted | Information | bot, amount, donor ID and name, origin chat, charge ID |
| Donation payment refused (donations off) | Information | bot, donor, amount |
| Refund done | Information | bot, administrator, donor, amount, charge ID |
| Refund refused | Warning (exception attached) | bot, administrator, donor, charge ID, Telegram error |
| Invoice link creation failed | Error (exception attached) | bot, chat, amount |
| Balance read failed | Error (exception attached) | bot |
| Number reply checked | Debug | bot, chat, whether `reply_to_message` was present, whether it had a keyboard, which R3 rule matched |
