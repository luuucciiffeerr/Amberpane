# Contributing

Thanks for looking. Amberpane is a Windows desktop app; the bar for a change is "it builds
with no warnings, the tests pass, and nothing the owner relies on regresses".

## Before you start

1. By taking part you agree to the [Code of Conduct](CODE_OF_CONDUCT.md).
2. Read `docs/ARCHITECTURE.md` and the hard rules below. New to the project?
   [Getting started](docs/GETTING-STARTED.md) shows what it is for.
3. Adding a card? Follow [Adding a widget](docs/ADDING-A-WIDGET.md) - it is written so an
   agent can walk it without asking anyone.
4. For anything larger than a small fix, open an issue first so the approach can be agreed.
5. Build: `dotnet build Amberpane.slnx -c Release`
6. Test: `dotnet test Amberpane.slnx -c Release`
7. Scrub: `powershell -File tools/scrub-check.ps1` (must print `clean`)

## Hard rules (a change that breaks one is rejected)

- **No VPN or network-stack changes.** Never touch WireSock/OpenVPN, routes, DNS, adapters or
  the router.
- The panel stays **behind** normal windows, has **no taskbar button**, and never covers the
  taskbar or a dock. No `WS_EX_LAYERED`/`WS_EX_TRANSPARENT` in wallpaper mode.
- **No fake data.** Unavailable is reported as unavailable. Only `--demo` is synthetic, and
  it is labelled.
- **No per-frame layout animation** and no new timer without a reason; use the shared
  tokens in `Motion.cs`.
- **Secrets never** go to plain text, source, or logs. Use `Secrets`.
- **No telemetry.**
- Irreversible or external actions (push, release, issue, PR, store submission) need the
  owner's explicit go.

## Style

- Conventional Commits (`feat(scope): ...`, `fix(scope): ...`, `docs: ...`).
- Prefer small, focused files; split a large code-behind file as you touch it.
- Comments explain *why*, not *what*. A comment that restates the code is noise.
- Every user-visible setting needs: a schema key, a control in Settings, a default, and a
  line in `docs/CONFIGURATION.md`.

## Verification you should run

```powershell
dotnet build Amberpane.slnx -c Release
dotnet test  Amberpane.slnx -c Release
powershell -File tools/scrub-check.ps1
powershell -File tools/e2e-chat.ps1 -Mode chat      # composer, no phone needed
powershell -File tools/e2e-chat.ps1 -Mode fallback
```

A UI change should come with a capture: `Amberpane.exe --demo --screenshot shot.png`.

## Sign-off

When the project accepts pull requests, commits must carry a DCO sign-off
(`git commit -s`) certifying you wrote the change or have the right to submit it.
