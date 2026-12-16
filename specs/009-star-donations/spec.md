# Feature Specification: Star Donations and Payment Support

**Feature Branch**: `[master]`

**Created**: 2026-12-15

**Status**: Draft

**Input**: User description: "Star donations for bots in groups. Any BotFarm bot can show a Donate button on its own messages (for example a monthly stats message in a group). Pressing it shows the pressing user, and only them, a message with fixed-amount donation buttons in Telegram Stars and an invitation to reply with any whole number of Stars. Replying to that message with a number gives the user, only them, a button to donate that amount. Buttons open Telegram's payment form for that amount. The bot approves donation payments. Admins turn donations on or off per bot and set the fixed amounts in the admin UI, and see the bot's Star balance on its dashboard page. Bots that take payments, by donations or by selling goods through their own code, offer the /terms, /support and /paysupport commands Telegram requires; /support and /paysupport point users to a support contact the admin sets, and admins write the bot's terms. Texts follow the chat's language (en-US, ru-RU, uk-UA). A number reply that answers a different message from the bot is not treated as a donation amount; a reply that does not say which message it answers is. Out of scope: transaction history, storing donations. Stars go to the bot's own balance."

## Clarifications

### Session 2026-12-15

- Q: When someone donates, should the bot also post a notice about it in the bot's admin chat? → A: Yes, a silent notice naming the amount, the donor and the chat where they donated.
- Q: How does a user ask for a refund, and how does an administrator give one? → A: The user contacts the bot's support through the contact /paysupport shows; the administrator refunds with a Refund button on the donation's notice in the admin chat, after confirming. The donation's log entry names Telegram's identifier for the payment.
- Q: How do bots offer /terms, /support and /paysupport, including bots that sell goods without donations? → A: Payment support is a per-bot setting of its own on the dashboard, on whenever donations are on and available without them. /support and /paysupport show a support contact the administrator sets, such as an email address, website or helpdesk bot; support conversations happen there, outside BotFarm. /terms shows terms the administrator writes per language, with a shared default about donations.
- Q: How do users of a bot whose code adds no Donate button donate? → A: Every bot offers /donate while donations are on; it shows the sender the same donation message as the Donate button.

## User Scenarios & Testing

### User Story 1 - Donate a fixed amount from a group (Priority: P1)

As a member of a group that uses a bot, I want to press a Donate button on one of the bot's messages and pay one of a few offered amounts of Telegram Stars without leaving the group, so I can support the bot quickly, and without the rest of the group seeing my choice.

**Why this priority**: This is the core outcome: a bot can receive donations where its users already are. Everything else builds on it.

**Independent Test**: In a group with a bot that has donations turned on, press Donate on a message that carries it, verify that only the presser sees the amount buttons, pay the smallest amount, and verify the Stars appear in the bot's balance.

**Acceptance Scenarios**:

1. **Given** a bot has donations turned on and a message with a Donate button in a group, **When** a member presses Donate, **Then** a message appears that only this member sees, offering one button for each fixed amount set for the bot and inviting them to reply with any whole number of Stars.
2. **Given** that message is shown, **When** the member presses an amount button, **Then** Telegram's payment form opens for exactly that amount, and the member stays in the group.
3. **Given** the payment form is open, **When** the member confirms the payment, **Then** the payment is accepted and the Stars go to the bot's balance.
4. **Given** a member has pressed Donate, **When** other members look at the group, **Then** they see no new message and nothing that names the member or the amount.
5. **Given** the chat uses Russian or Ukrainian, **When** a member presses Donate, **Then** the message and its buttons are in the chat's language.
6. **Given** the bot is used in a private chat, **When** the user presses Donate, **Then** the same flow works there.
7. **Given** a member completed a donation, **When** the payment is accepted, **Then** the bot's admin chat receives a silent notice, delivered without sound, naming the amount, the member and the chat where they donated.
8. **Given** a bot has donations turned on, **When** a member sends /donate in a group, **Then** the same donation message appears, shown only to that member; in a private chat it is an ordinary message.
9. **Given** a bot has donations turned off, **When** users look at its command list or send /donate, **Then** /donate is not listed and the bot does not answer it.

---

### User Story 2 - Donate any amount (Priority: P1)

As a group member, I want to reply to the donation message with a number and get a button for exactly that many Stars, so I can give an amount the fixed buttons do not offer.

**Why this priority**: Fixed amounts rarely fit everyone; any amount is a stated part of the feature and works in the same place without extra setup.

