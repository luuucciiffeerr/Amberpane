# Architecture

Amberpane is a single WPF application (`net10.0-windows`) that reads two loopback HTTP
APIs from NectarLink and a set of local Windows counters, then draws one panel. It keeps no
server, sends no telemetry, and writes only to its own per-user data folder.

## Process model

| Thread | Responsibility |
| --- | --- |
| WPF dispatcher | All UI. Nothing does I/O here; background loops hand results over with `Ui(...)`. |
| Phone loop (`NectarLoopAsync`) | Polls `GET /v1/devices` and, when an agent token exists, the agent API every 3 s. Updates phone cards and notifications. |
| Panels loop (`PanelsLoopAsync`) | Every 2 s: media, weather, rates, browser profiles, timeline, AI usage. Each integration is independently gated and debounced (weather 15 min, rates 10 min, timeline 5 s). |
| Timers | Clock 1 s, metrics 1 s, process tables 2 s, perf flush 5 s, cat 300 ms (off in safe mode). |

Both loops are cancelled only by the window closing. A request timeout is logged and the
loop continues; only `OperationCanceledException` **with** `ct.IsCancellationRequested` ends a
loop.

## Data sources and failure behaviour

- **NectarLink local API** (`127.0.0.1:53320`, bearer token in `api-token.json`): devices,
  timeline, send, chat, clipboard. The API level is feature-detected: `POST /v1/chat` may
  answer 404 on an older build, and the composer falls back to a `.txt` file and says so.
- **NectarLink agent** (`127.0.0.1`, port from `agents/server.json`): phone settings and
  notifications. Optional; without it the card shows the battery-only state.
- **Windows**: PDH counters for CPU/disk/network, `GlobalMemoryStatusEx` for RAM, NVML when
  present for GPU, WMI for temperatures, `System.Windows.Media`/SMTC for media.
- Every source can be unavailable. The UI says "unavailable" with a reason instead of
  showing a fake value. The only synthetic data is `--demo`, and it is visibly labelled.

## Files (per user, never next to the exe)

`%LOCALAPPDATA%\Amberpane\`:

| File | Contents |
| --- | --- |
| `prefs.json` | Sites, pins, integration choices, flash settings, hidden timeline ids. Unknown keys are preserved. |
| `settings.json` | Window placement. |
| `secrets.dat` | DPAPI-protected values (today: the AI-usage token). Never plain text. |
| `events.log`, `widget.log` | Capped appends with a previous generation. Tokens are never logged. |
| `outbox\` | Files written for the composer's fallback path. |

Writes go through `AppData.WriteAtomic` (temp file + move). First run copies a legacy
`NectarWidget` folder and leaves the original untouched (`migrated-from.txt`).

## Performance rules

- No per-frame layout animation: helpers in `Motion.cs` animate only `Opacity` and
  `RenderTransform`, and clear the animation when it ends.
- One sampler for metrics; one timer per concern; sparklines are ring buffers.
- Notification lists reconcile in place rather than being rebuilt.
- Fullscreen apps stop process enumeration and media polling.
- Idle target: ~1 % of the machine, no growth over time. `tools/measure-idle.ps1` is the
  yardstick (30 s warmup, 60 s window).

## Layout

The panel fills the chosen monitor's **work area** and is pinned behind normal windows with
`WS_EX_TOOLWINDOW` (no taskbar button). It never reserves space with `SHAppBarMessage`;
work-area changes are handled with a deferred check and growth hysteresis, so an auto-hiding
taskbar or a dock always comes back.

## Current source layout and the intended split

Today the app is one project at the repository root, split by concern into partial
`MainWindow` files and a few focused classes. The intended structure (Phase 3 of the public
plan) is `src/Amberpane`, `src/Amberpane.Core`, `src/Amberpane.Widgets` and
`tests/Amberpane.Tests`. The tests project already exists; the source split is in progress.
This document is updated when the split lands.
