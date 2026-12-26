# Configuration

The Settings window is a view over these files: it reads them, writes them back and can
export or import them, but the JSON is the source of truth - which is why every key is
listed here whether or not the window shows a row for it. Every value has a safe default:
**nothing personal is assumed and every integration that needs a location or a provider is
off until you turn it on.**

## Where the files live

| File | Location | Purpose |
|---|---|---|
| `prefs.json` | `%LOCALAPPDATA%\Amberpane\` | your preferences: launcher sites, pins, hidden items, and the opt-in integrations below |
| `settings.json` | next to `Amberpane.exe` (optional) | window placement only; absent = defaults |
| `widget.log` | `%LOCALAPPDATA%\Amberpane\` | trace: startup, placement, perf buckets, loop errors |
| `events.log` | `%LOCALAPPDATA%\Amberpane\` | one line per meaningful event, rotates at 512 KB |

On first run, if `%LOCALAPPDATA%\NectarWidget\` exists (the app this one grew out of), its
files are **copied** into the new folder and `migrated-from.txt` records where they came
from. The old folder is left untouched.

## prefs.json

```json
{
  "Sites": [ { "Name": "Mail", "Url": "https://mail.example.com/", "Glyph": "M", "Ai": false } ],
  "Pins":  [ { "Name": "Notepad", "Path": "C:\\Windows\\notepad.exe", "Args": "" } ],
  "HiddenReceived": [ 186 ],

  "Weather": {
    "Enabled": false,
    "Name": "",
    "Latitude": 0.0,
    "Longitude": 0.0,
    "TimeZone": ""
  },

  "Rates": {
    "Provider": "off",
    "TgjuKey1": "price_dollar_rl",
    "TgjuKey2": "price_eur",
    "EcbBase": "EUR",
    "EcbTarget1": "USD",
    "EcbTarget2": "GBP"
  },

  "Calendar": { "Secondary": "none" },

  "Motion": { "Level": "followWindows", "Speed": 1.0 },

  "PrivacyMode": "off",
  "HideOnLock": true,

  "Cat": { "Enabled": true, "Size": 1, "Speed": 1.0, "Behaviour": "full" },

  "Earbuds": {
    "DeviceName": "",
    "PollSeconds": 30,
    "ShowCase": true,
    "ShowDetail": true
  },

  "Battery": {
    "PollSeconds": 30,
    "WarnBelow": 20
  },

  "ClaudeMonitorUrl": "",
  "ClaudeStatusPath": ""
}
```

`ClaudeMonitorToken` is **not** in this file: it lives in `secrets.dat`, encrypted for your
Windows user with DPAPI, and an older plaintext copy is moved there the first time the file
is read.

### Weather (off by default)

`Enabled` plus `Name`, `Latitude` and `Longitude`. `TimeZone` may stay empty; Open-Meteo then
resolves it from the coordinates. The card shows `Weather is off` until this is filled in.
Coordinates can be found with Open-Meteo's geocoding API, which the Settings window will
call directly (`WebInfo.SearchPlacesAsync` already implements it).

### Rates (off by default)

`Provider` is one of:

- `"off"` - no network call at all.
- `"tgju"` - an Iranian market feed (`call1.tgju.org`). It quotes **rial**; the card divides
  by ten and shows **toman**, with the day change when the feed provides it. Unofficial and
  may break.
- `"ecb"` - European Central Bank reference rates through `frankfurter.dev`: 1 `EcbBase`
  equals n `EcbTarget1` / `EcbTarget2`, and the change is against the previous published
  day. Daily, not intraday.

The card renders whatever the provider returns, so a third provider only needs a parser in
`WebInfo.RatesAsync`.

### Calendar

`"none"` (Gregorian strip) or `"persian"` (Solar Hijri date line and strip). ISO week and the
Gregorian date are always shown. An unknown value falls back to Gregorian rather than
guessing.

### AI usage (off by default)

Point `ClaudeMonitorUrl` at any claude-monitor compatible endpoint
(`/export/all`), or set `ClaudeStatusPath` to a `status.json`. `ClaudeMonitorToken` is sent
as both `X-Monitor-Token` and `Authorization: Bearer` when set, which a hosted deployment
needs. With neither URL nor path configured the card says `AI usage is off` and makes no
request. The gear button on the card edits URL and token in place.

`ClaudeMonitorToken` is stored with DPAPI for your Windows user in `secrets.dat`, never in
`prefs.json`; a plaintext token found in an older `prefs.json` is moved on load.

### On-screen privacy (off by default)

`PrivacyMode` is `"off"`, `"blur"` or `"mask"` and decides how text that came from the
phone - notification bodies, chat notes, file names - is drawn. `mask` puts a bullet where
every visible character was and keeps the whitespace, so the line keeps its shape and the
list does not jump; `blur` leaves the string alone and lets the renderer blur it, which
stops a glance but not a determined screenshot. The chip (`CHAT`), the clock and the
panel's own words carry no phone content and are drawn the same in every mode. A value
this file does not contain reads as `off`.

`HideOnLock` (default `true`) hides the panel when Windows locks the session and brings
it back exactly as it was on unlock. A panel you had already hidden with the show/hide
hotkey stays hidden - unlock never resurrects it.

### The pixel cat

`Cat.Enabled` (default `true`) shows or hides the cat that patrols the card borders;
turning it off stops the stepper as well as the drawing. `Cat.Size` is `1` to `4` and is
a multiplier on top of what the monitor scale asks for: the art is 24x24 and is always
drawn as whole pixels, so a percentage would blur the edges where a multiplier cannot. The
cat also stands down on its own in full-screen apps and in the island and dock form
factors, where there is no card border to walk on.

`Cat.Speed` (0.5 to 2) is how fast a tick runs: half is a slow stroll, double is brisk,
and the clamp means a hand-edited value cannot spin the stepper. `Cat.Behaviour` is
`full` (walk, sit and nap - the shipped rhythm), `patrol` (never stops walking) or
`quiet` (spends most of its time dozing). An unknown value reads as `full`.

### Motion

| Key | Default | Meaning |
| --- | --- | --- |
| `Motion.Level` | `followWindows` | `full` plays everything, `reduced` keeps fades and drops movement, `off` is instant, `followWindows` does what the system's animation setting says. |
| `Motion.Speed` | `1.0` | Multiplier on every duration, 0.5 (half speed) to 2 (double). |

The level and speed are read on every animation, so a change in Settings applies to the next
frame without a restart. Reduced motion is opacity-only and capped at 83 ms; nothing
translates or scales in that level.

### Earbuds (off until you turn the widget on)

The Soundcore card reads the pair over Bluetooth using the same protocol library as
SoundcoreDesk (`SoundcoreDesk.Core`, referenced as a project, not a package).

| Key | Default | Meaning |
| --- | --- | --- |
| `Earbuds.DeviceName` | `""` | Empty = the first connected Soundcore device, then any paired one. Set it when you own two pairs. |
| `Earbuds.PollSeconds` | `30` | Seconds between readings, clamped to 10-600 so a hand-edited file cannot spin the radio. |
| `Earbuds.ShowCase` | `true` | Show the charging case level on models that report it. |
| `Earbuds.ShowDetail` | `true` | The second line: `Adaptive`, `Manual 1-5` or `Transport: Plane`. |

**One control client.** The earbuds accept a single controller, so while `SoundcoreDesk.exe`
is running this panel stands down and the card reads **Controlled by SoundcoreDesk** with the
mode buttons disabled; the Settings page has an action to open SoundcoreDesk when you want
full control there instead. Nothing is sent to the earbuds in that state - not a poll, not a
mode change.

If the widget is switched off in the active layout preset, the card does no Bluetooth work
at all: no discovery, no connection, no radio.

**Builds without the library.** `SoundcoreDesk.Core` is detected at build time
(`Directory.Build.props); a clone that does not have it compiles without the earbuds radio
code and the card reads **"Not built into this copy."** Everything else in Amberpane, in
every preset, works the same.

