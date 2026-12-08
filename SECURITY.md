# Security

## Reporting

Please report a vulnerability privately to the maintainers (open a draft security advisory
on the repository, or contact the owner listed there) rather than in a public issue. Include
the version, the steps, and what you expected to happen.

## What Amberpane stores

- `prefs.json` / `settings.json`: preferences and window placement. No tokens.
- `secrets.dat`: values encrypted with **DPAPI for the current Windows user** (today, the
  optional AI-usage token). A copied file is useless on another account or machine.
- `events.log` / `widget.log`: application events. Tokens are never written; notification
  text is only logged where the code says so (titles are trimmed).

## Network behaviour

- Talks only to `127.0.0.1` (NectarLink) and, when an integration is explicitly configured,
  the configured weather/rates/AI-usage endpoints.
- No telemetry, no analytics, no crash upload.
- `--safe-mode` and `--demo` set `App.NetworkOff`, which prevents every fetch.

## Scope

Amberpane is a client of NectarLink's local API. Bugs in NectarLink itself are out of scope
here; report those to the NectarLink project.
