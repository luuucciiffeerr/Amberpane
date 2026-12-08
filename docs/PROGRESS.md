# Progress log

Newest first. One entry per phase/commit of substance: what was done, what was verified,
what is next.

## 2026-12-08 - M1: secondary calendar is a setting

- `CalendarPrefs.Secondary` (`none` | `persian`) now drives both the Jalali line under the
  clock and the five-day strip; `none` shows Gregorian days and a Gregorian month title
  instead of leaving the card half-empty. Unknown values fall back to Gregorian.
- `docs/CONFIGURATION.md` documents every key, the off-by-default rule and the data that
  leaves the PC per provider.
- Verified on this machine with the personal overlay set in
  `%LOCALAPPDATA%\Amberpane\prefs.json` (weather, tgju rates, persian calendar): the panel
  renders exactly like the private build - same slot on the second monitor, the weather
  card, USD/EUR in toman, the Azar 1405 strip - while the repository itself contains none
  of those values.
- Next: baseline capture (layout rects, idle CPU, screenshots), then the settings window.

## 2026-12-08 - M1: opt-in integrations instead of hard-coded regional values

- Weather, exchange rates, the AI-usage endpoint and the secondary calendar are now
  settings (`prefs.json` > `weather` / `rates` / `calendar`), all **off by default**, and
  the cards say so honestly instead of showing a stale personal city or feed.
- `WebInfo` is provider-neutral: parameterised Open-Meteo forecast, an Open-Meteo
  geocoding search for the future location picker, and `RatesAsync` returning rows for
  either the tgju feed (rial -> toman, day change) or ECB reference rates through
  frankfurter.dev (base currency, two quote currencies, previous-published-day change).
- The rates card renders any provider's rows: money without decimals, FX quotes at three
  or four, change as a percentage (or an absolute delta when the provider gives no
  percentage).
- `AppData` is the single authority for the data folder and performs a **copy** migration
  from the legacy folder on first run (source untouched, `migrated-from.txt` marker).
- `tools/scrub-check.ps1` + `tools/scrub-patterns.txt`: CI-ready check that fails when
  personal or machine-specific text appears in tracked files (clean on this tree).
- Verified: `dotnet build -c Release` 0 errors (one pre-existing WFAC010 analyzer warning);
  `scrub-check` exit 0.
- Known gap: `CalendarPrefs` is declared but the Jalali date and five-day strip still
  render unconditionally; the Settings UI that edits these values is Phase 5.

## 2026-12-08 - M0: repository created

- Backup of the private tree: `backups/NectarWidget-src-2026-12-08_1425.zip` (70.4 MB,
  33 entries, includes the working `dist\NectarWidget.exe`) and
  `backups/NectarWidget-userdata-2026-12-08_1425.zip` (prefs + logs).
- Public tree created at `C:\github\Amberpane` from the private source, with
  `NectarWidget` -> `Amberpane` renamed (23 files); `dotnet build -c Release` succeeds,