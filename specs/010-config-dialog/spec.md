# Feature Specification: Config Dialog

**Feature Branch**: `[master]`

**Created**: 2026-12-18

**Status**: Draft

**Input**: User description: "Shared /config command and settings dialog for all bots. Every bot offers /config to everyone; it sends a settings dialog, an ordinary message with buttons that everyone in the chat shares. Changing the chat language is a built-in, admin-only button in the dialog, and bots offer no separate command for it. Bots can add their own buttons, each usable by anyone or by admins only. Every button is visible to everyone; a user who may not use a button gets an alert and nothing else happens. Pressing a button replaces the dialog's text and buttons in place; every nested screen has a Back button, which the platform provides to bots, leading to the main screen or to a screen the bot names. After a language is chosen, the result replaces the dialog, with a Back button to the main screen in the new language. Anyone may move through the dialog; only actions are restricted. A bot whose commands or button keys clash with the built-in ones does not start. Texts follow the chat's language (en-US, ru-RU, uk-UA)."

## Clarifications

### Session 2026-12-18

- Q: How should a config dialog be closed when someone is done with it? → A: An admin-only Close button on the main screen deletes the dialog message.
- Q: Can a bot hide one of its config buttons while the feature behind it is turned off? → A: Yes. Each bot button says whether it is currently available; an unavailable button is not shown, and presses of it on dialogs shown earlier do nothing.
- Q: Should the language button on the main screen show the chat's current language? → A: No; its label is a fixed "Language" text in the chat's language.

## User Scenarios & Testing

### User Story 1 - Change the chat language from the config dialog (Priority: P1)

As a group administrator, I want to send /config, press the language button and pick a language, so the bot speaks my group's language, all within one message.

**Why this priority**: The config dialog is the only way to change a chat's language, so a bot without it working loses a feature its users have today.

**Independent Test**: In a group, send /config as an administrator, press the language button, pick Ukrainian, and verify the same message now confirms the change in Ukrainian and offers a Back button that returns to the main screen in Ukrainian.

**Acceptance Scenarios**:

1. **Given** a bot in a group, **When** any member sends /config addressed to the bot, **Then** the bot replies with the config dialog: a message with a short prompt and a button for each setting, including the language button.
2. **Given** the config dialog is shown, **When** an administrator presses the language button, **Then** the same message shows a button for each language the bot supports and a Back button.
3. **Given** the language list is shown, **When** an administrator picks a language, **Then** the chat's language is saved and the same message confirms the change in the new language, with a Back button.
4. **Given** the confirmation is shown, **When** someone presses Back, **Then** the same message shows the main screen in the new language.
5. **Given** the language list is shown, **When** someone presses Back, **Then** the same message shows the main screen again and the language is unchanged.
6. **Given** a private chat with the bot, **When** the user sends /config and changes the language, **Then** the same flow works there.
7. **Given** a user looks at the bot's command list, in a private chat or a group, **Then** /config is listed and no separate command for changing the language is.
8. **Given** the main screen is shown, **When** an administrator presses Close, **Then** the dialog message is deleted.

---

### User Story 2 - Keep admin-only settings for administrators (Priority: P1)

As a group administrator, I want members who are not administrators to be unable to use admin-only settings, while they can still open the dialog and see what is there.

**Why this priority**: The dialog is shared by the whole group, so without this any member could change settings meant for administrators, including the language.

**Independent Test**: In a group, have a member who is not an administrator open /config and press the language button; verify an alert says only administrators can do this, and the message does not change.

**Acceptance Scenarios**:

1. **Given** the config dialog in a group, **When** a member who is not an administrator presses an admin-only button, **Then** they see an alert saying only administrators can do this, and the message and the settings do not change.
2. **Given** a nested screen of an admin-only button is shown in a group, **When** a member who is not an administrator presses one of its buttons, **Then** they see the same alert and nothing changes.
3. **Given** the config dialog in a group, **When** an administrator presses an admin-only button, **Then** it works.
4. **Given** the config dialog in a group, **When** an administrator posting on behalf of the group sends /config and uses an admin-only button, **Then** they are treated as an administrator.
5. **Given** a private chat with the bot, **When** the user presses any button, **Then** it works; the user counts as an administrator there.
6. **Given** the config dialog in a group, **When** any member presses a button open to everyone, **Then** it works.
7. **Given** the config dialog in a group, **When** any member presses Back or opens a nested screen of a button open to everyone, **Then** the message changes for everyone in the group.
8. **Given** the config dialog in a group, **When** any member looks at it, **Then** they see every button, with no mark showing which are admin-only.

---

### User Story 3 - Add a bot's own settings to the config dialog (Priority: P2)

As a bot developer, I want to add my bot's own buttons to the config dialog, each open to everyone or admin-only, and give them nested screens with a Back button the platform provides, so my bot's settings live in the same place as the shared ones and behave the same way.

**Why this priority**: The shared dialog is useful on its own; bot-specific settings build on it.

**Independent Test**: In the test bot, use its admin-only button; verify it appears on the main screen, its nested screens replace the message and carry a Back button, and a non-administrator gets the alert. A Back button that leads to a screen the bot names is verified by automated tests.

**Acceptance Scenarios**:

