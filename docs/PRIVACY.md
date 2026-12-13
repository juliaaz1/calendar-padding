# Privacy

Calendar padding is a background service that runs on your computer. This page says what it reads, what it writes and what it keeps.

## What it does with your data

- It acts on behalf of the person who signed in and asks only for the calendar permissions listed in the setup guide.
- It reads event details from your calendars to match rules, and writes only its own blocks to the work calendar. Titles, categories and locations are used only to match rules.
- It stores your saved sign-ins. Windows data protection, the macOS Keychain or the Linux system keyring protects them for your user. Where the system keyring can't be reached, such as a Linux server without a desktop session, a system-wide systemd service or Docker, and on any system with `PAD_TOKEN_PROTECTION=key`, they are files in its data folder encrypted with your `PAD_ENCRYPTION_KEY`. If you enter a Google client secret in the settings window, it is saved the same way. Each data folder has its own saved sign-ins.
- On macOS and Linux, Run in the background writes the variables the service needs, which can include a CalDAV password or `PAD_ENCRYPTION_KEY`, into its LaunchAgent or into `~/.config/systemd/user/calendar-padding.env`. Only your user can read them.
- It keeps no event titles, locations or attendees on disk, and no cache of your calendars.
- After each `run` or `once` check, it writes `status.json` in its data folder. The file holds the time of the check, whether it worked, the number of blocks created, updated and deleted, the poll interval, the process ID, the keys of calendars that are not signed in yet, a short error code or message when a check failed, for each calendar that could not be read its key, error and whether its saved sign-in was missing, expired or made for a different app or tenant, and the settings problems with the time of the last try when the service can't use the saved settings. It never holds tokens, secrets or event details from your calendars.
- `run` and `once` also write a log file, `calendar-padding.log`, in the data folder. At 1 MB it is renamed to `calendar-padding.log.1`, and a new file starts. The log holds counts, calendar keys, the names and start times of the blocks it writes (the names come from your settings, such as `Travel` or `Busy`; the times follow your events), the paths of its own files, and error types or codes. It never includes event titles, locations, attendees or tokens. On macOS and Linux only your user can read it.
- The settings window edits `settings.yaml`. The first time it saves over the file, it keeps a copy of the old file next to it with `.bak` added to its name (`settings.yaml.bak`). Both files hold only your settings, such as rules, time zone and app IDs.

The full list of permissions, hosts and stored files is in [Data and permissions](SETUP.md#data-and-permissions).
