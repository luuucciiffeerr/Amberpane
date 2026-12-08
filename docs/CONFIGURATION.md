# Configuration

There is no Settings window yet (it lands in the productisation plan, phase 5). Until
then everything is a JSON file, and every value has a safe default: **nothing personal is
assumed and every integration that needs a location or a provider is off until you turn it
on.**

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
  "Sites": [ { "Name": "Gmail", "Url": "https://mail.google.com/", "Glyph": "G", "Ai": false } ],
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

  "ClaudeMonitorUrl": "",
  "ClaudeMonitorToken": "",
  "ClaudeStatusPath": ""
}
```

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

**Tokens are plain text in `prefs.json` today.** DPAPI protection is planned (decision D8);
the file never leaves your machine either way.

## settings.json (placement)

Optional, read once at startup from the folder that contains the exe:

```json
{
  "monitorIndex": -1,
  "width": 1520,
  "height": 900,
  "margin": 12,
  "fillMonitor": true,
  "topmost": false
}
```

- `monitorIndex`: `-1` = first non-primary monitor, otherwise `Screen.AllScreens` index.
- `fillMonitor: true` = fill that monitor's **work area** (wallpaper mode). `false` = a
  centred window of `width` x `height` with `margin`.
- `topmost`: `false` by default; the tray menu toggles it live.

The panel re-fits itself when appbars (taskbar, docks) appear or disappear, with hysteresis:
it shrinks immediately and only grows once the work area has been stable, so an auto-hiding
taskbar can always come back.


## Command line

| Argument | Effect |
| --- | --- |
| `--fresh-profile <dir>` | Use `<dir>` for `prefs.json`, `settings.json`, `events.log` and `outbox\` instead of `%LOCALAPPDATA%\Amberpane`. Nothing in the real profile is read or written. |
| `--nectar-dir <dir>` | Read the NectarLink local-API token and port from `<dir>` instead of `%LOCALAPPDATA%\Nectarlink`. Used by `tools/e2e-chat.ps1` to point at a stand-in without touching the real install. |
| `--settings` | Open the settings window on start. |
| `--dump-layout [file]` | Write every card rectangle (device-independent pixels) and the window/DE gap to a file (default `layout-dump.json`) and exit. |
| `--version` | Print the version and exit. A GUI-subsystem exe has no console of its own, so redirect stdout to capture it: `Amberpane.exe --version > version.txt`. |
| `--reset-settings` | Move `prefs.json`, `settings.json` and `secrets.dat` to timestamped `.bak` files and start from defaults. Nothing is deleted. |
| `--safe-mode` | No integrations, no motion, factory defaults. For diagnosing a crash or a bad interaction. |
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

