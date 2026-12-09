# The installer project

`Amberpane.aip` is an Advanced Installer 23.7 package (x64 MSI). It is tracked so the
installer is reviewable and reproducible; the built `.msi` is not (it is large, and it is a
release artefact).

Build it:

```powershell
powershell -NoProfile -File tools/build-installer.ps1 -Verify
```

`-Verify` publishes the single-file build, builds the MSI, then performs an
*administrative* install into a temp folder - an extraction, not an installation - and
fails unless the extracted `Amberpane.exe` is byte-identical to the one just published.
That is how "the package contains what we built" is proven without touching the machine.

## What the package does

| | |
| --- | --- |
| Installs to | `%ProgramFiles%\Amberpane` |
| Adds | a Start Menu shortcut ("Amberpane") |
| Registers | an entry in Apps & features, with the project and releases URLs |
| Elevates | once, because Program Files is machine-wide |
| Leaves alone | `%LOCALAPPDATA%\Amberpane` (prefs, logs, secrets) - uninstalling keeps them |

The application itself never needs admin: it writes only to your profile, and it starts at
sign-in through `install-autostart.ps1` (a Startup shortcut in your own profile), which the
installer deliberately does **not** do for you.

## Known gaps, stated rather than hidden

- **Not signed.** The MSI and the exe are unsigned, so Windows will warn on first run.
- **x64 only.** Same as the release zip. The package sets the x64 summary bit; an ARM64 build
  would need its own project.
- **The icon is extracted from the exe.** `ARPPRODUCTICON` points at `amberpane.exe`, so the
  Apps & features entry can never disagree with the app - which also means changing the icon
  is a matter of regenerating `assets/icon/amberpane.ico` (`tools/icon/build-icon.ps1`) and
  rebuilding both.
