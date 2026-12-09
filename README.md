# Amberpane

[![build](https://github.com/luuucciiffeerr/Amberpane/actions/workflows/build.yml/badge.svg)](https://github.com/luuucciiffeerr/Amberpane/actions/workflows/build.yml)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![platform: Windows 10/11](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d4.svg)](#requirements)

A second-screen dashboard companion for [NectarLink](https://github.com/thtbee/nectarlink).

Amberpane turns a spare monitor into a calm, always-there panel: your phone's battery and
notifications, the PC's CPU/RAM/GPU/disk/network and top processes, the clock and calendar,
weather, exchange rates, now-playing media and (optionally) Claude usage. It fills the
monitor's work area, sits **behind** normal windows, never takes focus, and never covers the
taskbar or a dock.

> **Status: 0.1.0 is published.** Download `Amberpane-0.1.0-win-x64.zip` from the
> [releases page](https://github.com/luuucciiffeerr/Amberpane/releases/latest), unzip it
> anywhere and run `Amberpane.exe` - the build is self-contained, so no .NET runtime is
> needed. Or build it yourself in a couple of minutes; `tools/build-installer.ps1` turns it
> into a one-click MSI. The panel is in daily use on the machine it was written on, which is
> why the rough edges are named in the docs instead of being hidden.

![Amberpane in demo mode](docs/demo.png)

## What it does

| Area | Panels |
| --- | --- |
| Phone | battery and charging, connection state, Wi-Fi/Bluetooth/DND/ringer/torch, notifications with reply, a chat composer and the recent items the phone sent |
| PC | CPU, RAM, GPU, disk, network, temperatures, top processes by RAM and CPU, now playing |
| Info | clock, calendar (optional second calendar), optional weather, optional exchange rates |
| Extras | launcher tiles, pinned apps, optional AI-usage card, the [todo](docs/TODO.md) list |

Everything degrades honestly: a missing integration says so instead of showing a fake value.

## NectarLink, and the fork it pairs with

Amberpane is a companion to [NectarLink](https://github.com/thtbee/nectarlink). It reads the
phone's state over NectarLink's loopback API and never talks to the phone itself, so NectarLink
is the only part that ever needs to know about your device.

The chat composer prefers NectarLink's `POST /v1/chat` route, which sends a real message bubble
rather than a file. That route is not in upstream NectarLink yet, so this panel is paired with
the patched fork:

**[luuucciiffeerr/nectarlink](https://github.com/luuucciiffeerr/nectarlink)** - upstream
NectarLink plus the local-API chat route.

Everything else works against either build. Without the route the panel sends a `.txt` and says
so on the status line; [NectarLink patches](docs/NECTARLINK-PATCHES.md) records exactly what the
patch changes and how to re-apply it after an upstream update.

## Checks

Every claim in these docs has a command behind it. CI runs the ones that can run on a runner;
the window and panel ones need a desktop and are meant to be run before a release.

| Command | What it proves |
| --- | --- |
| `dotnet test` | 283 unit tests: preference clamps, layout presets, theme maths, to-do parsing, settings parity |
| `tools/ui-smoke.ps1` | every control on every surface is reachable and does something, in a throwaway profile |
| `tools/e2e-behind.ps1` | the panel stays behind another window, still answers a real click (the header buttons included), still takes typing |
| `tools/e2e-chat.ps1` | the chat route, and the `.txt` fallback against an older NectarLink |
| `tools/e2e-privacy.ps1` | mask, blur, off, and hide-on-lock against a fake NectarLink |
| `tools/e2e-zero-requests.ps1` | all widgets off really means zero HTTP requests |
| `tools/scrub-check.ps1` | no personal or regional values in tracked files |
| `tools/build-installer.ps1 -Verify` | the MSI carries the exact build it was made from |

`docs/UI-TEST-PLAN.md` is the plan behind the smoke test, including what it deliberately leaves
to a human.

## Test it without a phone

```powershell
powershell -File tools/e2e-chat.ps1 -Mode chat       # send a chat note to a stand-in API
powershell -File tools/e2e-chat.ps1 -Mode fallback   # older API: the .txt fallback
Amberpane.exe --demo --screenshot shot.png           # sample data, no personal content
```

## Documentation

- [Getting started](docs/GETTING-STARTED.md) - from the zip to a panel that shows your phone
- [Configuration](docs/CONFIGURATION.md) - every setting, file and command-line flag
- [Layout and form factors](docs/LAYOUT-AND-FORM-FACTORS.md) - wallpaper, floating, island,
  dock bar, presets, keep-clear zones
- [Motion](docs/MOTION.md) - levels, tokens, and the rules animations follow
- [Privacy](docs/PRIVACY.md) - everything stored, everything that leaves the PC
- [Troubleshooting](docs/TROUBLESHOOTING.md) - the three commands that answer most questions
- [Compatibility](docs/COMPATIBILITY.md) - Windows, NectarLink versions, deliberate limits
- [NectarLink patches](docs/NECTARLINK-PATCHES.md) - the upstream route the composer prefers,
  how to re-apply it after a NectarLink update, and what the panel does without it
- [The to-do panel](docs/TODO.md) - the todo CLI's list as a panel, why there is no "sync",
  and the one-click installs for its optional pieces
- [Adding a widget](docs/ADDING-A-WIDGET.md) - the ten-step recipe, for people and agents
- [Architecture](docs/ARCHITECTURE.md) - threads, data sources, performance rules
- [Decisions](docs/DECISIONS.md) - why each choice was made, and what it costs
- [Manual QA](docs/MANUAL_QA.md) - what a release must be checked against by hand
- [UI test plan](docs/UI-TEST-PLAN.md) - every control on every surface, driven and asserted
- [Contributing](CONTRIBUTING.md) - build, test, hard rules
- [Code of Conduct](CODE_OF_CONDUCT.md)
- [Security](SECURITY.md) - what is stored and where
- [Changelog](CHANGELOG.md)

## Requirements

- Windows 10 build 19041 (version 2004) or later, or Windows 11, x64
- [NectarLink](https://github.com/thtbee/nectarlink) installed and running, with its **local
  automation API** enabled and an agent token for this app (some panels need it; everything
  else degrades honestly when it is missing)
- .NET SDK only if you build from source (the released build is self-contained)

## Build

The earbuds widget is built on [SoundcoreDesk](https://github.com/luuucciiffeerr/SoundcoreDesk)
(MIT), which is **optional**: clone it next to this repository and the build picks it up;
without it everything else builds and the earbuds card says so.

```powershell
git clone https://github.com/luuucciiffeerr/Amberpane
cd Amberpane
git clone https://github.com/luuucciiffeerr/SoundcoreDesk   # optional, for the earbuds
dotnet build -c Release
dotnet publish Amberpane.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist
```

Or, for the one-click installer (needs Advanced Installer 23.7+):

```powershell
powershell -NoProfile -File tools/build-installer.ps1 -Verify
```

## Independence

Amberpane is an independent project. It is **not affiliated with or endorsed by** the
NectarLink project. "NectarLink" is the property of its authors; see their trademark policy.
Amberpane talks to NectarLink only over its loopback HTTP APIs and ships none of its assets.

## License

MIT - see [LICENSE](./LICENSE).