### Battery (on when the widget is on)

The card reads **this PC's own battery** through Windows and shows the percentage,
whether it is charging, and how full the bar is. Nothing is fetched and nothing leaves
the PC.

| Key | Default | Meaning |
| --- | --- | --- |
| `Battery.PollSeconds` | `30` | Seconds between readings, clamped to 5-600 so a hand-edited file cannot spin the CPU. |
| `Battery.WarnBelow` | `20` | At or below this percentage the card says `low` and turns yellow. `0` never warns; clamped to 0-100. |

A PC with no battery reads **No battery in this PC** and shows `--` - an unread battery
is never drawn as `0%` - and a machine that will not say whether it is on mains says
**Power source unknown** rather than guessing. The value itself comes from Windows,
never from this file.

If the widget is switched off in the active layout preset, the card does no work at all:
no reading and no line in `widget.log`.

### Every key in `prefs.json`

Generated from the schema by `SettingsDocs` - the test that keeps this table true fails
when a key is added, renamed or given a new default, and `AMBERPANE_WRITE_DOCS=1 dotnet
test` rewrites it.

<!-- BEGIN GENERATED:prefs -->

| Key | Type | Default |
| --- | --- | --- |
| `AccentHue` | int | -1 |
| `Appearance.Background` | string | "wash" |
| `Appearance.CardRadius` | double | 14.0 |
| `Appearance.ContentOpacity` | double | 1.0 |
| `Appearance.FontFamily` | string | "" |
| `Appearance.TabularNumbers` | bool | true |
| `Battery.PollSeconds` | int | 30 |
| `Battery.WarnBelow` | int | 20 |
| `Calendar.Secondary` | string | "none" |
| `Cat.Behaviour` | string | "full" |
| `Cat.Enabled` | bool | true |
| `Cat.Size` | int | 1 |
| `Cat.Speed` | double | 1.0 |
| `ClaudeMonitorUrl` | string | "" |
| `ClaudeStatusPath` | string | "" |
| `ConnectionChecklistSeen` | bool | false |
| `Earbuds.DeviceName` | string | "" |
| `Earbuds.PollSeconds` | int | 30 |
| `Earbuds.ShowCase` | bool | true |
| `Earbuds.ShowDetail` | bool | true |
| `Extra` | Dictionary | (empty) |
| `Flash.CooldownMs` | int | 1500 |
| `Flash.DurationMs` | int | 900 |
| `Flash.Enabled` | bool | true |
| `Flash.Peak` | double | 0.28 |
| `HiddenReceived` | List | (empty) |
| `HideOnLock` | bool | true |
| `Layout.Edits` | Dictionary | (empty) |
| `Layout.Preset` | string | "classic" |
| `LogNotificationTitles` | bool | false |
| `Metrics.SampleSeconds` | int | 1 |
| `Motion.Level` | string | "followWindows" |
| `Motion.Speed` | double | 1.0 |
| `Notifications.PollSeconds` | int | 5 |
| `Notifications.StripItems` | int | 2 |
| `PhoneHues` | Dictionary | (empty) |
| `Pins` | List | (empty) |
| `PrivacyMode` | string | "off" |
| `Rates.EcbBase` | string | "EUR" |
| `Rates.EcbTarget1` | string | "USD" |
| `Rates.EcbTarget2` | string | "GBP" |
| `Rates.Provider` | string | "off" |
| `Rates.RefreshMinutes` | int | 10 |
| `Rates.TgjuKey1` | string | "price_dollar_rl" |
| `Rates.TgjuKey2` | string | "price_eur" |
| `Reminders.PollSeconds` | int | 15 |
| `Reminders.Url` | string | "" |
| `RemindersToken` | string | "" |
| `Sites` | List | (empty) |
| `Tables.RefreshSeconds` | int | 2 |
| `Tables.ShowIcons` | bool | true |
| `Theme` | string | "dark" |
| `Todo.ToolFolder` | string | "" |
| `Until.Enabled` | bool | true |
| `Until.StartDate` | string | "" |
| `Until.TargetDate` | string | "" |
| `Weather.Enabled` | bool | false |
| `Weather.Latitude` | double | 0.0 |
| `Weather.Longitude` | double | 0.0 |
| `Weather.Name` | string | "" |
| `Weather.RefreshMinutes` | int | 15 |
| `Weather.TimeZone` | string | "" |

