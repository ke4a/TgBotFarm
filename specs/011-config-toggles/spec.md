# Feature Specification: Config Toggles

**Feature Branch**: `[master]`

**Created**: 2026-12-18

**Status**: Draft

**Input**: User description: "On/off toggle buttons in the shared /config dialog, building on spec 010-config-dialog. Bots can add config buttons that switch a chat setting on or off. The main screen shows each toggle's current state as part of its label (✅ on, ❌ off, the same in every bot), and pressing it switches the setting and redraws the main screen in place. The button carries the state it switches to, so near-simultaneous presses never flip the setting back unexpectedly. Toggles go through the same availability and admin checks as other config buttons, mix freely with them, and follow the same layout. The platform owns the state display and the redraw, so every bot's toggles look and behave the same."

## User Scenarios & Testing

### User Story 1 - Switch a bot setting on or off from the main screen (Priority: P1)

As a group administrator, I want to see on the config dialog's main screen whether each of the bot's on/off settings is on, and switch one with a single press, so I don't have to dig into nested screens for a simple yes/no choice.

**Why this priority**: This is the whole point of the feature; without it a bot's on/off settings stay hidden one level down.

**Independent Test**: In a bot that has a toggle, send /config as an administrator, check that the toggle's label starts with ✅ or ❌ matching the setting, press it, and verify the same message now shows the opposite marker and the bot behaves according to the new setting.

**Acceptance Scenarios**:

1. **Given** a bot with a toggle that is on in a chat, **When** anyone sends /config, **Then** the main screen shows the toggle's label preceded by ✅.
2. **Given** a bot with a toggle that is off in a chat, **When** anyone sends /config, **Then** the main screen shows the toggle's label preceded by ❌.
3. **Given** the main screen shows a toggle as on, **When** a permitted user presses it, **Then** the setting is turned off for the chat and the same message shows the main screen again, with the toggle marked ❌.
4. **Given** the main screen shows a toggle as off, **When** a permitted user presses it, **Then** the setting is turned on and the same message shows the toggle marked ✅.
5. **Given** a toggle is pressed, **When** the main screen is shown again, **Then** every toggle on it shows its state at that moment, and buttons that became unavailable in the meantime are no longer shown.
6. **Given** a private chat with the bot, **When** the user presses a toggle, **Then** it switches, as the user counts as an administrator there.
7. **Given** a toggle is switched, **Then** the log records who switched which setting in which chat, and its new state.

---

### User Story 2 - Toggle presses are safe for everyone in the chat (Priority: P1)

As a group administrator, I want toggles to respect who may use them, and presses on dialogs that are out of date to never undo what someone just did.

**Why this priority**: The dialog is shared by the whole group, and several people can look at the same message at once; a toggle that flips back or that anyone can press would make the settings unreliable.

**Independent Test**: In a group, open /config twice so two dialogs show the same toggle as off; press it on the first dialog, then on the second; verify the setting is on after both presses and the second dialog now shows it as on.

**Acceptance Scenarios**:

1. **Given** two dialogs both show a toggle as off, **When** it is pressed on one and then on the other, **Then** the setting is on after both presses, and each pressed dialog shows it as on.
2. **Given** an admin-only toggle in a group, **When** a member who is not an administrator presses it, **Then** they see the administrators-only alert, and the setting and the message do not change.
3. **Given** a toggle open to everyone, **When** any member presses it, **Then** it switches.
4. **Given** a dialog shown while a toggle was available, **When** the toggle becomes unavailable and someone presses it, **Then** nothing happens and the setting does not change.
5. **Given** a press on a toggle whose button does not say which state to switch to, or says something other than on or off, **When** it arrives, **Then** it is acknowledged and nothing changes.

---

### User Story 3 - Add a toggle to a bot (Priority: P2)

As a bot developer, I want to add an on/off setting to the config dialog by saying only how to read and save it, so it looks and behaves like every other bot's toggles without my writing labels with state, redraws or permission checks.

**Why this priority**: Toggles are only useful once bots add them, but the platform behavior in stories 1 and 2 comes first.

**Independent Test**: Following the guide for creating a bot, add a toggle backed by one on/off chat setting; verify it appears on the main screen with its state, switches when pressed, and sits in the order it was added among the bot's other config buttons.

**Acceptance Scenarios**:

