# Data Model: Star Donations and Payment Support

## PaymentSettings (stored)

One document per bot in the `BotPaymentSettings` collection of the BotFarmControl database.
A bot without a document has the defaults below.

| Field | Type | Default | Rules |
|-------|------|---------|-------|
| `BotName` | string | — | Registered bot name; the document id, so one document per bot. |
| `DonationsEnabled` | bool | `false` | When `true`, `PaymentSupportEnabled` must be `true` (FR-011). |
| `DonationAmounts` | int[] | `[10, 50, 100]` | 1–6 distinct values, each 1–10,000 (`PaymentLimits.MaxDonationStars`); stored in ascending order (FR-002, FR-003). |
| `PaymentSupportEnabled` | bool | `false` | When `true`, `SupportContact` is required. |
| `SupportContact` | string? | `null` | Trimmed; 1–256 characters when payment support is on. Kept when payment support is turned off. |
| `Terms` | map<string, string> | empty | Key `""` is the default entry, other keys are locales the bot has a language file for (e.g. `ru-RU`). Values trimmed, 1–4096 characters; an empty value removes the key (FR-014). |
| `UpdatedAtUtc` | DateTime | — | Time of the last accepted save. |
| `UpdatedBy` | string | — | User name of the administrator who saved. |

**State rules**:
- Whenever donations are on, the service saves payment support as on, whatever the change says; the dialog shows the switch locked on.
- Turning donations off leaves payment support as it is.

**Terms lookup for `/terms`** in a chat whose language is `L`: `Terms[L]`, else `Terms[""]`, else
the shared default terms text in language `L`, with the support contact filled in.

## PaymentSettingsChange (dashboard input)

The full set of editable fields: `DonationsEnabled`, `DonationAmounts`, `PaymentSupportEnabled`,
`SupportContact`, `Terms`. The service trims, sorts amounts, applies the state rules, then validates.

## PaymentSettingsSaveResult

`Saved` with the new settings, or `Rejected` with one or more problems:
`AmountOutOfRange`, `DuplicateAmount`, `NoAmounts`, `TooManyAmounts`, `ContactRequired`,
`ContactTooLong`, `TermsTooLong` (with the language), or
`StoreUnavailable`. A rejected save leaves the stored and cached settings unchanged.

## StarBalanceResult

`Loaded(amount)`, `NotConfigured`, or `Failed`.

## Donation (not stored)

Exists only in Telegram, in the log line and in the admin chat notice.

| Item | Source |
|------|--------|
| Amount | `successful_payment.total_amount` |
| Donor | `message.from` (ID, name, username) |
| Origin chat | invoice payload `donation:<chatId>` |
| Charge ID | `successful_payment.telegram_payment_charge_id`, shown in the notice as a `code` entity |
| Refund state | the notice: Refund button present = not refunded; text naming who refunded = refunded |

## Telegram identifiers used by the flow

| Item | Format | Limit |
|------|--------|-------|
| Invoice payload | `donation:<chatId>` | ≤ 128 bytes |
| Donate callback | `pay-donate` | ≤ 64 bytes |
| Refund callbacks | `pay-refund:<donorId>:<amount>`, `pay-refund-yes:<donorId>:<amount>`, `pay-refund-no:<donorId>:<amount>` | ≤ 64 bytes |
