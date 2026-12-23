# Contract: History Page and CSV File

## Page

- Address `/dashboard/history`, for signed-in administrators. `?bot=<name>` opens it filtered to that bot.
- Main navigation: "History", after "Health".
- Bot dashboards: a History icon button in the app bar, before the Metrics link, opening
  `/dashboard/history?bot=<name>`. It is shown with or without a Metrics link.

**Card header**: the title, Refresh and Download CSV. Download CSV is disabled while loading and while no
entry matches.

**Filters**, above the table:

| Filter | Choices | Default |
|--------|---------|---------|
| Bot / App | All, App, each installed bot | All, or the bot in the address |
| Action type | All, Settings, Bot control, Messages, Chats, Bot profile, Backups, Access, Refunds, Application | All |
| Problems only | on, off | off |

Changing a filter reloads from the first page and leaves the address as it is. A bot in the address that is not installed is added to the
choices, so its entries can be seen.

**Table**: newest first, server-side pages with the pager of the Chats card.

| Column | Content |
|--------|---------|
| Time | In the display time zone |
| Admin | Name; `Name (Telegram <ID>)` for a refund; "Unknown" when absent |
| Bot / App | Name, or "App" for an entry without a bot |
| Action | Translated action and target, with the details below in muted text |
| Result | Chip with the translated result, with the reason below. Colors: Done success, Partial warning, Failed error, Requested default |

A chat target is shown as `Name (ID)`, or the ID alone when the name was not known.

**Messages**: "No actions recorded yet" without filters, "Nothing matches the filters" with one, and an
error notification when loading or downloading fails. After a failed load the table shows "Failed to load the
history." instead of its message for no entries.

**Texts**: `BotFarm` admin language files, keys `History.Action.<code>`, `History.Type.<type>`,
`History.Target.<group>`, `History.Result.<result>`, `History.Reason.<code>`, `History.Detail.<code>` and
`History.Setting.<name>`, which also covers profile fields and the places `Server` and `Sftp`. A code without a text is shown as it is.

## CSV file

- Name: `botfarm-history-<yyyy-MM-dd>.csv`, the UTC date of the download.
- UTF-8 with a byte order mark; CRLF line ends.
- Separator: semicolon when the browser's locale writes decimals with a comma, otherwise comma.
- Content: every entry that matches the filters when the button is pressed, newest first.

| Column | Content |
|--------|---------|
| `time` | `2026-12-22T14:32:05Z` |
| `admin` | As on the page, with the fixed word `Unknown` |
| `bot` | Name or empty |
| `action` | Action code |
| `target` | As on the page, but with codes for settings groups |
| `result` | `Done`, `Partial`, `Failed` or `Requested` |
| `details` | `code=value` pairs joined with `, `, then `reason=<code>` when there is one |

Example:

```text
time,admin,bot,action,target,result,details
2026-12-22T14:32:05Z,admin,TestBot,message.broadcast,,Partial,"sent=118, unreachable=1, failed=1, reason=SomeChatsFailed"
2026-12-22T14:10:41Z,admin,TestBot,chat.delete,'=Name (-1001234567890),Done,
2026-12-22T14:02:17Z,admin,TestBot,chat.delete,-1009876543210,Done,
```

**Quoting**: a value with a comma, semicolon, quote or line break is quoted, and quotes in it are doubled.

**Formulas**: a value that starts with `=`, `+`, `-`, `@`, a tab or a carriage return gets a leading
apostrophe, unless the whole value is a number.
