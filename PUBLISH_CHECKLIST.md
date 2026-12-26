# Publish checklist

The Definition of Done from `private/PUBLISH_MASTER.md`, section 17, with the current
state and the evidence. Updated as phases close.

Legend: **[x]** done and verified · **[~]** mostly done, the gap is named · **[ ]** not done.

## Done

- [x] **D1-D7 settled and logged** - decisions D0 to D14 in `docs/DECISIONS.md`; name
      collision checks recorded in D1 (GitHub, NuGet, winget). *The Microsoft Store name
      check is only needed if a Store listing is ever attempted.*
- [x] **No personal or regional values in tracked files** - `tools/scrub-check.ps1` runs in
      CI and prints `clean`; secrets are DPAPI-protected in `secrets.dat` and a test proves a
      token is in neither `prefs.json` nor an export. The scrub tool caught a real leak while
      this was being written (a personal city name in the docs), and the audit that followed
      removed three more: the accent hue (now a setting, with the owner's colour in his own
      untracked prefs), the launcher sites that shipped his three as factory defaults (now
      none), and the tracked pattern list that named what it was looking for (private
      patterns moved to the gitignored `private/scrub-extra.txt`). History was rewritten and
      force-pushed so the values are not readable in `git log` either, and the whole history
      was re-scanned afterwards. A double-encoded degree sign in the XAML, reported by the
      owner as looking like a typo, was fixed in the same pass.
- [x] **net10.0-windows, warnings as errors, tests green** - 0 warnings and 93/93 tests in
      both build variants (with and without SoundcoreDesk.Core).
- [x] **Classic reproduces the original layout** - 17/17 rectangles match the preset table
      from the real dump, and a settings file from before modes existed computes the exact
      rectangle the old code did (test + dump on the machine).
- [x] **Four form factors** - wallpaper, floating, island and dock verified at 100 % and
      150 % on two real monitors, with a live-cursor hover test for the island and an
      end-to-end click test in floating mode. Wallpaper still obeys every hard rule: work
      area only, behind windows, no taskbar entry, never topmost by default. *Vertical edges
      for the bar and island are deferred with the reason recorded in D14.*
- [x] **The panel is the most background window** - `WS_EX_NOACTIVATE` while it is not
      topmost, so a click answers the control under the pointer without activating (and so
      without rising over whatever else lives on that monitor); a click into a text box is
      the one case that takes the foreground, and it gives it back when the box is left.
      `tools/e2e-behind.ps1` proves the four cases against a stand-in window.
- [x] **Size and placement configurable** - monitor, anchor, offsets, three size modes,
      margin, keep-clear zones and per-monitor remembered rectangles, all unit-tested.
- [x] **Repo health files** - issue forms (bug, feature, widget), pull request template,
      CODEOWNERS, dependabot, code of conduct, and CI covering build, tests, scrub, links
      and the composer end-to-end.
- [x] **Release dry-run** - `tools/package-release.ps1` produces
      `Amberpane-0.1.0-win-x64.zip` (72.4 MB) and `SHA256SUMS.txt`, uploads nothing, and
      says whether the earbuds dependency is in the build.
- [x] **Release workflow on tags** - `.github/workflows/release.yml` runs only for a pushed
      `vX.Y.Z` tag (no schedule, no branch): it builds a self-contained single file **and** a
      framework-dependent zip from the tag, writes `SHA256SUMS.txt` and attaches both to the
      release. Pushing a tag is the owner's go, which is exactly the gate (documented in the
      workflow's own header).
- [x] **CI covers hygiene, not just the build** - `dotnet format --verify-no-changes`
      (the repository is format-clean; the 17 files it touched are the only ones), a
      **gitleaks** scan of every commit (`fetch-depth: 0`, the same allowlist used locally),
      `tools/check-notices.ps1` (every dependency must be named in
      `THIRD-PARTY-NOTICES.md`) and a **CycloneDX SBOM** uploaded as an artifact.
      *Gap, handed over: a pixel-level golden regression per preset. The geometry is covered
      by the preset table and `--dump-layout`, and CI uploads a demo screenshot as
      evidence, but a pixel golden needs a fixed DPI/GPU runner and demo fixtures per
      preset - committing PNGs that only match one machine would be a test that fails for
      the wrong reason.*
