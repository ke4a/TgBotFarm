# Feature Specification: Bot Profile Editing

**Feature Branch**: `[master]`

**Created**: 2026-12-07

**Status**: Draft

**Input**: User description: "write a spec for the bot profile editing card"

## User Scenarios & Testing

### User Story 1 - Edit the bot's texts (Priority: P1)

As an authenticated dashboard administrator, I want to see and change a bot's name, description and short description from the bot's dashboard page, so I can keep its public profile up to date in the same place I operate the bot, without opening @BotFather.

**Why this priority**: The texts are what users see first: the name in their chat list, the short description on the profile and in shared links, and the description in an empty chat before they press Start. They change most often of all profile parts.

**Independent Test**: Open a configured bot's dashboard page, change its short description, save, and verify the bot's profile in a Telegram client shows the new text and the card still shows it after the page is reloaded.

**Acceptance Scenarios**:

1. **Given** a bot is configured, **When** an administrator opens its dashboard page, **Then** a Profile card shows the bot's Telegram ID and @username, and its current name, short description and description as Telegram reports them.
2. **Given** the Profile card is open for editing, **When** the administrator changes one or more texts within their length limits and saves, **Then** Telegram receives the new values, the card shows them, and a confirmation names what was changed.
3. **Given** the administrator types more characters than a text allows, **When** they look at the field, **Then** it shows how many characters are used out of the limit and the save is refused until the text fits.
4. **Given** a bot is enabled or disabled, **When** its profile is saved, **Then** whether it is enabled and how it receives updates do not change.
5. **Given** a text was changed in @BotFather since the card was loaded, **When** the administrator refreshes the card, **Then** it shows the value changed in @BotFather.
6. **Given** a bot is configured, **When** an administrator looks at its Settings card, **Then** it shows only what the application stores for the bot (whether a token is set, the admin chat, the emoji, the webhook secret and the last change), and the bot's Telegram ID and @username appear only on the Profile card.
7. **Given** an administrator saves a new token on the Settings card, **When** the save is accepted, **Then** the Profile card reloads and shows the ID and @username of the account the token belongs to.
8. **Given** the editor is open, **When** the administrator changes whether the bot can be added to groups, its group privacy mode or its inline mode and saves, **Then** Telegram receives only the settings that were changed, the other settings stay as they are, and the confirmation names the behaviour settings together with any texts that were changed.

---

### User Story 2 - Give each language its own texts (Priority: P1)

As an administrator of a bot that talks to users in several languages, I want to set the name, description and short description separately for each language the bot supports, so users see the profile in their own language, the same way they see the bot's messages and command menu.

**Why this priority**: The bots in the farm are multilingual; a profile in one language only undermines the rest of the localization.

**Independent Test**: For a bot with English, Russian and Ukrainian language files, set a Ukrainian short description, then verify a Telegram client set to Ukrainian shows it and a client set to a language without its own text shows the default one.

**Acceptance Scenarios**:

1. **Given** a bot has language files for several languages, **When** the administrator opens the card's language choice, **Then** it lists a default entry, shown to users whose language has no texts of its own, followed by each language the bot has a language file for.
2. **Given** a language is chosen, **When** the card shows the texts, **Then** it marks each text that has no value of its own for that language and shows the default text it falls back to.
3. **Given** a language has its own text, **When** the administrator clears it and saves, **Then** that language falls back to the default text.
4. **Given** the administrator has unsaved changes, **When** they switch to another language or close the editor, **Then** they are asked whether to discard the changes.

---

### User Story 3 - Change the profile photo (Priority: P2)

As an administrator, I want to upload a new profile photo for the bot or remove the current one from the dashboard, so the bot's look can be changed without @BotFather.

**Why this priority**: The photo changes rarely, but it is part of the same profile and is the last thing that would still need @BotFather.

**Independent Test**: Upload a square image for a configured bot and verify a Telegram client shows it as the bot's photo; then remove it and verify the client shows the default placeholder.

**Acceptance Scenarios**:

1. **Given** a bot has a profile photo, **When** the card loads, **Then** it shows the photo.
2. **Given** the administrator chooses an image file in an accepted format and size, **When** they confirm the upload, **Then** it becomes the bot's profile photo and the card shows it.
3. **Given** the administrator chooses a file that is not an accepted image or is too large, **When** they try to upload it, **Then** it is rejected with a message naming the accepted formats and size, and the current photo is kept.
4. **Given** a bot has a profile photo, **When** the administrator removes it, **Then** they are asked to confirm, told that the dashboard cannot bring the photo back, and on confirmation the photo is removed.

---

### User Story 4 - One picture of the bot (Priority: P3)

