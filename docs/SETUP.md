# Setup

## What it does

calendar-padding is a background service. Every minute by default it reads your Outlook calendar and writes short Busy blocks next to events that match your rules.

Example: you block 12:00 to 1:00 PM for the gym and need 30 minutes each way. The service adds a 30 minute "Travel" block before and after. A booking page that reads your calendar can no longer offer 11:30.

Example: a rule for "Demo" adds 15 minutes of "Prep" before and 30 minutes of "Wrap-up" after. The demo itself keeps its real length.

When an event moves, its blocks move with it, even when they had already passed: a meeting moved from yesterday to tomorrow keeps its blocks and gets no second copy. When an event is deleted, the blocks it had earlier today are removed too. Blocks from earlier days, and blocks of events still at that time, stay as they are.

It works with any booking page or scheduling tool that reads Outlook busy times: Bookings with me, Microsoft Bookings, or the Scheduling Assistant.

## The settings window

Most people can set everything up in the settings window. It edits `settings.yaml`, signs in your calendars and starts the service, so the steps under [Setup](#setup) are only needed on a server, in Docker or if you prefer a terminal.

1. Get the program (step 1 under [Setup](#setup)) and unpack it.
2. Open the window. On Windows, double-click `calendar-padding.exe`. On any system, run `calendar-padding settings` in a terminal in the program's folder (`.\calendar-padding settings` in PowerShell, `./calendar-padding settings` on macOS and Linux). On Windows the window needs the Microsoft Edge WebView2 Runtime, which comes with current versions of Windows 11 and Microsoft Edge. On Linux it needs WebKitGTK (`libwebkit2gtk-4.1`) and a desktop session. Without one, for example over SSH, `settings` prints a note and exits with code 1. Edit `settings.yaml` as described under [Setup](#setup) instead.
3. Under Calendars, Connection, enter the application ID of your Microsoft Entra app (see [Connecting Outlook](#connecting-outlook-and-microsoft-365)). Add a Google app ID and client secret there only if you use Google Calendar. The window keeps the Google client secret with your saved sign-ins and never writes it to the settings file.
4. Save, then sign in to your work calendar under Calendars. Your browser opens for the Microsoft sign-in. Sign in to other calendars the same way.
5. Set your time zone, rules and the other settings, then save.
6. Under General, turn on Run in the background. The service starts right away and again each time you sign in.

The window shows whether each calendar is signed in, and a line at the top that says whether the service is running and when it last checked. Until a Microsoft app ID is saved or set in `PAD_MS_CLIENT_ID`, a note at the top of the window points to Calendars, Connection. The window marks the app IDs and the Google client secret when the service would be missing them. It also checks the variables each CalDAV and ICS calendar names, as the service will see them, and says when one isn't set or doesn't hold an `https://` address. Sections that have a problem are marked, and each problem is shown next to its field. When Run in the background is on and the service isn't running, the status line turns red and says to press Start.

Until your work calendar is signed in, a note at the top of every page and the "Writes to" card at the bottom left have a Sign in button. When the service's last check found that a saved sign-in had expired, the calendar's row, the card and the note say "Sign-in expired" and show Sign in again. When the saved sign-in was made with a different app ID or tenant than the ones in use now, they say so instead. After you sign in again, the status line says "Signed in. Waiting for the next check." until the service checks again. A sign-in that isn't finished in the browser within 5 minutes stops with "Sign-in timed out after 5 minutes. Try again." Under Calendars, Connection, each value set by an environment variable on this computer (`PAD_MS_CLIENT_ID`, `PAD_MS_TENANT`, `PAD_GOOGLE_CLIENT_ID` or `PAD_GOOGLE_CLIENT_SECRET`) is marked with the variable's name and the value in use. The Google client secret's value is never shown.

How the window saves:

- It checks the settings before it saves and writes the file in one step, so a failed save leaves your old file in place.
- The first time it saves over a settings file, it keeps the old file next to it with `.bak` added to its name (`settings.yaml.bak`). Saving drops the comments in the file, and the window asks first when there are any.
- When `settings.yaml` is a symbolic link, the window saves the file it points to and keeps the link.
- If the file changed on disk while the window was open, Save asks whether to reload it, overwrite it with the settings in the window, or keep editing.
- With changes that aren't saved, Start and turning on Run in the background ask whether to save first.
- If a value in the settings file fails its check, the window opens as usual with that field marked. If the file can't be read, for example because of a YAML mistake, the window lists each problem with its line and setting, and lets you try again or start from the defaults. Starting from the defaults puts the rules, busy days and calendars back to the defaults and keeps the app IDs under Connection when they can still be read. If the service is running, the window stops it first and says so. Press Start when your settings are ready.

The window uses `./settings.yaml` and `./data` in the folder it starts in, or the files named by `PAD_SETTINGS` and `PAD_DATA_DIR`. Opened by a double-click on Windows, also from a shortcut, the window always uses the program's folder.

Run in the background keeps the service going without a terminal:

- Windows: adds a value named `CalendarPadding` under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` with the command `"<path>\calendar-padding.exe" run --hidden`. The service starts in the background when you sign in. A terminal window may show for a moment. It starts in the program's folder and gets the environment variables saved for your Windows user. The Run entry can't hold variables, so if a variable the service needs (any `PAD_` variable, or one an extra calendar names) is set only in the terminal the window was opened from, turning the switch on is refused and names it. Save it for your user in the Environment Variables dialog or with `setx NAME "value"`. The `--hidden` start keeps `--no-tray` when you add it to the Run value by hand.
- macOS: writes a LaunchAgent named `io.github.juliaaz1.calendar-padding` to `~/Library/LaunchAgents` and loads it. The LaunchAgent holds the full paths of the settings file and data folder, and the variables the service needs (every `PAD_` variable and each variable an extra calendar names) as they are set for the window. Only your user can read it. launchd starts the service again when it ends with an error, at most once a minute.
- Linux: writes the systemd user unit `~/.config/systemd/user/calendar-padding.service`, reloads systemd, enables the unit and starts it. It writes the same paths and variables to `~/.config/systemd/user/calendar-padding.env`, which only your user can read. The unit restarts the service a minute after it crashes or ends with exit code 2 (a data folder it can't use). It doesn't restart it after exit code 1, for example when another copy already runs. Settings problems don't end the service: it reports them and tries again at each poll.

On macOS and Linux, the entry keeps the variables as they were when you turned the switch on. After you change one, turn Run in the background off and on again. The window says when a variable is set in its terminal but not in the entry.

On every system, turning the switch on starts the service now if it isn't running, and turning it off stops it. On macOS and Linux, turning it on stops a service started from the window and starts it through the system. If that service doesn't stop, the window says so and leaves the switch off. If the entry starts another copy of the program, the window says where that copy is and shows the switch as off. Turning it on then points the entry at this copy. On Windows it also stops the service of that other copy.

Start and the switch work only when the window's settings file and data folder are the same whether their paths start from the current folder or from the program's folder. A double-click does that, and so do full paths in `PAD_SETTINGS` and `PAD_DATA_DIR`. Otherwise the window says so and leaves the switch off. On Windows, if `PAD_SETTINGS` or `PAD_DATA_DIR` is set only for this window, or has another value for your Windows user, Start still works, but the switch stays off and says which variable to save.

While the service runs, it reloads `settings.yaml` when the file changes, so a save in the window takes effect at the next poll. If the saved settings can't be used, for example because the Microsoft app ID or the Google client secret is missing, the service keeps the settings it had, logs why in `calendar-padding.log`, and the window's status line says "Your saved settings are not in use" with the reason. The service tries again at each poll, so a Google client secret saved later or a variable set later is picked up without another save. If the settings can't be used when the service starts, it logs the reason, writes it to `status.json` and tries again at each poll, every minute when the file doesn't load. When you press Start, the window waits a few seconds and shows the reason if the service stops right away or runs without your saved settings. A calendar that is not signed in yet is skipped with a warning that names `sign-in <key>`. While it is skipped, the blocks made from it are kept, and "Fully booked" and `keepFree` blocks are left as they are. The service includes the calendar as soon as you sign in.

Only one copy of the service runs for each data folder. A second `run` tries for about a second, then prints `Calendar padding is already running.` and exits with code 1. Run one copy per work calendar. Two copies that write to the same work calendar, for example one on a laptop and one on a desktop, remove each other's blocks.

Each `run` and `once` check writes `status.json` and appends to `calendar-padding.log` in the data folder. The window reads the status file to show whether the service is running. [Data and permissions](#data-and-permissions) says what they hold.

Remove all blocks, under General, deletes every block the service created, like `remove-all`. If your calendar couldn't be read completely, it says some blocks may remain; select it again. It refuses while the service runs and offers to stop it first. While Run in the background is on, the blocks come back at the next check, so turn it off first to keep them off.

### The tray icon

While `run` is going, it shows an icon so you can see the service and reach it without a terminal.

- Windows: the icon is in the notification area. Windows 11 hides new icons at first. To keep it next to the clock, open Settings > Personalization > Taskbar > Other system tray icons and turn on Calendar padding. With more than one display, the icon shows only on the main display's taskbar.
- macOS: the icon is in the menu bar. The program has no Dock icon. The menu bar item is new in this preview and hasn't been tested on a Mac yet. If it gives you trouble, start `run --no-tray` and please open an issue.
- Linux: there is no icon. The settings window shows the status.

Click the icon to open settings. Right-click it for the menu:

- The top line is the status, for example "Running. Last check 3 minutes ago." It uses the same words as the status line in the settings window. When a calendar needs you to sign in, it names that calendar instead, for example "Running. Sign in to home under Calendars."
- Open settings opens the settings window. When a window is already open, it comes to the front.
- Check now starts the next check without waiting for the poll interval. It doesn't interrupt a check that is running.
- Stop ends the service with exit code 0. Run in the background stays on, so the service starts again at your next sign-in, and launchd doesn't restart it.

A small dot on the icon means something needs attention: your saved settings are not in use, the last check failed, or a calendar needs you to sign in. The top line of the menu says which, and names the calendar that needs you to sign in.

The icon is left out, without an error, over SSH, in Docker, under Task Scheduler with "Run whether user is logged on or not", and when you start `run --no-tray`. If the icon can't be created, the service logs one warning and keeps running.

## Setup

1. Get the program. Download the file for your system from the [Releases page](https://github.com/juliaaz1/calendar-padding/releases) and unpack it: `win-x64` for Windows, `osx-arm64` for a Mac with Apple silicon, `linux-x64` for Linux. You get a folder named `calendar-padding` with the program (`calendar-padding.exe` on Windows, `calendar-padding` on macOS and Linux), `settings.example.yaml` and the licence. Nothing else needs to be installed. If you already have the [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0) or a later one, you can take the smaller file whose name ends in `-needs-dotnet10` (about 2 MB instead of about 8 MB on Windows, and it unpacks to a folder named `calendar-padding-dotnet`). There is no download for a Mac with an Intel processor. Build the program from source for it with `-r osx-x64`.

   - Windows: before you unzip it, right-click the zip, choose Properties and tick Unblock.
   - macOS: if macOS says it can't verify the developer, run `xattr -d com.apple.quarantine calendar-padding` in that folder. The program isn't signed by Apple.

   To check that a download is the one GitHub built, see [Checking a download](#checking-a-download).

   To build it from source instead, use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In the repository folder, run:

   ```
   dotnet publish src/CalendarPadding -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o out/calendar-padding
   ```

   Use `-r osx-arm64` for a Mac with Apple silicon, `-r osx-x64` for a Mac with an Intel processor or `-r linux-x64` for Linux. The program is written to `out/calendar-padding`: `calendar-padding.exe` on Windows, `calendar-padding` on macOS and Linux. Copy `settings.example.yaml` into that folder.

   Open a terminal in the program's folder and run every command in this guide from there. The program looks for `./settings.yaml` and keeps its sign-ins in `./data`, and both paths start from the folder you run it in. PowerShell, macOS and Linux don't run a program from the current folder by its name alone. Type `.\calendar-padding` in PowerShell and `./calendar-padding` on macOS and Linux.

2. Set environment variables.

   | Name | Meaning |
   |---|---|
   | `PAD_MS_CLIENT_ID` | Required here or as `connection.microsoftClientId` in the settings file. The application (client) ID of your Entra app. |
   | `PAD_MS_TENANT` | Optional. Your work tenant ID or domain. Default `organizations` (any work or school account). Use `consumers` for a personal Outlook.com main calendar. |
   | `PAD_GOOGLE_CLIENT_ID` | Only if you use Google Calendar. Can also be `connection.googleClientId` in the settings file. |
   | `PAD_GOOGLE_CLIENT_SECRET` | Only if you use Google Calendar. |
   | `PAD_SETTINGS` | Optional. Path to the settings file. Default `./settings.yaml`. |
   | `PAD_DATA_DIR` | Optional. Folder for the sign-in files. Default `./data`. |
   | `PAD_ENCRYPTION_KEY` | Only on a Linux server without a desktop session, in a system-wide systemd service or in Docker, or with `PAD_TOKEN_PROTECTION=key`. Base64 text for 32 bytes. Encrypts the saved sign-ins where the system can't protect them. |
   | `PAD_TOKEN_PROTECTION` | Optional. `auto` (the default) uses the system's protection where it is available and `PAD_ENCRYPTION_KEY` elsewhere. `key` always uses `PAD_ENCRYPTION_KEY`. Use `key` to sign in on one machine and copy the files to another. See [Where to sign in](#where-to-sign-in). |

   To set a variable for the current terminal:

   - PowerShell: `$env:PAD_MS_CLIENT_ID = "<id>"`
   - macOS and Linux: `export PAD_MS_CLIENT_ID=<id>`

   To keep a variable for new terminals on Windows, run `[Environment]::SetEnvironmentVariable('PAD_MS_CLIENT_ID', '<id>', 'User')` and open a new terminal. On macOS and Linux, add the `export` lines to your shell profile (`~/.zshrc` on macOS, `~/.bashrc` on most Linux systems). For a service, set the variables in the service definition. See [Running it](#running-it). Run in the background passes the window's variables to the service on macOS and Linux, so turn it off and on again after you change one. On Windows, save them for your user as above.

   On Windows, on macOS and on a Linux desktop, the system protects the saved sign-ins, so there is no key to create. See [Saved sign-ins](#saved-sign-ins).

   A Linux server without a desktop session, a system-wide systemd service and Docker have no system keyring. There, create a key once with openssl and set it as `PAD_ENCRYPTION_KEY`:

   ```
   openssl rand -base64 32
   ```

   For Docker on Windows, this PowerShell line prints a key:

   ```
   $b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
   ```

   Keep a copy of the key in a safe place, such as a password manager. The key is a secret: anyone who has it and a copy of the data folder can use your saved sign-ins. If you change the key, the saved sign-ins can't be read and you have to sign in again.

3. Copy `settings.example.yaml` to `settings.yaml` (`Copy-Item settings.example.yaml settings.yaml` in PowerShell, `cp settings.example.yaml settings.yaml` on macOS and Linux) and edit it. Set `timeZone` to the same time zone as your Outlook (an IANA id, for example `America/Chicago`). Other settings: `horizonDays` (1 to 365, default 60; make it at least as long as how far ahead your booking pages allow), `pollMinutes` (1 to 60, default 1), and `padShowAs`. Every setting is listed in the [Settings reference](#settings-reference).

   If the settings file has a problem, the program prints each problem and exits with code 2. `run` instead logs the problem, writes it to `status.json` and tries again at each poll. A YAML error names the line and column. A key the program doesn't know is rejected with `Unknown setting '<key>'`, and a key listed twice in the same section is rejected too.

4. Sign in to your work calendar:

   ```
   .\calendar-padding sign-in work     # PowerShell
   ./calendar-padding sign-in work     # macOS and Linux
   ```

   Run it in a normal terminal window so the browser can open and you can see the progress. The sign-in is saved in the system's protected storage, or encrypted with `PAD_ENCRYPTION_KEY` where the system can't protect it. See [Connecting Outlook](#connecting-outlook-and-microsoft-365).

5. Preview what it would write. Nothing is changed:

   ```
   .\calendar-padding dry-run     # PowerShell
   ./calendar-padding dry-run     # macOS and Linux
   ```

   The output lists block labels, times and counts only. It never prints the titles of your events.

6. Start it:

   ```
   .\calendar-padding run     # PowerShell
   ./calendar-padding run     # macOS and Linux
   ```

   It keeps running until you press Ctrl+C. To start it at boot, see [Running it](#running-it).

Commands (type each one after the program name, for example `./calendar-padding once`):

| Command | What it does |
|---|---|
| `run [--no-tray]` | Reconciles every poll interval until stopped. Shows the [tray icon](#the-tray-icon) unless you add `--no-tray`. |
| `once` | Reconciles one time. |
| `dry-run` | Prints the changes a run would make and writes nothing. |
| `sign-in <key> [--device-code]` | Signs in a calendar and saves the token. |
| `remove-all [--dry-run]` | Deletes every block the service created from 400 days ago to 730 days ahead. When the work calendar isn't read completely, it deletes the blocks it found, says some may remain and returns 1. Run it again. |
| `settings` | Opens the [settings window](#the-settings-window). Starting the program on Windows with no command, as a double-click does, does the same. |

Exit codes:

| Code | When |
|---|---|
| 0 | The command finished. `run` also returns 0 when stopped with Ctrl+C or SIGTERM, or with Stop in the tray menu. `sign-in` returns 0 for a CalDAV or ICS key, which needs no sign-in. No command or `--help` prints the usage and returns 0. |
| 1 | The command failed: an unknown command, an argument the command doesn't take (for example `once --dry-run`: use `dry-run` to see the changes without writing them), `run` when another copy already runs with the same data folder (after trying for about a second), `sign-in` without a key, `--device-code` for a Google calendar, a calendar that couldn't be read during `once` or `dry-run`, a work calendar that `remove-all` couldn't read completely, an expired sign-in, a missing environment variable during `sign-in`, `settings` on Linux without a desktop session, or any other error. `once`, `dry-run`, `remove-all` and `sign-in` also return 1 when stopped with Ctrl+C or SIGTERM before they finish. |
| 2 | A settings problem found before the command starts: the settings file can't be read or has an error (except for `sign-in work`, which warns and carries on), or `sign-in` names a key that isn't in it. For `once`, `dry-run` and `remove-all`, also a missing or invalid environment variable or app ID: `PAD_MS_CLIENT_ID` (or `connection.microsoftClientId`), `PAD_ENCRYPTION_KEY` where the system can't protect sign-ins or `PAD_TOKEN_PROTECTION` is `key`, `PAD_TOKEN_PROTECTION`, the Google client variables, or a variable that an extra calendar names. Also a data folder that can't be created, locked or used; the message names the folder. `run` exits with code 2 only for the data folder. It doesn't exit for a settings problem: it reports it and tries again. |

`sign-in work` reads the settings file when it exists, to get the `connection` values. If the file doesn't load, it prints the problems as a warning and carries on with environment values. `run` doesn't end for a failed run or for settings it can't use. It logs the error, writes it to `status.json` and tries again at the next poll.

## Connecting Outlook and Microsoft 365

The project ships no app registration. Register your own app with the steps below, or use one your IT team registered for everyone (see [For IT teams](#for-it-teams)). The app needs no client secret. The steps below make an app that accepts personal Microsoft accounts (Outlook.com) as well as work and school accounts.

1. In the Microsoft Entra admin center, go to App registrations and create a new registration. Under supported account types, choose "Any Entra ID Tenant + Personal Microsoft accounts" (older screens say "Accounts in any organizational directory and personal Microsoft accounts"). Then the same app works for your work calendar and for a personal Outlook.com calendar.
2. Under Authentication, add a platform "Mobile and desktop applications" with the redirect URI `http://localhost`.
3. If you will sign in with `--device-code`, turn on "Allow public client flows" on the same page. Browser sign-in works without it.
4. Under API permissions, add the delegated Microsoft Graph permission `Calendars.ReadWrite`. Add `Calendars.Read` as well if you will read a personal Outlook.com calendar.
5. Copy the application (client) ID. Put it in `connection.microsoftClientId` in the settings file or in `PAD_MS_CLIENT_ID`. Environment variables win.

If you change the account type after registering and Entra says "requestedAccessTokenVersion is invalid", open the app's Manifest, set `requestedAccessTokenVersion` (under `api`) to `2`, save, then change the account type.

Leave `PAD_MS_TENANT` unset to use the default `organizations`, which accepts any work or school account, or set it to your tenant ID. Outlook.com calendars added under `extraCalendars` always sign in through `consumers`, so they need no setting.

To use a personal Microsoft account (Outlook.com) as the main calendar instead of a work account, set `PAD_MS_TENANT` to `consumers` before you run `sign-in work`. Bookings with me and Microsoft Bookings need a work account, so with a personal account the padding only helps tools that read your Outlook.com busy times.

If sign-in says "Need admin approval", someone with the Global Administrator, Application Administrator or Cloud Application Administrator role approves the app once. In the Entra admin center they go to App registrations > All applications > your app > API permissions and choose `Grant admin consent for <your organization>`. Being an administrator of your own computer is not enough.

### Where to sign in

Run `sign-in` in a normal terminal window so the browser can open and you can see the progress. Sign in on the machine that runs the service, as the user that runs it. A sign-in kept by Windows, the macOS Keychain or a Linux keyring can't be copied to another machine or user.

On a server or in Docker, run the sign-in there with `--device-code`: `./calendar-padding sign-in work --device-code` (`.\calendar-padding sign-in work --device-code` in PowerShell), then follow the printed message. [Linux (systemd)](#linux-systemd) and [Docker](#docker) show the full command. Some tenants block device code sign-in.

Google calendars have no device code sign-in. To sign one in for a server or Docker, sign in on a desktop and copy the files. Copying works only when both machines use the key, so set `PAD_TOKEN_PROTECTION=key` and the same `PAD_ENCRYPTION_KEY` on the desktop where you sign in and on the machine where the service runs. Then copy `google-*.bin`, and `tokens-*.bin` if you signed in to Microsoft accounts the same way, into the service's data folder. The same steps work for a Microsoft account when your tenant blocks device code sign-in.

If a sign-in expires, the service logs which key to sign in again.

To switch `work` to a different account, run `sign-in work` again and sign in with the other account. The new account replaces the old one in the saved sign-in. Blocks already written to the old account's calendar stay there, so run `remove-all` before you switch if you want them gone.

### Saved sign-ins

The service keeps each sign-in in the system's protected storage:

- Windows: a file in the data folder, encrypted with Windows data protection for your Windows user.
- macOS: an item in your login Keychain.
- Linux desktop: an item in the system keyring, such as GNOME Keyring.

These need no key, and only your user on that machine can read them. Each data folder has its own saved sign-ins. Where none of them is available, as on a Linux server without a desktop session, in a system-wide systemd service or in Docker, the service encrypts the sign-ins with `PAD_ENCRYPTION_KEY` and stops with an error if the variable isn't set. With `PAD_TOKEN_PROTECTION=key`, the service always uses the key and moves nothing. The log says at each start which protection is in use. [Data and permissions](#data-and-permissions) lists the files and items.

If you set `PAD_ENCRYPTION_KEY` for an earlier version, keep it set for the first start of this version. That start moves each saved sign-in to the system's protected storage and logs `Moved the saved sign-in`. After that, on Windows, macOS and a Linux desktop, you can remove the variable. On Windows, run `[Environment]::SetEnvironmentVariable('PAD_ENCRYPTION_KEY', $null, 'User')`. If the key is missing or wrong at that start, the log says so, and the old file stays until you set the key and start again or run `sign-in` again. After a new sign-in, you can delete any old `tokens-*.bin` and `google-*.bin` files left in the data folder.

## Other calendars

Extra calendars are read only. Each busy event there becomes a plain "Busy" block in your work calendar, plus any padding the rules give it. The event's title, location and details are never copied.

Add them to `settings.yaml` under `extraCalendars`. Each needs a `key` and a `type`. The key may contain only letters, digits, `-` and `_`, and can't start with `-`. It must differ from the other keys, ignoring case, and can't be `work`. `sign-in` finds the key ignoring case. All fields are listed in the [Settings reference](#settings-reference).

Never add a feed or calendar that contains this work calendar's own events. That includes the work calendar's published ICS link and any personal calendar that a sync tool fills from it. The service would read its own blocks back as new events. It doesn't mirror an event that a work event already covers. It also ignores any extra-calendar event that looks like a copy of one of its own blocks, as the next paragraph defines.

If the service finds three or more events in one extra calendar that look like copies of its own blocks (the exact times of a "Fully booked" block from [Limit meetings per day](#limit-meetings-per-day), the exact times of a padding block with that block's subject, another block subject or no title, or the exact times and subject of a "Busy" block or a block from [Keep time free](#keep-time-free)), it stops and writes nothing. The log says `Calendar '<key>' seems to contain this work calendar's own blocks. Remove it from extraCalendars.` Remove that calendar from `settings.yaml` and start the service again.

For ICS feeds and CalDAV calendars, the service reads time zones given as IANA IDs (for example `Europe/Berlin`), Windows IDs (for example `W. Europe Standard Time`) and zones defined in the feed's `VTIMEZONE` section. It skips an event in a time zone it can't identify. When some events in an extra calendar can't be read, it skips them, logs a warning and keeps all of that calendar's existing blocks for that run. Unreadable events that ended more than about a day and a half ago don't count. An event whose text is broken, for example a line in its description that is missing its leading space, is skipped too. It counts only if it repeats or ended less than about a day and a half ago. It also leaves all existing "Fully booked" and `keepFree` blocks as they are for that run. The same happens when an extra calendar can't be read at all, or is skipped because it is not signed in: its blocks stay, "Fully booked" and `keepFree` blocks stay as they are, and everything else is still padded. To remove the blocks of a calendar you no longer use, remove it from `extraCalendars`. When an extra calendar is not read completely for 30 reads in a row, the warning becomes an error that names the calendar and says its blocks are not being removed. A feed link read again from the last read does not count as a new read. The error repeats at each poll until a read of that calendar is complete. When the work calendar is not read completely, the service skips that run and logs a warning. It creates, moves and deletes no blocks of any kind, because blocks it can't see might already be there.

Each read has limits. A feed download, a CalDAV answer or one page of a Google calendar answer over about 20 MB fails the read, and so do more than about 5,000 event occurrences from one calendar in one read. A feed link that returns a web page instead of a calendar fails the read, and the window says so. Feed links and CalDAV URLs may redirect up to 5 times, and only to `https://` addresses. A CalDAV redirect is followed only to a host in the same domain, such as from `caldav.icloud.com` to `p12-caldav.icloud.com`, and the user name and password are sent there again. When the work calendar can't be read, that run is skipped. When an extra calendar can't be read, its blocks are kept and the rest of the run goes ahead. The window and `status.json` show the error. A Google or Microsoft calendar that sends the same page again, or more than 1,000 pages, counts as not read completely. See [If it stops](#if-it-stops).

### Google Calendar

1. In Google Cloud Console, create a project and turn on the Google Calendar API.
2. Set up the OAuth consent screen with the user type "External". Add your own Google account as a test user.
3. Publish the app to production on the consent screen's Audience page. An app left in "Testing" gets refresh tokens that expire after 7 days, so you would have to sign in again every week. For personal use with your own account, you don't need Google's verification. Sign-in then shows an "unverified app" warning, which you can pass because the app is yours.
4. Create an OAuth client of type "Desktop app".
5. Put the client ID in `connection.googleClientId` in the settings file or in `PAD_GOOGLE_CLIENT_ID`. Environment variables win. Set the client secret in `PAD_GOOGLE_CLIENT_SECRET`.
6. Add to settings:

   ```yaml
   extraCalendars:
     - key: home
       type: google
       calendarId: primary
   ```

   `calendarId` defaults to `primary`. To read another calendar, open Google Calendar on the web, open the calendar's settings and copy the Calendar ID from the Integrate calendar section.
7. Run `./calendar-padding sign-in home` (`.\calendar-padding sign-in home` in PowerShell). Device code is not available for Google. Your browser opens Google's sign-in page, and the command also prints its address in case the browser doesn't open. Open it in a browser on the same computer. Finish the sign-in within 10 minutes. The service asks only for read-only access to events.

If Google stops accepting the sign-in (it expired or you revoked it), the log says `Run: sign-in home`. Run `./calendar-padding sign-in home` (`.\calendar-padding sign-in home` in PowerShell) again.

### CalDAV (iCloud and others)

Create an app-specific password for the account (for iCloud, at appleid.apple.com). Put the calendar URL, user name and password in environment variables and name them in settings:

```yaml
extraCalendars:
  - key: family
    type: caldav
    urlEnv: PAD_FAMILY_CALDAV_URL
    usernameEnv: PAD_FAMILY_CALDAV_USER
    passwordEnv: PAD_FAMILY_CALDAV_PASSWORD
    email: me@example.com
```

No sign-in command is needed. `usernameEnv` and `passwordEnv` are required. The user name can't contain `:`.

`email` is optional. Set it to your address in that calendar. An event where that address is an attendee who declined then counts as free.

The URL must start with `https://` and point at one calendar collection. The server root and the calendar home (the folder that holds all your calendars) don't work. For iCloud the URL looks like `https://pNN-caldav.icloud.com/<id>/calendars/<calendar-guid>/`. A URL on `caldav.icloud.com` that iCloud redirects to your `pNN-caldav.icloud.com` server also works.

To find it, open the calendar's properties in a CalDAV client that shows the URL, such as Thunderbird (the Location field). Or ask the server with `curl`. For iCloud, with your Apple ID and the app-specific password, run the three commands below. They are for macOS and Linux. On Windows, type `curl.exe` and put each command on one line.

1. Find your principal. The answer contains `/<id>/principal/`.

   ```
   curl -s -X PROPFIND -u "APPLE_ID:APP_PASSWORD" -H "Depth: 0" -H "Content-Type: application/xml" \
     --data "<propfind xmlns='DAV:'><prop><current-user-principal/></prop></propfind>" \
     https://caldav.icloud.com/
   ```

2. Find your calendar home. The answer contains `https://pNN-caldav.icloud.com:443/<id>/calendars/`.

   ```
   curl -s -X PROPFIND -u "APPLE_ID:APP_PASSWORD" -H "Depth: 0" -H "Content-Type: application/xml" \
     --data "<propfind xmlns='DAV:' xmlns:C='urn:ietf:params:xml:ns:caldav'><prop><C:calendar-home-set/></prop></propfind>" \
     https://caldav.icloud.com/<id>/principal/
   ```

3. List the calendars in it. Each `href` whose `resourcetype` includes `calendar` is one calendar, and `displayname` is its name. Put the full URL of the one you want in the variable.

   ```
   curl -s -X PROPFIND -u "APPLE_ID:APP_PASSWORD" -H "Depth: 1" -H "Content-Type: application/xml" \
     --data "<propfind xmlns='DAV:'><prop><displayname/><resourcetype/></prop></propfind>" \
     https://pNN-caldav.icloud.com/<id>/calendars/
   ```

If the log says a CalDAV calendar returned no items and the URL may not point at a calendar collection, check the URL again. The same message appears for a calendar with no events in the next `horizonDays`.

### ICS feed links

```yaml
extraCalendars:
  - key: holidays
    type: ics
    urlEnv: PAD_HOLIDAYS_ICS_URL
    email: me@example.com
```

Keep the link in the environment variable. Anyone with the link can read the calendar.

The link must start with `https://`. A `webcal://` link also works, because the service reads it over `https://`. An `http://` link, or a link of any other kind, is a settings error.

`email` is optional and works the same as for CalDAV: an event where that address is an attendee who declined counts as free.

The service reads a feed link at most every 15 minutes, whatever `pollMinutes` is, and uses the last read in between. After a read fails, the service reports the same failure at each poll and tries the link again after 1 minute, then after 2, 4 and 8 minutes, and then every 15 minutes while it keeps failing. A good read starts that over.

### Outlook.com

```yaml
extraCalendars:
  - key: personal
    type: outlook
```

Run `./calendar-padding sign-in personal` (`.\calendar-padding sign-in personal` in PowerShell) and sign in with the personal Microsoft account. Without `calendarId`, the service reads the account's default calendar. To read another calendar, set `calendarId` to its ID. To find the ID, open [Graph Explorer](https://developer.microsoft.com/graph/graph-explorer), sign in with the personal account, run `GET https://graph.microsoft.com/v1.0/me/calendars` and copy the `id` of that calendar. The same Entra app is used, so it must allow personal Microsoft accounts.

## Rules

Rules are checked in order and the first match wins. A rule matches one of:

- `titleContains`
- `categoryEquals`
- `locationContains`
- `meetings: true`

Matching ignores case. Each rule sets `before` and `after` minutes (0 to 720) and optional labels (`labelBefore`, `labelAfter`) that become the block subject. A rule without `before` or `after` takes that value from `defaultPadding`, and a rule without labels uses `defaultPadding.label`. `defaultPadding` applies to events that match no rule and can be 0.

`meetings: true` matches real meetings with other people:

- an event someone else organized and invited you to, or
- an event you organized with at least one invitee who is a person. Rooms and equipment don't count.

An event you put on your own calendar with no invitees is not a meeting, and all-day events never count as meetings. Rules above a `meetings` rule still win, so put more specific rules (for example `titleContains: Demo`) above it. The service reads the invitee list only to decide this. Invitee names and addresses are never stored, logged or copied into blocks.

```yaml
rules:
  - titleContains: Demo
    before: 15
    after: 30
  - meetings: true
    before: 10
    after: 10
    labelBefore: Prep
    labelAfter: Wrap-up
```

Per-event overrides use Outlook categories on the event:

- `No padding` skips the event.
- `Pad 15/30` pads 15 minutes before and 30 after, instead of the rules.

The names come from `noPaddingCategory` and `padCategoryPrefix` in settings.

By default only events shown as Busy or Out of office are padded (`padShowAs` filters by that status only). All-day events get no default padding, but a matching rule or a Pad category still pads them.

The service owns its blocks. If you edit or delete one, the next run puts it back. To change padding, change the rule or give the event one of the two categories above. The service changes or deletes only blocks it created. If you copy a block or invite people to one, that event becomes yours: the service no longer changes or deletes it and makes a new block where one is needed.

## Limit meetings per day

Bookings with me and Microsoft Bookings have no setting for the most meetings you take in a day. The service can close a day for you once it has enough. Add this to `settings.yaml`:

```yaml
dailyLimit:
  max: 4
  dayStart: "08:00"
  dayEnd: "18:00"
  label: Fully booked
```

`max` is 1 to 50. `dayStart` and `dayEnd` are times in your `timeZone`, written as HH:mm (default 08:00 and 18:00). `label` is the block subject (default "Fully booked"). Leave the whole section out to turn the limit off.

What counts toward `max` on a day:

- meetings in your work calendar, as `meetings: true` describes them in [Rules](#rules),
- shown with a status in `padShowAs` (Busy or Out of office by default),
- not all-day,
- starting on that day in your `timeZone`.

Meetings before `dayStart` or after `dayEnd` still count toward that day. Events in extra calendars and the service's own blocks never count.

When a day reaches `max`, the service fills every free stretch between `dayStart` and `dayEnd` that day with blocks named after `label`. Free means not taken by a busy event in your work calendar or by a padding or "Busy" block the service writes. The blocks look like the other blocks: Busy, Private and in the `blockCategory` category. Bookings with me and Microsoft Bookings then stop offering times between `dayStart` and `dayEnd` that day. Times outside those hours stay open, so set `dayStart` and `dayEnd` to cover all the hours your booking pages offer.

When a meeting is cancelled and the day drops below `max`, the next run removes the blocks and the day opens again. When meetings move, the blocks move with them. `remove-all` deletes them with the other blocks.

To count only some events, add `countWhen` with one of `titleContains`, `categoryEquals`, `locationContains` or `meetings: true` (the default). They match the same way as in rules. For example, at most two demos a day:

```yaml
dailyLimit:
  max: 2
  countWhen:
    titleContains: Demo
```

## Keep time free

Outlook has one block of working hours per day, and booking pages offer every free minute in it. A recurring Busy event for lunch blocks the same hour every day, even on days you would move lunch to fit a meeting. With `keepFree`, the service keeps a number of minutes free somewhere inside a window. Add this to `settings.yaml`:

```yaml
keepFree:
  - label: Lunch
    days: [Mon, Tue, Wed, Thu, Fri]
    from: "11:30"
    to: "14:00"
    minutes: 60
    prefer: "12:00"
```

On each listed day, the service places one Busy block of `minutes` inside the window, with `label` as its subject. Booking pages can still offer the rest of the window, and the block keeps `minutes` of it free.

How the block is placed:

- It goes only where the time is free. Taken time is: events from every calendar shown as Busy or Out of office or with a status listed in `padShowAs`, including all-day events; padding blocks; and blocks from `keepFree` rules higher in the list on that day. "Fully booked" blocks from [Limit meetings per day](#limit-meetings-per-day) don't count.
- A block stays where it is while it is still `minutes` long, fits inside the window and nothing taken overlaps it, even when a time closer to `prefer` opens up. If you drag the block to another free time inside the window, it stays there. If you change its length, the next run moves it and sets its length back to `minutes`.
- When something taken overlaps the block, the next run moves it to the free time closest to `prefer`. When two times are equally close, it takes the earlier one.
- When no free stretch in the window is long enough, that day gets no block. The log names the date and the label once. In `run` it logs that day again only after the day had room and then lost it.
- A window that has already ended is skipped. A window that is in progress today is still planned, and a block that has to move there goes only into time still ahead.

Leave out `minutes` and the service fills every free stretch in the window, the way `dailyLimit` fills a full day. Set the window to your whole working day for a no-meeting day:

```yaml
keepFree:
  - label: No meetings
    days: [Wed]
    from: "08:00"
    to: "18:00"
```

Meetings already in your calendar that day stay where they are. The blocks fill the time around them.

What you can set:

- `from`, `to` and `prefer` are times in your `timeZone`, written as HH:mm. `to` must be after `from`.
- `days` takes `Mon`, `Tue`, `Wed`, `Thu`, `Fri`, `Sat` and `Sun`, in any case, each at most once. It defaults to Monday to Friday.
- `minutes` is from 5 to the length of the window.
- `prefer` needs `minutes`. It defaults to `from` and must leave room for `minutes` before `to`.
- You can list up to 10 rules. Each block belongs to its rule's place in the list, so changing the order of rules moves the blocks once.

The blocks look like the other blocks: Busy, Private and in the `blockCategory` category. They never get padding and never count toward `dailyLimit`, even when a rule's `titleContains` matches the label. On a day that reaches `dailyLimit`, the "Fully booked" blocks fill the time around them. When an extra calendar is not read completely, can't be read or is not signed in, the service leaves the existing `keepFree` blocks as they are for that run, because where they go depends on every calendar. It still adds a block on a listed day that has none. When the work calendar is not read completely, it skips the whole run. `remove-all` deletes them with the other blocks.

## Microsoft Bookings settings

Buffers in Bookings are written into your copy of the meeting, which makes it look longer. Use the service's rules instead.

- On your own Bookings with me meeting types, set "Buffer before" and "Buffer after" to 0. Add rules here for the padding you want.
- A shared Bookings page for your team has buffers that apply to everyone on it. Leave those buffers as they are, unless everyone invited runs their own copy. Add a rule with `before: 0` and `after: 0`, matched on the title of those meetings, and put it above your other rules so the service doesn't pad on top of the Bookings buffer. Padding around your personal events still blocks those pages, because they read your calendar.
- In Microsoft Bookings, the staff setting "Events on Office calendar affect availability" must be on.
- Meetings booked earlier with a buffer keep their longer length in your calendar, and the service pads around them as they are. To fix them, shorten them by hand once.

## Settings reference

This table lists every key in `settings.yaml`. Only `timeZone` is required. Text values can't be empty.

| Key | Type | Default | Meaning |
|---|---|---|---|
| `timeZone` | text | required | Your Outlook time zone as an IANA ID, for example `America/Chicago`. Day boundaries, `dailyLimit` hours, `keepFree` windows, all-day events and `dry-run` times use it. |
| `horizonDays` | 1 to 365 | 60 | How many days ahead the service writes blocks. |
| `pollMinutes` | 1 to 60 | 1 | Minutes between runs in `run` mode. Calendar links (`Ics`) are read at most every 15 minutes. |
| `padShowAs` | list | `[Busy, OutOfOffice]` | Statuses whose events get padding and count toward `dailyLimit`. Values: `Free`, `Tentative`, `Busy`, `OutOfOffice`, `WorkingElsewhere`, `Unknown`. The list can't be empty. Extra-calendar events with these statuses become Busy blocks, and so do all Busy and Out of office events there. |
| `defaultPadding.before` | minutes, 0 to 720 | 0 | Padding before events that match no rule, and for rules without `before`. |
| `defaultPadding.after` | minutes, 0 to 720 | 0 | Padding after events that match no rule, and for rules without `after`. |
| `defaultPadding.label` | text | `Padding` | Subject of default padding blocks. Also the subject of blocks from rules without labels and from Pad categories. |
| `blockCategory` | text | `Padding` | Outlook category on every block. An event in this category that has a block subject, has no hidden tag and is not a meeting counts as a block that lost its tag. It is never padded. Three or more of them stop the run. See [If it stops](#if-it-stops). |
| `noPaddingCategory` | text | `No padding` | Category that skips an event. |
| `padCategoryPrefix` | text | `Pad` | Start of the category that sets padding for one event, for example `Pad 15/30` (minutes before/after, each 0 to 720). |
| `mirrorSubject` | text | `Busy` | Subject of the blocks copied from extra calendars. |
| `rules` | list | none | Padding rules, checked in order. The first match wins. |
| `dailyLimit` | section | off | Closes a day once it has enough meetings. See [Limit meetings per day](#limit-meetings-per-day). |
| `keepFree` | list | none | Windows where time stays free, up to 10. See [Keep time free](#keep-time-free). |
| `extraCalendars` | list | none | Other calendars to read. See [Other calendars](#other-calendars). |
| `connection` | section | none | App IDs for sign-in: `microsoftClientId`, `microsoftTenant` and `googleClientId`. They are public identifiers. An environment variable (`PAD_MS_CLIENT_ID`, `PAD_MS_TENANT`, `PAD_GOOGLE_CLIENT_ID`) wins when it is set. The Google client secret and the encryption key never go in this file. |

Fields of each rule:

| Field | Default | Meaning |
|---|---|---|
| `titleContains`, `categoryEquals`, `locationContains`, `meetings: true` | none | What the rule matches. Use exactly one. Matching ignores case. |
| `before`, `after` | `defaultPadding.before`, `defaultPadding.after` | Minutes of padding, 0 to 720. |
| `labelBefore`, `labelAfter` | `defaultPadding.label` | Subjects of the blocks before and after. |

Fields of `dailyLimit`:

| Field | Default | Meaning |
|---|---|---|
| `max` | required | Meetings that close a day, 1 to 50. |
| `dayStart` | `"08:00"` | Start of the hours to close, HH:mm in your `timeZone`. |
| `dayEnd` | `"18:00"` | End of the hours to close, HH:mm. Must be after `dayStart`. |
| `label` | `Fully booked` | Subject of the blocks that close the day. |
| `countWhen` | `meetings: true` | What counts toward `max`: one of `titleContains`, `categoryEquals`, `locationContains` or `meetings: true`. |

Fields of each entry in `keepFree`:

| Field | Default | Meaning |
|---|---|---|
| `label` | required | Subject of the blocks. |
| `days` | `[Mon, Tue, Wed, Thu, Fri]` | Days the rule applies: `Mon`, `Tue`, `Wed`, `Thu`, `Fri`, `Sat`, `Sun`. Each day at most once. |
| `from` | required | Start of the window, HH:mm in your `timeZone`. |
| `to` | required | End of the window, HH:mm. Must be after `from`. |
| `minutes` | whole window | Minutes to keep free, from 5 to the length of the window. Left out, every free stretch in the window gets a block. |
| `prefer` | `from` | Preferred start of the block, HH:mm. Needs `minutes`. Must be between `from` and `to` minus `minutes`. |

Fields of each entry in `extraCalendars`:

| Field | Types | Meaning |
|---|---|---|
| `key` | all | Required. A name for the calendar, used by `sign-in`. Letters, digits, `-` and `_` only, not starting with `-`. Unique ignoring case. `work` is reserved. |
| `type` | all | Required. `outlook`, `google`, `caldav` or `ics`. |
| `calendarId` | outlook, google | Optional. Google: default `primary`. Outlook.com: default is the default calendar of the account. |
| `urlEnv` | caldav, ics | Required. Name of the environment variable that holds the URL. |
| `usernameEnv`, `passwordEnv` | caldav | Required. Names of the environment variables that hold the user name and password. |
| `email` | caldav, ics | Optional. Your address in that calendar. Events where this attendee declined count as free. |

## Data and permissions

The service asks for these permissions. All of them act on behalf of the person who signed in.

| Calendar | Permission |
|---|---|
| Work calendar (`work`) | Microsoft Graph `Calendars.ReadWrite` (delegated) |
| Outlook.com extra calendars | Microsoft Graph `Calendars.Read` (delegated) |
| Google Calendar | `https://www.googleapis.com/auth/calendar.events.readonly` |
| CalDAV | The user name and app-specific password you set |
| ICS feed | None. Anyone with the link can read the feed. |

MSAL, the Microsoft sign-in library, also requests `openid`, `profile` and `offline_access`. They identify the account and let the sign-in be renewed without a browser.

What it reads:

- From Outlook, through Microsoft Graph: each event's `id`, `subject`, `start`, `end`, `isAllDay`, `showAs`, `categories`, `location`, `isCancelled`, `isOrganizer` and `attendees`, plus the two hidden properties of its own blocks.
- From Google: each event's `id`, `summary`, `location`, `start`, `end`, `transparency` and `status`, whether you organized it, and for each attendee whether it is you, the response and whether it is a room or resource.
- From CalDAV and ICS: the calendar data the server sends.

Titles, categories and locations are used only to match rules. Attendees are used only to decide what counts as a meeting and whether you declined.

Hosts it connects to:

- `login.microsoftonline.com` for Microsoft sign-in
- `graph.microsoft.com` for Outlook calendars
- `accounts.google.com`, `oauth2.googleapis.com` and `www.googleapis.com`, only if you use Google Calendar
- the CalDAV and ICS hosts you set in environment variables, and the `https://` addresses they redirect to (for CalDAV, only hosts in the same domain)

Sign-in also opens Microsoft or Google sign-in pages in your browser.

What it stores: the saved sign-ins, one for each Microsoft account (`tokens-<key>`) and one for each Google calendar (`google-` and a hash of the calendar key).

- Windows: `tokens-<key>.protected` and `google-*.protected` files in the data folder, encrypted with Windows data protection (DPAPI) for the current Windows user. Only that user on that machine can read them. Each file is written to a temporary file, flushed to disk and then moved into place.
- macOS: items in the login Keychain with the service name `calendar-padding`. The account is the file name followed by `-` and 12 characters made from the data folder's full path, so each data folder has its own items. The data folder holds an empty `.protected` file for each.
- Linux desktop: items in the system keyring (Secret Service) labeled `calendar-padding sign-in`, with the attributes `application` set to `calendar-padding` and `item` set to the file name followed by `-` and 12 characters made from the data folder's full path. The data folder holds an empty `.protected` file for each.
- On macOS and Linux, a sign-in that an earlier version saved under the file name alone is copied to the new name the first time it is read. The old item stays. An empty `.moved` file next to each `.protected` file tells the service not to read the old item again.
- Where none of these is available, as on a Linux server without a desktop session, in a system-wide systemd service or in Docker, or with `PAD_TOKEN_PROTECTION=key`: `tokens-<key>.bin` and `google-*.bin` files in the data folder, encrypted with AES-256-GCM using `PAD_ENCRYPTION_KEY`. Each file is written to a temporary file, flushed to disk and then moved into place.

At each start, the service checks the system's protection. On Windows, it protects and reads back a test value in memory and writes nothing. On macOS and Linux, it saves, reads and removes a test item with a new random name each time (`protection-check-<random>` in the Keychain or keyring, with a short-lived marker file of the same name in the data folder). On macOS and Linux, the service creates the data folder with mode 0700, and the key-encrypted files with mode 0600. A data folder that already exists keeps its mode. On Windows, the files get the permissions of the folder they are in. The service keeps no event titles, locations or attendees on disk, and no cache of your calendars.

Besides the sign-ins, the data folder holds these files:

- `status.json`: written after each `run` or `once` check. It holds the time of the check, whether it worked (a check where any calendar could not be read counts as failed), how many blocks were created, updated and deleted, an error message when it failed, the poll interval, the process ID, the keys of calendars that are not signed in yet, and for each calendar that could not be read, its key, the error and whether its saved sign-in was missing, expired or made for a different app or tenant. When `run` can't use the saved settings, it also holds the settings problems, such as a variable that isn't set, and the time it last tried them. The settings window reads it to show whether the service is running.
- `calendar-padding.log`: the log of `run` and `once`, with the same messages they print to standard error. When it reaches 1 MB it is renamed to `calendar-padding.log.1`, which replaces the previous one. On macOS and Linux both files are created with mode 0600.
- `run.lock` and `run.pid`: the lock that allows one copy of the service for each data folder, and the process ID of the copy that holds it.
- `google-client-secret`: the Google client secret you enter in the settings window, saved like a sign-in (in the Keychain, the keyring, a Windows data protection file or an encrypted file, as described above).

Next to the settings file, the window also writes `settings.yaml.bak` (the settings file's name with `.bak` added), a copy of the file as it was before the window first saved over it. Run in the background adds the entry described in [The settings window](#the-settings-window), and Uninstall below removes it. On macOS and Linux the entry holds the values of the variables the service needs, which can include a CalDAV password or `PAD_ENCRYPTION_KEY`. The LaunchAgent and `~/.config/systemd/user/calendar-padding.env` can be read only by your user.

What it writes to Outlook: only its own blocks in the work calendar. Each block has a subject from your settings, a start and an end, and is Busy, Private, without a reminder and in the `blockCategory` category. Each block also carries two hidden properties: a tag and the block's own event ID. The tag holds a version, whether the block is before, after, a copy, a "Fully booked" block or a `keepFree` block, the key of the calendar the event came from, and a one-way hash (SHA-256, first 32 hex characters) of that event's ID. The service changes or deletes only events that carry its tag and their own event ID, that you organized and that have no invitees who are people. A block made by an earlier version has no ID yet. The service adds it the first time `run` or `once` sees the block, if the block still has a subject the service writes and the `blockCategory` category. Extra calendars are only read.

Logs: the service writes its log to standard error and, for `run` and `once`, to `calendar-padding.log` in the data folder. The log holds counts, calendar keys, block subjects and times, the paths of its own files, and error types or codes. It never includes event titles, locations, attendees or tokens. `dry-run` prints block subjects and times to standard output. `sign-in` prints the account name it signed in with.

## For IT teams

An IT team can register one app for everyone in the company tenant. Each person then sets `PAD_MS_CLIENT_ID` to that app's ID and skips the registration steps in [Connecting Outlook](#connecting-outlook-and-microsoft-365).

1. In the Microsoft Entra admin center, go to App registrations and create a new registration. A single tenant app ("Accounts in this organizational directory only") is enough for work calendars. With a single tenant app, each person sets `PAD_MS_TENANT` to the tenant ID, because the default `organizations` sign-in fails with error AADSTS50194. Outlook.com extra calendars sign in through `consumers` and need an app that accepts personal Microsoft accounts.
2. Under Authentication, add the platform "Mobile and desktop applications" with the redirect URI `http://localhost`. The app is a public client and needs no client secret.
3. Turn on "Allow public client flows" only if people will sign in with `--device-code`.
4. Under API permissions, add the delegated Microsoft Graph permission `Calendars.ReadWrite` and nothing else.
5. Grant admin consent so people aren't asked for approval: API permissions > `Grant admin consent for <organization>`. When the app is registered in another tenant, an administrator of the company tenant opens `https://login.microsoftonline.com/<tenant-id>/adminconsent?client_id=<client-id>` instead.
6. Give people the application (client) ID and the tenant ID.

Each person signs in with their own account, and where a key is needed, creates their own `PAD_ENCRYPTION_KEY`. Each copy of the program writes only to the calendar of the account signed in as `work`.

IT can build the program from source with the `dotnet publish` command in [Setup](#setup), which uses the release build options apart from the version number, or check a release download as described below.

### Checking a download

Releases after v0.2.0 include `SHA256SUMS.txt` and GitHub build provenance attestations. The download files are named `calendar-padding-<tag>-<rid>.zip` for Windows and `calendar-padding-<tag>-<rid>.tar.gz` for macOS and Linux. `<tag>` is the release tag and `<rid>` is `win-x64`, `osx-arm64` or `linux-x64`. The smaller downloads that need the .NET 10 runtime or a later one add `-needs-dotnet10` before the extension.

To check the attestation with the [GitHub CLI](https://cli.github.com/):

```
gh attestation verify calendar-padding-<tag>-win-x64.zip --repo juliaaz1/calendar-padding
```

Or compute the file's SHA-256 and compare it with the file's line in `SHA256SUMS.txt`. Upper or lower case doesn't matter.

- PowerShell: `Get-FileHash .\calendar-padding-<tag>-win-x64.zip -Algorithm SHA256`
- macOS: `shasum -a 256 calendar-padding-<tag>-osx-arm64.tar.gz`
- Linux: `sha256sum calendar-padding-<tag>-linux-x64.tar.gz`

## Running it

It needs any always-on machine: a home server, a small cloud container or your own PC.

On your own computer, turn on Run in the background in the [settings window](#the-settings-window). It does what the Task Scheduler, launchd and systemd steps below do, for your user, with the app IDs from your settings file. On macOS and Linux it also passes the variables set for the window. On Windows the variables must be saved for your user. The rest of this section is for servers, services that run before anyone signs in, and Docker. Use one of the two ways for a data folder, because only one copy of the service runs for each data folder.

### Single executable

Run the program with `run` from its folder, with the environment variables set. To start it at boot, use your system's service tool. The examples below set the working folder to the program's folder, so the default `./settings.yaml` and `./data` are found there. You can also set `PAD_SETTINGS` and `PAD_DATA_DIR` to absolute paths. Without either, a service tool may start the program in another folder, for example `C:\Windows\System32` under Task Scheduler.

Where you use `PAD_ENCRYPTION_KEY`, it is a secret. Anyone who can read it and the data folder can use the saved sign-ins. Make each file that holds it readable only by its owner.

#### Windows Task Scheduler

1. Set the environment variables as user variables for the account that will run the task (see step 2 of [Setup](#setup)). Run `sign-in work` once as that account.
2. Open Task Scheduler and choose Create Task.
3. On the General tab, choose "Run whether user is logged on or not". Leave "Do not store password" cleared. Windows data protection can read the saved sign-ins only when the task logs on with the account's password.
4. On the Triggers tab, add a trigger: "At startup" or "At log on".
5. On the Actions tab, add the action "Start a program". Program/script: the full path to `calendar-padding.exe`. Add arguments: `run`. Start in: the program's folder, for example `C:\calendar-padding`, without quotes.
6. On the Settings tab, clear "Stop the task if it runs longer than".
7. Choose OK and enter the account's password.

Task Scheduler shows no console output. Read the log in `calendar-padding.log` in the data folder.

#### Linux (systemd)

Put the variables in `/etc/calendar-padding.env`, one per line, and make the file readable only by root with `sudo chmod 600 /etc/calendar-padding.env`. systemd reads the file before it starts the program.

```
PAD_TOKEN_PROTECTION=key
PAD_ENCRYPTION_KEY=<key>
PAD_MS_CLIENT_ID=<id>
```

Create `/etc/systemd/system/calendar-padding.service`. Change the paths and the user name to yours. The user must be able to read and write the data folder.

```
[Unit]
Description=calendar-padding
Wants=network-online.target
After=network-online.target

[Service]
User=<user>
WorkingDirectory=/opt/calendar-padding
EnvironmentFile=/etc/calendar-padding.env
ExecStart=/opt/calendar-padding/calendar-padding run
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

A system-wide systemd service has no keyring, so it uses `PAD_ENCRYPTION_KEY`. `PAD_TOKEN_PROTECTION=key` makes every command started with this file use the key too, even on a desktop that has a keyring. Sign in with the service's user and variables, so the sign-in is saved with the key in the service's data folder:

```
sudo systemd-run --pty --uid=<user> -p WorkingDirectory=/opt/calendar-padding -p EnvironmentFile=/etc/calendar-padding.env /opt/calendar-padding/calendar-padding sign-in work --device-code
```

For a Google calendar, or a tenant that blocks device code sign-in, sign in on a desktop and copy the files as described in [Where to sign in](#where-to-sign-in).

Start it and read its log:

```
sudo systemctl daemon-reload
sudo systemctl enable --now calendar-padding
journalctl -u calendar-padding
```

#### macOS (launchd)

Create `~/Library/LaunchAgents/local.calendar-padding.plist`. Change the paths to yours. launchd starts the program when you log in.

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>local.calendar-padding</string>
  <key>ProgramArguments</key>
  <array>
    <string>/Users/you/calendar-padding/calendar-padding</string>
    <string>run</string>
  </array>
  <key>WorkingDirectory</key>
  <string>/Users/you/calendar-padding</string>
  <key>EnvironmentVariables</key>
  <dict>
    <key>PAD_MS_CLIENT_ID</key>
    <string>your-client-id</string>
  </dict>
  <key>RunAtLoad</key>
  <true/>
  <key>StandardErrorPath</key>
  <string>/Users/you/calendar-padding/calendar-padding.log</string>
</dict>
</plist>
```

Make the file readable only by you and load it:

```
chmod 600 ~/Library/LaunchAgents/local.calendar-padding.plist
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/local.calendar-padding.plist
```

The log is written to the `StandardErrorPath` file. The service reads its sign-ins from your login Keychain. After you replace the program with a new version, macOS may ask once whether calendar-padding can use its Keychain items. Choose Always Allow.

### Docker

```
docker build -t calendar-padding .
docker run -d --name calendar-padding --restart unless-stopped \
  -v /path/to/data:/data \
  -e PAD_ENCRYPTION_KEY=... \
  -e PAD_MS_CLIENT_ID=... \
  calendar-padding
```

In PowerShell, end lines with a backtick instead of `\`.

A container has no keyring, so it needs `PAD_ENCRYPTION_KEY`. The `/data` volume holds `settings.yaml` and the encrypted sign-in files. Pass any other variables with `-e`. Sign in inside the container with a device code:

```
docker run --rm -it -v /path/to/data:/data -e PAD_ENCRYPTION_KEY=... -e PAD_MS_CLIENT_ID=... calendar-padding sign-in work --device-code
```

Google calendars have no device code sign-in. Sign them in on a desktop with `PAD_TOKEN_PROTECTION=key` and the container's `PAD_ENCRYPTION_KEY`, then copy the `google-*.bin` files into `/path/to/data`, as described in [Where to sign in](#where-to-sign-in). Adding `-e PAD_TOKEN_PROTECTION=key` to the container is optional, because a container has no keyring and always uses the key.

On Linux, the data folder you mount must be writable by the container user (`$APP_UID`, usually 1654), for example `chown 1654 /path/to/data`.

Run another command by adding it at the end, for example `docker run --rm -v /path/to/data:/data -e ... calendar-padding dry-run`.

### If it stops

Nothing breaks. Blocks already in your calendar stay, and new padding appears the next time it runs.

While the work calendar can't be read, nothing changes in it. The same goes for a run where the work calendar is not read completely. While an extra calendar can't be read or is not signed in, its blocks stay, "Fully booked" and `keepFree` blocks stay as they are, and everything else is still padded. The log names the calendar that failed. If the log says a sign-in expired, run `sign-in <key>` for that calendar.

The window's status line says what went wrong and what to do, for example that the calendar refused the user name, password or link, or that the link no longer works. A message that ends with "It will try again at the next check" clears on its own.

In `run` mode, the service checks that it can see the blocks it created on the previous run. This protects you from duplicate blocks when the service can't read its own mark back.

- If a block it created on the previous run is missing (for example, you deleted it), it puts the block back once and logs a warning with the number of blocks.
- If a block it put back that way is missing again on the next run, it stops putting that one block back until the program restarts, logs `Block <subject> at <time> was removed twice after it was created, so it is not created again until the service restarts` once, and keeps writing the other blocks.
- If it suddenly sees none of its blocks after seeing three or more and would create three or more, it writes nothing and logs `Blocks created on the last run were not found again; stopping to avoid duplicates. If you deleted them yourself, restart calendar padding (Stop, then Start in the settings window).`

After that error, the `run` process keeps logging it at each poll and writes nothing until the missing blocks are found again or you restart the program. Saving settings or signing in a calendar does not reset this. Before you restart, run `dry-run`. Restart only if the blocks it would create are not already in your calendar. If they are already there, the service can't see its own blocks, and a restart would add a copy of each one.

To get rid of a single block, give its event the `No padding` category. If you delete a block twice, the service stops putting that one block back until it restarts.

If you delete a block while a run is updating or deleting it, the run treats the block as gone and carries on.

If Microsoft Graph rejects a change to one block, the service skips that block, logs `Microsoft Graph rejected the <action> of a <kind> block at <time>` once, and carries on with the others. It tries that block again at each check.

If three or more events in your work calendar look like blocks without the service's hidden tag, the service writes nothing and logs `Blocks were found on the work calendar without their tag; stopping to avoid duplicates.` Such an event is not a meeting, has the `blockCategory` category (`Padding` by default) and has a subject the service writes, with the same capitals: `defaultPadding.label`, a rule's `labelBefore` or `labelAfter`, `mirrorSubject`, the `dailyLimit` `label` or a `keepFree` `label`. Such events are never padded. Delete copies of blocks that lost their tag, or change the subject or category of your own events. The check runs at each poll, so `run` continues once fewer than three are left.

### Updating to a new version

1. Download the new version and unpack it into a new folder.
2. Keep your settings and sign-ins. Copy `settings.yaml` and the `data` folder from the old program's folder into the new one, or set `PAD_SETTINGS` and `PAD_DATA_DIR` to their full paths (on Windows, save them for your user). On macOS and Linux, saved sign-ins belong to the data folder's full path, so after copying the data folder you may need to sign in again and enter the Google client secret again. Pointing `PAD_DATA_DIR` at the old folder avoids that.
3. Open the new version's settings window and turn on Run in the background under General. The entry then starts the new version. On Windows, turning it on also stops the old version's service. On macOS and Linux, the system restarts the service from the new version.
4. Once the new version runs, delete the old folder, unless `PAD_SETTINGS` or `PAD_DATA_DIR` points into it.

### Uninstall

1. Stop the service. If you turned on Run in the background, open the settings window and turn it off, which also stops the service. Otherwise end and delete the scheduled task, run `sudo systemctl disable --now calendar-padding`, run `launchctl bootout gui/$(id -u)/local.calendar-padding`, or stop the container.
2. Delete the blocks. In the settings window, use Remove all blocks under General. Or in the program's folder, with the same environment variables the service used, run:

   ```
   .\calendar-padding remove-all --dry-run     # PowerShell
   .\calendar-padding remove-all               # PowerShell
   ./calendar-padding remove-all --dry-run     # macOS and Linux
   ./calendar-padding remove-all               # macOS and Linux
   ```

   The first command only lists the blocks. The second deletes them and nothing else. `remove-all` looks from 400 days ago to 730 days ahead. Blocks outside that range stay. It needs the settings file, a working `work` sign-in, `PAD_MS_CLIENT_ID`, `PAD_ENCRYPTION_KEY` where the service uses it, and every environment variable that an extra calendar names. With Docker, run `docker run --rm -v /path/to/data:/data -e ... calendar-padding remove-all`.
3. Delete the data folder (`data` in the program's folder, or the folder in `PAD_DATA_DIR`), then the program's folder, which also holds your settings file and `settings.yaml.bak`. On macOS, also open Keychain Access and delete the items named `calendar-padding`. On a Linux desktop, also run `secret-tool clear application calendar-padding`.
4. Remove the service definition: the scheduled task, `/etc/systemd/system/calendar-padding.service` and `/etc/calendar-padding.env`, or `~/Library/LaunchAgents/local.calendar-padding.plist`. On Windows, remove each user variable with `[Environment]::SetEnvironmentVariable('PAD_MS_CLIENT_ID', $null, 'User')`, using each variable's name.
5. Remove the app's access to your accounts:
   - Personal Microsoft account: [account.live.com/consent/Manage](https://account.live.com/consent/Manage)
   - Google: [myaccount.google.com/permissions](https://myaccount.google.com/permissions)
   - Work or school account: an administrator removes the app's permissions in the Microsoft Entra admin center under Enterprise apps > the app > Permissions.
