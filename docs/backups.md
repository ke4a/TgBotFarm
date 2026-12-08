# Backups

## Scheduled backups

Every bot's database is backed up once a day at `ScheduledJobs:BackupTime` (default `05:00`) in the `ScheduledJobs:TimeZone` time zone (default `UTC`) to `backups/<BotName>/` in the [data folder](../README.md#data-folder) as a zip archive. The app refuses to start if either setting is invalid. Bots are backed up one after another; if one bot's backup fails, the admin is alerted and the remaining bots are still backed up. Each bot's MongoDB database is named after the bot in lowercase (e.g. `testbot`).

A backup holds the bot's own database only. Its token, admin chat and other settings are not included (see [Bot settings](../README.md#bot-settings)).

## Retention

The `Backups` section sets how many archives are kept per bot, newest first by the date in the archive name. Older ones are deleted after each new backup or copy.

| Setting                | Environment variable    | `.env` (docker-compose)  | Default | Keeps                      |
|------------------------|-------------------------|--------------------------|---------|----------------------------|
| `Backups:KeepOnServer` | `Backups__KeepOnServer` | `BACKUPS_KEEP_ON_SERVER` | `7`     | Archives on the server     |
| `Backups:KeepRemote`   | `Backups__KeepRemote`   | `BACKUPS_KEEP_REMOTE`    | `30`    | Copies on the SFTP server  |

Each value is a whole number from 1 to 365. An invalid value uses the default and is logged as a warning at startup. The values are read at startup, so a change takes effect after a restart. Archives removed from the server can still be restored from their SFTP copies.

## SFTP backup copies

The app can copy every new backup to an SFTP server, so a bot can be restored even when the server and its data volume are lost. Copies are optional: without the SFTP settings, backups stay on the server only.

> [!WARNING]
> Keep the SFTP settings, including the password or private key and the host key fingerprint, somewhere off the main server, for example in a password manager. If the server is lost together with its settings, the copies cannot be restored from the dashboard of a new installation.

### The SFTP server

Any SSH server works, for example a VPS, a NAS or a hosted storage box, as long as it has an account that can create folders and write files in the remote folder. The app connects over SFTP only; plain FTP and FTPS are not supported. One server and remote folder hold the copies of every bot.

### Host key fingerprint

The app connects only to a server whose host key matches the configured fingerprint, and never trusts a key on first use. Read the fingerprint once, from a computer you trust, replacing `<port>` with the server's SSH port and `<host>` with its address. Save the server's host keys to a file:

```bash
ssh-keyscan -p <port> <host> > host_key
```

Then print their fingerprints:

```bash
ssh-keygen -lf host_key
```

Each line shows a `SHA256:...` fingerprint and the key type. Set `HostKeyFingerprint` to the fingerprint of the key the server presents to the app: the `ED25519` one, or `ECDSA` when there is no `ED25519` key, or `RSA` when there is neither. Check it against the fingerprint the server's provider or administrator shows, if available. When the server's host key changes, the copies fail with a host key error until the fingerprint is updated.

### Configuration

| Setting                     | Environment variable          | `.env` (docker-compose)        | Default           |
|-----------------------------|-------------------------------|--------------------------------|-------------------|
| `Sftp:Host`                 | `Sftp__Host`                  | `SFTP_HOST`                    | required          |
| `Sftp:Port`                 | `Sftp__Port`                  | `SFTP_PORT`                    | `22`              |
| `Sftp:UserName`             | `Sftp__UserName`              | `SFTP_USER_NAME`               | required          |
| `Sftp:Password`             | `Sftp__Password`              | `SFTP_PASSWORD`                | -                 |
| `Sftp:PrivateKey`           | `Sftp__PrivateKey`            | `SFTP_PRIVATE_KEY`             | -                 |
| `Sftp:PrivateKeyPath`       | `Sftp__PrivateKeyPath`        | `SFTP_PRIVATE_KEY_PATH`        | -                 |
| `Sftp:PrivateKeyPassphrase` | `Sftp__PrivateKeyPassphrase`  | `SFTP_PRIVATE_KEY_PASSPHRASE`  | -                 |
| `Sftp:HostKeyFingerprint`   | `Sftp__HostKeyFingerprint`    | `SFTP_HOST_KEY_FINGERPRINT`    | required          |
| `Sftp:RemoteFolder`         | `Sftp__RemoteFolder`          | `SFTP_REMOTE_FOLDER`           | `botfarm-backups` |

