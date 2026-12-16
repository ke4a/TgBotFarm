# Contract: Telegram Flows

"Ephemeral reply" means: when the incoming message or callback came from a group, send with
`ephemeral_message_parameters` so only that user sees it, also when a command arrived without an
`ephemeral_message_id`. A reply to the user's own ephemeral message also sets
`reply_parameters.ephemeral_message_id`; a reply to a button press does not, because
`callback_query_id` ties it to the press. In a private chat, send an ordinary message. A message sent on
behalf of a chat (`sender_chat` is set: an anonymous group administrator or a member posting as a
channel) gets an ordinary group message, since Telegram shows its sender as a shared account that
cannot receive an ephemeral message. This covers the four commands and number replies alike.
All texts come from the shared language files (overridable by the bot) in the chat's language.

## Commands (registered for every bot)

`/donate` is available while donations are on; the other three while payment support is on.

| Command | Menu | Answer |
|---------|------|--------|
| `/donate` | Everyone, `is_ephemeral` in group menus | Ephemeral reply with the donation message, as in "Donate button → donation message" steps 2 to 4, with no callback to answer. |
| `/terms` | Everyone, `is_ephemeral` in group menus | Ephemeral reply with the terms (data-model terms lookup). |
| `/support` | Everyone, `is_ephemeral` in group menus | Ephemeral reply: "For help, contact {contact}." |
| `/paysupport` | Everyone, `is_ephemeral` in group menus | Ephemeral reply: "For questions about payments and refund requests, contact {contact}." |

A command that is not available is left out of the menu and not routed, so the bot does not
answer it. `/donate` comes first of the four in the menu.

## Donate button → donation message

1. Callback `pay-donate` from a user.
2. Donations off: ephemeral reply "Donations are not available"; answer the callback.
3. Donations on: create one invoice link per fixed amount (title, description and price label: the localized donation title in the chat's language, currency `XTR`, one
   price, payload `donation:<chatId>`), send the ephemeral donation message:
   - text: invitation to pick an amount or reply with a whole number from 1 to 10,000;
   - keyboard: one URL button per amount, "⭐ {amount}", in ascending order, three to a row;
   then answer the callback.
4. Link creation fails: ephemeral reply "Could not create a payment link. Try again later."; log.

## Number reply → payment button

Applies to a message whose text does not start with `/` and that has an `ephemeral_message_id` or
comes from a private chat (where messages to the bot are ordinary). It **answers the donation
flow** when its `reply_to_message` is from this bot, with a URL button linking to an invoice
(`https://t.me/$…`).

It is **unlabelled** when it has an `ephemeral_message_id` and no `reply_to_message`. A private-chat
message without a `reply_to_message` is not unlabelled: it goes to the bot, which may use numbers
for its own purposes. In a private chat the answer is an ordinary message.

| Message | Text | Answer (ephemeral reply to the user's message) |
|---------|------|------------------------------------------------|
| Answers the donation flow or unlabelled, donations on | Whole number 1–10,000 | One URL button "⭐ Donate {amount}" with a new invoice link. |
| Answers the donation flow, donations on | Anything else | "Reply with a whole number of Stars from 1 to 10,000." |
| Answers the donation flow or unlabelled, donations off | Whole number 1–10,000 | "Donations are not available." |
| Answers the donation flow, donations off | Anything else | "Donations are not available." |

Everything else goes to the bot's update service: commands, unlabelled text that is not a whole
number from 1 to 10,000, replies to other messages, and group messages without an
`ephemeral_message_id`.

## Pre-checkout query

| Payload | Donations | Answer |
|---------|-----------|--------|
| `donation:<chatId>` | on | `ok = true` |
| `donation:<chatId>` | off | `ok = false`, error "Donations are not available" in the chat's language |
| other | — | passed to the bot's update service |

## Successful payment

Payload `donation:<chatId>`: log the donation and send the admin chat a silent message
(`disable_notification = true`) in the admin chat's language. The chat is named by its title from
`getChat`, as "a private chat" (localized) when it is a private chat, or by its ID when `getChat`
fails (for example after the bot left the group):

> ⭐ {amount} Stars from {donor name, linked to the profile} in {chat title or ID}.
> Payment ID: `{charge ID}`
> [Refund]

Other payloads: passed to the bot's update service.

## Refund (admin chat only)

| Callback | Action |
|----------|--------|
| `pay-refund:<donorId>:<amount>` | Replace the keyboard with [Confirm refund] [Cancel]. |
| `pay-refund-no:<donorId>:<amount>` | Restore the [Refund] keyboard. |
| `pay-refund-yes:<donorId>:<amount>` | `refundStarPayment(donorId, charge ID from the notice)`; the amount in the data is for the log. Success: edit the notice to add "Refunded by {administrator}", no keyboard. Already refunded (Telegram error `CHARGE_ALREADY_REFUNDED`): edit the notice to add "Already refunded", no keyboard. Other failure: reply to the notice with "Refund failed: {Telegram description}", restore [Refund]. |

Refund callbacks from any chat other than the bot's admin chat are answered with no action.