- [x] **`docs/MANUAL_QA.md`** - the owner's checks, including the earbuds, the four form
      factors and the settings actions.
- [x] **One-click installer** - `installer/Amberpane.aip` is an Advanced Installer 23.7
      project (x64 MSI) built by `tools/build-installer.ps1`. It installs the same
      self-contained build into `%ProgramFiles%\Amberpane`, adds a Start Menu shortcut and
      an Apps & features entry, elevates once, and leaves `%LOCALAPPDATA%\Amberpane` alone on
      uninstall. `-Verify` performs an *administrative* install into a temp folder - an
      extraction, not an installation - and fails unless the extracted `Amberpane.exe` is
      byte-identical to the build just published, so "the package contains what we built" is
      proven rather than assumed. The built package is 74.7 MB and its hash is printed. The
      package icon is extracted from the installed `amberpane.exe`, so the Apps & features
      entry, the shortcut, the window and the tray all show the same mark. *Remaining gaps,
      stated in `installer/README.md`: the package is unsigned, and it is x64 only.*
- [x] **One icon, everywhere** - `assets/icon/amberpane.ico` is generated by
      `tools/icon/build-icon.ps1` from the panel's own palette (an ink "A" on the accent
      square), in nine sizes from 16 to 256. It is the executable's icon
      (`ApplicationIcon`), the WPF `Window.Icon` of all three windows, the tray icon (read
      back from the running exe, so it cannot drift) and the package icon. Before this the
      exe, the tray and the shortcut all showed generic Windows icons.
- [x] **Linux (Debian/Ubuntu) verdict** - written into `docs/COMPATIBILITY.md`: this is a
      port, not a build target. The numbers are measured (4 XAML files, 24 of 56 source
      files on `System.Windows`, 58 `DllImport`s, `PerformanceCounter`/DPAPI/registry
      standing in for `/proc`/Secret Service/`$PATH`) and NVML does carry over - but the
      decisive blocker is the window contract: no reliable "behind everything, never
      activates" on Wayland, and only an approximation on X11. The sane route, if it is ever
      wanted, is an Avalonia shell over the toolkit-free core as its own project.
- [x] **Every control on every surface is driven** - `tools/ui-smoke.ps1` walks the panel,
      all 13 Settings pages, the To-do window and the four in-panel overlays in a throwaway
      profile (`--fresh-profile --demo --nectar-dir --todo-file`, with the real prefs.json
      and real to-do file hashed before and after), asserts that each control is reachable
      and that each flow leaves an observable result, and fails on a control that swallows a
      click. It found three real defects on its first pass, all fixed: the profile menu's
      close button had no accessible name, "Clear all" said "Cleared 2 notifications." when
      every dismissal had failed, and the phone toggles left no trace in the log. The four
      in-panel overlays now all expand from the right rail - a centred version had put them
      over the phone column, and the test asserts `left edge > panel midpoint` for each.
      Last run: **0 failed, 1 skipped, 82 passed** (the skip is the chat Reply composer,
      which the demo data does not build). The plan it implements is
      `docs/UI-TEST-PLAN.md`.

## Mostly done

- [x] **All widgets behind the widget contract** - `WidgetProviders.cs` makes every catalog
      widget declare the provider it switches off (or that it is display-only), and
      `WidgetProvidersTests` fails if a new card declares neither. Every stage now asks
      before it works: phone poll, timeline, AI usage, browser-profile scan, the metric
      sampler and the process pass. `tools/e2e-zero-requests.ps1` proves it from outside -
      all 18 widgets off means **0 HTTP requests** to NectarLink, defaults means 8, so the
      zero is the gate and not a broken probe.
