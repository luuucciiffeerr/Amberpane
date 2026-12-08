# Compatibility

## Windows

| | |
| --- | --- |
| Supported | Windows 10 build 19041 (version 2004) and later, and Windows 11 |
| Framework | .NET 10 LTS (supported to November 2028); the release package carries its own runtime |
| DPI | Per-monitor v2: verified at 100 % and 150 % on two monitors with mixed scaling |
| Architecture | x64 (the release package); build from source for others |

Nothing needs admin rights: no driver, no service, no scheduled task, no shell extension.
The one optional extra is the Startup shortcut, which `install-autostart.ps1` writes to your
own profile.

## NectarLink

NectarLink is **pre-1.0**, so its local API changes; the panel is written to detect what
your build actually offers rather than assume it.

| Feature | Needs | If it is missing |
| --- | --- | --- |
| PC dashboard (CPU, RAM, processes, clock, calendar) | nothing | always works |
| Phone card, battery, quick toggles | NectarLink running, phone paired and online | card says `Phone offline` |
| Notifications | the local automation API enabled (loopback, off by default) | `NectarLink: searching...` |
| Drag a file to the phone | `POST /v1/send` | button disabled with the reason |
| Chat note (a real message bubble) | `POST /v1/chat` - API level 3 | falls back to sending a `.txt`, and the status line says which one it used |
| AI usage card | any claude-monitor compatible endpoint, or a `status.json` | card says `AI usage is off` |

The panel never claims something it did not do: if a route is absent you get the file and
the words "this NectarLink has no chat route", not a lie about a bubble.

## Other software on the machine

- **DisplayFusion / docks / taskbars** - they reserve work area, and the panel re-fits
  itself with hysteresis so an auto-hiding taskbar is never fought with. Nothing reserves
  space in turn: the panel is a normal window, not an appbar.
- **SoundcoreDesk** - the companion app for the same earbuds. The earbuds accept one control
  client, so while SoundcoreDesk is running the panel stands down and says so.
- **VPN, routes, DNS, adapters** - never touched, by rule. This app has no networking
  opinions beyond its own outbound HTTP.

## Deliberate limits

- Unsigned builds: SmartScreen will ask (see [GETTING-STARTED](GETTING-STARTED.md)).
- Single user: settings live in your profile; there is no multi-user synchronisation.
- Music: transport and now-playing come from Windows' own media session, so whatever the
  player exposes is what you get - the queue is not exposed by Windows at all.
