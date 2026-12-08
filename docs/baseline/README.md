# Baseline

Regression yardsticks captured on 2026-12-08 from the build that was running before the
productisation work, on the owner's machine (Ryzen 7 5800H, 31.4 GB, RTX 3070 Laptop,
Windows 11 Pro; second monitor 1600x900, its work area smaller by the shell's dock).

| Artefact | What it is |
|---|---|
| `layout.json` | every card rectangle (device-independent pixels) plus the live palette, written by `--dump-layout` |
| `inventory.md` | hosts contacted, timers, files written, processes started |

Screenshots are kept in `private/baseline/` (gitignored): they show real phone names and
notifications, and no personal content ships in this repository.

## Numbers

Measured with `tools/measure-idle.ps1` (60 s window, 30 s warmup, normalised by 16 logical
cores), one build at a time and nothing else started by the test.

| Build | Idle CPU (avg) | Peak (1 s) | Working set | Handles | Threads |
|---|---|---|---|---|---|
| `net8.0` baseline | 0.97 % | 1.38 % | 258 MB | 1449 | 47 |
| `net10.0` retarget | 0.98 % | 1.62 % | 266 MB | 1481 | 48 |

Acceptance rule for later phases: idle CPU within **+0.3 points** of the baseline, and no
growth in handles/GDI over a soak.