1. **Given** a bot that adds a button to the config dialog, **When** a user opens /config, **Then** the main screen shows the shared buttons and the bot's buttons, each with its label in the chat's language.
2. **Given** a bot's button, **When** a permitted user presses it, **Then** the bot's own handling runs and can replace the message with its own text and buttons.
3. **Given** a bot shows a nested screen, **When** the screen is displayed, **Then** it carries a Back button, labeled in the chat's language like the shared screens', that leads to the main screen, without the bot building that button itself.
4. **Given** a bot shows a screen two levels deep, **When** it names the screen Back should lead to, **Then** Back leads there.
5. **Given** a bot declares its button admin-only, **When** a member who is not an administrator presses it, or a button on any of its nested screens, **Then** the alert appears and the bot's handling does not run.
6. **Given** a bot adds no buttons, **When** a user opens /config, **Then** the main screen shows only the shared buttons.
7. **Given** a bot's button is currently unavailable, **When** a user opens /config, **Then** the main screen does not show it.
8. **Given** a dialog shown while a bot's button was available, **When** the button becomes unavailable and someone presses it or a button on one of its nested screens, **Then** nothing happens and the bot's handling does not run.

---

### Edge Cases

- A bot registers a command or button key that is the same as a built-in one, such as /config: the bot does not start, and the log names the clash.
- A button on a language list shown earlier is pressed: the language still changes, as it does today.
- Two members press buttons on the same dialog one after the other: each press acts on the message as it is at that moment; the last press decides what the message shows.
- /config is sent in a group without being addressed to the bot: the bot ignores it, as it does other commands.
- An administrator loses administrator rights while a dialog is open: their next press of an admin-only button shows the alert.
- A language the bot no longer supports is pressed on an old language list: the language is not changed, as today.
- Close is pressed on a dialog Telegram no longer lets the bot delete, because it is too old: the dialog's buttons are removed instead, so it can no longer be used.
- A member who is not an administrator presses Close in a group: the administrators-only alert appears and the dialog stays.

## Requirements

### Functional Requirements

- **FR-001**: Every bot MUST offer a /config command, listed in the command menu for everyone in private chats and groups, that anyone can use.
- **FR-002**: /config MUST reply with the config dialog: an ordinary message, visible to everyone in the chat, with a prompt and one button per setting.
- **FR-003**: The config dialog MUST always include a language button, labeled with a fixed "Language" text in the chat's language; bots MUST NOT offer a separate command for changing the chat language.
- **FR-004**: Bots MUST be able to add their own buttons to the config dialog; each button has a label in the bot's language files and is either open to everyone or admin-only.
- **FR-005**: A bot button MUST be able to say whether it is currently available. The main screen MUST NOT show an unavailable button, and presses of it, or of buttons on its nested screens, on dialogs shown earlier MUST do nothing.
- **FR-006**: The language button MUST be admin-only.
- **FR-007**: Every viewer MUST see every button of a screen; labels MUST NOT mark admin-only buttons.
- **FR-008**: When a user who is not an administrator presses an admin-only button, or a button on any screen reached from it, the platform MUST show them an alert saying only administrators can do this and MUST NOT carry out the press.
- **FR-009**: The private-chat user and an administrator posting on behalf of the group MUST count as administrators.
- **FR-010**: Pressing a button that opens a screen MUST replace the dialog message's text and buttons in place, without sending a new message.
- **FR-011**: Every nested screen MUST have a Back button. The platform MUST provide it to bots, labeled in the chat's language, leading to the main screen unless the bot names another screen.
- **FR-012**: Anyone in the chat MUST be able to press Back and open the nested screens of buttons open to everyone; only actions behind admin-only buttons and Close are restricted.
- **FR-013**: The main screen MUST have an admin-only Close button that deletes the dialog message.
- **FR-014**: The language screen MUST list every language the bot supports. Choosing one MUST save it for the chat and replace the message with a confirmation in the new language and a Back button; Back MUST show the main screen in the new language.
- **FR-015**: Language buttons on language lists shown earlier MUST keep changing the chat language.
- **FR-016**: A bot whose commands or button keys clash with the built-in ones MUST fail to start with an error naming the clash.
- **FR-017**: All texts the platform shows in the config dialog, the /config description, the language button, the Back and Close buttons and the administrators-only alert, MUST be available in en-US, ru-RU and uk-UA and follow the chat's language.
- **FR-018**: The guide for creating a bot and the bot template MUST describe /config and how a bot adds its own buttons and nested screens.

### Key Entities

- **Config button**: A setting shown on the main screen of the config dialog. Has a label, who may use it (everyone or administrators), whether it is currently available, and what happens when it is pressed: the bot's own handling, or, for a toggle, switching its state (see specs/011-config-toggles). Shared buttons come with every bot; a bot adds its own.
- **Screen**: What the dialog message shows at a moment: a text and buttons. The main screen lists the config buttons; a nested screen belongs to one config button and has a Back button leading to the main screen or to another of that button's screens.

## Success Criteria

### Measurable Outcomes

- **SC-001**: In every bot, an administrator can change a chat's language from /config, and the whole flow, including the confirmation and Back, stays within the one message the bot sent.
- **SC-002**: In a group, no member who is not an administrator can change the language or carry out any other admin-only action through the config dialog.
- **SC-003**: A bot developer can add a setting with nested screens to the config dialog without writing Back buttons or permission checks for its screens.
- **SC-004**: No bot lists a separate language command, and every bot lists /config, in each supported language.
- **SC-005**: A bot that clashes with a built-in command or button key never starts serving updates.

## Assumptions

- The language button is the only shared button; other shared settings are out of scope.
- The dialog is not locked to the user who opened it; anyone in the chat can move through it.
- Bot buttons appear after the shared ones, in the order the bot adds them.
- Administrator status is checked with Telegram on each press of an admin-only button, the same way existing admin-only bot actions check it.
- A bot's handling of keys other than its config buttons' keys is not checked by the platform; such handling checks permissions itself.
- Dialog messages stay usable as long as Telegram keeps them; nothing expires them.