Backup copies are set up when the host, the user name, a password or a private key, and the host key fingerprint are all set. The settings are read at startup, so a change takes effect after a restart.

- **Sign-in:** set one of `Password`, `PrivateKey` or `PrivateKeyPath`. `PrivateKey` holds the text of an OpenSSH private key, from `-----BEGIN OPENSSH PRIVATE KEY-----` to the `END` line with its line breaks; `PrivateKeyPath` is the path of a key file instead. When several are set, `PrivateKey` is used first, then `PrivateKeyPath`, then the password. `PrivateKeyPassphrase` is needed only for an encrypted key.
- **Secrets:** the password, the private key and its passphrase are secrets. Keep them in the environment, user secrets, a secrets store or a mounted file, and never in `appsettings.json`, `docker-compose.yml` or any other tracked file.
- **Remote folder:** `RemoteFolder` is relative to the SFTP user's home folder unless it starts with `/`. Each bot's copies are kept in a subfolder named after the bot, each with a `.md5` file holding its checksum. Other files in these folders are ignored and never deleted.

For local development, store the settings as user secrets of the host, one command per setting, replacing the placeholders with your values. For example, the host:

```bash
dotnet user-secrets set "Sftp:Host" "<host>" --project BotFarm
```

With docker-compose, set the `.env` names from the table. To sign in with a private key, either set `SFTP_PRIVATE_KEY` to the key's text in double quotes, with each line break written as `\n`, or mount the key file read-only into the app container, as the commented example under `volumes` in `docker-compose.yml` shows, and set `SFTP_PRIVATE_KEY_PATH` to its path inside the container, e.g. `/app/sftp/id_ed25519`. The file must be readable by the container's `farmer` user.

### Checking the connection

The Backup copies card on the main dashboard shows whether copies are set up, the server, and the last successful and failed copy. **Check connection** tests the settings without waiting for a backup: the app signs in, creates the remote folder if it is missing, writes and deletes a small test file, and reports success or the reason it failed.

### How copies are made

Each backup created while copies are set up, nightly or with **Create backup**, is copied in the background right after it is created. A copy appears under its final name only once it is complete and matches the archive's size, so an interrupted upload never counts as a copy.

Only the backup just created is copied automatically. An archive created while copies were not set up, or whose copy failed or was deleted, is copied with **Copy now** on its row of the bot's backup card.

A backup listed as `SFTP only` exists on the SFTP server but no longer on the server. **Download** and **Restore** work on it too: the copy is first downloaded to the server, which needs free disk space of the copy's size plus 10%, and checked against its size and checksum.

### Alerts

The bot's admin chat is alerted when a copy fails, with the archive and the reason. When the SFTP server rejects the sign-in or presents a host key that does not match the fingerprint, each bot is alerted only once, until a copy for that bot succeeds again. Fix the SFTP settings and restart the app, then choose **Copy now** on the rows that show `Copy failed`.

### Recovering on a new server

To restore bots on a new installation from their SFTP copies:

1. Set the same `Sftp` settings as on the old server (see the warning above).
2. Start the app, create the admin account (see [Authentication](../README.md#-authentication)) and sign in.
3. Open the bot's page. Its copies are listed as `SFTP only`.
4. Choose **Restore** on the newest backup and confirm.
5. Enter the bot's token and admin chat in its settings card and turn it on, because a backup does not hold the bot's settings.

`Backups:KeepRemote` sets how far back a lost server can be restored: the default of 30 keeps a month of daily backups.

### Monitoring copies

Each verified copy is counted as a `backup_uploaded` bot event, and the Grafana dashboard marks it with a "Backup uploaded" annotation (see [Monitoring](monitoring.md)). Failed copies are logged as a warning naming the bot, the archive and the reason.