**Independent Test**: Press Donate, reply to the donation message with "7", verify that only the replier sees a button for 7 Stars, and pay it.

**Acceptance Scenarios**:

1. **Given** a member sees the donation message, **When** they reply to it with a whole number within the allowed range, **Then** they, and only they, receive a message with a button that opens the payment form for that many Stars.
2. **Given** a member replies to the donation message with something that is not a whole number within the allowed range, **When** the bot receives it, **Then** the member, and only they, are told the allowed range, and no payment button is offered.
3. **Given** the bot has another message only one member sees that is not a donation message, **When** the member replies to that message with a number, **Then** the bot does not treat the number as a donation amount.
4. **Given** a member's reply that only the bot sees does not say which of the bot's messages it answers, **When** it is a whole number within the allowed range, **Then** the bot treats it as a donation amount.
5. **Given** a member writes a number as an ordinary group message, **When** the bot sees it, **Then** it is not treated as a donation amount.
6. **Given** a user sees the donation message in their private chat with the bot, **When** they reply to it with a whole number within the allowed range, **Then** they receive a button that opens the payment form for that many Stars; a number that does not reply to anything is handled by the bot as an ordinary message.

---

### User Story 3 - Turn donations on and set the amounts (Priority: P1)

As an authenticated dashboard administrator, I want to turn donations on or off for each bot and set its fixed amounts on the bot's dashboard page, so I decide which bots ask for donations and what they suggest, without changing code or restarting.

**Why this priority**: Without this, no bot can take donations; it also lets an administrator stop donations at once.

**Independent Test**: On a bot's dashboard page with a support contact set (User Story 4), turn donations on with amounts 10, 50 and 100, press Donate in a group and verify those three amounts are offered; turn donations off and verify new messages no longer carry the Donate button.

**Acceptance Scenarios**:

1. **Given** a bot has never had donation settings saved, **When** an administrator opens its dashboard page, **Then** donations are shown as off, with suggested amounts of 10, 50 and 100 Stars filled in.
2. **Given** an administrator turns donations on and saves amounts, **When** a member presses Donate afterwards, **Then** the saved amounts are offered, in ascending order, without a restart.
3. **Given** an administrator enters an amount that is not a whole number within the allowed range, a duplicate amount, or no amounts at all, **When** they save, **Then** the save is rejected with a message naming the problem and the bot keeps its current donation settings.
4. **Given** donations are off for a bot, **When** the bot sends a message that would carry the Donate button, **Then** the message has no Donate button.
5. **Given** donations were turned off after a message with a Donate button was sent, **When** a member presses that button, **Then** only they are told that donations are not available, and no amounts are offered.
6. **Given** donations were turned off after a member received a payment button, **When** the member tries to pay, **Then** the payment is refused with a message that donations are not available, and no Stars are taken.

---

### User Story 4 - Offer payment support (Priority: P1)

As an administrator of a bot that takes payments, by donations or by selling goods through its own code, I want to turn on /terms, /support and /paysupport for the bot, set where users get support and write the bot's terms, so the bot meets Telegram's requirements for payments and users know where to turn, without BotFarm handling support conversations.

**Why this priority**: Telegram requires these commands from bots that take payments, so donations cannot be turned on without them; bots that sell goods need them too.

**Independent Test**: For a bot with donations off, turn payment support on with the contact "support@example.com" and an English terms text; in a group, send /terms, /support and /paysupport and verify that only the sender sees each command and its answer, that /support and /paysupport show the contact, and that /terms shows the text.

**Acceptance Scenarios**:

1. **Given** a bot has never had payment support settings saved, **When** an administrator opens its dashboard page, **Then** payment support is shown as off, with no support contact and no terms of the bot's own.
2. **Given** an administrator turns payment support on and saves a support contact, **When** users look at the bot's command list, **Then** /terms, /support and /paysupport are listed with descriptions in their language, whether donations are on or off.
3. **Given** an administrator turns payment support on with no support contact, or with one longer than 256 characters, **When** they save, **Then** the save is rejected with a message naming the problem and the bot keeps its current settings.
4. **Given** an administrator turns donations on, **When** they save, **Then** payment support is on too, and the save is rejected while no support contact is set; payment support cannot be turned off while donations are on.
5. **Given** payment support is on, **When** a user sends /support, **Then** the bot answers, in the chat's language, with the support contact; **When** a user sends /paysupport, **Then** the answer gives the same contact and says that payment questions and refund requests go there.
6. **Given** payment support is on, **When** a user sends /terms, **Then** the bot answers with the bot's terms in the chat's language; a language without terms of its own gets the bot's default terms, and without default terms it gets shared default terms saying that donations are voluntary, give nothing in return and that refund requests go to the support contact.
7. **Given** a user sends any of the three commands in a group from the command list, **When** other members look at the group, **Then** they see neither the command nor the bot's answer.
8. **Given** payment support is off, **When** users look at the command list or send one of the three commands, **Then** the commands are not listed and the bot does not answer them.

