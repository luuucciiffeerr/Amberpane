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

> **The owner's own component.** LibertyDesk is written by the owner of this project for his
> personal use, and he has authorised its use here (decision D13), so it is not a
> third-party dependency and carries no third-party terms. Whether LibertyDesk itself is
> ever published with a LICENSE file is his separate decision; Amberpane simply uses the
> library he wrote.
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