<!-- END GENERATED:prefs -->

## settings.json (placement)

Optional, read once at startup from the data folder (then from next to the exe):

```json
{
  "monitorIndex": -1,
  "mode": "wallpaper",
  "width": 1520,
  "height": 900,
  "sizeType": "fillworkarea",
  "percent": 100,
  "anchor": "center",
  "offsetX": 0,
  "offsetY": 0,
  "margin": 12,
  "edge": "top",
  "barThickness": 209,
  "pillWidth": 260,
  "pillHeight": 44,
  "islandExpandPercent": 70,
  "keepClear": [ { "x": 0, "y": 700, "w": 1600, "h": 128 } ],
  "floatingRects": { "\\.\\DISPLAY2": { "x": -1350, "y": 64, "w": 1100, "h": 700 } },
  "showHotkey": "",
  "openNectarHotkey": "",
  "topmost": false
}
```

- `mode`: `wallpaper` | `floating` | `island` | `dock`. **Omitted = a settings file from
  before modes existed**, and `fillMonitor` then decides - so an existing setup keeps behaving
  exactly as it did.
- `monitorIndex`: `-1` = first non-primary monitor, otherwise `Screen.AllScreens` index.
- `sizeType`: `fillworkarea` (edge to edge, ignores margin), `fixed` (uses `width`/`height`),
  `percent` (a share of the work area). Nothing set means "the mode's own default".