- [x] **Settings window** - search, revert (per row and whole window), export/import,
      live apply, and the Motion, Shortcuts and Advanced pages are in; both parity tests
      are green: docs-to-model, and model-to-control (`SettingsUiParityTests` reflects
      every settable key and fails if the settings window does not reference it, with each
      exception listed and its reason - it found two unreachable keys and added rows for
      them). The matrix now covers the parts that change what the panel *does*: received
      item count and poll seconds, process refresh and icons, metric sample period, weather
      and rates refresh, plus the cat and privacy rows. Every one of them drives the code
      that uses it, and each is clamped so a hand-edited file cannot spin a timer
      (`PrefClampTests`, 19 tests). The purely visual half is in as well: the
      light/dark/system theme, the background paint (wash, flat, deep) and the shared card
      corner radius join the font stack, tabular figures, content opacity and the accent
      colours. The look knobs are pure functions of (mode, colours) in `PanelBackground`, so
      they are asserted in `AppearanceLookTests` (21 tests) rather than eyeballed, and the
      round trip is driven end to end by the UI smoke test (it switches Background to deep
      and back and checks the isolated prefs both times). *Density and UI scale are
      deliberately not shipped - a fixed-size wallpaper has nothing to redistribute and a
      scale transform would clip or letterbox the measured presets. The reasoning is D25.*
- [~] **"Open NectarLink"** - located by process, registry, shortcut or install folder,
      launched or focused, honest when not installed; a button on the panel, an entry in the
      tray, and a global hotkey of its own (empty by default, refused with a message rather
      than stolen when another program has it - registration proven in the log for both
      combinations). One method, `OpenNectar()`, is what the button, the tray and the hotkey
      all end at. On a machine without NectarLink the tooltip says so before the click and
      the click opens the download page instead of failing.
- [x] **Notification flash** - one soft pulse, burst coalescing, DND and fullscreen
      suppression, reduced-motion path and a Preview button, with the trigger rules extracted
      into `FlashTrigger` and tested: first-poll seed, nothing arrived, the switch, DND,
      Windows animations, fullscreen, network off, cooldown coalescing, and the clamp that
      stops a hand-edited zero cooldown from becoming a strobe (12 tests).
- [~] **Motion system** - tokens in one place, level and speed gating, reduced-motion
      behaviour, the full catalogue (enter, hover lift, press, number tween, ring sweep,
      skeleton, cross-fade, layout settle, toggle thumb) implemented through helpers with
      their decisions tested, the idle gate measured (0.85 % against a 0.94 % baseline);
      the animated second accent was later removed at the owner's request (D27; its stepped
      band measured 1.06 % and its storyboard version 3.75 %, D21), leaving the static
      per-launch random aurora with no background timer
      the 60-second soak passed: twelve animation bursts fired through
      `--soak-animations`, GDI 62 -> 62, user objects +1, handles -18, memory +9 MB, so
      nothing accumulates (two runs, both green). The catalogue is **wired where it has a
      place**: cards lift on hover, buttons press, a new received row enters from below, and
      the phone's battery ring sweeps its dash instead of rebuilding an arc on every poll.
      Both the hover and the press were verified against the running panel (a moved card in
      the pixels, a `ScaleTransform` on the button), and wiring them found two real bugs
      (below). `NumberTween`, `SkeletonShimmer`, `CrossFadeSlide`, `LayoutSettle` and
      `ToggleThumb` are implemented and tested but have no call site yet - they are there
      for the controls that will need them, not decoration.
- [~] **Pixel cat** - drawn from the sprite sheet in `assets/cat/` (text grids, palette,
      generator, contact sheet, 8 frames at 24x24), whole-pixel scaling from the monitor
      scale, a tested schedule for sit/nap/walk, stands down in full screen and in the
      island and dock, and on/off, size, speed and behaviour settings that all apply live
      (off = zero cat pixels in the frame; the behaviour rates are pure functions in
      `CatAnimation`, so patrol=never-sits and quiet=sits-more are tests rather than
      vibes). *Gap: the owner's review of the contact sheet.*
- [~] **Docs** - getting started, configuration, layout, motion, privacy, troubleshooting,
      compatibility, architecture, adding a widget, contributing, security, decisions,
      progress, manual QA, changelog, code of conduct. The settings tables in
      `CONFIGURATION.md` are now **generated from the schema** (40 keys in prefs.json, 22 in
      settings.json) and a test fails when they are stale; `AMBERPANE_WRITE_DOCS=1 dotnet
      test` rewrites them.
