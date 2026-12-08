# Baseline inventory (2026-12-08)

What the app talks to, what ticks, and what it writes. Captured before any behaviour
change, so a later diff is meaningful. Method: source search plus a live run of the
published build.

## Outbound hosts

| Host | Used for | When | Auth |
|---|---|---|---|
| `127.0.0.1:53320` | NectarLink local API: devices, timeline, send files | 3 s phone loop, 5 s received strip | token from NectarLink's own file |
| `127.0.0.1:53321` | NectarLink agent API: notifications, phone settings, actions | 3 s phone loop, on user action | agent bearer token |
| `api.open-meteo.com` | weather forecast | every 15 min, **only when a location is configured** | none |
| `geocoding-api.open-meteo.com` | place search for the location picker | on demand (not wired to UI yet) | none |
| `call1.tgju.org` | Iranian market rates | every 10 min, **only when provider = tgju** | none |
| `api.frankfurter.app` | ECB reference rates | every 10 min, **only when provider = ecb** | none |
| `lrclib.net` | synced lyrics | on demand, when the Music card shows Lyrics | none |
| `www.google.com` (s2 favicons) | launcher tile favicons | on demand, cached | none |
| `monitor URL` (user) | claude-monitor `/export/all` | 15 s (loopback) / 25 s (remote), only when configured | optional shared token |
| launcher site URLs | opened in a browser | on click | none |

No telemetry, no update check, no analytics. NectarLink is contacted only on loopback.

## Timers and loops

| Name | Period | Work | Notes |
|---|---|---|---|
| `NectarLoopAsync` | 3 s | phones, toggles, notifications, second-phone count | separate task; survives panels failures |
| `PanelsLoopAsync` | 2 s tick | media, profiles (5 min), weather (15 min), rates (10 min), AI usage (15/25 s), received strip (5 s) | every stage has a budget |
| `_clockTimer` | 1 s | clock, date, calendar rebuild on day change | |
| `_metricTimer` | 1 s | CPU/RAM/GPU sample + sparklines | single sampler |
| `_procTimer` | 2 s | process tables | paused while a fullscreen app owns the screen |
| `_mediaTimer` | 1 s | progress interpolation only | no polling |
| `_catTimer` | 300 ms | pixel-cat movement | source swap, no layout animation |
| work-area timer | 3 s + shell hooks | re-fit on appbar changes | deferred to dispatcher, hysteresis |
| shell pulse | 30 s | explorer restart detection, 5-minute heartbeat | writes events.log |
| watchdog / reassert | 1 s x5 then 15 s | keep the window behind normal windows | |
| toast timer | 3.5 s | hides an in-panel toast | |

## Files written

| Path | What | Notes |
|---|---|---|
| `%LOCALAPPDATA%\Amberpane\prefs.json` | preferences | plain text; DPAPI for secrets is planned |
| `%LOCALAPPDATA%\Amberpane\widget.log` | trace | append-only |
| `%LOCALAPPDATA%\Amberpane\events.log` | structured events | rotates at 512 KB, one previous file |
| `%LOCALAPPDATA%\Amberpane\migrated-from.txt` | provenance marker | written once, on first run after a legacy install |
| `%LOCALAPPDATA%\Amberpane\icons\` | favicon cache | |
| `%LOCALAPPDATA%\Amberpane\outbox\` | typed text sent as `.txt` | older than 7 days deleted at startup |
| `<path>\layout.json` | `--dump-layout` output | opt-in diagnostic |

Nothing is written next to the exe except the optional `settings.json` (placement), and
nothing is written outside the user profile.

## External processes started

- a browser, in a discovered profile (launcher tiles)
- any user-pinned executable or shortcut
- the default handler for a received file

Never started: NectarLink itself (button not implemented yet), elevated processes, or
anything at startup.

## Window behaviour baseline

- one top-level window, `WS_EX_TOOLWINDOW` (no taskbar button, no Alt+Tab entry)
- pinned to the bottom of the z-order; never topmost unless asked
- fills the target monitor's work area (the tested machine's second monitor)
- re-fits on appbar changes with deferred checks and growth hysteresis
