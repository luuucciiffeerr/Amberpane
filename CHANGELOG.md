# Changelog

All notable changes are recorded here. The format follows Keep a Changelog and the project
uses Semantic Versioning once it ships.

## [Unreleased]

### Added
- Phone panel: battery, connection state, Wi-Fi/Bluetooth/DND/ringer/torch toggles.
- Notifications with reply and dismissal; gentle one-pulse notification flash.
- Composer that sends a real chat note through `POST /v1/chat`, with an honest `.txt`
  fallback for older NectarLink builds.
- PC panel: CPU/RAM/GPU/disk/network sparklines, temperatures, top processes, now playing.
- Clock/calendar, optional weather, optional exchange rates, optional AI usage.
- Settings window with Integrations, Layout, Appearance, Feedback and About pages; live,
  debounced apply.
- `--demo`, `--safe-mode`, `--screenshot`, `--fresh-profile`, `--reset-settings`,
  `--dump-layout`, `--version`.
- DPAPI secret storage; unknown settings keys preserved across saves.
- Automated composer test (`tools/e2e-chat.ps1`) and an xunit test project.
- CI workflow: build, tests, scrub check, demo screenshot artifact.
- Privacy page; notification titles are redacted from the log by default.
- General page: start with Windows (per-user shortcut) and copy diagnostics.
- One motion system (`Motion.cs`) with reduced-motion support.
