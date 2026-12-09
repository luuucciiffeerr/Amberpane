# Install

## From the MSI

`Amberpane-<version>-x64.msi` installs the same self-contained build into
`%ProgramFiles%\Amberpane`, adds a Start Menu shortcut, and registers an entry in **Apps &
features** so uninstalling is the usual one click. The package is x64 only and elevates
once, because it writes to Program Files; the application itself never needs admin, and
uninstalling leaves your data in `%LOCALAPPDATA%\Amberpane` alone (delete that folder to
remove settings too).

It is built from `installer/Amberpane.aip` with `tools/build-installer.ps1`; the zip below
is still produced for anyone who would rather not install anything.

## From a release archive

1. Download `Amberpane-<version>-win-x64.zip` and its `SHA256SUMS.txt`.
2. Check the hash: `Get-FileHash .\Amberpane-<version>-win-x64.zip -Algorithm SHA256` must
   match the line in `SHA256SUMS.txt`.
3. Unzip anywhere (for example `%LOCALAPPDATA%\Programs\Amberpane`). There is no installer:
   the build is self-contained and needs no .NET runtime.
4. Run `Amberpane.exe`.

Windows may show a SmartScreen warning for an unsigned build. Choose "More info" then
"Run anyway", or build from source and run your own binary.

## First run

- The panel fills a monitor's work area and stays behind normal windows. It never takes
  focus and has no taskbar button; use the tray icon to show, hide, pin on top, open
  settings or exit.
- On a fresh profile it asks for nothing: weather and rates are **off** until you choose a
  location/provider in Settings, and daily-use data sources start off.
- To connect your phone, install [NectarLink](https://github.com/thtbee/nectarlink), pair the
  phone, and enable its **local automation API**. Amberpane reads the token from
  NectarLink's own data folder; it does not ask you to paste one.

## Start at sign-in (optional)

```powershell
powershell -File install-autostart.ps1          # a shortcut in your Startup folder
powershell -File install-autostart.ps1 -Task    # also a scheduled task
powershell -File install-autostart.ps1 -Remove  # undo
```

## Data and uninstall

Everything lives in `%LOCALAPPDATA%\Amberpane` (`prefs.json`, `settings.json`,
`secrets.dat`, logs, `outbox`). Deleting the unzipped folder and that data folder removes
the app completely. Nothing is written to Program Files and no service is installed.

## Command line

| Flag | Effect |
| --- | --- |
| `--settings` | Open settings on start |
| `--fresh-profile <dir>` | Use `<dir>` as the data folder for this run |
| `--reset-settings` | Move preferences aside (to `.bak`) and start from defaults |
| `--safe-mode` | No integrations, no motion |
| `--demo` | Sample data with a DEMO badge |
| `--screenshot <png>` | Render the window once and exit |
| `--version` | Print the version (redirect stdout to capture it) |
