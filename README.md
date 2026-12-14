<p align="center">
  <img src="assets/banner.svg" alt="calendar-padding: busy blocks around your events, so booking pages leave you time to get there" width="100%">
</p>

<p align="center">
  <a href="https://github.com/juliaaz1/calendar-padding/releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/juliaaz1/calendar-padding?include_prereleases&style=for-the-badge&color=2563C9&label=download"></a>
  <img alt="Windows, macOS and Linux" src="https://img.shields.io/badge/runs%20on-Windows%20%7C%20macOS%20%7C%20Linux-1D4FA3?style=for-the-badge">
  <a href="LICENSE"><img alt="MIT licence" src="https://img.shields.io/badge/licence-MIT-3A96DD?style=for-the-badge"></a>
</p>

<h3 align="center">Your booking link offers every free minute. This keeps the minutes around your meetings for you.</h3>

<p align="center">
  calendar-padding adds travel, prep and wrap-up time to your Outlook calendar<br>
  and shows your personal Google, iCloud and Outlook.com events there as busy.<br>
  Set it up once in a small window. It keeps your calendar padded in the background.
</p>

<p align="center">
  <a href="https://github.com/juliaaz1/calendar-padding/releases"><b>Download</b></a>
  &nbsp;&nbsp;|&nbsp;&nbsp;
  <a href="docs/SETUP.md"><b>Setup guide</b></a>
  &nbsp;&nbsp;|&nbsp;&nbsp;
  <a href="#common-questions"><b>Common questions</b></a>
</p>

<br>

<p align="center">
  <img src="assets/settings-rules.png" alt="The settings window showing five padding rules: Gym with 30 minutes of travel on each side, Team demo with none, Demo with 15 minutes of prep and 30 of wrap-up, any meeting with other people with 10 minutes each side, and the Travel category with 45 minutes each side." width="92%">
</p>

## The gym problem

You share a booking link: Bookings with me, a Microsoft Bookings page, Calendly, or anything else that reads your calendar. You block noon to one for the gym. Someone books a demo at 11:30, because the booking page has no idea you need half an hour to get there.

Outlook can't pad an event. Making the meeting longer shows invitees the wrong length. The Microsoft Bookings buffer gets written into your copy of the meeting, so it looks longer in your own calendar ([1](https://learn.microsoft.com/en-us/answers/questions/1403093/bookings-buffer-included-in-outlook-appointment), [2](https://techcommunity.microsoft.com/discussions/microsoftbookings/bookings-buffer-included-in-outlook-appointment/3963895/replies/4338035)). Other schedulers only pad the meetings they booked themselves ([3](https://community.calendly.com/how-do-i-40/buffers-325)).

calendar-padding writes the padding into your calendar as its own short **Busy** blocks. Every booking page and everyone checking your availability sees them. Your meetings keep their real length.

<p align="center">
  <img src="assets/before-after.svg" alt="Without padding, a demo gets booked at 11:30 and a call at 1:00, right against the gym. With calendar-padding, travel, prep and wrap-up blocks keep that time busy." width="100%">
</p>

## What it does