---

### User Story 5 - Refund a donation (Priority: P2)

As an administrator, I want to refund a donation from its notice in the admin chat, so I can settle a payment made by mistake without tools outside Telegram.

**Why this priority**: Refunds are rare, but a donor who asks for one through the support contact needs an answer, and Telegram expects bots that take payments to handle such requests.

**Independent Test**: Donate one Star, press Refund on the donation's notice in the admin chat, confirm, and verify the Star returns to the donor and the notice shows the refund.

**Acceptance Scenarios**:

1. **Given** a donation notice in the admin chat, **When** an administrator presses Refund, **Then** they are asked to confirm, and nothing is refunded until they do.
2. **Given** the administrator confirms, **When** Telegram accepts the refund, **Then** the Stars return to the donor and the notice shows that the donation was refunded and who refunded it, with no Refund button left.
3. **Given** the administrator cancels the confirmation, **When** they look at the notice, **Then** it is unchanged and can still be refunded.
4. **Given** Telegram refuses the refund, for example because the bot's balance is too low, **When** the administrator confirms, **Then** the admin chat is told the refund failed and why, and the notice does not show the donation as refunded.
5. **Given** the donation was already refunded, **When** an administrator confirms its refund, **Then** the notice shows the donation as refunded, with no Refund button left.

---

### User Story 6 - Add the Donate button to a bot's message (Priority: P2)

As a developer of a bot in the farm, I want to add the Donate button to any keyboard my bot already sends, with the rest of the flow handled for me, so every bot can take donations without its own payment code.

**Why this priority**: It lets a bot put donations on its own messages, such as a monthly stats message; /donate works without it.

**Independent Test**: Add the Donate button to a message a bot sends in a group and verify the message carries the button and the whole flow of User Stories 1 and 2 works, with no other payment code in the bot.

**Acceptance Scenarios**:

1. **Given** a bot's message keyboard, **When** the developer adds the Donate button to it, **Then** the button is shown in the chat's language when donations are on and left out when they are off.
2. **Given** a bot adds the Donate button, **When** members use it, **Then** amounts, any-amount replies, payment approval, refunds and the payment support commands work without code in the bot beyond adding the button.

---

### User Story 7 - See the bot's Star balance (Priority: P3)

As an authenticated dashboard administrator, I want to see how many Stars a bot has on its dashboard page, so I know what donations brought in without opening Telegram.

**Why this priority**: It is information only; donations work without it, and Telegram shows the balance too.

**Independent Test**: Donate one Star to a bot, open its dashboard page and verify the shown balance matches the balance Telegram shows for the bot.

**Acceptance Scenarios**:

1. **Given** a bot is configured, **When** an administrator opens its dashboard page, **Then** the page shows the bot's current Star balance as Telegram reports it, whether donations are on or off.
2. **Given** the page is open, **When** a donation arrives and the administrator refreshes the balance, **Then** the shown balance includes it.
3. **Given** Telegram cannot be reached or refuses the request, **When** the page loads the balance, **Then** it says the balance could not be loaded and offers a retry, instead of showing a number.
4. **Given** a bot is "Not configured", **When** an administrator opens its dashboard page, **Then** the balance is shown as unavailable until the bot is configured.

---

### Edge Cases