1. **Given** a bot adds toggles and ordinary config buttons, **When** a user opens /config, **Then** the main screen shows Language first, then the bot's buttons and toggles in the order the bot added them, then Close on a row of its own.
2. **Given** a toggle's label, marker included, is longer than 15 characters in the chat's language, **When** the main screen is shown, **Then** the toggle gets a row of its own; shorter toggle labels share rows like other buttons.
3. **Given** a bot adds a toggle, **When** a user opens /config, **Then** the toggle's label is the bot's text for it in the chat's language, preceded by the marker; the bot supplies no marker itself.
4. **Given** a toggle's key clashes with a built-in key or another of the bot's keys, **When** the bot is enabled, **Then** it fails to start, as for any other clashing key.
5. **Given** the guide for creating a bot, **When** a developer reads it, **Then** it shows a minimal toggle for one on/off chat setting and explains when to use a toggle instead of a button with nested screens.

---

### Edge Cases

- Reading a toggle's state fails while the main screen is drawn, on /config or after a press: the error is logged like other errors in handling an update, and the main screen is not drawn with a guessed state.
- Saving a toggle's state fails: the error is logged, and the message keeps showing the state before the press.
- A toggle is pressed and its setting already has the state the button asks for, because someone else switched it first: the state stays as it is and the main screen is redrawn with the current states.
- A dialog is out of date in some other way, for example a toggle was added or removed since it was shown: a press redraws the main screen as it is now.
- The language button and Close: they keep their behavior; toggles do not change them.

## Requirements

### Functional Requirements

- **FR-001**: Bots MUST be able to add toggles to the config dialog's main screen, in the same way they add other config buttons. A toggle has a label in the bot's language files, is open to everyone or admin-only, says whether it is currently available, and reads and saves an on/off state per chat.
- **FR-002**: The main screen MUST show each available toggle's label preceded by a marker of its current state in that chat: ✅ when on, ❌ when off. The markers MUST be the same in every bot and every language.
- **FR-003**: Each toggle button MUST carry the state it switches to: off when it is shown as on, on when it is shown as off.
- **FR-004**: Pressing a toggle MUST save the state its button carries for the chat, then replace the dialog message with the main screen showing every toggle's current state, then acknowledge the press. Pressing a toggle MUST NOT send a new message.
- **FR-005**: A press whose carried state is missing or is neither on nor off MUST be acknowledged and change nothing.
- **FR-006**: Toggles MUST go through the same checks as other config buttons before anything is saved: a press of an unavailable toggle does nothing, and a press of an admin-only toggle by a member who is not an administrator shows the administrators-only alert and saves nothing. The private-chat user and an administrator posting on behalf of the group count as administrators.
- **FR-007**: Each switch MUST be logged with the user, the chat, the setting and the new state.
- **FR-008**: The main screen MUST keep its order with toggles: Language, then the bot's toggles and other buttons in the order the bot added them, then Close on a row of its own.
- **FR-009**: Toggle labels, marker included, MUST follow the main screen's layout rule: two buttons per row, and a label longer than 15 characters on a row of its own.
- **FR-010**: An unavailable toggle MUST NOT be shown on the main screen.
- **FR-011**: When a toggle's state cannot be read, the main screen MUST NOT be shown with a guessed state; the error MUST be logged like other errors in handling an update.
- **FR-012**: Toggle keys MUST be covered by the existing check that stops a bot with clashing keys from starting.
- **FR-013**: The language button and Close MUST keep their current behavior.
- **FR-014**: The guide for creating a bot MUST describe toggles with a minimal example of a toggle for one on/off chat setting, and when to use a toggle instead of a button with nested screens. The bot template MUST mention toggles where it describes config buttons.

### Key Entities

- **Toggle**: A config button whose label shows an on/off state for the chat and whose press switches that state. Has a label, who may use it, whether it is currently available, and a way to read and save its state per chat. It has no nested screens.
- **Toggle state**: Whether a toggle's setting is on or off in one chat. The bot stores it; the platform shows it and changes it.

## Success Criteria

### Measurable Outcomes

- **SC-001**: An administrator can see and switch any of a bot's on/off settings from the config dialog's main screen with one press, without leaving the message the bot sent.
- **SC-002**: However many members press a toggle on dialogs that show the same state, the setting ends in the state those buttons offered to switch to, never back where it started.
- **SC-003**: No member who is not an administrator can switch an admin-only toggle.
- **SC-004**: Toggles in every bot show their state the same way, and a bot developer writes no label, redraw or permission code to get that.

## Assumptions

- A toggle switches one setting; settings with more than two values stay buttons with nested screens.
- TestBot's chat settings have no natural on/off setting, so TestBot gets no sample toggle; the behavior is covered by automated tests and by the bots that add toggles.
- The state markers are part of the label and count toward its length, so the same toggle can share a row in one language and get its own row in another.
- Pressing a toggle always returns to the main screen, because toggles live only on the main screen.