- `anchor` + `offsetX`/`offsetY`: where a fixed or percentage window sits, and how far it is
  slid from there. `margin` is the gap kept on the sides the anchor touches.
- `edge`, `barThickness`: which edge the dock bar and island use, and how deep the bar is
  (the Strip row is 209 px, which is what the bar ships as). **Top and bottom only for now** -
  a side bar needs a portrait layout that is not shipped yet.
- `islandExpandPercent`: how much of the work area the island opens into; it always keeps the
  panel's own aspect so nothing is stretched.
- `pillWidth`, `pillHeight`: how big the island is *before* it opens, in pixels. Settings
  clamps them to 120-800 and 28-200; the placement code clamps again to the screen it lands
  on, so a hand-edited value that is too large for a monitor cannot push the pill off it.
- `showHotkey`, `openNectarHotkey`: global combinations for show/hide and for opening
  NectarLink (or focusing it when it is already running). Both are empty by default - a
  combination another program already owns is refused with a message rather than stolen,
  and the panel keeps working without it. `Ctrl+Alt+Space` is never offered: that belongs
  to NectarLink's own command palette.
- `keepClear`: rectangles the panel shrinks away from instead of covering, in work-area
  pixels. Edited from Settings > Layout as `x,y,w,h` zones separated by semicolons.
- `floatingRects`: where the user left a floating window, per monitor device name; written
  when a drag ends, so a restart puts it back.
- `topmost`: `false` = behind normal windows (the wallpaper behaviour). The island is always
  topmost so it can be hovered; the tray menu toggles this for the other modes.
