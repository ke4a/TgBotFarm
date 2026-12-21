# Backups

## Backup settings

The schedule, retention and the SFTP connection are set on the main dashboard. Choose the pencil on the Backup copies card to open the Backup settings dialog, and save to apply the changes without a restart. The card shows the nightly backup time and the retention limits. A value that is not saved uses its default and is marked "Default" in the dialog; the undo button next to a saved one sets it back, and each section has its own **Reset section**. Saved settings are stored in MongoDB, so the dialog can only be saved while they are loaded.

## Scheduled backups

With the nightly backup on, every bot's database is backed up once a day to `backups/<BotName>/` in the [data folder](../README.md#data-folder) as a zip archive. Bots are backed up one after another; if one bot's backup fails, the admin is alerted and the remaining bots are still backed up. Each bot's MongoDB database is named after the bot in lowercase (e.g. `testbot`).

A backup holds the bot's own database only. Its token, admin chat and other settings are not included (see [Bot settings](../README.md#bot-settings)).

In the **Schedule and retention** section:

| Field                                  | Default | Allowed values                             |
|----------------------------------------|---------|--------------------------------------------|
| Nightly backup                         | On      | On or off                                  |
| Backup time                            | `05:00` | 24-hour `HH:mm`                            |
| Time zone                              | `UTC`   | An IANA time zone ID, e.g. `Europe/Berlin` |
| Archives kept on the server per bot    | `7`     | A whole number from 1 to 365               |
| Copies kept on the SFTP server per bot | `30`    | A whole number from 1 to 365               |

A saved time or time zone reschedules the next run at once.

### Turning the nightly backup off

The dialog asks for confirmation before it turns the nightly backup off, and the card then shows a highlighted "Off". While it is off, only backups created with **Create backup** on a bot's dashboard are made and copied; turn it back on to keep recovery current.

## Retention

Each bot keeps the newest archives on the server and the newest copies on the SFTP server, by the date in the archive name. Older ones are deleted after each new backup or copy, using the limits saved in the dialog. Archives removed from the server can still be restored from their SFTP copies.

## SFTP backup copies

The app can copy every new backup to an SFTP server, so a bot can be restored even when the server and its data volume are lost. Copies are optional: without an SFTP connection, backups stay on the server only.

> [!WARNING]
> Keep the SFTP connection details, including the password or private key and the host key fingerprint, somewhere off the main server, for example in a password manager. If the server is lost together with its settings, the copies cannot be restored from the dashboard of a new installation.

### The SFTP server

Any SSH server works, for example a VPS, a NAS or a hosted storage box, as long as it has an account that can create folders and write files in the remote folder. The app connects over SFTP only; plain FTP and FTPS are not supported. One server and remote folder hold the copies of every bot.

### Host key fingerprint

The app connects only to a server whose host key matches the saved fingerprint, and never trusts a key on first use. Read the fingerprint once, from a computer you trust, replacing `<port>` with the server's SSH port and `<host>` with its address. Save the server's host keys to a file:

```bash
ssh-keyscan -p <port> <host> > host_key
```

Then print their fingerprints:

```bash
ssh-keygen -lf host_key
```

Each line shows a `SHA256:...` fingerprint and the key type. Enter the fingerprint of the key the server presents to the app: the `ED25519` one, or `ECDSA` when there is no `ED25519` key, or `RSA` when there is neither, in the **Host key fingerprint** field. The `SHA256:` prefix is optional. Check it against the fingerprint the server's provider or administrator shows, if available. When the server's host key changes, the copies fail with a host key error until the fingerprint is updated.

### SFTP connection

In the **SFTP connection** section of the Backup settings dialog:

| Field                  | Default           | Notes                                                              |
|------------------------|-------------------|--------------------------------------------------------------------|
| Host                   | required          | Name or address of the SFTP server                                 |
| Port                   | `22`              | SSH port                                                           |
| User name              | required          |                                                                    |
| Remote folder          | `botfarm-backups` | Relative to the SFTP user's home folder unless it starts with `/`  |
| Host key fingerprint   | required          | The `SHA256:...` value from the previous section                   |
| Password               | -                 | A secret                                                           |
| Private key            | -                 | A secret: the key text, from the `BEGIN` line to the `END` line    |
| Private key passphrase | -                 | A secret, needed only for an encrypted key                         |

Backup copies are set up when the host, the user name, a password or a private key, and the host key fingerprint are all saved. A saved connection applies at once.

- **Sign-in:** enter a password or a private key. Paste the key's text, an OpenSSH private key with its line breaks; the app does not read key files on the server. When both are saved, the private key is used. The passphrase is needed only for an encrypted key.
- **Secrets:** the password, the private key and its passphrase are encrypted with the app's data protection keys (see [Data folder](../README.md#data-folder)) before they are stored, and are never shown again, logged or included in backups. A stored secret shows "Stored" with **Replace** and **Clear**. If the key ring is lost, enter the connection again.
- **Remote folder:** each bot's copies are kept in a subfolder named after the bot, each with a `.md5` file holding its checksum. Other files in these folders are ignored and never deleted.

**Reset section** in this section removes the saved connection, including the stored credentials, after a confirmation; copies are then shown as not configured.

### Checking the connection

The Backup copies card on the main dashboard shows whether copies are set up, the server, and the last successful and failed copy. **Check connection**, an icon button in the card header, tests the settings without waiting for a backup: the app signs in, creates the remote folder if it is missing, writes and deletes a small test file, and reports success or the reason it failed.

### How copies are made

Each backup created while copies are set up, nightly or with **Create backup**, is copied in the background right after it is created. A copy appears under its final name only once it is complete and matches the archive's size, so an interrupted upload never counts as a copy.

Only the backup just created is copied automatically. An archive created while copies were not set up, or whose copy failed or was deleted, is copied with **Copy now** on its row of the bot's backup card.

The backup card keeps the list of copies on the SFTP server for up to 5 minutes. Copies the app uploads or deletes show up at once; after changing files on the SFTP server yourself, choose **Refresh** on the card.

A backup listed as `SFTP only` exists on the SFTP server but no longer on the server. **Download** and **Restore** work on it too: the copy is first downloaded to the server, which needs free disk space of the copy's size plus 10%, and checked against its size and checksum.

### Alerts

The bot's admin chat is alerted when a copy fails, with the archive and the reason. When the SFTP server rejects the sign-in or presents a host key that does not match the fingerprint, each bot is alerted only once, until a copy for that bot succeeds again. Fix the connection in the Backup settings dialog, then choose **Copy now** on the rows that show `Copy failed`.

### Recovering on a new server

To restore bots on a new installation from their SFTP copies:

1. Start the app, create the admin account (see [Authentication](../README.md#-authentication)) and sign in.
2. Enter the same SFTP connection as on the old server in the Backup settings dialog (see the warning above), including the host key fingerprint and the password or private key.
3. Open the bot's page. Its copies are listed as `SFTP only`.
4. Choose **Restore** on the newest backup and confirm.
5. Enter the bot's token and admin chat in its settings card and turn it on, because a backup does not hold the bot's settings.

The copies kept on the SFTP server set how far back a lost server can be restored: the default of 30 keeps a month of daily backups.

### Monitoring copies

Each verified copy is counted as a `backup_uploaded` bot event, and the Grafana dashboard marks it with a "Backup uploaded" annotation (see [Monitoring](monitoring.md)). Failed copies are logged as a warning naming the bot, the archive and the reason.
