# Third-party notices

Amberpane is MIT-licensed (see `LICENSE`). It links only against the platform:

| Component | License | Use |
| --- | --- | --- |
| .NET 10 / WPF / Windows Forms (Microsoft) | MIT | Runtime and UI framework |
| Windows APIs (PDH, DWM, user32, NVML when present) | OS / vendor | Metrics, window behaviour, GPU |

## Source dependency: LibertyDesk.Core

The earbuds widget is built on **LibertyDesk.Core**, the Soundcore Bluetooth protocol
library from the owner's companion app `LibertyDesk`. It is referenced as a **project
reference** (source, built with the app), not as a NuGet package, so no package asset is
redistributed on its own.

> **License: unknown.** The LibertyDesk repository contains no LICENSE file as of
> 2026-12-08, so no terms can be stated here. Until the owner supplies them, Amberpane must
> not be published in any form that includes this dependency (release binary or source
> copy). Local development, testing and the owner's own use are unaffected. This is tracked
> as decision D13 in `DECISIONS.md`.
>
> **The dependency is optional at build time.** `Directory.Build.props` looks for the
> sibling `LibertyDesk.Core` project and defines `LIBERTYDESK` only when it is there; a
> clone without it (and CI) builds without the earbuds radio code, and the card reads
> "Not built into this copy." Amberpane itself can therefore be published; shipping the
> earbuds feature is what waits on the license above.

The test project uses:

| Component | License | Use |
| --- | --- | --- |
| xunit / xunit.runner.visualstudio | Apache-2.0 | Tests only |
| Microsoft.NET.Test.Sdk | MIT | Tests only |

NectarLink is a separate project and is **not** bundled. Amberpane talks to it over loopback
HTTP and ships none of its assets, icons or code. "NectarLink" is the property of its
authors; see their trademark policy.
