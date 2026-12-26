# Decisions

Status: living document. Every entry records the choice, the reason, and what it costs.
When a public requirement conflicts with the owner's own panel, **the owner's panel wins**
and the public behaviour is layered on top as configuration (see D0).

## D0 - Private-first tie-breaker (2026-12-08)

The owner's private build (folder `NectarWidget`, exe `NectarWidget.exe`) is the reference
for behaviour: the DisplayFusion dock strip must stay uncovered, wallpapers-mode window
rules, hysteresis on work-area growth, ~1 % idle CPU, no per-frame animation. Public
requirements never remove or weaken those; they generalise them into presets/settings and
then default back to the owner's behaviour in the `Classic` preset.

Corollary: this repository is the shared codebase. The owner's personalisation lives in
untracked files (see D8), so improvements made here reach both the public project and the
owner's own panel. The owner's daily build keeps running the frozen pre-fork exe until a
build from here passes the parity gate.

## D1 - Name: Amberpane (2026-12-08)

Chosen after collision checks: 0 GitHub repositories, 0 NuGet packages, 0 winget packages,
no software product under this name. `Nectar` and `NectarWidget` were rejected: `kua8/Nectar`
is a Windows notch/dock app in the same product space, and NectarLink's `TRADEMARKS.md`
forbids names that suggest endorsement. Tagline: "a second-screen dashboard companion for
NectarLink". The Microsoft Store listing check is still outstanding (only needed before any
Store publication).

## D9 - Chat contract: send through NectarLink, fall back honestly (2026-12-08)

The composer's goal is a message bubble on the phone, not a `.txt` file. NectarLink 0.1.6
has no route that writes a note into the phone's chat, so the public build asks for
`POST /v1/chat` (patch drafted on `feat/local-api-chat`), and when the route is absent it
falls back to the existing file route with the status line saying which one it used. The
widget never claims a bubble it did not deliver. Cost: until a NectarLink release carries the
route, installs without the patch get files, clearly labelled.

## D10 - Demo mode is the only synthetic data (2026-12-08)

`--demo` is the only path that fabricates values. It is unmistakable: a `DEMO` badge in the
header, a phone called "Demo Phone", notifications that say they are samples, and process
names no real program uses. It fetches nothing (`App.NetworkOff`) so a screenshot can never
leak a real phone, a real process list or a network call. Every other surface reports
"unavailable" with a reason instead of inventing a value.

## D11 - Release packaging is local and hash-published (2026-12-08)

`tools/package-release.ps1` builds the self-contained exe, stages license/readme/changelog/
install/notices, zips it and writes `SHA256SUMS.txt`. It never uploads or tags. Publishing
(creating a release, submitting to winget/Store) stays an owner action under rule 11.

## D12 - Notification titles are private by default (2026-12-08)

The event log records that a notification arrived, from which app and when, but not its
title or body. `logNotificationTitles` opts in for debugging. A log shared for support must
not leak message text without the user choosing to.

## D13 - Earbuds control stands down for SoundcoreDesk (2026-12-08)

The Soundcore packet protocol lives in **SoundcoreDesk.Core**, the owner's own library, so
the earbuds widget references it as a **project reference** rather than re-implementing a
proprietary protocol. The earbuds accept one control client at a time, so while the
companion app is running the panel does not open a socket at all: the card reads
"Controlled by SoundcoreDesk" with the mode buttons disabled, and Settings offers to open it
for full control. Fighting the companion app for the radio would produce dropped connections
on both sides for no benefit. Cost: reading the earbuds requires closing it; the panel never
claims a reading it did not get.