As an administrator, I want the application to show no logo, in the dashboard's top bar or on the sign-in pages, so the only picture of a bot is its real Telegram photo on the Profile card, and a new bot needs no image file of its own.

**Why this priority**: The logo is decoration. On a bot's page it is an image kept in the application that can differ from the bot's real photo, and on the other pages it carries no information. Removing it is independent of the other stories.

**Independent Test**: Open the main dashboard, the history page and a bot's page and verify the top bar shows the page title and no logo; open the sign-in page and verify it shows the BotFarm name and no logo; create a bot from the template and verify no logo file is created or asked for.

**Acceptance Scenarios**:

1. **Given** an administrator is signed in, **When** they open any dashboard page, **Then** the top bar shows the page title and its actions and no logo.
2. **Given** a bot's dashboard page, **When** it loads, **Then** the only picture of the bot is the photo on the Profile card.
3. **Given** someone opens the sign-in page or the first-run setup page, **When** it loads, **Then** it shows the BotFarm name and no logo.
4. **Given** a developer creates a bot from the template, **When** the bot is generated, **Then** it has no logo file, and the instructions printed afterwards do not mention a logo.

---

### Edge Cases

- A bot that is "Not configured" has no usable token, so the card says the profile is unavailable until the bot is configured and offers no editing.
- If Telegram cannot be reached or refuses a request while loading, the card says the profile could not be loaded and offers a retry; it does not show stale or empty values as if they were current. The bot's Telegram ID is still shown, because it is known from the token without asking Telegram.
- If Telegram refuses a save, for example because the name was changed too often, the card says what kind of refusal it was, with Telegram's error code and, when Telegram gives one, how long to wait. Texts Telegram did not accept are not shown as saved, and the administrator's input stays in the editor.
- When a save changes several texts and only some are accepted, the card reports which were saved and which were not, and then shows the values Telegram has.
- The behaviour settings are saved after the texts and are accepted or refused together. When Telegram refuses them, the editor says so with the same kind of reason as for a text, keeps the administrator's ticks, and still reports the texts that were saved.
- The behaviour settings belong to the bot, not to a language: switching the language in the editor keeps what the administrator ticked and does not ask about it.
- Group privacy mode is read by a group when the bot joins it, so for a group the bot is already in, a change applies after the bot is removed and added again. The editor says so next to the setting.
- The default name cannot be cleared, because a bot always has a name. A language's own name can be cleared so that the language falls back to the default name.
- Leading and trailing spaces are removed before saving; a text that is empty after that counts as cleared.
- When the bot's token is replaced with one for a different Telegram account, the card shows the profile of the new account.
- When two administrators edit the same bot's profile, the later accepted save wins, and each administrator's card shows what Telegram has after their save.
- Restoring a bot's database backup does not change its profile.

## Requirements

### Functional Requirements

