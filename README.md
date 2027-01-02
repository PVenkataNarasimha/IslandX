# IslandX

A Dynamic Island for Windows 11 (and Windows 10 2004+), in C# / WPF on .NET 10.
Standalone: no Windhawk or other modding tools. First versions for [Ubuntu](#ubuntu) and [macOS](#macos) are included.

- **Island**: a floating pill at the top of the screen; hover or click to open it.
- **Anywhere you like**: hold the closed island and drag it to where you want it, also on another screen. Near an
  edge or the middle it snaps in place, and it opens toward where there is room. It stays there after a restart.
  Right-click it > Reset position puts it back; a switch in Settings > Appearance locks it. The same on Windows,
  Ubuntu and macOS.
- **Dashboard**: music, Control Center, calendar, notifications, focus timer, screen time,
  clipboard, notes, system monitor.
- **Search**: open the dashboard and type. It finds your apps, files and folders (by name: Desktop, Documents,
  Downloads, Pictures, Music, Videos and what is in them), notes and copies, and runs IslandX's own actions. It also answers sums
  (`15% of 240`, `240 + 18%`) and conversions (`10 km in mi`), starts a timer (`timer 10`), sets a reminder
  (`remind 5pm call Ravi`) and writes a note (`note buy milk`). The arrows choose, Enter does it. It keeps no
  index of your files and nothing runs in the background: it looks when you type. (On Windows it keeps the
  list of your apps, about 20 KB, so they open at once.) The same on Windows, Ubuntu and macOS.
- **Motion**: dashboard pages slide in and the dock highlight glides to the next icon; a new song
  slides in, its picture cross-fades, and the bars, progress and glow take the picture's colour
  (Settings > Features > Music turns that off). Pick Calm, Smooth or Bouncy in Settings >
  Appearance. Movement is kept to a minimum when Windows' Animation effects are off.
- **Clipboard history**: opt-in. Your last 25 copies of text, pictures (shown as thumbnails) and
  files (by name). Click one to put it back on the clipboard. Pin up to 10 to keep them at the top
  and past the limit. History stays in memory only; pinned text and file paths are saved on this
  PC so pins last after a restart (pinned pictures are not saved). Pictures are kept smaller
  (1600 px at most) and compressed, and only the last 5 besides pinned ones.
- **Phone**: opt-in (Settings > Phone). With [IslandX for Android](IslandX.Android/README.md) on the phone, what you
  copy on the PC is on the phone's clipboard at once, and what you copy on the phone comes to the PC with a tap on
  the phone's island. You pair once on the same Wi-Fi by comparing a code on both screens. Files go both
  ways too: drop them on the island (or Settings > Phone > *Send files to the phone*), and what the phone shares lands
  in Downloads. Your notes and the texts in the clipboard history are the same on both: write, change, pin or
  delete one on either, and it is so on the other; the phone keeps the notes, so you can write while the PC is off.
  A link from the phone opens in your browser with a click, and if you allow it on the phone, its
  notifications show on the island and a one-time code in one is copied at once (it stays out of clipboard histories).
  Everything goes encrypted, on that network only; copies that a password manager marks as private stay on the PC, and
  nothing listens while it is off.
- **Control Center**: switches that act directly (Wi-Fi with a network list, Bluetooth,
  IslandX Focus, display mode and refresh rate, power mode: Best power efficiency,
  Balanced or Best performance), sliders for volume, microphone and brightness, and
  shortcuts to Windows pages for what Windows gives apps no switch for (Night light among them).
- **Productivity on the island**:
  - **Meetings:** a countdown to your next meeting ("In 4 min · Teams"). Click the island for its Join button (Teams, Zoom, Meet, Webex).
  - **Quick notes:** Ctrl+Alt+N opens a new note from any app, starting with the text selected there. A line such as `remind 3pm call Ravi`, `remind in 20 min tea` or `remind 25 Dec 9am cake` reminds you on the island and with a Windows notification (installed version), and `[ ]` lines become checkboxes. **New reminder** on the Notes page does the same without typing: pick a day on a calendar, a time and how often, and it adds the line to a *Reminders* note. Clicking the Windows notification opens the reminder's note. Reminders can repeat: `remind every day 9am stand-up`, `remind every monday 10am report`, `remind weekdays 6pm leave` or `remind every mon, wed and fri 7am gym`. Click a reminder on the island to open its note with **Snooze** (10 minutes) and **Done**; Done ticks the line (`[x] remind 3pm call Ravi`) so it won't remind you again. Done on a repeating reminder puts it away until its next day; tick or delete the line to stop it.
  - **Focus rounds:** pop-ups are held back while a focus round runs, and the island nudges you back if a distracting app or website you listed comes to the front.
  - **Daily limit:** opt-in. The distracting apps and websites share a time budget for the day; once it's used up, the island says so while one of them is in front. A website is recognized by its name in the browser's window title (`YouTube`, or `youtube.com`).
  - **Morning briefing:** opt-in. The first time you unlock the PC in the morning: today's meetings, the first one's time, and the weather.
  - **Breaks:** opt-in reminders to rest your eyes (20-20-20 rule: every 20 minutes, look 20 feet away for 20 seconds) and to stretch.
  - **Daily summary:** opt-in. Screen time against yesterday, top app, focus, water and meetings, once a day; on Sundays the week follows. Click it for the breakdown.
- **Device alerts on the island**:
  - **Bluetooth:** "Headphones · Connected" when a paired device connects or disconnects.
  - **Camera and microphone:** "Camera on · Zoom" when an app starts or stops using them (green for the camera, orange for the microphone).
  - **Call timer:** while an app uses the microphone (a Teams, Zoom or Meet call), the island shows the app, how long the call has run and whether you're muted; click the island to mute or unmute. "Call ended · 42:10" follows. A call already running when IslandX starts isn't timed.
  - **Screenshots:** a thumbnail when a screenshot is saved to Pictures\Screenshots; click the island to open it.
  - **Downloads:** "report.pdf · Downloaded" when a browser finishes a download; click the island to show it in its folder.
  - **Internet:** "No internet" when the connection drops, "Back online · HomeWiFi" when it returns.
  - **Brightness:** a level bar when the built-in screen's brightness changes, like the volume one.
  - **Charged:** "Fully charged" (or "Charged · 80%" at a level you pick), so you can unplug.
  - **Caps Lock and Num Lock:** opt-in. "Caps Lock · On" when you press them.
- **Updates itself** from this repository's GitHub Releases, downloading only what changed (usually a few MB, not the whole 57 MB package; see [RELEASING.md](RELEASING.md)).

## Install

Download `IslandX-<version>.zip` from the [latest release](../../releases/latest), extract it and
run `Install.cmd`. It trusts IslandX's certificate (one administrator prompt) and installs the
app. Later versions install themselves (Settings > Updates).

## Use

| Action | Result |
|---|---|
| Hover over the island | A small panel (music, clock, system) |
| Click the island | The dashboard (click outside, press Esc or the X to close) |
| Right-click the island or the tray icon | Menu: open/close, hide/show, Reset position (once it was moved), Settings, Exit |
| Scroll over the closed island | Volume up or down (turn it off in Settings > Appearance) |
| Swipe sideways on the closed island, or Shift and scroll | Next or previous song while music plays |
| Type in the dashboard | Search: apps, files, folders, notes, copies, actions, sums, conversions, timers, reminders |
| Ctrl+1 to Ctrl+9, ← and → in the dashboard | Go to a page of the dock, or the one next to it (the arrows go to text boxes, sliders and lists when they have the keyboard) |
| Ctrl+Alt+I | Open or close (change it in Settings > Shortcuts) |
| Ctrl+Alt+Shift+I | Hide or show (configurable) |
| Ctrl+Alt+N | A new note, ready to type, starting with the text selected in the app in front; Esc closes it, and an empty one isn't kept (configurable) |
| Your own keys (Settings > Shortcuts) | Open any dashboard page (press again to close it), play/pause, next or previous track, start or pause focus, add a glass of water, mute the microphone, show your message, pair a phone. None are set until you pick keys, so IslandX never takes a shortcut another app uses; Settings warns when two actions share keys |
| Ctrl+Enter in a note | Ticks the checklist line under the cursor (`[ ]` / `[x]`), or makes the line one |
| Hold the closed island and drag | Moves it, also to another screen |
| Click the island during a meeting countdown | That meeting's details, with a Join button |
| Click the island while it shows a screenshot | Opens the screenshot |
| Click the island while it shows a download | Opens its folder with the file selected |
| Click the island during a call | Mutes or unmutes the microphone |
| Click the island during the daily or weekly summary | The Screen time page: apps, hours of the day and the week |
| Click the island while it shows what the phone sent | A text: the Clipboard page, with all of it (when clipboard history is on). A link: opens it. A file: its folder, with the file selected |
| Drop files on the island | Sends them to your phone, when it is linked |
| Start IslandX again | Opens the Settings window of the running instance |

The first start shows a short welcome tour; Settings > About shows it again. In Settings > Appearance the
theme can follow Windows' light and dark mode, with a theme of your choice for each.

Settings: `%LOCALAPPDATA%\IslandX\settings.json`, applied live when saved. Errors go to
`islandx-app.log` in the same folder. Nothing leaves the PC except the weather (opt-in,
Open-Meteo), update checks (GitHub) and, with a phone linked (opt-in), the texts you copy, your notes and the files
you send: those go to that phone only, over your own network. *Search the web* in Search opens your browser with what you typed.

## Ubuntu

A first version for the Ubuntu desktop (GNOME), in C# / Avalonia on the same core: the island with
the time or the playing song, a hover panel, and a dashboard. All themes and motion styles, and start
at login. The dashboard's pages:

- **Home** and **Music**: the time, weather, battery and volume; the playing song with its controls.
- **Controls**: switches for Wi-Fi, Bluetooth, airplane mode and Night Light, screen brightness, microphone,
  power mode, and the Wi-Fi networks and paired Bluetooth devices to connect to. A network that needs a new
  password opens Ubuntu's own settings. The Display tab has the screen's refresh rates and, with a second
  screen, Extend, Mirror, Built-in only and External only (as Windows' Win+P). What your PC doesn't have
  isn't shown.
- **Focus**: the focus timer, and the glasses of water you drank today.
- **Screen time** (needs IslandX's GNOME extension, below): today's total against yesterday, the apps that
  were in front longest, the hours of the day and the last seven days. Apps and websites you list as
  distracting get a nudge when they come to the front during a focus round, and can share a daily limit;
  screen time itself can have one too. A daily summary (and on Sundays the week) is opt-in.
- **Notes**: `[ ]` lines are checkboxes, and a line such as `remind 3pm call Ravi` (or the bell button)
  reminds you on the island, with a sound, and stays in GNOME's notification list. Click it to open its
  note with Snooze and Done. It writes reminders the same way as on Windows.
- **Calendar** (opt-in): the month and each day's events from Ubuntu's own Calendar app, with the
  accounts you added in Ubuntu's settings. Online meetings (Meet, Teams, Zoom, Webex) have a Join button.
- **Notifications** (opt-in): what other apps said since IslandX started, by app. Ignore an app, or let
  the island show notifications instead of Ubuntu's pop-ups.
- **Clipboard** (opt-in): the text, pictures and files you copied. Click one to copy it again, or pin it.
- **Weather**: now, the next hours and five days, once you type your city.
- **Units**: type a number and see it in every unit.
- **System**: processor, memory, disk and network (and graphics on AMD) with their last minute.
- **Search**: as on Windows; typing on any page starts it.

**Phone** (opt-in, Settings > Phone): the link with [IslandX for Android](IslandX.Android/README.md), as on Windows.

The closed island also tells you for a moment when the volume or screen brightness changes, the charger
goes in or out, the battery is low or charged, the internet drops or comes back, a Bluetooth device
connects, a browser finishes a download (click to show it in its folder) and a screenshot is saved to
`Pictures/Screenshots` (click to open it), an app turns the camera on or off, and (opt-in) Caps Lock or Num
Lock is pressed. Each has its switch in Settings. When the charger goes in, the battery bar fills up.

During a call (an app records from the microphone) it shows the app and how long the call has run; a click
mutes or unmutes the microphone, and a right-click has Open. Before a meeting in your calendar it counts
down to it; a click opens the Calendar page.

Keyboard shortcuts are in Settings, off until you pick keys. They are Ubuntu's own custom shortcuts, which
run commands such as `islandx open`, `islandx page.notes` or `islandx mic.mute`; you can use these too.
The new-note shortcut (`islandx capture`) starts the note with the text you selected in the app in
front, if you selected it in the last two minutes.

IslandX's icon in the top bar opens the island, hides it or shows it again, and has Settings and Quit
(Ubuntu shows apps' icons there; on plain GNOME it needs the AppIndicator extension). A hidden island
lets every click through; opening IslandX from the app list or a shortcut (`islandx hide`) shows it again.

Opt-in, in Settings: break reminders (rest your eyes, stretch), the edge light (a light runs along the
island's outline when something happens), the morning briefing (the first time you
use the PC in the morning: today's meetings and the weather), fading the closed island when nothing is on
it, hiding it while apps you list are in front (a game, say), and
your own message, shown from Settings, the top bar's icon or a shortcut (`islandx message.flash`).

Scrolling over the island changes the volume, and a sideways swipe (a touchpad or a tilt wheel) skips the song.
In the dashboard, Ctrl+1 to Ctrl+9 and the arrow keys move between pages. The theme can follow Ubuntu's
light and dark style (Settings > Appearance), and the first start shows a short welcome tour (Settings
shows it again).

When a new version is out, the island says so once (click it to see what's new) and Ubuntu's notification
list keeps it. IslandX looks every six hours; Settings > Updates has Check now, a Download button for the
new `.deb` and a switch to turn the checks off. It never installs anything itself: open the downloaded
`.deb` (or `sudo apt install ./islandx_<version>_amd64.deb`) to update. Settings and notes are kept.

1. Download `islandx_<version>_amd64.deb` from the [latest release](../../releases/latest) (from
   0.20.0 on), or build it: `packaging/linux/build-deb.sh`. The newest build of `main` is the
   `islandx-ubuntu-deb` artifact of its [CI run](../../actions/workflows/ci.yml) (GitHub asks you
   to sign in).
2. `sudo apt install ./islandx_<version>_amd64.deb`, then start IslandX from the app list.
3. To remove it: `sudo apt remove islandx`.

Click the island to open it, press Esc or click elsewhere to close it, right-click it for Settings
and Quit. Settings and notes are in `~/.local/share/IslandX`. Notifications and copies are kept in memory
only, until IslandX closes; what you pin on the Clipboard page is saved there too, and copies that a
password manager marks as secret are left out. Nothing leaves the PC, except that
album pictures are downloaded from where the player says they are, the update check asks GitHub for the
list of releases, and, once you type a city for the weather, its name and place go to Open-Meteo.

- Needs Ubuntu 22.04 or later on a 64-bit Intel or AMD PC. Tested on Ubuntu 26.04 with GNOME 50 on
  one screen at 100% scale; other versions, scales and several screens are not tested yet.
- The island hangs below GNOME's top bar, and GNOME's own notifications appear over it. When you let the
  island show them, IslandX keeps Ubuntu's Do Not Disturb on until it closes. If you had it on already,
  nothing pops up and they go to the list only.
- Calendar needs `evolution-data-server`, which Ubuntu's desktop has. A new event can take five minutes to
  show. It is tested with a calendar on the PC, not yet with an online account.
- Keyboard shortcuts in Settings need GNOME.
- Break reminders need GNOME: it tells IslandX how long the keyboard and mouse have been still.
- Brightness is for the built-in screen only. Wi-Fi needs NetworkManager and power modes need
  power-profiles-daemon; Ubuntu's desktop has both. The switches are tested with stand-ins for this
  hardware, not yet on a real laptop.
- Screen time, the focus nudge, the daily limits and hiding the island for an app need IslandX's small
  GNOME extension (GNOME 45 or later, so Ubuntu 23.10 or later): on Wayland only the desktop knows which app
  is in front. The `.deb` installs it; the Screen time page or Settings turns it on, and it starts at your
  next login. It tells IslandX the app in front, and window titles only while distracting websites are
  listed (to tell them apart). Screen time stays on this PC, in `screentime.json`, as on Windows.
- Night Light and the Display tab need GNOME. Extend, Mirror and the one-screen choices are not tested with
  a second screen yet.
- The music bars move while a song plays but don't follow its sound: that would mean recording what the
  speakers play, and Ubuntu would show that something is recording.
- Not there yet: updating itself (install the new `.deb` instead).

## macOS

A first version for the Mac, with the same screens as the Ubuntu app, from the same files. **It has only
run on GitHub's build machines so far**, which have no battery, Wi-Fi, Bluetooth, camera or music player: what
needs those is written but not tried on a real Mac yet.

The same as on Ubuntu: Home, Music, Controls, Focus, Screen time, Notes with reminders, Calendar (macOS's own
Calendar app), Clipboard, Weather, Units, System and Search; the link with IslandX on your phone; the focus nudge and
the daily limits; themes and motion; your own message; the messages for volume, battery, internet, downloads,
screenshots, camera, calls and Caps Lock; keyboard shortcuts, the icon in the menu bar, and start at login. Screen
time needs nothing to set up here; only to tell distracting websites apart, allow IslandX under Accessibility.

What macOS doesn't let an app do, and so isn't there: other apps' notifications, a list of Wi-Fi networks (the
Controls page switches Wi-Fi and opens macOS's settings for the rest), airplane mode, and power modes. Music
follows Spotify and Apple's Music, not web browsers. There are no messages for the screen's brightness or for
Bluetooth devices. Not there yet: refresh rates and screen arrangement, Night Shift, and updating itself.

1. Download `IslandX-<version>-mac-arm64.dmg` (Apple's own processors, M1 and later) or
   `IslandX-<version>-mac-x64.dmg` (Intel) from a release that has one, or build it on a Mac:
   `packaging/macos/build-dmg.sh`. The newest build of `main` is the `islandx-macos` artifact of its
   [CI run](../../actions/workflows/ci.yml).
2. Open it and drag IslandX onto Applications.
3. IslandX has no Apple developer account, so macOS refuses it the first time. Open it once, then choose *Open
   Anyway* in System Settings > Privacy & Security.
4. To remove it: quit IslandX and put it in the Bin. Settings and notes are in
   `~/Library/Application Support/IslandX`.

macOS asks before IslandX may see your calendars, ask Spotify or Music what they play, use Bluetooth, be found by
your phone on the local network, or look in your Desktop, Documents and Downloads. Each question comes when you first
use what needs it, and *no* only turns that part off. Needs macOS 14 or later.

## Build

Requirements: the .NET 10 SDK; for the installer, also the Windows 10/11 SDK (makeappx, signtool).

```powershell
dotnet build IslandX.sln -c Release      # 0 warnings: warnings are errors
dotnet test IslandX.Tests -c Release     # unit tests
dotnet run --project IslandX.App         # run from the build (no package identity)
IslandX.exe --exit                       # close a running IslandX cleanly
powershell -ExecutionPolicy Bypass -File packaging\build.ps1   # signed MSIX + installer zip
```

`packaging\build.ps1` writes `artifacts\IslandX-<version>\` and `artifacts\IslandX-<version>.zip`.
The installed (packaged) version has package identity, which Windows requires for notifications,
the calendar, the startup task and self-updates; run from a folder, those are unavailable.

| Project | Role |
|---|---|
| `IslandX.App` | WPF app: island, dashboard, settings window, tray icon, updater |
| `IslandX.Core` | Settings, themes, update logic, weather, animation and other logic with no Windows dependency (unit-tested) |
| `IslandX.Services` | Windows integrations: displays, media sessions, audio, brightness (WMI, DDC/CI), radios and Wi-Fi, Bluetooth devices, display modes, power mode, battery, system monitor, clipboard, notifications, calendar, being found by phones (mDNS), update download and install |
| `IslandX.Linux` | The Ubuntu app (Avalonia). Not in `IslandX.sln`: build it with `dotnet build IslandX.Linux` |
| `IslandX.Mac` | The macOS app: the screens of `IslandX.Linux` with macOS's own services. Not in `IslandX.sln`: build it with `dotnet build IslandX.Mac` (on any system) |
| `IslandX.Tests` | xUnit tests for Core |
| `packaging` | MSIX manifest, build script, Install/Uninstall scripts; `packaging/linux` builds the `.deb`, `packaging/macos` the `.dmg` |
| `tools/perf` | `perf-check.ps1` measures start time, idle CPU, memory, exit time and size against `budget.json` (CI runs it on every pull request); the other scripts measure CPU and memory of the installed app |
| `tools/make_icon.py` | Generates `res/islandx.ico` |

## Known limitations

- Windows gives apps no supported way to switch Airplane mode, Night light, Battery saver,
  VPN, hotspot, Do not disturb, or the default audio device. (Night light's state sits in an
  undocumented registry blob that other tools rewrite, but its format and place change between
  Windows builds, so IslandX doesn't touch it.) IslandX opens the right Windows
  page for these instead of showing a switch that would pretend.
- Connecting a paired Bluetooth device is left to Windows' Bluetooth page (no public API).
- On Windows 11 24H2 and later, the Wi-Fi network list needs location access for apps.
- Synthetic keyboard input can't trigger the shortcuts while an elevated app is in front
  (Windows UIPI). Real key presses work.
- The phone link needs Windows' firewall to let the phone in on port 47811. The installed version brings that rule
  with it, for every kind of network, and Windows asks nothing. Run from a folder, Windows asks the first time the link
  is on, and only an administrator can say yes. On networks that keep devices apart (many guest and office networks) the
  phone can't reach the PC at all.