| | |
|---|---|
| **Pads the events you choose** | Match by title, Outlook category, or any meeting with other people. Pick the minutes before and after and what each block is called: Travel, Prep, Wrap-up. |
| **Follows your changes** | Move an event, change its length or cancel it, and its blocks move or disappear with it at the next check, every minute by default. |
| **Closes busy days** | Once a day has 4 meetings, or however many you choose, the rest of your workday shows as **Fully booked**. Cancel one and the day opens again. Bookings has no daily limit of its own ([1](https://learn.microsoft.com/en-us/answers/questions/4564555/bookings-limit-number-of-bookings-in-a-day), [2](https://learn.microsoft.com/en-us/answers/questions/5109838/limiting-the-number-of-appointments-that-can-be-sc)). |
| **Keeps time free** | Keep an hour for lunch somewhere between 11:30 and 2:00. The block sits at noon and moves to the nearest free hour when a meeting lands on it. Leave out the length and the whole window stays free, for a no-meeting day. |
| **Shows your personal calendars as busy** | Your dentist appointment in Google Calendar blocks your work calendar as a plain **Busy** block, without its title. Works with Google, iCloud and other CalDAV calendars, Outlook.com and calendar feed links (.ics). |
| **Takes one-off changes from Outlook** | Give an event the category **No padding** to skip it, or **Pad 15/30** for 15 minutes before and 30 after. |

<p align="center">
  <img src="assets/settings-busy-days.png" alt="The Busy days page: close the rest of the day after 4 meetings between 8:00 AM and 6:00 PM, and keep 60 minutes free for lunch between 11:30 and 14:00 on weekdays." width="92%">
</p>

## Get started

1. **Download** the file for your system from the [Releases page](https://github.com/juliaaz1/calendar-padding/releases) and unpack it.
2. **Open the settings window.** On Windows, double-click `calendar-padding.exe`. On macOS and Linux, run `./calendar-padding settings` in the program's folder.
3. **Connect Outlook.** Under Calendars, Connection, add the application ID of your Microsoft Entra app, then save. Register your own app or use one your IT team registered: [the setup guide](docs/SETUP.md#connecting-outlook-and-microsoft-365) shows how. Then sign in to your work calendar.
4. **Add your rules**, save, and turn on **Run in the background** under General.

The service starts right away, starts again each time you sign in to your computer, and keeps working with the window closed.

While the service runs, an icon in the Windows notification area or the macOS menu bar shows it. Click it to open settings. Right-click it for its status, Check now and Stop. A small dot on the icon means something needs attention, and the menu says what. Linux has no icon.

| Download | Size | Needs |
| --- | --- | --- |
| `calendar-padding-<tag>-<rid>` | about 8 MB | Nothing else. |
| `calendar-padding-<tag>-<rid>-needs-dotnet10` | about 2 MB on Windows | The [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0) or a later one. It uses .NET 10 when that is installed and otherwise the next newer version. |

Sizes are for Windows and vary a little by system. If you are not sure, pick the first one. The window needs the Microsoft Edge WebView2 Runtime on Windows, which Windows 11 already has, and WebKitGTK on Linux.

<details>
<summary><b>Prefer a settings file, or running it on a server?</b></summary>

<br>

Everything in the window is also a plain `settings.yaml`, which is how you set it up on a server, in Docker, or on Linux without a desktop. Copy `settings.example.yaml` to `settings.yaml`, edit it, run `calendar-padding sign-in work`, then start the service with `calendar-padding run`.

```yaml
rules:
  - titleContains: Gym
    before: 30
    after: 30
    labelBefore: Travel
    labelAfter: Travel

  - meetings: true
    before: 10
    after: 10
    labelBefore: Prep
    labelAfter: Wrap-up

dailyLimit:
  max: 4
  dayStart: "08:00"
  dayEnd: "18:00"

keepFree:
  - label: Lunch
    from: "11:30"
    to: "14:00"
    minutes: 60
    prefer: "12:00"

extraCalendars:
  - key: home
    type: google
    calendarId: primary
```

Every setting, the Google, iCloud and calendar feed steps, the Microsoft Bookings settings, Docker and notes for IT teams are in [docs/SETUP.md](docs/SETUP.md).

</details>

## Privacy

- The blocks are marked **Private** and never copy anything from your events.
- Events from your personal calendars appear at work only as plain **Busy** blocks. Their titles, places and attendees stay out.
- It never edits or deletes an event it didn't create. If you copy one of its blocks or invite people to one, that event is yours from then on, and the service leaves it alone.
- Your sign-ins are protected by Windows, the macOS Keychain or the Linux keyring. On servers, in Docker, or anywhere you set `PAD_TOKEN_PROTECTION=key`, they are encrypted with your key.
- Its status and log files hold times, counts, calendar keys and block names, and never event details from your calendars.
- In Outlook it stores only its own blocks. Each one has hidden properties: its own event ID, and a tag with the calendar key and a one-way hash of the source event's ID.

The full list of permissions, data and hosts is in [Data and permissions](docs/SETUP.md#data-and-permissions).

## Common questions

<details>
<summary><b>How do I add buffer time between meetings in Outlook?</b></summary>

Outlook has no buffer setting for your own calendar. calendar-padding adds short **Busy** blocks before and after the events that match your rules, so booking pages and colleagues see that time as taken.
</details>

<details>
<summary><b>How do I add travel time to an Outlook calendar event?</b></summary>

Add a rule for the event's title or category, such as Title contains "Gym" with 30 minutes before and after. The service writes **Travel** blocks on both sides, and they move when the event moves.
</details>

<details>
<summary><b>Why does my Microsoft Bookings buffer show up in my Outlook meeting?</b></summary>

Microsoft Bookings writes its buffer time into your copy of the meeting, so the meeting looks longer in your calendar. calendar-padding keeps the meeting at its real length and puts the padding in separate blocks. If you use both, set the Bookings buffers to 0 so the time isn't counted twice.
</details>

<details>
<summary><b>How do I limit how many meetings people can book in a day?</b></summary>

Bookings with me and Microsoft Bookings have no daily limit. Turn on the daily limit under Busy days, and once a day has that many meetings, the rest of your working day shows as busy.
</details>

<details>
<summary><b>How do I block lunch in Outlook so people can't book over it?</b></summary>

Add time to keep free under Busy days, with a window and the minutes you need, such as 60 minutes between 11:30 and 2:00 PM. The service keeps a private **Lunch** block in the free part of that window and moves it to another free hour in the window when a meeting lands on it.
</details>

<details>
<summary><b>How do I set a no-meeting day in Outlook?</b></summary>

Add time to keep free for that day, with your whole working day as the window and no length. The service fills every free stretch that day with private Busy blocks, so booking pages offer no times. Meetings already in your calendar stay where they are.
</details>

<details>
<summary><b>How do I show my Google Calendar events as busy in Outlook?</b></summary>

Add your Google calendar under Calendars. The service copies each busy event into your work calendar as a private **Busy** block, without its title. iCloud, other CalDAV calendars, Outlook.com and calendar feed links (.ics) work the same way. A calendar added to Outlook by link never counts as busy for booking pages, and a connected Google account only counts its main calendar ([1](https://learn.microsoft.com/en-us/answers/questions/5570983/how-to-show-my-personal-google-calendar-events-as), [2](https://learn.microsoft.com/en-us/answers/questions/6056036/the-personal-gmail-calendar-i-added-to-outlook-is)).
</details>

<details>
<summary><b>Does it work with Calendly and other booking tools?</b></summary>

Yes. Any booking page that reads your Outlook calendar sees the padding blocks as busy time.
</details>

## Why this exists

We kept running into this at work: people booked demos right up against the gym, and right after other demos. A quick search showed plenty of other people asking for the same thing, with no simple tool for it. So we wrote this one.

**Enjoy it, and if you can make it better, please do.** Issues and pull requests are welcome.

## Licence

[MIT](LICENSE). Use it, change it, share it.

<sub>Not affiliated with Microsoft. Outlook and Microsoft 365 are trademarks of Microsoft Corporation.</sub>