- [x] **Deliverables** - this checklist, the manual QA list, and both drafts for the
      NectarLink project (a Discussion post and an issue, with the DCO note) exist in
      `private/DRAFTS.md`. Nothing has been posted: posting is the owner's call.

## Open

- [x] **First-run connection checklist** (plan 6.0) - `MainWindow.Checklist.cs` checks five
      things live (installed, running, token, local API, phone online), says plainly what is
      missing and offers a fix button per row; opens once on a first run where something is
      wrong and re-runs from Settings -> Integrations. Captured in both states: with
      NectarLink 4/5 green with the phone honestly offline; with an empty data folder the
      token and API rows fail with "NectarLink data folder missing".
- [x] **Privacy mode and hide-on-lock** - `Privacy.cs` decides how phone text is drawn
      (`off` / `blur` / `mask`), applied at the one place notification bodies and chat
      notes are built; `HideOnLock` (on by default) answers `WM_WTSSESSION_CHANGE` on the
      existing window hook. `tools/e2e-privacy.ps1` proves all six cases against the fake
      NectarLink: mask draws bullets and not the note, off draws the note, blur leaves the
      string intact while its pixels lose 84% of their edge energy, lock hides and unlock
      restores with both logged, `HideOnLock:false` ignores the lock, and a panel the user
      had hidden stays hidden across a lock/unlock.
- [x] **Full-history secret scan** (gitleaks) - 38 commits, **no leaks**, exit 0, with a
      narrow `.gitleaks.toml` allowlist for the one rule that fires on `WebInfo.cs`
      (`var keys = new[] { prefs.TgjuKey1 ... }` read as a credential; those are tgju feed
      field names published as defaults in CONFIGURATION.md). The allowlist names the rule
      and the file, so a real key anywhere else still fails the scan.
- [x] **CI on a real remote** - the repository is public and the workflow ran on the push
      that created it: **build success** on `main` (0 warnings, tests, scrub, links and the
      composer end-to-end), plus six dependabot PR builds, all green.
- [x] **The "add a widget" acceptance run** - a fresh agent session given only
      `docs/ADDING-A-WIDGET.md` produced `pc-battery` in one pass: 13 files, 0 warnings,
      134 tests green at the time, scrub clean, e2e-chat PASS, the layout dump matching the
      preset table card for card, and off-means-off shown by a log with no battery lines and
      `visible=False` in two presets. It also reported seven places the guide was wrong or
      silent (see `docs/ADDING-A-WIDGET.md` and PROGRESS); the guide was fixed, not the run.
- [ ] **Owner QA** - everything in `docs/MANUAL_QA.md`. It is now a live check rather than
      a staged one: the panel in his Startup folder is this build with his data (D19), so
      anything wrong shows up in daily use.

## Go gates

**Published on 2026-12-09 with the owner's explicit go:** the repository is public at
[github.com/luuucciiffeerr/Amberpane](https://github.com/luuucciiffeerr/Amberpane), MIT, and
his own panel now runs this build (D19).

**v0.1.0 is the first release** (2026-12-09). The tag `v0.1.0` follows
`.github/workflows/release.yml`: it builds and tests from the tag on a hosted runner and
attaches three files - `Amberpane-0.1.0-win-x64.zip` (self-contained, 74.7 MB),
`Amberpane-0.1.0-win-x64-framework.zip` (6.6 MB, needs the .NET 10 desktop runtime) and
`SHA256SUMS.txt`. `tools/package-release.ps1` and `tools/build-installer.ps1` produce the same
binaries locally, which is how the MSI is made: `installer/Amberpane-SetupFiles/Amberpane.msi`
is **not** attached to the release, because Advanced Installer is commercial and a hosted
runner cannot build it - attaching it is a manual drag onto the release page.

Still true and unchanged: **nothing has been posted to the NectarLink project** (the two
drafts in `private/DRAFTS.md` are unposted, and posting them is a separate decision). The
dependency-update PRs from dependabot are open and green; merging them is the owner's call.
