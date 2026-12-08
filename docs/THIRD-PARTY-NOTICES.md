# Third-party notices

Amberpane is MIT-licensed (see `LICENSE`). It links only against the platform:

| Component | License | Use |
| --- | --- | --- |
| .NET 10 / WPF / Windows Forms (Microsoft) | MIT | Runtime and UI framework |
| Windows APIs (PDH, DWM, user32, NVML when present) | OS / vendor | Metrics, window behaviour, GPU |

No third-party NuGet package ships with the application. The test project uses:

| Component | License | Use |
| --- | --- | --- |
| xunit / xunit.runner.visualstudio | Apache-2.0 | Tests only |
| Microsoft.NET.Test.Sdk | MIT | Tests only |

NectarLink is a separate project and is **not** bundled. Amberpane talks to it over loopback
HTTP and ships none of its assets, icons or code. "NectarLink" is the property of its
authors; see their trademark policy.