- Several bots in one group each handle presses on their own Donate buttons and payments for their own donations; Stars go to the bot whose button was used.
- A member presses Donate several times: each press shows them a donation message again; any of the offered buttons can be used.
- Two members press the same Donate button: each sees their own donation message and pays separately.
- Telegram does not guarantee delivery of messages only one member sees and may remove them after some time or when the app restarts. A member who no longer sees the donation message presses Donate again.
- A member who left the group before paying can still pay through a button they already have; the payment is accepted while donations are on.
- A disabled bot does not answer, so its Donate buttons and payment buttons do nothing until it is enabled again. A payment form opened before the bot was disabled is refused because the bot does not approve it in time; no Stars are taken.
- A group is upgraded to a supergroup after a Donate button was sent: the button keeps working in the upgraded group.
- A changed fixed amount affects donation messages shown afterwards; payment buttons already shown keep their amount.
- Restoring a bot's database backup does not change its donation or payment support settings.
- Turning donations off leaves payment support on until an administrator turns it off, so a bot keeps its terms and support contact for payments already made.
- A changed support contact or terms text applies to the next answer; answers already shown keep the old text.
- A bot that sells goods through its own code approves and refunds its own payments; the bot's own payments get no donation notice and no Refund button.
- Two administrators confirm a refund of the same donation: one refund is accepted, and the notice shows the donation as refunded for both, with no Refund button left.
- A user types /terms, /support or /paysupport instead of choosing it from the command list: Telegram still sends it so only the bot sees it, and only the user sees the answer.
- An anonymous group administrator, or a member posting as a channel, sends /terms, /support or /paysupport: Telegram does not say who they are, so the answer is an ordinary group message everyone sees.
- An anonymous group administrator presses Donate (the press shows who they are, so only they see the donation message) and then replies to it: the reply is sent on behalf of the group, so the payment button or the range hint is an ordinary group message everyone sees; anyone who uses that button donates to the bot.
- Refunds work whether donations are on or off; a disabled bot does not answer, so Refund does nothing until the bot is enabled again.

## Requirements

### Functional Requirements

- **FR-001**: Each bot's dashboard page MUST let an authenticated administrator turn donations on or off, set the bot's fixed amounts, turn payment support on or off, set the support contact and write the bot's terms, using the existing dashboard access rules. Changes MUST take effect without a restart.
- **FR-002**: Donations MUST be off for a bot until an administrator turns them on. Fixed amounts MUST be one to six distinct whole numbers of Stars within the allowed range, offered in ascending order; the suggested amounts for a bot without saved settings MUST be 10, 50 and 100.
- **FR-003**: The allowed range for any donation MUST be from 1 Star to the largest amount Telegram accepts for one payment.
- **FR-004**: Bot developers MUST be able to add a Donate button to any keyboard their bot sends. The button MUST be present only while donations are on for the bot and MUST be labelled in the chat's language.
- **FR-005**: Pressing the Donate button MUST show the presser, and nobody else in the chat, a donation message with one payment button per fixed amount and an invitation to reply with any whole number of Stars.
- **FR-006**: Each payment button MUST open Telegram's payment form for its amount in Telegram Stars without making the user leave the chat.
- **FR-007**: A reply that only the bot sees, that is a whole number within the allowed range, and that answers a message of the donation flow (the donation message or a payment button the bot sent) or does not say which message it answers, MUST give the replier, and nobody else, a payment button for that amount (for a reply sent on behalf of a chat, see Edge Cases). In a private chat with the bot, a reply that answers a message of the donation flow and is a whole number within the allowed range MUST do the same. A reply that answers another of the bot's messages MUST NOT be treated as a donation amount.
- **FR-008**: A reply to the donation message that is not a whole number within the allowed range MUST give the replier, and nobody else, a message stating the allowed range.
- **FR-009**: The bot MUST approve a donation payment while donations are on for it and MUST refuse it, with a message that donations are not available, while they are off.
- **FR-010**: Pressing a Donate button while donations are off MUST tell the presser, and nobody else, that donations are not available.
- **FR-011**: Payment support MUST be off for a bot until an administrator turns it on. It MUST be on whenever donations are on, and MUST NOT be turned off while they are. While it is on, the bot MUST have a support contact of 1 to 256 characters, such as an email address, a website or a Telegram username.
- **FR-012**: While payment support is on, the bot MUST offer /terms, /support and /paysupport and list them in its command list; while it is off, it MUST neither list nor answer them. In a group, the answer to any of the three commands MUST be shown only to the user who sent it, whether the command was chosen from the command list or typed as an ordinary group message. When the sender posts on behalf of a chat (an anonymous group administrator or a member posting as a channel), who cannot be shown a message of their own, the answer MUST be an ordinary group message.
- **FR-013**: /support MUST answer with the support contact. /paysupport MUST answer with the support contact and say that payment questions and refund requests go there.
- **FR-014**: /terms MUST answer with the bot's terms in the chat's language. Administrators MUST be able to write the terms separately for a default entry and for each language the bot has a language file for, up to 4096 characters each. A language without terms of its own MUST get the bot's default terms; without default terms it MUST get shared default terms saying that donations are voluntary, give nothing in return and that refund requests go to the support contact. The dashboard MUST show when the shared default terms are in use.
- **FR-015**: All texts shown to users by this feature MUST be available in English, Russian and Ukrainian and follow the chat's language. The dashboard texts MUST be available in every admin interface language.
- **FR-016**: The system MUST log each accepted donation with the bot, the amount, the donor, the chat where it was started and Telegram's identifier for the payment, and each change of donation or payment support settings with the bot and the administrator who made it. For each accepted donation, the bot MUST also send its admin chat a silent notice, delivered without sound, naming the amount, the donor and that chat.
- **FR-017**: Donations MUST go to the bot's own Star balance. The system MUST NOT store donations.
- **FR-018**: Each donation notice in the admin chat MUST carry a Refund button. Pressing it MUST ask for confirmation; on confirmation, the bot MUST ask Telegram to refund that payment to the donor. When Telegram accepts, the notice MUST show that the donation was refunded and who refunded it, and lose its Refund button; when Telegram refuses because the payment was already refunded, the notice MUST show the donation as refunded and lose its Refund button; when Telegram refuses for another reason, the admin chat MUST be told the refund failed and why. The system MUST log each refund and each refused refund with the bot, the payment and the administrator.
- **FR-019**: While donations are on, every bot MUST offer /donate and list it in its command list; while they are off, it MUST neither list nor answer it. /donate MUST answer with the donation message of FR-005, shown in a group only to the user who sent it, under the same rules as the commands of FR-012, including a sender posting on behalf of a chat.
- **FR-020**: Each configured bot's dashboard page MUST show the bot's current Star balance as Telegram reports it, with a way to load it again. When the balance cannot be loaded, the page MUST say so instead of showing a number; for a bot that is "Not configured", it MUST show the balance as unavailable.
- **FR-021**: The developer documentation MUST describe that every bot offers /donate while donations are on, how to add the Donate button to a bot's message, and that a bot selling goods through its own code gets the payment support commands by turning payment support on. The dashboard documentation MUST describe the donation and payment support settings, the Star balance and how to refund a donation.

