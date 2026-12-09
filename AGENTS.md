# Amberpane - agent handoff

Read this file, `docs/DECISIONS.md` and `docs/PROGRESS.md` before changing code.

If a NectarLink update breaks chat, or you are about to change anything that calls its
local API, read `docs/NECTARLINK-PATCHES.md` first: the `POST /v1/chat` route our composer
prefers is an upstream patch that lives on a branch, not in a release, and that file is the
recipe for putting it back and proving it.

## What this is

A Windows WPF dashboard that fills a spare monitor's work area, stays behind normal
windows, and shows NectarLink phone data, PC metrics, clock/calendar, weather, rates, media
and optional Claude usage. It is an independent companion to NectarLink (loopback HTTP
only, MIT licensed) and never redistributes NectarLink assets.

## Hard rules (do not regress)

1. **No networking/VPN scope.** Do not touch adapters, routes, DNS, proxies or VPN clients.
   The app only makes outbound HTTPS to its documented hosts and loopback calls to
   NectarLink.
2. **Window behaviour (Wallpaper mode):** `WS_EX_TOOLWINDOW` only; no `WS_EX_LAYERED`/
   `WS_EX_TRANSPARENT`; never topmost by default; never cover the work area's reserved
   strips (taskbar, docks); one instance; the tray icon owns show/hide/topmost/exit.
3. **Never do layout work inside a shell broadcast.** `WM_SETTINGCHANGE`/
   `WM_DISPLAYCHANGE` arrive while the shell is enumerating appbars; defer to the
   dispatcher (`QueueAreaCheck`).
4. **Work-area growth needs hysteresis.** Shrink immediately, grow only after the area is
   stable, or an auto-hiding taskbar can never return and the shell churns appbars forever.
5. **A timeout is not a shutdown.** `HttpClient.Timeout` throws
   `OperationCanceledException`; only end a poll loop on `ct.IsCancellationRequested`.
6. **Performance budget:** one metrics sampler, one set of timers, no per-frame animation of
   layout properties, GPU through the single PDH wildcard query, notification list
   reconciled in place, ~1 % idle CPU.
7. **No fake data.** Unavailable means "unavailable" with a plain-language reason; demo mode
   is the only synthetic source and is always watermarked.
8. **No personal data in tracked files.** Location, providers, URLs and tokens come from
   settings; personal values live in the gitignored `private/` overlay.

## Layout

```
Amberpane.csproj        net8.0-windows (target: net10, see D4), WPF + WinForms, x64
app.manifest            per-monitor DPI awareness
App.xaml / .cs          palette, styles, single instance, tray icon
MainWindow.xaml         the entire dashboard layout
MainWindow.xaml.cs      placement, z-order, shell guardians, clock, metrics, tables
MainWindow.Nectar.cs    phone poll loop, notifications, action results
MainWindow.Panels.cs    launcher, pins, Claude card, info cards, music, cat, aurora
NectarClient.cs         HTTP client for NectarLink's two loopback APIs
WebInfo.cs              weather (Open-Meteo) + rates
SystemMetrics.cs        CPU/RAM/GPU/disk/net + temps + VRAM + top processes
MediaSession.cs         Windows SMTC + cover art + transport
Log.cs                  widget.log (trace) + events.log (structured events)
private/                UNTRACKED owner notes and plans
```

## Build / run / publish

```powershell
dotnet build -c Release
# stop a running instance first, it locks the exe
Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish Amberpane.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist
Start-Process ".\dist\Amberpane.exe"
```

## Logs

| What | Where |
|---|---|
| Trace | `%LOCALAPPDATA%\Amberpane\widget.log` |
| Events | `%LOCALAPPDATA%\Amberpane\events.log` (rotates at 512 KB, one previous) |

## Current milestone

M0 (repository created) is done. Next is M1: scrub personal/regional values into settings,
legacy data migration, `tools/scrub-check.ps1`, baseline capture. See
`docs/PROGRESS.md`.