- `showHotkey`: a global combination that shows or hides the panel while another program
  has the focus, e.g. `"Ctrl+Alt+A"`. Empty means none (the default). Letters, digits and
  `F1`-`F24` with `Ctrl`/`Alt`/`Shift`/`Win`; if another program already owns it, the
  registration fails and the status line says so. `Ctrl+Alt+Space` is deliberately not
  offered - that is NectarLink's command palette.

### Every key in `settings.json`

Generated from the schema by `SettingsDocs`, the same way as the table above.

<!-- BEGIN GENERATED:config -->

| Key | Type | Default |
| --- | --- | --- |
| `Anchor` | string | "center" |
| `BarThickness` | double | 209.0 |
| `Edge` | string | "top" |
| `Extra` | Dictionary | (empty) |
| `FillMonitor` | bool | true |
| `FloatingRects` | Dictionary | (empty) |
| `Height` | double | 900.0 |
| `IslandExpandPercent` | double | 70.0 |
| `KeepClear` | List | (empty) |
| `Margin` | double | 12.0 |
| `Mode` | string | "" |
| `MonitorIndex` | int | -1 |
| `OffsetX` | double | 0.0 |
| `OffsetY` | double | 0.0 |
| `OpenNectarHotkey` | string | "" |
| `Percent` | double | 100.0 |
| `PillHeight` | double | 44.0 |
| `PillWidth` | double | 260.0 |
| `ShowHotkey` | string | "" |
| `SizeType` | string | "" |
| `Topmost` | bool | false |
| `Width` | double | 1520.0 |

<!-- END GENERATED:config -->

## Command line

| Argument | Effect |
| --- | --- |
| `--fresh-profile <dir>` | Use `<dir>` for `prefs.json`, `settings.json`, `events.log` and `outbox\` instead of `%LOCALAPPDATA%\Amberpane`. Nothing in the real profile is read or written. |
| `--nectar-dir <dir>` | Read the NectarLink local-API token and port from `<dir>` instead of `%LOCALAPPDATA%\Nectarlink`. Used by `tools/e2e-chat.ps1` to point at a stand-in without touching the real install. |
| `--settings` | Open the settings window on start. |
| `--dump-layout [file]` | Write every card rectangle (device-independent pixels) and the window/DE gap to a file (default `layout-dump.json`). It dumps the *live* panel and then keeps running - read the file and close the window when you have it. |
| `--version` | Print the version and exit. A GUI-subsystem exe has no console of its own, so redirect stdout to capture it: `Amberpane.exe --version > version.txt`. |
| `--reset-settings` | Move `prefs.json`, `settings.json` and `secrets.dat` to timestamped `.bak` files and start from defaults. Nothing is deleted. |
| `--safe-mode` | No integrations, no motion, factory defaults. For diagnosing a crash or a bad interaction. |
| `--soak-animations` | Fires the preview animations every 5 s for 60 s and then stops by itself, so `tools/soak-motion.ps1` can watch handles, GDI objects and memory across repeated animations. Measurement only. |
| `--demo` | Sample data with a `DEMO` badge and synthetic process names; nothing is fetched or sent. Used for screenshots and docs. |
| `--screenshot <png>` | Render the window once to a PNG and exit. Combine with `--demo` (or `--fresh-profile`) for a capture without personal data. |
## Privacy

- `logNotificationTitles` (default `false`): when off, the event log records that a
  notification arrived and from which app, but not its title or body. Turn it on only while
  diagnosing something, then turn it back off.
- The AI-usage token lives in `secrets.dat`, encrypted with DPAPI for the current Windows
  user. It is never written to `prefs.json` or the log.
- No telemetry. The app talks to NectarLink on this PC and to integrations you explicitly
  enable.

## Start with Windows

The Settings > General switch adds or removes a shortcut in your per-user Startup folder.
No admin rights, no service, no registry. It always points at the exe you are running.
The same thing from a shell: `install-autostart.ps1` and `install-autostart.ps1 -Remove`.

