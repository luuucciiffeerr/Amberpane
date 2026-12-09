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

> **Status: source published, pre-1.0.** There are no release binaries yet - the build
> instructions below produce one in a couple of minutes. The panel is in daily use on the
> machine it was written on, which is why the rough edges are named in the docs instead of
> being hidden.

![Amberpane in demo mode](docs/demo.png)

## What it does

| Area | Panels |
| --- | --- |
| Phone | battery and charging, connection state, Wi-Fi/Bluetooth/DND/ringer/torch, notifications with reply, a chat composer and the recent items the phone sent |
| PC | CPU, RAM, GPU, disk, network, temperatures, top processes by RAM and CPU, now playing |
| Info | clock, calendar (optional second calendar), optional weather, optional exchange rates |
| Extras | launcher tiles, pinned apps, optional AI-usage card, the [todo](docs/TODO.md) list |

Everything degrades honestly: a missing integration says so instead of showing a fake value.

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

## Independence

Amberpane is an independent project. It is **not affiliated with or endorsed by** the
NectarLink project. "NectarLink" is the property of its authors; see their trademark policy.
Amberpane talks to NectarLink only over its loopback HTTP APIs and ships none of its assets.

## License

MIT - see [LICENSE](./LICENSE).