- **FR-001**: Each bot's dashboard page MUST have a Profile card that shows the bot's Telegram ID, @username, name, short description and description, and whether it has a profile photo, as Telegram currently reports them. The ID and @username are shown read-only. The editor MUST say briefly where each text appears to users.
- **FR-002**: An authenticated dashboard administrator MUST be able to change the name, short description and description, using the existing dashboard access rules.
- **FR-003**: The card MUST offer a default entry and one entry for each language the bot has a language file for, and MUST let the administrator view and change the three texts separately for each entry.
- **FR-004**: For a language without a text of its own, the card MUST mark the text as falling back and show the default text it falls back to. Clearing a language's text MUST make it fall back to the default text.
- **FR-005**: The system MUST enforce Telegram's length limits before saving: name up to 64 characters, short description up to 120 characters, description up to 512 characters. Each field MUST show its character count against its limit.
- **FR-006**: The system MUST NOT allow the default name to be cleared.
- **FR-007**: The system MUST warn before discarding unsaved changes when the administrator switches language or closes the editor.
- **FR-008**: After every save, the card MUST show the values Telegram reports, and MUST report which texts were saved and which were refused, with the kind of refusal (changed too often, refused, or Telegram could not be reached), Telegram's error code when there is one, and any wait time it gives.
- **FR-009**: The card MUST always load the profile from Telegram and MUST NOT present a stored copy of the texts or behaviour settings as current. The photo last read from Telegram MAY be shown while the photo is being read again and when it cannot be read, so the picture does not disappear on each load; it MUST be replaced by what Telegram reports as soon as that is known. The system MUST NOT re-apply profile values on its own, so changes made in @BotFather are kept.
- **FR-010**: Administrators MUST be able to upload a new profile photo and to remove the current one. Uploads MUST accept JPEG and PNG images up to 10 MB and reject other files with a message naming the accepted formats and size. Removing the photo MUST require confirmation.
- **FR-011**: Loading or saving the profile MUST NOT change whether the bot is enabled and MUST NOT interrupt update delivery.
- **FR-012**: For a bot that is "Not configured", the card MUST say that the profile is unavailable until the bot is configured and MUST NOT offer editing.
- **FR-013**: The system MUST log each accepted or refused profile change with the bot, the changed fields, the language and the administrator who made it. The log MUST NOT include the bot's token.
- **FR-014**: The card's text MUST be available in every admin interface language.
- **FR-015**: The Settings card MUST show only what the application stores for the bot: whether a token is set, the admin chat, the emoji, the webhook secret and the last change. It MUST NOT show the bot's Telegram ID or @username.
- **FR-016**: The Profile card MUST reload after a token is saved on the Settings card. When the profile cannot be loaded from Telegram, the card MUST still show the bot's Telegram ID.
- **FR-017**: The dashboard documentation MUST describe the Profile card, what each text is for, how languages fall back to the default texts, and what still has to be changed in @BotFather.
- **FR-018**: The dashboard's top bar MUST NOT show a logo on any page, and the sign-in and first-run setup pages MUST show the BotFarm name without a logo. A bot's dashboard page MUST show the bot's picture only on the Profile card.
- **FR-019**: A bot MUST NOT need a logo image of its own: bot pages take no logo, and the bot template, the new-bot scripts and their documentation MUST NOT create or mention one.
- **FR-020**: The editor MUST show three behaviour settings as Telegram currently reports them and let an administrator change them: whether the bot can be added to groups, group privacy mode, and inline mode. Each MUST have a short note on what it does, and the note for group privacy mode MUST say that for a group the bot is already in, a change applies after the bot is removed and added again. The section MUST also say that @BotFather may keep showing the earlier values for some time after a change made in the editor. A save MUST send only the settings that were changed and leave the others as they are, MUST report the settings as saved or refused in the same way as a text, and MUST keep the administrator's choices when Telegram refuses them. The warning in FR-007 MUST also cover unsaved setting changes when the editor is closed. The log in FR-013 MUST name the changed settings with their new values. The Profile card itself MUST NOT show these settings.

### Key Entities

- **Bot Profile**: What Telegram users see about a bot: its ID, @username, name, short description, description and profile photo. Held by Telegram, not by the application. The ID and @username cannot be changed from the dashboard.
- **Behaviour Settings**: Three settings of the bot's account held by Telegram: whether it can be added to groups, whether group privacy mode is on (the bot then sees only commands, replies to it and mentions in groups), and whether inline mode is on. They are the same for every language.
- **Profile Language Entry**: The default entry or one of the bot's languages, each with its own optional name, short description and description. A language without its own value falls back to the default entry.
- **Bot Language**: A language the bot has a language file for; the same list the bot uses for its messages and command menu.

## Success Criteria

### Measurable Outcomes

- **SC-001**: An administrator can change a bot's name, short description, description and profile photo, in each of the bot's languages, and whether it can be added to groups, its group privacy mode and its inline mode, without using @BotFather.
- **SC-002**: After every accepted save, the values a Telegram client shows match the values on the card in 100% of cases.
- **SC-003**: A refused or partly refused save never leaves the card showing a value Telegram does not have.
- **SC-004**: Changes made in @BotFather appear on the card the next time it loads, and are never overwritten by the application unless an administrator saves the card.
- **SC-005**: Profile changes cause no change to any bot's enabled state and no lost or delayed updates.
- **SC-006**: No page of the application shows a logo, and a new bot is created without any image file.

## Assumptions

- The existing authenticated dashboard users are the administrators; no separate permission for profile changes is introduced.
- Telegram is the only store of the profile. The application stores no copy, so profiles are not part of bot backups or of the control data. The last photo read for each bot is held in memory only, until the application stops.
- The profile can be read and changed whenever the bot has a usable token, whether or not it is enabled.
- The command menu stays generated from each bot's commands and language files, and is out of scope for this card: values typed on the card would be replaced the next time the application starts.
- Changing the username, revoking the token, the picture shown above the description, the menu button and the default administrator rights for groups and channels stay out of scope.
- The other behaviour settings Telegram offers, such as connecting the bot to business accounts, managing other bots, guest and join-request queries, topics in private chats, communication with other bots, the inline placeholder, inline location requests and inline feedback, are out of scope and stay in @BotFather.
- Animated profile photos are out of scope; the photo is a single still image.
- Text length is counted the way the application counts characters, so some emoji count as two. If Telegram counts a text differently and refuses it, the refusal is reported like any other.
- Telegram limits how often a bot's name can be changed; the card reports those refusals and does not work around them.
- The browser tab icon is unchanged.
- The application runs as one instance; nothing needs to be synchronised between instances.
