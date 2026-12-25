# Quickstart: Validating Bot Profile Editing

This guide shows the feature working end to end. Models are in [data-model.md](data-model.md), and
the service, dashboard and log behavior is in [contracts/bot-profile.md](contracts/bot-profile.md).

## Prerequisites

- .NET 10 SDK.
- Docker, for MongoDB and the integration tests.
- TestBot configured on the dashboard with a token from @BotFather. It does not need to be turned
  on, and no webhook address is needed.
- A Telegram client signed in to an account that can open the bot, and the ability to switch that
  client's language (English, Ukrainian, and one language TestBot has no language file for).
- A second token for a different Telegram bot, and a registered bot left "Not configured", for the
  checks in section 5.
- A JPEG image, a PNG image with transparency, a PDF or text file, and an image larger than 10 MB.

## 1. Automated checks

Unit tests cover the profile rules and service: language entries, fallback detection, validation,
partial saves, refusals, rate limits, the photo checks and the behaviour settings.

```bash
dotnet test tests/BotFarm.Core.UnitTests
```

Component tests cover the Profile card's states, the edit dialog and the Settings card.

```bash
dotnet test tests/BotFarm.Shared.UnitTests
```

The integration tests resolve the profile service from the running host and use the fake Telegram
API. They start MongoDB in Docker.

```bash
dotnet test tests/BotFarm.IntegrationTests
```

## 2. View and edit the texts (User Story 1)

1. Open TestBot's dashboard page. Expected: the Profile card is above the Settings card and shows
   the bot's ID, @username, name, short description and description as @BotFather shows them.
2. Check the Settings card. Expected: it has a Token row saying a token is set, and no bot ID or
   username.
3. Open the editor, change the short description and save. Expected: a confirmation names the
   short description, the card shows the new text, and the bot's profile in the Telegram client
   shows it.
4. Type a short description longer than 120 characters. Expected: the counter shows the excess and
   Save is disabled.
5. Clear the name of the default entry. Expected: Save is disabled.
6. Change the description in @BotFather, then refresh the card. Expected: the card shows the text
   set in @BotFather.
7. Turn TestBot on and repeat step 3 with another text. Expected: the save works and TestBot stays
   on and keeps answering.

## 3. Languages (User Story 2)

1. Open the language selector. Expected: Default, then English, Russian and Ukrainian.
2. Choose Ukrainian before any Ukrainian text was set. Expected: all three texts are marked as
   using the default text.
3. Set a Ukrainian short description and save. Expected: with the Telegram client in Ukrainian the
   profile shows it; in a language TestBot has no file for, the profile shows the default text.
4. Choose Ukrainian again. Expected: the short description is no longer marked as using the
   default; the name and description still are. This also confirms how Telegram answers for a
   language without its own text (see [research.md](research.md)).
5. Clear the Ukrainian short description and save. Expected: it is marked as using the default
   again, and the Ukrainian client shows the default text.
6. Type a change, then switch the language. Expected: a question whether to discard the change.

## 4. Photo (User Story 3)

1. Upload the JPEG. Expected: the card and the Telegram client show it as the bot's photo. This
   also confirms that the bot can read its own photo (see [research.md](research.md)).
2. Upload the PNG with transparency. Expected: it is accepted, and the card and the Telegram
   client show it as the bot's photo.
3. Choose the PDF or text file, then the image over 10 MB. Expected: each is rejected with a
   message naming JPEG, PNG and 10 MB, and the current photo stays.
4. Reload the page, then open the editor. Expected: the photo is there as soon as the card and
   the editor appear, without the placeholder showing first.
5. Change the photo in @BotFather and reload the page. Expected: the card shows the earlier photo
   for a moment and then the new one.
6. Remove the photo. Expected: a confirmation saying the dashboard cannot bring it back; after
   confirming, the card and the Telegram client show the placeholder.

## 5. Refusals and unavailable states

1. Change the default name several times in a row until Telegram refuses. Expected: the dialog
   says the name was changed too often and when to try again, the typed name stays in its field,
   and the card shows the name Telegram has.
2. In the same save, change the name (still refused) and the description. Expected: the
   description is reported as saved and the name as not saved.
3. Stop the network connection of the application and refresh the card. Expected: the card says
   the profile could not be loaded, shows the bot ID and a retry, and shows no texts.
4. On a bot that is "Not configured", open its dashboard page. Expected: the Profile card says the
   profile is unavailable until the bot is configured and offers no editing.
5. Save a token for a different Telegram bot on the Settings card. Expected: the Profile card
   reloads and shows the new account's ID, @username and profile.

## 6. Logs

After the steps above, the application log has an information entry for each accepted change and a
warning for each refusal, each naming the bot, the fields, the language and the administrator. An
entry for the behaviour settings names the changed settings with their new values.
Expected: no entry contains the token or a text value.

## 7. App bar and new bots (User Story 4)

1. Open the main dashboard, the history page and TestBot's page. Expected: the app bar shows the
   page title and its actions and no logo; TestBot's only picture is on the Profile card.
2. Open the sign-in page in a private window. Expected: it shows the BotFarm name and no logo or
   broken image, and the browser tab still has its icon.
3. Create a bot with the script below. Expected: the solution builds, the new project has no logo
   file, and the printed next steps do not mention a logo. Remove the generated bot afterwards.

```bash
scripts/new-bot.sh DemoBot
```

## 8. Behaviour settings

1. Open the editor. Expected: below the texts, "Can be added to groups", "Group privacy mode" and
   "Inline mode" are ticked as Telegram reports them.
2. Change "Can be added to groups" and save, then refresh the card and open the editor again.
   Expected: the confirmation names the behaviour settings, and the editor shows the new value and
   the other two settings as before.
3. Do the same for "Group privacy mode", then for "Inline mode", switching each on and off once.
   Expected: each change, switching off included, shows in the reopened editor. @BotFather can
   keep showing the earlier values until a setting is changed there, so it is not the check (see
   [research.md](research.md)).
4. Change a text and a setting and save once. Expected: the confirmation names both.
5. Tick a setting, switch the language. Expected: no question, and the tick stays. Then close the
   editor. Expected: a question whether to discard the change.
6. Change one of the three settings in @BotFather, refresh the card and open the editor again.
   Expected: the editor shows the value set in @BotFather.
7. Look at the Profile card. Expected: it shows none of the three settings.
