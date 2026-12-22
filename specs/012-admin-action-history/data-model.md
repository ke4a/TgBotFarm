# Data Model: Admin Action History

## AdminHistoryEntry

Collection `AdminHistory` in the `BotFarmControl` database. Entries are only inserted, never updated.

| Field | Type | Meaning |
|-------|------|---------|
| `_id` | ObjectId | Assigned on insert; not part of the model. Second sort key. |
| `AtUtc` | date | When the entry was recorded, to the millisecond. Set by `RecordAsync`. |
| `Administrator` | string, optional | Dashboard user name, or the Telegram user's name for a refund. Absent for a sign-in with an unknown user name. |
| `TelegramUserId` | long, optional | Set only when the administrator is a Telegram user. |
| `BotName` | string, optional | Absent for actions that belong to no bot. |
| `Action` | string | Action code, `<type>.<action>`. |
| `Target` | string, optional | What the action was performed on: chat ID, backup name, settings group, profile language, donor ID. |
| `TargetName` | string, optional | The chat's name when it was known. |
| `Result` | string | `Done`, `Partial`, `Failed` or `Requested`. |
| `Reason` | string, optional | Reason code; set for every `Partial` and `Failed` entry. |
| `Details` | list, optional | Pairs of `Code` and `Value`, in display order. |

Codes: [contracts/recording.md](contracts/recording.md).

**Mapping**: Registered in `MongoClassMaps`, with extra elements ignored and absent optional fields left
out. `Result` is stored as text.

**Index**: TTL on `AtUtc`, 90 days.

**Lifecycle**: inserted → removed by the index after 90 days. No other transition.

## AdminHistoryFilter

| Field | Type | Meaning |
|-------|------|---------|
| `BotName` | string, optional | `null`: any; empty: entries without a bot ("App"); otherwise that bot. |
| `ActionType` | string, optional | The part of the action code before the dot. |
| `ProblemsOnly` | bool | Only `Partial` and `Failed`. |

All set conditions must match.

## AdminHistoryPage

The entries of one page, newest first, and the number of entries that match the filter.

## Ownership, compatibility and rollback

- The history is control data: it records operations on bots. Of a bot's data it holds only what
  identifies a target: a chat's ID and name, or a donor's Telegram user ID.
- Bot backups and restores do not touch `BotFarmControl`, so they do not touch the history.
- A new collection; nothing is migrated. After a rollback the collection stays unused, and MongoDB keeps
  removing expired entries.
