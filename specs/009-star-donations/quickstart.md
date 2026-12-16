# Quickstart: Star Donations and Payment Support

Validation guide for the feature. Contracts: [payments-service.md](contracts/payments-service.md),
[telegram-flows.md](contracts/telegram-flows.md). Settings: [data-model.md](data-model.md).

## Prerequisites

- The application running locally with a public webhook URL (for example through ngrok), and
  TestBot configured with a token and an admin chat.
- TestBot added to a test group in which you and a second account are members.
- A few Telegram Stars on your account.

## Automated checks

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

```bash
dotnet test tests/BotFarm.Shared.UnitTests
```

```bash
dotnet test tests/TestBot.UnitTests
```

```bash
dotnet test tests/BotFarm.IntegrationTests
```

Expected: all pass, with no call to Telegram.

## Manual checks

1. **Defaults**: open TestBot's dashboard page. The Payments card shows the balance, donations off
   with 10, 50 and 100, payment support off. In the group, the command menu has no `/donate`, `/terms`,
   `/support` or `/paysupport`, and `/donate@<TestBot>` gets no answer.
2. **Turn on**: in the dialog, turn donations on without a support contact and save: rejected.
   Add the contact `support@example.com` and amounts 1 and 2, save. Payment support is now on and
   locked. The command menu shows `/donate` and the three commands (reopen the chat if needed).
3. **Fixed amount**: send `/donate@<TestBot>`, press Donate. Only you see the donation message
   with ⭐ 1 and ⭐ 2; the second account sees nothing. Pay 1 Star. The admin chat gets a silent
   notice with the amount, your name, the group and a payment ID; the balance on the card rises
   after a reload. Set an amount of 10,000 and press Donate again: the link opens the payment form
   (checks research R1; do not pay).
4. **Any amount**: reply to the donation message with `3`: only you get a "⭐ Donate 3" button.
   Reply with `abc` and `0`: you get the range hint. Write `3` as a normal group message: nothing
   happens. In the log, the debug line for the reply says whether `reply_to_message` was present and
   had a keyboard; it must have the keyboard (research R3). Restart the application and reply `4` to the same
   donation message: you get a "⭐ Donate 4" button.
5. **Privacy mode**: repeat steps 3 and 4 and send `/support` with group privacy mode on and off
   in @BotFather (remove and re-add the bot to the group after each change). Record the result in
   the README.
6. **Support commands**: send `/terms`, `/support` and `/paysupport` in the group from the menu.
   Only you see the commands and answers; `/terms` shows the shared default terms with the contact.
   Type `/support@<TestBot>` in the group: Telegram marks it as visible only to the bot, and only you
   see the answer.
   Open the private chat with the bot: the menu lists all three commands too.
   Write Russian terms in the dialog, switch the group to Russian with `/changelanguage`, send
   `/terms`: the Russian terms show.
7. **Refund**: in the admin chat, press Refund on the notice from step 3, then Cancel: the Refund
   button returns. Press Refund and Confirm: the Star returns to you and the notice says who
   refunded it. Nothing else can be pressed on it.
8. **Turn off**: turn donations off and save. `/donate` leaves the menu and gets no answer. Pressing the old Donate button says donations are not
   available; opening a payment link received before shows a refused payment and no Stars are
   taken. The commands stay until payment support is turned off; then they leave the menu and the
   bot ignores them.
9. **Selling goods**: with donations off, turn payment support on alone; the commands work as in
   step 6.