**Licence: settled, MIT, in public.** The library was published as
[SoundcoreDesk](https://github.com/luuucciiffeerr/SoundcoreDesk) under the MIT licence
(copyright 2026 Ali Abroudoust), so it is a normal open-source dependency with a normal
obligation: reproduce the permission notice where a copy is distributed.
`THIRD-PARTY-NOTICES.md` does that. Nothing about it blocks publishing Amberpane.

**Both names are honoured.** The app existed locally as `LibertyDesk` before it was
published as `SoundcoreDesk`, and either may be what is installed on a given machine - so
detection checks both process names, both install layouts and both checkouts, and the card
names whichever one is actually holding the earbuds rather than guessing.

**How the code carries it:** `Directory.Build.props` looks for the project in three places
(a sibling `SoundcoreDesk` checkout, which is what a contributor clones; the owner's own
layout; and the older `LibertyDesk` checkout it was renamed from) and defines
`SOUNDCOREDESK` when it finds it. With it, the build is the full feature set; without it
(a stranger's clone, CI) the radio code is not compiled and the card says "Not built into
this copy." So the dependency gates **the earbuds widget**, not the application - the public
project stays buildable and honest either way. Verified both ways: `-p:AmberpaneNoEarbuds=true`
builds with 0 warnings and 75/75 tests; the normal build gives 105/105.

## D14 - Four form factors, one calculation (2026-12-08)

The panel can be **Wallpaper** (fills the work area behind everything - unchanged, and still
the default for every existing settings file), **Floating** (a normal window: drag by the
header band, resize from a 6 px edge band, remembered per monitor), **Island** (a clipped
pill at a screen edge that opens on a deliberate hover) or **Dock bar** (a bar along the top
or bottom edge showing the Strip row). All four are computed by one pure function
(`WindowPlacement.Compute`) with unit tests, because four ad-hoc placement routines would
disagree with each other and with the work area.

Choices worth knowing:

- **Legacy files keep their behaviour.** A settings file with no `Mode` resolves through its
  own `FillMonitor` switch, and the computed rectangle is identical to the old code's - proved
  by a test and by a dump on the real machine: the same rectangle as before, to the pixel.
- **Entering a bar or island moves off Classic, and only off Classic.** The Classic grid is
  fixed at its own size and cannot be a strip or a pill, so those modes need the canvas
  (Strip for the bar, Compact for the island). A preset the user chose themselves is never
  overridden.
- **The bar shows its row, not a squashed panel.** The canvas is wrapped in a host the size of
  the visible band, so a 209 px bar shows the 209 px Strip row at its own proportions instead
  of compressing the whole panel into a strip.
- **Top and bottom edges only, for now.** A bar down the side needs a portrait layout that
  does not exist yet; offering it would mean shipping a broken option. The geometry already
  handles left/right, so it is a layout away.
- **The island is a window region, not a layered window.** `SetWindowRgn` clips both pixels
  and hit testing, which gives a true pill and no invisible clickable area, without
  `WS_EX_LAYERED` (hard rule 2, decision D6). It carries `WS_EX_NOACTIVATE` while parked so
  hovering never steals focus, and drops it when open so the composer can take keystrokes.
- **The island is topmost, the others are not.** A pill you cannot reach is not a pill; it is
  the one mode where "topmost by default" is the feature rather than a violation of the rule.
- **Keep-clear rectangles shrink the window, never move it.** The cheapest side is trimmed,
  and a zone that cannot be satisfied is left alone: a panel that disappears is worse than
  one that touches a zone.

## D2 - Delivery: standalone repository, optional addon (2026-12-08)

No PR into `thtbee/nectarlink`. The widget is C#/WPF, their app is Rust/Qt; a foreign-stack
patch will not merge. Optional later outreach: a docs-only PR or a Discussion post linking
this project, drafted and left unposted until the owner says otherwise.

## D3 - License: MIT (2026-12-08)

The app talks to NectarLink only over loopback HTTP, so it is an independent work. MIT for
maximum reuse. If a code merge upstream ever becomes plausible, revisit (their apps are
GPL-3.0-or-later).

## D4 - Target framework (2026-12-08)

.NET 8 left support on 2026-11-10; .NET 10 is the current LTS. Plan: retarget this
repository first, keep the owner's private build on .NET 8 until a .NET 10 build survives a
week of real use (gaming soak + shell stability). Requires the .NET 10 SDK, which is not
installed yet (only the 10.0.15 runtime is).

## D5 - Settings UI (2026-12-08)

Spike the built-in WPF Fluent theme (`PresentationFramework.Fluent`, `ThemeMode`) for one
hour; fall back to WPF-UI (MIT) only for the Settings window if the built-in theme is not
enough. The wallpaper panel keeps its own phone-derived palette in either case.

## D6 - Island form factor without layered windows (2026-12-08)

`WS_EX_LAYERED`/`AllowsTransparency` broke clicks in the past, so Island mode is prototyped
in this order: (1) DWM rounded corners + rectangular pill; (2) `SetWindowRgn`; (3)
`AllowsTransparency` in Island mode only, if click tests pass. Wallpaper mode never gets
layering. If all three fail, Island ships rectangular or is deferred with the reason
recorded.

## D7 - Presets versus personal preferences (2026-12-08)

Factory defaults are generic: no city, no rate feed, no personal URLs. A shipped `Classic`
preset reproduces the owner's exact layout, palette, dock keep-clear rectangle and feature
set. Legacy `prefs.json`/`settings.json` migrate into the new model and select `Classic`
automatically.

## D8 - Personal values never enter this repository (2026-12-08)

Personal values (weather location, rate provider, monitor URL, tokens, phone names) live in
an untracked overlay: `private/preset-values.json` plus the OS-protected secret store. The
tracked code contains no personal data; `tools/scrub-check.ps1` fails CI if it appears.

## D15 - Language and regional defaults (2026-12-08)

English UI, 24-hour clock, tabular numerals. Gregorian + ISO week always; a secondary

## D16 - On-screen privacy is opt-in, hide-on-lock is not (2026-12-08)

Phone text on the panel can be drawn three ways: `off` (as it arrives), `blur` (the
string is untouched, a render effect stops a glance - and the docs say a determined
screenshot still could read it) or `mask` (a bullet per character, whitespace kept so the
strip does not jump). The default is `off`: the panel is the owner's own screen and
privacy-by-default would hide his own messages from him. Everything else in the privacy
stack already defaults private (notification titles out of the log, redacted diagnostics,
synthetic demo data), and this one follows the owner's rule that his own preference wins
on his own machine.

Hide-on-lock is the opposite: on by default, because nothing of the phone's should sit on
a lock screen and nobody is inconvenienced by a panel that steps aside and comes back.
The rule the tests pin down is that unlock restores only what the lock took away - a
panel the user had hidden with the hotkey stays hidden.

## D19 - The owner's own panel is this build, with his data, in his Startup folder (2026-12-09)

His daily panel used to be the older private build
(`NectarWidget\dist\NectarWidget.exe`, started by a Startup shortcut). It is now this app,
published to `NectarWidget\personal\` and started by `Startup\Amberpane.lnk` - the same
shortcut name the settings window manages, so the General page's "Start with Windows" reads
the truth instead of inventing a second entry.

**His settings were not touched.** The first run copies `%LOCALAPPDATA%\NectarWidget` to
`%LOCALAPPDATA%\Amberpane` (copy-only; the original folder is left exactly as it was) and
moves the plaintext Claude-monitor token into the DPAPI secret store. Verified with his real
profile rather than a test one: his two phones, his launcher sites, his city's weather, his
rate feed, the Persian calendar strip and his own Claude monitor all appear, and the token
is no longer readable in `prefs.json`.

**Reversal is one file.** Rename `Startup\NectarWidget.lnk.bak` back to `.lnk` and delete
`Startup\Amberpane.lnk`. The old build and its data folder are untouched. This is decision
D0 applied literally: the private side gets every change, first class, and never a
compromise.

## D17 - Connection problems are explained, not implied (2026-12-08)

An offline card with no reason is the worst first-run experience this panel can offer, so
the first run opens a checklist that checks five things live (installed, running, token,
local API, phone online), says what is missing in plain language and offers a button that
can fix or explain each line. It opens once and never again on its own; Settings ->
Integrations can re-run it. The same standard applies to the wording: two different
absences (no NectarLink installed, versus installed with no agent added) get two different
answers, because telling the second group to reinstall sends them in a circle.
calendar (none, Persian, Hijri, others via `System.Globalization`) is a setting. Jalali is
available, not mandatory.

## D18 - The battery card lives at the top of the right rail (2026-12-09)

Adding **Battery of this PC** ran into the one thing the widget guide does not spell out:
the Classic canvas has **no slack**. Every column's rows already sum to exactly the 760 px
the body is tall, so a new card can only be drawn by taking height from an existing row -
the question was which row, because that decides how many other widgets' rectangles move.

## D21 - A second accent, stepped rather than animated (2026-12-09) - SUPERSEDED by D27

> **Superseded 2026-12-26 (D27):** the owner reported the stepped band as an unsmooth pale
> wash that made the panel hard to read. It was removed; the backdrop is the static
> per-launch random aurora again.

The owner asked for the panel's colour to stop being one flat accent: a second colour, a
little further round the wheel, that the panel drifts towards and back "gently, in a fluid
way".

**Chosen:** a second sheen band tinted `accent + 32 deg`, faded and moved on a **two-second
step** (48 steps to a 96-second cycle), not a storyboard.

- The obvious implementation - a 34-second `DoubleAnimation` on the band's opacity and
  transform, `AutoReverse` + `Forever` - was built first, and measured **3.75 % of the
  machine** against a 1.05 % baseline. The window is a whole monitor, so every composited
  frame is a full-screen affair; "cheap because it is only opacity" is not true at this size.
- Stepping the same curve every two seconds costs one repaint every two seconds and measured
  **1.06 %**, which is the baseline. At 96 seconds a cycle the fastest the colour moves is
  about 2 % of its range per second, so a two-second step is not visible as a step.
- 32 degrees is deliberate: enough to see the panel change, small enough that it reads as the
  same colour breathing rather than two colours arguing.
- It is part of the motion system, not beside it: `Motion.Enabled`/`Reduced` decides whether
  it moves at all, the tray's **Pause animations** stops it through `Motion.Changed`, and
  with motion off the band simply sits still.
- This is the first thing in the panel that moves for as long as the panel is on screen. The
  rule it bends is "nothing animates forever"; the reason it is allowed to is the measured
  cost (nothing) and the owner's explicit ask. Section 9.3's planned "aurora drift" setting
  is where it gets its own on/off switch.

## D20 - The panel is the most background window on its monitor (2026-12-09)

The owner runs **Smart Notch** on the same monitor and wants it in front of the panel,
always. It was not: clicking the panel activated it, and an activated window is raised -
so the panel came up over the other app until the owner clicked elsewhere, which brought
it back. "Behind normal windows" was implemented as *pin to the bottom whenever it is not
active*, which cannot be true while the click that just happened made it active.

**Chosen:** make the window **non-activating** rather than keep re-lowering it.

- `WS_EX_NOACTIVATE` is applied whenever the panel is not topmost and not the island
  (`AlwaysBehind`). A click is still delivered to the control under the pointer - toggles,
  cards and buttons all work - but the window is never activated, and an inactive window is
  never raised over the one in front. This is the honest way to say "most background": not
  a race to put it back, a reason for it never to move.
- The one exception is a click into a **text box**, because Windows will not route typed
  keys to a window that is not active. `Panel_PreviewMouseDown` asks for the foreground
  for exactly that click; the panel parks itself again - and hands the foreground to the
  window underneath - as soon as the owner clicks anywhere else in the panel, or the panel
  loses activation. Windows does not send `WM_MOUSEACTIVATE` to a non-activating window,
  which is why this is answered in WPF's own input rather than in the message hook.
- A one-second watchdog re-applies the policy and parks the panel if anything managed to
  take the foreground. It asks Windows (`GetForegroundWindow`), not WPF: a parked
  `WS_EX_NOACTIVATE` window still reports `IsActive` to WPF, and gating on that made the
  exception fire in the wrong direction.
- `tools/e2e-behind.ps1` proves all of it from outside: a stand-in window over part of the
  panel, then four checks - a click on the overlap does not raise or activate the panel, a
  click into a text box does bring it forward, leaving the box parks it behind again, and
  the style is back. The run is isolated with `--safe-mode --fresh-profile`, so it never
  touches the owner's panel.

**Cost:** the panel cannot be focused by clicking it, so anything that needs the keyboard
needs the text-box click first. That is the intended trade - a widget that answers the
mouse from the bottom of the z-order is what was asked for.

**Chosen (D18):** the right rail's first row, with `launcher-profiles` giving up 104 px
(330 -> 226).

- Joining the six metric cards was the most natural home and the worst diff: seven equal
columns change **twelve** rectangles across Classic and Compact, and the bar row in Strip
cannot take a seventh card without failing the test that pins that row's exact membership.
- The left column would have worked with one changed rectangle too, but it is the phone
column: a PC reading between the phone card and its notifications has no business there.
- The right rail is where status cards already live (earbuds, AI usage), the launcher list
is a `ScrollViewer` so losing a third of its height costs nothing but a shorter list, and
the change is visible in review: **one other rectangle moves in the entire repository.**

`--dump-layout` is what settles it rather than arithmetic: Classic still measures 18/18
against the preset table with the new card at 1282,52,300,104. **Cost:** the launcher card
is 226 tall instead of 330, and Strip's only free space is the 154-wide column down the
right edge, so the battery ships hidden there with a rectangle already drawn for it - the
same deal every other Strip widget outside the bar row got.

## D22 - Light and dark are one palette, rendered twice (2026-12-09)

A dashboard that is indistinguishable from a black hole is fine at night and wrong at noon,
and "just invert the colours" produces grey-on-white text that reads as broken. The panel's
palette was already computed from one hue, so the theme is the *ramp* that hue is rendered
through, not a second set of hard-coded brushes.

**Chosen:** `Theme` holds two ramps (saturation and lightness per palette step) and returns
the one the preference names; `ApplyThemeColors` walks the ramp exactly as it did the inline
constants. `Theme` may be `dark`, `light` or `system`, and `system` follows
`HKCU\...\Themes\Personalize\AppsUseLightTheme` live - `WM_SETTINGCHANGE` and
`WM_THEMECHANGED` re-apply it, so changing Windows' mode changes the panel in place.

- **Dark stays the default.** A stranger gets exactly the panel that existed before, and the
  owner's own panel is unchanged: his preference file has no `Theme` key, which reads as
  `system` only when he asks for it - the shipped default is `dark`.
- **The accent has two jobs, so it is two colours.** Text and edges want a saturated accent;
  fills (the logo tile, the selected calendar day, the ONLINE pill, an enabled toggle) carry
  the panel's *dark* ink in both themes, so they need a fill accent that stays light. `AccentBrush`
  is the text accent and `AccentFillBrush` the fill one, with `AccentLive` - the animated
  second accent - following the fill.
- **The ramps are data, and a test measures them.** `Theme.Ramp` is a record so `ThemeTests`
  can hold both ramps to WCAG: body text >= 7:1 and secondary text >= 4.5:1 against the card,
  at red, green, blue and violet hues. The test earned its keep immediately: the light ramp's
  `Dim` at L 0.42 measured **4.34:1** on a green card - under AA - and was darkened to 0.38.
- **A theme switch repaints what the palette cannot reach.** Most of the panel reads its
  colours through `DynamicResource` and repaints itself, but the phone pills are tinted from
  code and would keep the old palette until the next poll, so `ApplyThemeSetting` repaints
  them explicitly.

**Cost:** one more attribute to keep honest - a new palette key has to be added to
`ApplyThemeColors` *and* to the mutable-brush list, or it will silently stay dark in light
mode. `ThemeTests` cannot see a key that was never wired up; the light screenshot is the
check for that.

## D23 - The to-do panel edits the tool's file, it does not sync with a service (2026-12-09)

The to-do tool already offers two ways to be driven from outside: a CLI that owns
`%APPDATA%\todo\tasks.json`, and a local HTTP server that reads and writes the same file.
A panel that talked to the server would be simpler to sandbox and would fit the existing
"integration" pattern - and would be useless the moment the server was not running, which is
the normal state: it is an optional script started by a scheduled task.

**Chosen:** read and write the file itself, and treat the server as an optional extra.

- The file *is* the API. Both programs load and save the whole document, so a change made here
  is visible to the CLI on its next run with no sync step, no port, no service and no token.
  "Sync with the CLI version" is satisfied by construction rather than by polling.
- The mutation is a read-modify-write through `JsonNode`, so unknown fields written by a newer
  tool version survive, and a task whose text changed between drawing and clicking is refused
  instead of overwritten (`Todo.Mutate` compares the text it saw).
- The write is atomic (the same temp-and-move the app uses for its own preferences), and an
  encrypted file is never written: it is not JSON, so the panel says so and stops.
- The tool's *own* rules are kept, not approximated: `Todo.ParseInput` mirrors the CLI's
  `parse_task_input` and `extract_tags_and_text` word for word, and `DueLabel` mirrors
  `due_label`. Two programs writing one file must not disagree about what a line means.
- **Cost:** the panel cannot do anything that needs the tool's logic beyond those rules, and a
  task inside a *nested* tag is read-only here because the tool's HTTP API cannot address one
  (the CLI still can). Both are stated in the window and in `docs/TODO.md` rather than hidden.

The optional pieces - the tool itself, Python, `cryptography`, `cloudflared` - exist for the
terminal, the phone and encryption. None is needed to use the panel, so Settings shows each
one's detected state and installs it only when a button is pressed; the panel never installs
anything on its own.

## D24 - "Opacity" dims the content, because a layered window would undo D20 (2026-12-09)

The settings matrix asks for a window-opacity control. Set on the window itself
(`Window.Opacity`), anything below 1.0 makes WPF render the window as a **layered window** -
and that has two costs this panel cannot pay. Off-screen capture (`--screenshot`,
`--todo-shot`) returns an empty bitmap, which was observed at 0 bytes; and the window's
compositing path changes, while D20 depends on a plain, non-activating window that the DWM
leaves where it is.

**Chosen:** the setting fades `rootBorder` (the panel's own content) between 0.55 and 1.0,
against the window's own background. The window stays opaque and ordinary, so nothing about
"behind every other window" changes, screenshots keep working, and the control still does
what someone asks for late at night: a quieter panel. The desktop does not show through, and
the help text says so rather than letting people expect glass.

## D25 - The look knobs are paint and geometry, never a different window (2026-12-09)

The settings matrix asks for backgrounds, density and a UI scale. The first two are paint and
one shared number; the last two would change the window itself, and that is where the panel's
promises live.

**Chosen:** three background paints (`wash`, `flat`, `deep`) built from the live palette, and
one card corner radius (6 to 20) set as the `CardCorner` resource every card reads. Both are
pure functions of (mode, colours) in `PanelBackground`, so the picture is asserted in a test
instead of eyeballed on one monitor, and both repaint live without touching the window - D20
and D24 stay true.

**Not shipped, and this is the decision:** *density* and *UI scale*. The panel is a fixed-size
wallpaper whose card rectangles come from the preset table and are asserted against it; density
would move two 16 px gutters and nothing else, and a scale transform would either letterbox the
preset or clip it, at exactly the sizes the layout was measured at. A knob that can only make
things worse is not a feature. If a smaller panel is wanted, that is the form factors (Island,
Dock, Compact) and the size settings, which already exist and are tested.

## D26 - ARMOURY CRATE profiles are thermal writes plus Windows power plans (2026-12-18)

Three compact buttons - **Silent**, **Performance**, **Turbo** - directly under the battery
indicator inside the battery card, as one segmented strip. The card row grows by 32 px and the
launcher row gives up exactly that much, so nothing below the battery moves. The mapping is
the G713QR one measured on
the owner's chassis with a load test: ATKACPI `DEVS(0x00120075, v)` with **2 = Silent,
0 = Performance, 1 = Turbo**, and the matching Windows power schemes
`64a64f24-…` / `27fa6203-…` / `6fecc5ae-…`.

**Chosen:** each click sends the thermal policy through `\\.\ATKACPI` (`0x0022240C`, DEVS
header + device/value, result 1) and activates the matching Windows plan through
`PowerSetActiveScheme`, in that order and off the UI thread. The lit button is the profile
whose plan is active, re-read every two seconds with `PowerGetActiveScheme`, so an outside
switch (Fn+F5, ARMOURY CRATE) moves the highlight too; any other plan lights nothing. Demo and
safe mode read the state truthfully but ignore clicks so a test or screenshot run can never
change the owner's fans or plan.

**Why not the service or the registry:** ARMOURY CRATE's own service protocol was not
reversed, and writing its registry state would fight the service. A direct DEVS write changes
the EC thermal/fan policy but not the service's UI or `ThrottleModeOnAC`; setting the plan
ourselves keeps the owner's visible state honest. The cost is that ARMOURY CRATE's own window
does not reflect a switch made here, and `DSTS(0x00120075)` reads a constant, so the power
plan is the only public source of truth. On a non-ASUS PC the thermal write fails plainly and
the toast says so instead of pretending the profile changed.

## D27 - The backdrop is a random static pattern, not an animated band (2026-12-26)

The owner reported the animated second accent from D21 as "a low frame rate unsmooth pale
whiteish pattern that makes the entire app pale and hard to read" and asked for it to be
removed in favour of a background pattern generated at random on every launch, as before.

**Chosen:** remove `sheenSecond`, the stepped timer (`ApplyLiquidMotion` /
`StepLiquidAccent`) and the `Motion.Changed` / `Motion.Stretch` hooks that existed only
for it. The backdrop is the original per-launch aurora again: `AuroraPattern.Generate`
(pure, in `Appearance.cs`) scatters four large soft glows at random positions, sizes and
hue offsets behind one static accent sheen band. Nothing animates and no timer runs, so
idle cost is only the launch-time paint. `AuroraPatternTests` pins the bounds and that
different seeds produce different patterns.

**Why:** the band was full-window, stepped every two seconds (a visible snap in a pale wash
over translucent cards), and it fought text contrast instead of supporting it. A static
random pattern keeps the "never looks the same twice" quality with no recurring repaint or
readability cost.