### Key Entities

- **Payment settings**: Per bot: whether donations are on, the fixed amounts, whether payment support is on, the support contact, and the terms for the default entry and each language. Part of the platform's control data about the bot, set by administrators.
- **Donation**: One payment of a number of Stars by one user, started from one chat, identified by Telegram's identifier for the payment. Logged and announced in the admin chat when accepted; not stored. Can be refunded once.

## Success Criteria

### Measurable Outcomes

- **SC-001**: A group member can complete a donation of a fixed amount or of any amount without leaving the group.
- **SC-002**: No member other than the donor sees any message of the donation flow, in any test scenario.
- **SC-003**: A developer can add donations to an existing bot by adding only the Donate button to one of its messages; no other code in the bot is needed.
- **SC-004**: An administrator can turn donations on or off and change the amounts for a bot from its dashboard page, and the next press of Donate reflects the change.
- **SC-005**: No Stars are taken for a payment while donations are off for the bot.
- **SC-006**: The Star balance shown on a bot's dashboard page matches the balance Telegram shows for the bot.
- **SC-007**: An administrator can refund any donation from its notice in the admin chat, without the dashboard or tools outside Telegram.
- **SC-008**: A bot that sells goods through its own code can offer /terms, /support and /paysupport with donations off, set up from its dashboard page alone.
- **SC-009**: No bot can take donations without offering /terms, /support and /paysupport.

## Assumptions

- Telegram lets a bot show messages to one member of a group only, and lets members reply to them so only the bot sees the reply; replies the bot receives this way reach it whatever the bot's group privacy mode is. The manual checks of the feature confirm this.
- A reply that only the bot sees might not say which message it answers; Telegram documents that this information may be missing. When it does say, the bot can see the buttons of the message it answers; the manual checks of the feature confirm this.
- The largest amount Telegram accepts for one payment in Stars is set from Telegram's documentation and confirmed by the manual checks of the feature.
- Withdrawing Stars and transaction history are out of scope; administrators use Telegram for them.
- Everyone in a bot's admin chat is trusted to refund donations, as they are already trusted with its admin alerts.
- Telegram lets a bot declare a command that, in a group, only the sender and the bot see. The manual checks of the feature confirm this.
- Telegram expects bots that take payments to offer /terms, /support and /paysupport. Support conversations happen wherever the support contact leads, such as email, a website or a helpdesk bot, outside BotFarm.
- The bot sends no thank-you after a donation; Telegram's payment form confirms the payment to the donor.
- Payment settings are platform control data about the bot, like its other dashboard settings, so they are not part of per-bot backups.
