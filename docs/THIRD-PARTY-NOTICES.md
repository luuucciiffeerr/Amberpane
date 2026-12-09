# Third-party notices

Amberpane is MIT-licensed (see `LICENSE`). It links only against the platform:

| Component | License | Use |
| --- | --- | --- |
| .NET 10 / WPF / Windows Forms (Microsoft) | MIT | Runtime and UI framework |
| Windows APIs (PDH, DWM, user32, NVML when present) | OS / vendor | Metrics, window behaviour, GPU |

## Source dependency: SoundcoreDesk.Core

The earbuds widget is built on **SoundcoreDesk.Core**, the Soundcore Bluetooth protocol
library from [SoundcoreDesk](https://github.com/luuucciiffeerr/SoundcoreDesk) - an
unofficial Windows client for Soundcore earbuds, written by the same author as this
project. It is referenced as a **project reference** (source, built with the app), not as a
NuGet package, so no package asset is redistributed on its own.

| Component | License | Use |
| --- | --- | --- |
| [SoundcoreDesk](https://github.com/luuucciiffeerr/SoundcoreDesk) - `SoundcoreDesk.Core` | MIT | Bluetooth discovery and the Soundcore packet protocol for the earbuds widget |

> **MIT, by the author of this project.** Copyright (c) 2026 Ali Abroudoust. The full
> permission notice is in that repository's `LICENSE` and is reproduced below, as MIT
> requires when a copy is distributed.

```text
MIT License

Copyright (c) 2026 Ali Abroudoust

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
>
> **The dependency is optional at build time.** `Directory.Build.props` looks for the
> project in three places - a sibling `SoundcoreDesk` checkout, the author's own layout,
> and the older `LibertyDesk` checkout it was renamed from - and defines `SOUNDCOREDESK`
> only when it finds one. A clone without it (and CI) builds without the earbuds radio code
> and the card reads "Not built into this copy." MIT is satisfied either way: with the
> dependency, this file carries the permission notice above; without it, no copy is made.

## Optional download: todo

The to-do panel edits the data file of **todo**, a small CLI task manager by the same author
([github.com/luuucciiffeerr/TODO](https://github.com/luuucciiffeerr/TODO), MIT). Its files are
**not** shipped with Amberpane and are not on the build path: the panel reads and writes the
data file directly, so nothing of that project is needed to build or run this one. Its scripts
are downloaded only when someone presses *Install* in **Settings > To-do**, into a folder they
choose, and they remain under that project's own MIT licence and copyright notice.

## Original artwork: the pixel cat

The pixel cat in `assets/cat/` is original work made for this project and is covered by
this repository's MIT licence, like the code. It is authored as text grids
(`assets/cat/*.txt`, one character per pixel) beside a palette file, and `cat.png` is
generated from them by `tools/sprites/build-sprites.ps1` - so the art is diffable,
recolourable and reproducible from committed source instead of being an opaque binary.
Nothing in it is derived from another sprite set, a game, or an icon font.

The test project uses:

| Component | License | Use |
| --- | --- | --- |
| xunit / xunit.runner.visualstudio | Apache-2.0 | Tests only |
| Microsoft.NET.Test.Sdk | MIT | Tests only |

NectarLink is a separate project and is **not** bundled. Amberpane talks to it over loopback
HTTP and ships none of its assets, icons or code. "NectarLink" is the property of its
authors; see their trademark policy.
