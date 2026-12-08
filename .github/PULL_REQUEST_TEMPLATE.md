## What this changes

<!-- One paragraph: the problem, then the fix. -->

## How it was verified

<!-- Commands run and what they printed, e.g. dotnet test (93 passed), scrub-check (clean),
     e2e-chat PASS. For anything that moves or polls, include the idle measurement. -->

-

## Checklist

- [ ] `dotnet build Amberpane.slnx -c Release` - 0 warnings
- [ ] `dotnet test Amberpane.slnx -c Release` - all green
- [ ] `powershell -File tools/scrub-check.ps1` - clean (no personal or machine data)
- [ ] Settings changed: `docs/CONFIGURATION.md` updated (the parity test checks this)
- [ ] Behaviour or layout changed: a `--demo` screenshot attached, never real data
- [ ] Anything that animates or polls: idle CPU reported with the documented method
- [ ] No new outbound host without a line in `docs/PRIVACY.md`
