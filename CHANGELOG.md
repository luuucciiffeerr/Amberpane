# Changelog

All notable changes are recorded here. The format follows Keep a Changelog and the project
uses Semantic Versioning once it ships.

## [Unreleased]

### Fixed
- The header buttons answer a real mouse click again in every canvas preset. The custom layout
  surface - the `Viewbox`/`Grid`/`Canvas` stack above the header - carried a transparent
  background, and in WPF a transparent brush still paints a hit-test surface, so Settings,
  To-do and NectarLink were covered by something invisible that answered the mouse instead of
  them. The cards carry their own backgrounds, so the surface between them needs none.
  `tools/e2e-behind.ps1` now clicks the header for real, so this cannot come back unseen.
- The panel no longer opens on its built-in hue when no phone has reported yet. The first
  paint wears the accent set in Settings - and the built-in hue only when none was ever set -
  so a panel whose accent is blue no longer opens green until a phone connects, which read as
  a different application having started. A phone that goes away hands the accent back the
  same way, and `theme:` in the log now records the hue.

## [0.1.0] - 2026-12-09

The first release: the panel as it is used every day, published so it can be installed without
building it.

### Added
- An application icon, drawn from the panel's own mark (`tools/icon/build-icon.ps1`): the
  executable, all three windows, the tray and the installer now share one identity instead of
  a generic icon.
- A one-click installer (`installer/Amberpane.aip`, built by `tools/build-installer.ps1`),
  which installs into `%ProgramFiles%\Amberpane`, adds a Start Menu shortcut and an Apps &
  features entry. `-Verify` proves the package carries the exact build it was made from.
- The to-do window's title bar follows the theme, so it is no longer a bright bar on a dark
  panel; Settings and To-do share one helper for it.
- Appearance settings for the background paint (wash, flat, deep) and the shared card corner
  radius, both live and both asserted in `AppearanceLookTests`.
- `tools/ui-smoke.ps1` and `docs/UI-TEST-PLAN.md`: every control on every surface is driven in
  a throwaway profile and has to produce an observable result.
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
- The About page links the project and the patched NectarLink fork it pairs with.

### Fixed
- The four in-panel dialogs expand from the right rail again instead of covering the phone
  column, and the profile menu's close button has an accessible name.
- "Clear all" no longer reports "Cleared 2 notifications." when every dismissal failed.
- Demo and safe mode no longer open your real NectarLink.
- The music transport buttons carry accessible names instead of a bare glyph.
