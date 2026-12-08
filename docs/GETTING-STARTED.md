# Getting started

Sixty seconds from a zip to a panel that shows your phone, your PC and your day.

## 1. Install

Unzip `Amberpane-<version>-win-x64.zip` anywhere you like - a folder in your user profile
is fine, there is no installer and nothing is written outside your own folders. Run
`Amberpane.exe`.

- **It does not need the .NET SDK.** The package is self-contained.
- **SmartScreen** may warn because the build is unsigned: *More info → Run anyway*. Every
  open-source Windows app not backed by a code-signing certificate gets this; it is not a
  signal about the software.
- **Nothing is added to the taskbar.** The panel is a normal window kept behind your other
  windows; the tray icon is how you reach it (double-click to show or hide).

To start it with Windows:

```powershell
powershell -File install-autostart.ps1
```

Run it again with `-Uninstall` to remove the shortcut. It adds one shortcut to your Startup
folder - no admin rights, no service, no scheduled task.

## 2. First run

On a clean profile the panel opens on your second monitor (or the first non-primary one)
and shows what it can without any setup:

- CPU, RAM, GPU, temperature, disk and network - straight from this PC.
- Processes by memory and by CPU.
- Clock, calendar (Gregorian with ISO week), and the Jalali date if you switch it on.
- Your browser profiles and pinned apps.
- Notifications, chat and the phone card show **"Phone offline"** until NectarLink is
  connected - they never invent a phone.

Weather, exchange rates and AI usage are **off until you choose them**, because they need a
location, a provider and a URL that are yours to pick.

## 3. Connect NectarLink (optional, for the phone half)

1. Install [NectarLink](https://github.com/thtbee/nectarlink) and pair your phone.
2. In NectarLink, turn on the **local automation API** (loopback only, off by default -
   see its privacy page) and create an agent token.
3. Open **Settings → Integrations** in the panel. It looks for a running NectarLink first,
   then the uninstall registry, then Start Menu shortcuts, then the usual folders.
4. Paste the token if it asks for one.

What you get: notifications as they arrive, a composer that sends a note to the phone's
chat, files you drag onto the panel, quick toggles (Wi-Fi, Bluetooth, DND, ringer, torch)
and the phone's battery. Without NectarLink the panel is still a perfectly good PC
dashboard - it says so honestly instead of pretending.

## 4. Set it up the way you like it

Open **Settings** (tray menu, or `Amberpane.exe --settings`):

- **Layout** - which monitor, and the form factor: Wallpaper (fills the work area behind
  everything), Floating (a window you move and resize), Island (a pill at an edge that opens
  on hover) or Dock bar (a bar along the top or bottom edge).
- **Widgets** - pick a layout preset (Classic is the original grid) and turn individual
  cards on or off.
- **Motion** - Full, Reduced, Off or Follow Windows, and how fast.
- **Privacy** - what goes in the log, and what is hidden.

Every change applies immediately, nothing needs a restart, and **Revert** puts back
whatever you changed your mind about.

## 5. Keep it

- **Export** your settings from the footer before moving to a new PC; **Import** puts them
  back (tokens are not in the file - they are encrypted for your Windows user).
- The data folder (Preferences → **Open data folder**) holds `prefs.json`,
  `settings.json`, `secrets.dat` and the logs. Nothing is written anywhere else.
- To start over: Settings → **Advanced → Reset everything**. The old files are kept as
  `.bak`, so it is reversible.

## Something not working?

See [TROUBLESHOOTING.md](TROUBLESHOOTING.md): it starts with the three commands that
answer most questions.
