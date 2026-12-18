# Progress log

Newest first. One entry per phase/commit of substance: what was done, what was verified,
what is next.

## 2026-12-18 - ARMOURY CRATE profile buttons under the battery indicator

The owner asked for three compact buttons - Silent, Performance, Turbo - that show the active
ARMOURY CRATE profile and switch it on click, then specified where: on the battery card,
under the battery indicator. They sit there as a segmented strip (`ProfileButton`, 10.5 px,
10,2 padding) in a new Auto row at the bottom of `cardBattery`. The battery's row in the
right rail grows 74 -> 106 px and the launcher row gives up exactly that much (238 -> 206),
so nothing below the battery moves; `ClassicRects` and the Compact preset carry the
matching rectangles. The active pill takes the accent fill with dark ink; the others sit on
the chip surface with dim text, and all three carry `AutomationProperties.ItemStatus`
(`Active`).

**Hardware path.** `ArmouryProfiles` (`ArmouryProfiles.cs`) is the single place holding the
G713QR mapping verified earlier with a 16-thread load test: `DEVS(0x00120075, 2/0/1)` for
Silent/Performance/Turbo plus the matching Windows power scheme
(`64a64f24…`, `27fa6203…`, `6fecc5ae…`). `ArmouryHardware` opens `\\.\ATKACPI`
for each write (`0x0022240C`, result 1) and uses powrprof `PowerSetActiveScheme` /
`PowerGetActiveScheme`; `ArmouryProfileSwitcher` owns the order (thermal, then plan).
`MainWindow.Profile.cs` runs a click off the dispatcher, logs `[profile] Silent thermal=ok
scheme=ok active=Silent`, toasts any half-failure, ignores clicks in demo/safe mode, and
polls the active scheme every 2 s so outside switches redraw the highlight. Theme changes
re-tint the local pill brushes through `RepaintProfileSwitch`.

**Verified:** 295 tests (10 new in `ArmouryProfileTests`, fake hardware only), build 0
warnings, `dotnet format --verify-no-changes`, scrub, notices and links clean. `ui-smoke`
passed 0 failed / 1 skipped / 86 passed (the leftover sweep invokes the three buttons in demo;
they are ignored and the real prefs hash is unchanged). `e2e-behind` passed 12/12 with the
OpenCode window temporarily moved off monitor 2 - it covered the panel's left half and was
correctly staying in front of the panel, so the real-click checks failed for an environmental
reason until it was moved. On the live personal build, invoking Silent changed the active
scheme to `64a64f24…` with the highlight on Silent; Turbo restored `6fecc5ae…` with the
highlight on Turbo; `prefs.json` stayed at SHA-256 `9C7471D5…`.

**Next:** owner's visual check of the strip under the battery indicator in Compact/Classic,
and the pending reboot for the 12 GiB fixed pagefile.

## 2026-12-09 - The first reboot after the release: a green panel, and a checklist

The owner restarted Windows and reported that an old version had booted: the panel was green,
there was no phone, and a page had opened over its right half. Nothing had regressed in the
display - the second monitor is exactly where it was, and the only launchable build on the
machine is the deployed one. Two things were real, and both are fixed.

**The accent was the shipped hue, not his.** `_themeHue` starts on 108 and only a phone could
change it, so a panel whose accent is 228 opened green on every launch until NectarLink came
up - which reads as a different application having started. The first paint now wears
`PhoneHue.Idle(Prefs.AccentHue)`: the accent that was chosen, and the shipped hue only when
none was. Deliberately not `Resolve` with an empty device, because that falls through to
`Derive` and hashing nothing is an arbitrary colour rather than the panel as it has always
looked. A phone that goes away hands the accent back the same way. `theme:` in the log now
records the hue, so it is checkable without an eye: `theme: dark (dark palette) accent=228`.

**The checklist.** `ConnectionChecklistSeen` was still false, so the first-run connection
checklist - a 540-wide card anchored top-right over the panel, five rows of what the phone
half needs, with Re-check and Close - opened three seconds into every launch and was never
marked seen, because only its own Close sets the flag. It is now set on his machine, through
that button, so it stays available from Settings but stops ambushing him.

**And then the header stopped answering.** Settings, To-do and NectarLink were unclickable in
a canvas preset. The custom layout surface (`Viewbox` > `Grid` > `Canvas`, ZIndex 50) sits
above the header, and it carried a `Transparent` background - and in WPF a transparent brush
still paints a hit-test surface, so an invisible layer, not the button, answered the mouse.
Both backgrounds are gone; the cards carry their own, so the surface between two cards needs
none and a click there belongs to the panel underneath.

It took three attempts because the first two were verified the wrong way: the first removed
only one of the two backgrounds, and the second was checked with a UIA invoke, which bypasses
hit testing entirely - the handler ran, so it looked fixed. `docs/UI-TEST-PLAN.md` now names
both limits, including that the harness needs the owner's panel stopped: `--fresh-profile` does
not take the single-instance mutex away, so a second copy makes the smoke test report
`0 passed` and the behind-the-window test click the wrong panel.

`tools/e2e-behind.ps1` now asserts the header itself: it finds each header button, checks the
window under its centre is the panel, and clicks for real, so the regression cannot come back
unnoticed. That is 12 checks, all passing. (Getting there cost two of my own bugs: a Unicode
window title read through an ANSI marshaller, which returns one letter and never matches, and
a probe whose coordinates were half physical and half virtualised - hence the single DPI
awareness pinned at the top of the script.)

Verified: 285 tests, 0 warnings, format/scrub/notices/links clean, ui-smoke 0 failed / 1
skipped / 86 passed and e2e-behind 12/12 (both with the owner's panel stopped, as above), plus
a real mouse click on the header opening Settings and To-do on his own panel.

One measurement trap worth writing down, because it cost an hour: a DPI-unaware probe on this
desk reports every coordinate 1.5x, because the primary runs at 150%. The second monitor
"became" 2400x1350 and the panel's window "became" 2400x1242, and the black band beside the
panel was a capture artifact of the same mistake. Probe code has to set per-monitor-v2 before
it asks for a rectangle, or the numbers it prints are fiction.

## 2026-12-09 - The panel that proves itself: UI smoke test, installer, icon, and a green CI

Four commits, each verified before it shipped.

**The in-panel dialogs expand from the right rail again.** Un-nesting them in `fa0474c` gave
each a full-panel column span with no width, so the `Border` stretched across the panel and
the content landed over the phone column. All four now anchor right at a fixed width, and the
smoke test asserts `left edge > panel midpoint` for every one of them.

**`tools/ui-smoke.ps1`** (plan: `docs/UI-TEST-PLAN.md`) drives every control on the panel, all
thirteen Settings pages, the To-do window, the four overlays and the form factors in a
throwaway profile, and requires each flow to leave an observable result. It found three real
bugs on its first pass: the profile menu's close button had no accessible name, "Clear all"
printed "Cleared 2 notifications." when every dismissal had failed, and the phone toggles left
no trace in the log. All three are fixed. `tools/e2e-behind.ps1` also gained the assertion it
was missing - a click on the background panel actually fires the control under it.

**The look knobs** (D25): three background paints and one shared card radius, pure functions in
`PanelBackground` so the picture is asserted in `AppearanceLookTests`, and live on the
Appearance page. Density and UI scale are deliberately not shipped, with the reason written
down rather than left as a gap.

**One-click installer** (`installer/Amberpane.aip`, `tools/build-installer.ps1 -Verify`): an
x64 MSI that installs to Program Files, adds a Start Menu entry and an Apps & features entry,
and proves itself by extracting the package administratively and comparing the payload hash
byte for byte.

**One icon everywhere.** `tools/icon/build-icon.ps1` draws the mark from the panel's palette in
nine sizes; it is the exe icon, all three windows, the tray (read back from the running exe)
and the package icon. The To-do window's title bar follows the theme now, and the music
transport carries real accessible names.

**CI is green again.** It had been red for eight runs, since the light theme: a test asserted
that an unrecognised theme value means *dark*, which is only true on a dark desktop. CI's
runner is light. The test now compares against `Theme.SystemPrefersLight()` itself, and the
workflow names the failing test in a run annotation instead of only printing counts.

Verified: 283 tests, 0 warnings, format/scrub/notices/links clean, ui-smoke 0 failed / 1
skipped / 86 passed, e2e-behind 10/10, MSI payload hash identical, CI green.

Then the owner's go: **v0.1.0 is tagged and published** - two zips and `SHA256SUMS.txt`, built
from the tag by `release.yml`. The last fix before it was the header: a canvas preset's rows
are measured from the top of the panel, but the header is drawn in front of the canvas, so
Compact's first row (y=34) started six pixels inside the header (14..40) and cut through the
app name. The canvas now moves down by exactly enough to clear it, and no further than the
slack at the bottom.

## 2026-12-09 - The first of the visual half: content opacity, the font, and steady digits

G9's remaining items start here. Three window-level look settings, all riding WPF's own
inheritance instead of re-styling every card:

- **Content opacity** (0.55 to 1) fades the panel's contents towards its own background. It
  is deliberately *not* window transparency: `Window.Opacity < 1` turns the window into a
  layered window, which returned a 0-byte `--screenshot` and would put D20's
  "most background window" on a different compositing path. See D24.
- **Font** is an empty-by-default stack; an unknown family falls back rather than throwing
  somewhere inside the first layout pass.
- **Tabular numbers** is on by default: `Typography.NumeralAlignment` is inheritable, so one
  call on the root keeps every column of figures from shifting as values change.

Verified by screenshot with Consolas at 0.72: the font visibly changes, the content dims,
the background does not, and the capture is 278 KB rather than the 0 bytes the window-level
version produced. Twelve `AppearanceTests` cover the clamp and the font normalisation.


## 2026-12-09 - The to-do list, from the header button to the same file the CLI writes

A **To-do** button in the panel header opens the task list from the owner's
[todo](https://github.com/luuucciiffeerr/TODO) CLI as its own window - not a tab in the
dashboard, whose rectangles are preset-tested and would not survive a scrolling list. The
window is the whole tool: add with the CLI's inline syntax (`!1`, `@2026-01-31`, `#work`),
tick off, edit, delete, clear completed, filter open/all, search by text or tag, and the
nested tags the CLI draws.

It is **not** wired to the tool's server. Both programs work on
`%APPDATA%\todo\tasks.json`, so the panel reads and writes that file: a task added here is a
task `todo` shows, with no sync step, no port and nothing to have running. The rules are the
tool's own, mirrored in `Todo.ParseInput`/`Todo.DueLabel` so the two can never disagree, and
the write is atomic and refused outright on an encrypted file. A task whose text changed
between drawing and clicking is refused rather than overwritten.

**Settings > To-do** names every optional piece and installs it with one click: the tool (a
zip from its repository), Python (`winget`), `cryptography` (`pip`), `cloudflared`
(`winget`), plus check/start/open for the local server. The panel needs none of them, which is
why they are offered rather than assumed - and the to-do page detects the owner's existing
`C:\tools\TO-DO` on first open.

**Verification:** **247 tests** (13 new: the shape read from the tool's own document, nested
tags read-only, the inline syntax and its near-misses, the due wording, every mutation against
a real temp file, the stale-text refusal, and an encrypted file being left byte-identical);
format, scrub-check, links and notices clean; screenshots of the panel and of the To-do
settings page with live detection (tool found, Python 3.14.6, cryptography 50.0.1).

## 2026-12-09 - The panel learns to be light

An Appearance row called **Theme** (dark, light, follow the desktop) turns the palette the
wrong way up. It is not an inversion: `Theme` keeps one ramp per theme and `ApplyThemeColors`
renders the accent hue through it, so a light panel is the same panel with near-white
surfaces and dark ink rather than a photograph negative. `system` reads Windows' own
light/dark flag and re-applies on `WM_SETTINGCHANGE`/`WM_THEMECHANGED`, so flipping the OS
theme moves the panel with it. Dark remains the shipped default, so anyone who never opens
settings sees exactly the panel that shipped before.

The accent needed splitting in two: text and edges want it saturated, but fills - the logo
tile, the selected day, the ONLINE pill, an enabled toggle - carry dark ink in both themes
and so need a fill that stays light (`AccentFillBrush`, with the animated accent following
it). Two follow-ups fell out of the work: the object-initialiser formatting `dotnet format`
had been carrying unaddressed (three demo snapshots, whitespace only), and a **privacy fix** -
`PhoneHueTests` had been committed with the owner's device name in its fixtures, which
`tools/scrub-check.ps1` caught; the fixtures are now brand names.

**Verification:** **234 tests** (7 new in `ThemeTests`: spelling, `system` agreeing with the
registry, and both ramps held to >= 7:1 body / >= 4.5:1 secondary contrast at four hues - the
assertion that caught the light ramp's dim being 4.34:1 and got it darkened); build and
`dotnet format --verify-no-changes` clean; `tools/scrub-check.ps1` clean; light and dark
demo screenshots captured with the new fill accent landing correctly on every tile and pill.

## 2026-12-09 - The accent follows the phone in front, per device

The owner taps the small phone card to bring the other phone forward and expects the whole
page to change colour with it. It did, once, because the accent was derived from the
foreground phone's id - and stopped when he picked a fixed accent. `PhoneHues` replaces the
interim second-phone hue: a hue per device id (name accepted too), resolved as *this phone's
own hue, else the panel accent, else a stable hash of the device*. The card for the phone
that is not in front is tinted with that phone's colour, so blue-in-front means a green
A21s card and green-in-front means a blue A55 card.

Verified on his desk by tapping the card: blue -> green -> blue (mean blue-minus-green over
the card area +0.96 / -0.93 / +0.96), with the events log showing the swap each way. Seven
tests cover the resolution order, the name fallback when a hand-edited file only knows one
of the two, and the stability of the derived colour.

## 2026-12-09 - The second phone gets its own colour

Two phones on one panel are two devices, and a glance should tell them apart. `SecondaryPhoneHue`
(0-359, -1 follows the accent) tints the second phone's card edge and its battery figure; the
ONLINE/OFFLINE pill keeps its state colour, because state is not decoration. It has a row on
the Appearance page, the generated settings table follows it, and the owner's own panel now
runs 228 for the panel (the blue) with 108 for the second phone (the green it used to be).

## 2026-12-09 - The publish hygiene the plan asked for, done rather than named

Four gaps from Phase 10 closed. **Every outbound request now identifies itself** with
`Amberpane/<version> (Windows desktop dashboard; +repository)` through one `NetAgent`, on
the weather, rates, lyrics and favicon clients, with tests that the version is a version and
that applying it twice does not stack two agents. **CI gates formatting, secrets, notices
and an SBOM**: `dotnet format --verify-no-changes`, gitleaks over the full history, a new
`tools/check-notices.ps1` that fails when a dependency is missing from the notices file,
and CycloneDX. A **release workflow on tags** builds the self-contained single file and the
framework-dependent zip, writes SHA256SUMS and attaches both - and cannot run except from a
deliberately pushed `vX.Y.Z` tag.

Making the format gate honest meant formatting 17 files (212/156 lines, whitespace only) -
it was failing on real deviations, not just line endings. One Phase 10 item is handed over
rather than faked: pixel-level goldens per preset, because a committed PNG only matches the
machine that made it; the geometry stays covered by the preset table and the demo screenshot
is uploaded as evidence.

## 2026-12-09 - The NectarLink patch is written down, not just written

The composer prefers `POST /v1/chat` because that is the only local-API route that puts a
note in the device chat; `/v1/send` with text only fills the clipboard. That route is an
upstream patch, so a NectarLink update can silently downgrade the panel to sending `.txt`
files. `docs/NECTARLINK-PATCHES.md` is the guide a future agent needs: what the patch is,
the exact handler and route arm, the two anchors that locate them in a new upstream tree,
what to do if the crate is restructured or the protocol changes, how to verify it (core and
protocol tests run without Qt; the desktop test needs Qt 6.12) and where the panel decides
so the fallback is never mistaken for a failure.

## 2026-12-09 - A second accent that breathes (and the measurement that changed it)

The panel's colour was one flat accent. There is now a second sheen band 32 degrees round
the wheel that fades up and drifts a little, so the surface moves without anything twitching.
It was built as a 34-second storyboard first and measured at **3.75 % of the machine** -
this window is a whole monitor, so every composited frame is full-screen work. Stepping the
same curve every two seconds over a 96-second cycle measures **1.06 %** against a 1.05 %
baseline, and at that speed a two-second step is not visible as a step: 2058 of 4680 sampled
background pixels differ across 30 seconds, by at most 39 of 765. It obeys `Motion.Enabled`,
reduced motion and the tray pause through a new `Motion.Changed` signal.

## 2026-12-09 - The earbuds card grows up: gaming mode, 3D sound, battery state

The card showed the noise mode and three battery figures; the two switches the earbuds
actually have were missing. **Gaming mode** and **3D sound** are now buttons beside the
noise modes, read from the device (`DeviceState.GamingMode` / `SurroundSound`) rather than
remembered from the click, and written with `SetFlagAsync` so a refusal is a toast and an
unchanged button. The battery line says which side is charging, and says nothing at all
without a live reading. The card is 148 px instead of 120 - Claude usage gives up the
difference - and the Classic seeds were re-measured. Three tests cover the mapping and the
battery line; the radio itself is the owner's check in `docs/MANUAL_QA.md`.

## 2026-12-09 - Two buttons where the owner looked for them

The panel had one small icon for NectarLink and no way into settings at all (that lived only
in the tray). Both are now labelled buttons in the header: **NectarLink** launches or
focuses it (and says so plainly when it is running with no window to show), **Settings**
opens the same settings window the tray opens, through one shared `App.OpenSettings` so
there can never be two. Verified against a running panel: clicking the settings pill opened
"Amberpane settings", clicking the NectarLink pill reached `OpenNectar`.

## 2026-12-09 - The second hand stops going backwards once a minute

The owner watched the analog clock and saw the second hand sweep a whole turn
counterclockwise and snap onto twelve at :00. It was real, and arithmetic rather than
rendering: the hand's target angle was kept monotonically increasing by adding 360 whenever
the raw angle dropped more than 180 degrees, but the accumulated angle drifted a full turn
ahead of the raw one over each minute, so the "wrap" it corrected for *was* a full-turn
backwards sweep. `ClockMath.Advance` replaces it: always move forward by the shortest way
round, which is what a clock does and keeps the accumulator where it belongs. Six tests
cover the reported case, a full simulated minute, a stalled timer and a rebuilt hand, and a
75-second run of the real panel logged 72 targets with **no backward step and no jump over
12 degrees** across two minute boundaries.

## 2026-12-09 - The panel stops stealing the front from the app the owner keeps there

Smart Notch was being covered every time the panel was clicked. "Stay behind other windows"
was a pin-to-bottom that ran only while the panel was *not* active, so the click itself
raised it. The panel is now non-activating: a click reaches the control under the pointer
but never activates the window, and an inactive window is never raised. The single
exception is a text box, which needs an active window for typed keys - that click asks for
the foreground, and the panel parks itself and hands the foreground back as soon as the
owner clicks anywhere else in it. `tools/e2e-behind.ps1` proves the four cases with a
stand-in window, in an isolated `--safe-mode --fresh-profile` run.

## 2026-12-09 - Claude usage takes the rail's leftover height

The right rail had a blank band between pinned apps and Claude usage, because the slack row
lived there so the bottom two cards stayed put. Claude now absorbs that height instead: the
card reads 241 px with nothing pinned and shrinks to 206 px once three are pinned, while the
earbuds stay on the bottom edge. No card in the rail sits under a gap any more.

Its short states (off, unreachable, no reports, loading) are centred in the taller card rather
than stranded at the top of a big box; a real report stays top-aligned so long account lists
scroll normally.

## 2026-12-09 - The right rail earns its space (four requests from the owner's own panel)

All four came from him looking at his desk rather than at the plan:

- **The battery card is one line and a hairline bar** (104 -> 62 px). It only has to say how
  the PC is doing, so it gave its height back to the cards that have something to say.
- **The earbuds card is compact and now sits at the bottom** (176 -> 120 px, below Claude
  usage). It was the card with the most unused space and the least that changes.
- **Claude usage moved up**, into the slot the earbuds had.
- **Pinned apps sizes itself to what is pinned.** It no longer has a fixed height in the
  grid: it is exactly as tall as its content and grows as apps are pinned, with the slack
  living above the bottom two cards so they stay put.

**Measured rather than eyeballed:** empty the pinned card is 63 px, with three pins 98 px,
and Claude usage and the earbuds do not move either way. The widget minima followed the
cards - a floor that assumed a big number would have forced the empty space back in, and a
test asserted exactly that floor - and the Classic preset table was re-measured from the
running panel. Pinned apps is the one card whose canvas seed cannot equal the grid, because
in the grid it keeps growing; that is written into the preset file instead of being hidden.
## 2026-12-09 - The scrub tool caught a real leak, and the history was cleaned

While writing up the publication, `tools/scrub-check.ps1` refused the commit: a personal
city name had gone into the docs. That was the tool doing exactly its job, and it prompted
an audit of the whole tree - which turned up three more:

1. **The accent hue was a table of two phone models** in the palette code. It is now a
   setting: `-1` (the default) derives a colour from the device id, and a fixed value picks
   one. The colour the owner's own panel already showed is a value in *his* untracked
   prefs, not a constant in the source.
2. **The launcher sites shipped his three as factory defaults.** Now there are none: which
   sites someone keeps is their business, and the card says "Add" until they do. His own
   list came over with the migration.
3. **The tracked scrub pattern list named the things it was looking for** - including the
   city and his first name. Patterns that name something private moved to the gitignored
   `private/scrub-extra.txt`; the tracked list keeps only what is safe to publish.

**The owner found a fourth one by using the panel:** the temperature card's header read
`TEMP A C`. It was not a typo but a double-encoded degree sign - the classic `\u00c2\u00b0`
mojibake from a file once read as Latin-1 and re-encoded - which is invisible at 14 px and
looks like a stray letter at 9. A scan of every tracked file found exactly that one
occurrence, and it is fixed.

**History was rewritten, not just the tip.** Personal values were present in the initial
import, so a commit that removes them would still publish them to anyone reading `git log`.
The repository had been public for minutes and nothing had been cloned, so a filter-branch
pass replaced them across all 49 commits and the branch was force-pushed; before it, the
whole history was scanned again for each value.

## 2026-12-09 - Battery of this PC (the "fresh agent adds a widget" run)

A widget added by walking `docs/ADDING-A-WIDGET.md` end to end - the run the publish
checklist had left open - so the guide itself is what is being tested here.

**The card.** `pc-battery` / `cardBattery`, category PC, 300 x 104 (min 150 x 100), at the
top of the right rail: `PC BATTERY`, the percentage, `Charging` / `Plugged in` / `Fully
charged` / `On battery` / `Power source unknown`, and a bar that is a share of the card so
it stays true at any width a preset gives it. Minima are what the label, percentage, state
line and bar need to draw without clipping.

**Where it took its space from (D18).** The 1600 x 828 canvas has no slack: every column's
rows already sum to exactly 760. Joining the six metric cards would have changed twelve
rectangles across Classic and Compact, so the card sits in the right rail instead and the
launcher row gives up 104 px (330 -> 226). **One other rectangle in the whole repository
moves** - `launcher-profiles` - and `--dump-layout` proves Classic is still exact: 18 of 18
cards match the table, including the new one at 1282,52,300,104. Compact and Strip were
designed by hand and then re-read back off the live canvas: battery 1290,34,300,104 and
launcher 1290,150,300,164 in Compact; battery 1446,259,154,150 in Strip, hidden by default
(the only free space there is the 154-wide column down the right edge), verified by
enabling it the way Settings does and re-dumping.

**The data path.** `Battery.cs` owns one `GetSystemPowerStatus` call and publishes a
`BatteryReading`; `MainWindow.Battery.cs` only draws it. One `BatteryStageAsync` in
`PanelsLoopAsync`, on the panel's own schedule - the card creates no timer - and it returns
before any work when `IsWidgetEnabled("pc-battery")` is false, or in demo/network-off mode.
The service writes one `widget.log` line per change rather than per poll, so the file stays
bounded and the first line still proves the stage ran.

**Honest states.** No battery says *No battery in this PC* and shows `--` (an unread battery
is never drawn as 0 %); an unknown mains state says *Power source unknown* instead of
guessing unplugged; a low level says `low` in words as well as turning yellow, because
colour is never the only signal.

**Settings and demo.** Two rows on Settings > Widgets - poll seconds (5-600) and the warn
line (0-100, 0 = never) - clamped in the setter and again on read. Demo shows 84 %,
`Charging - sample reading`, under the DEMO badge: synthetic and marked as such.

**Verified:** build **0 warnings / 0 errors**; **134/134 tests** (13 new in
`BatteryTests`: wording, the dash-not-zero rule, clamping, the low line and the catalog
contract); `scrub-check` clean; `e2e-chat` **PASS**. The on/off proof is in the logs: with
the widget on, `widget.log` gets `battery: 100% on mains`; with the same run and the widget
switched off through its Settings edit, **0 battery lines** and the dump reports
`cardBattery visible=False` in Classic, `visible=True` in Compact. Screenshots come from
`--demo` only.

**Still open:** the rest of the settings matrix and the schema-parity test, and
`PUBLISH_CHECKLIST.md` still lists the "fresh agent adds a widget" run - this entry is the
evidence for closing it.

## 2026-12-09 - Published, and his own panel now runs it

**The repository is live:** [github.com/luuucciiffeerr/Amberpane](https://github.com/luuucciiffeerr/Amberpane),
public, MIT, `main`. Every commit is there, and the build workflow ran on the push and
**passed** - so the CI that had only ever been validated locally has now been validated on
a real runner. Dependabot opened six update PRs and their builds pass too.

Before pushing: gitleaks over the whole history (48 commits, no leaks), a clean scrub, the
package built and hash-summed, and all four end-to-end harnesses re-run green - chat,
zero-requests (0 with every widget off, 8 with defaults), the privacy cases (mask, lock,
lock-hidden) and the motion soak (twelve bursts, GDI 62 -> 62).

**His own panel runs this build.** The older private app was what started with Windows; it
is now this one, published beside it in `NectarWidget\personal\` and started by
`Startup\Amberpane.lnk`. His data was already migrated (his values came across on first
run, copy-only), and it was verified with his *real* profile rather than a synthetic one:
both phones, his launcher sites, his city's weather, his rate feed, the Persian date
strip, his Claude monitor reporting live - and the cat, the battery card and everything else
since. The old shortcut is kept as a `.bak`, the old build is untouched, and a
`README.txt` in that folder says exactly how to go back.

This is the whole point of the private-first rule: the panel he actually uses is the most
finished thing in the project, not the least.
## 2026-12-09 - The settings matrix grows teeth (and the visual half is named, not faked)

Nine keys from plan 9.3 are now real settings that change what the panel does, not rows
that write a value nobody reads:

- **Received strip:** item count (1-8) and poll seconds (2-120). A conversation still shows
  twice as many, capped at what the card can hold.
- **Process tables:** refresh seconds (1-30) and icons on/off - icons are a disk read and a
  decode per row, so off is a real saving rather than a look.
- **Metrics:** sample period (1-10 s). The 1 s timer is now a heartbeat, not the schedule.
- **Weather and rates:** refresh minutes (5-180), because both feeds move daily and faster
  polling cannot show anything new.

Each one clamps through an `Effective*` property - the same pattern the earbuds poll already
used - so a hand-edited `0`, or a `500`, resolves to something sane instead of spinning a
timer or muting a card. Nineteen tests cover the clamps and pin the shipped defaults.

**What is deliberately left open, and why:** the rest of 9.3 is visual - themes (a light
palette would have to be designed for every card), backgrounds, density, font and UI scale.
Those need design work and a reflow pass, not a row over behaviour that already exists, and
faking them with a setting that changes nothing would be worse than leaving them named.

Verified: 0 warnings, 194/194 tests (19 new), settings docs regenerated, scrub clean.
## 2026-12-09 - Wiring the motion catalogue found two bugs, which is what wiring is for

The catalogue existed and was tested; nothing in the panel called it. Wiring it up - cards
lift on hover, buttons press, a new received row enters from below - turned up two real
faults that no amount of reading would have found, and one of them was mine:

1. **The panel's layout engine leaves an identity `MatrixTransform` on every card.** The
   first version of `HoverLift` refused to touch a transform it did not own, so *no card
   lifted at all* and the feature was silently dead. It now takes over an identity matrix
   (which draws nothing, so nothing is lost) and still refuses to fight a real transform.
   Found by moving the cursor onto a card and diffing the pixels: the log said the hover
   had arrived, the pixels said nothing had moved.
2. **Clearing an animation hands the property back to its local value.** `HoverLift` and
   `RingSweep` cleared their animation on completion without writing the end value back,
   so each one animated and then snapped to where it started - invisible to anyone not
   looking at the right millisecond. Both now write the value back.

**The battery ring no longer rebuilds its geometry.** It drew a fresh `ArcSegment` on
every poll; it is now one fixed circle whose visible length is a dash, swept by animating
`StrokeDashOffset` - the plan's rule for a sweep (11.3), and it takes the geometry work out
of the loop. Verified by eye and by the pixels: at 76 % the arc covers the ring from twelve
o'clock clockwise with the gap in the upper left.

**Verified, not assumed:** the startup line reports `cards=18 buttons=29 enabled=True
hoverLift=-2`; a hover moves the card (-2 px, 850 pixels differ in the capture); a press
leaves a `ScaleTransform` on the button; the ring's arc matches the level. Two one-shot
log lines record the first hover and the first press, so a future regression says so
instead of going quiet.
## 2026-12-09 - The settings tables are generated, and the button tells the truth

**Generated-from-schema docs (plan 13.5).** `SettingsDocs` reflects over `UserPrefs` and
``WidgetConfig` and writes every key, its type and its shipped default into marked blocks
in `CONFIGURATION.md` - 40 keys for `prefs.json`, 22 for `settings.json`. The test that
checks them fails when a key is added, renamed or given a new default, and names the keys
that changed; `AMBERPANE_WRITE_DOCS=1 dotnet test` rewrites the blocks. The prose around
them stays hand-written, because a generator cannot explain *why* a value exists.

Two bugs fell out of writing it: the walker was reading nested sections' defaults off the
wrong root object (a `TargetException` the moment it reached `BatteryPrefs`), and the
table emitted a CLR artefact (`Dictionary\`2`) and a trailing space on every row.

**The NectarLink button now tells the truth before you click it.** Hovering says whether
NectarLink is installed and what will happen; when it is not, the click opens the
download page rather than failing with a message. The tray and the hotkey end at the same
method, so all three behave alike.

**Deliverables closed as stale:** `private/DRAFTS.md` already held both drafts - the
Discussion post and the issue - so the gap on the checklist was out of date.

Verified: 0 warnings, 175/175 tests (4 new), scrub clean, 23/23 links.
## 2026-12-09 - The cat's speed and temperament are settings, and they are tested

Closes the last gap on the pixel-cat line: `Cat.Speed` (0.5 to 2) changes the stepper's
interval - the clamp means a hand-edited value cannot spin it - and `Cat.Behaviour` picks
between `full` (walk, sit and nap), `patrol` (never stops) and `quiet` (mostly dozing).

The rates are pure functions in `CatAnimation` rather than numbers buried in the loop, so
"patrol never sits" and "quiet sits more than full" are tests instead of vibes, and a
behaviour value the settings file made up reads as `full` rather than doing something
strange. Eight new tests cover it; 171/171 overall.

Both settings apply live: `ApplyCatSettings` stops the stepper, rebuilds the sprite at the
new size and starts again at the new interval.
## 2026-12-09 - The motion soak: twelve bursts, nothing accumulates

Plan 11.4 asks for a 60-second soak with animations triggered every five seconds and no
growth in handles, GDI objects or memory. There was no way to trigger animations from
outside the app, so `--soak-animations` was added: it fires the motion and flash previews
every 5 s and stops itself after twelve, changing nothing else about how the panel runs.

`tools/soak-motion.ps1` samples the process before and after, counting GDI and user
objects through `GetGuiResources` - `HandleCount` does not include them, which is why the
idle tool's "gdi" column was really the thread count and this one is not.

**Two runs, both green:**

| | handles | GDI | user | memory | threads |
|---|---|---|---|---|---|
| run 1 | -36 | **62 -> 62** | -2 | -4 MB | -9 |
| run 2 | -18 | **62 -> 62** | +1 | +9 MB | -7 |

GDI is flat at 62 against the plan's baseline of about 61, and every other number moves
down or by a rounding error - repeated animations leave nothing behind. The script also
parses how many bursts actually fired (it first reported the number of matching log lines,
which was 1; the log said 12, and the check now asserts at least ten).
## 2026-12-09 - The tray does what the plan's quality-of-life list asked for

Plan 6.4 lists the tray menu as: Show/Hide, Settings, Edit layout, Open NectarLink, Pause
animations, Demo mode, Exit. It had Show/hide, Always on top, Open NectarLink, Settings
and Exit - three items were missing, and "Open NectarLink" had no hotkey.

- **Edit layout** opens Settings straight on the Widgets page (a new `OpenPage` on the
  settings window; the tray says where it is going instead of dumping the user on page one).
- **Pause animations** sets `Motion.Paused`, a runtime override that deliberately does
  *not* touch the level the user saved - pausing for a moment must not become the setting
  the panel comes back to.
- **Demo mode** toggles live through one owner (`App.SetDemoMode`): on re-seeds the
  synthetic data at once, off lets the loops repaint with real values on their next pass.
- **Open NectarLink hotkey** is a second global combination (`openNectarHotkey`, empty by
  default - two global combinations are two chances to collide, so the second one has to be
  asked for). Registration went through the same path as show/hide rather than a second
  copy of it, so both are read and re-registered in one pass and can never disagree.

All three ways of opening NectarLink - panel button, tray, hotkey - now end at one method,
`OpenNectar()`, which always logs and always toasts, so "nothing happened" is impossible.

**Proven:** started with `showHotkey` and `openNectarHotkey` both set in a fresh profile;
the log records `show/hide hotkey registered: Ctrl+Alt+A` and `open NectarLink hotkey
registered: Ctrl+Alt+K`, and the app exits cleanly with the tray menu built. The hotkey was
not *fired* - firing it would launch NectarLink on the owner's machine, and the dispatch is
the same three lines the already-proven show/hide path uses.
## 2026-12-09 - The settings window cannot drift from the settings model

Plan 9.4 wants a test that enumerates both sides and fails on a mismatch. The model side
is reflection over every settable property of `UserPrefs` and `WidgetConfig`; the window
side is its source, because `Field` and `Page` are deliberately private and the window
cannot be built without a live panel. Every key has to be reachable, and every exception
has to be listed with a reason - so an exception is a decision rather than a gap.

**What its first run found:**

- Two keys nobody could reach: `PillWidth` and `PillHeight`, the island's size before it
  opens. They existed only in the JSON, changeable by hand-editing. Rows added, clamped to
  the same range the placement code clamps to.
- Four that are not settings at all, now listed with their reasons: `Extra` (twice - the
  `[JsonExtensionData]` bucket that keeps keys from a newer version), `FloatingRects`
  (remembered automatically when the window is dragged) and `FillMonitor` (set by the
  form-factor choice itself).

**The other direction is deliberately not tested:** a row pointing at a setting that no
longer exists is a typed C# reference, so a rename that breaks one breaks the build. A
regex would be a weaker copy of that. What the test does pin is that the window really
reads and writes the model rather than hard-coding values - more than 30 references, or it
fails.

It is also built not to pass vacuously: the walker has to find more than 30 keys including
`PrivacyMode`, `Cat.Size` and `Weather.Latitude`, or the assertions that follow never run.

Verified: 0 warnings, 163/163 tests (3 new), scrub clean, 23/23 links.
## 2026-12-09 - The pixel cat is a sprite now, not eight rectangles

Plan 6.3 asked for original art that is reviewable in git, integer-scaled, and no more
than eight frames per state. All of that is in place:

- **Art as text.** `assets/cat/*.txt` holds one character per pixel beside a palette
  file, and `tools/sprites/build-sprites.ps1` turns them into `cat.png` (states in rows,
  frames in columns) plus an 8x contact sheet for review. Running the script from the
  repository reproduced both files exactly - the property that matters, because it means
  a frame can be edited as a diff instead of redrawn in an editor.
- **Eight frames at 24x24:** two sit (a blink), four walk (four leg layouts), two sleep
  (one pixel flatter, so it breathes). Direction is the existing `ScaleTransform(-1,1)`;
  no frame is duplicated for the mirror.
- **Whole pixels only.** `CatSprites.ScaleFor` picks the multiplier from the monitor
  scale (1 at 100 %, 2 at 125 % and 150 %) and the size setting multiplies on top, with
  `BitmapScalingMode.NearestNeighbor` - a percentage would blur every edge the art has.
- **The schedule is pure.** `CatAnimation` decides how long a sit lasts (4-12 s), when a
  nap happens (18-60 s, rarely) and which frame shows; blinking and breathing advance
  every other tick, because a blink at walk speed is a strobe. Ten tests cover it,
  including the rule that the frame index never leaves the sheet.
- **It stands down** in full-screen apps (checked every tenth tick - the shell call is
  not free) and in the island and dock form factors, where there is no border to patrol.

Verified: 0 warnings, 160/160 tests (10 new). Two captures: with the cat on, its eye is
found at the expected 2x2 pixel in the running panel with its feet on a card border;
with `Cat.Enabled=false`, **0** cat pixels anywhere in the frame. Settings: on/off and
size, live. `THIRD-PARTY-NOTICES.md` records the art as original MIT work.
## 2026-12-09 - The motion catalogue exists, and the numbers a caller can read are tested

Plan 11.3 asked for the catalogue to be implemented through helpers rather than ad-hoc
storyboards. `Motion.cs` now carries **EnterFromBelow, HoverLift, Press, ShouldTween,
RingSweep, SkeletonShimmer, CrossFadeSlide, LayoutSettle and ToggleThumb** alongside the
existing fade helpers, each finishing and releasing its animation so the compositor goes
idle instead of holding a clock.

Two things were designed for testability rather than left to the eye:

- The **decisions are properties**: `EnterOffset`, `HoverLiftPx`, `PressScale`,
  `TweenDuration`. What a helper *would* do is a pure function of the motion level, so the
  tests assert that reduced motion and animations-off mean *nothing travels* without
  pumping a dispatcher. `ShouldTween` pins the rule that a card redrawing every second
  does not tween every second.
- **SkeletonShimmer carries its own time limit** (`RepeatBehavior` bounded by the cap), so
  a hung request cannot leave a forever-running animation behind it - the one infinite
  animation the plan allows is the one that stops on its own.

Two bugs were caught by writing it down rather than by looking at it: a press that queued
two animations on the same property would have cancelled the first (the card would never
come back up), and `Freeze` only takes a `CubicEase`, so the back ease in `LayoutSettle`
had to freeze itself.

**Perf gate (plan 11.4):** idle measured over a fresh profile, 30 s warmup and a 60 s
window: **0.85 % average, 1.05 % peak, 52 GDI objects** - the same as the previous
measurement and under the 0.94 % baseline, with no call sites added yet, so the catalogue
is proved not to cost anything before it is wired in.

Verified: 0 warnings, 150/150 tests (7 new). The two tests that construct WPF elements
run on a dedicated STA thread, because xunit runs MTA and WPF refuses - no new package
for that.
## 2026-12-09 - Full-history secret scan: clean, with one written-down false positive

gitleaks 8.28.0 over every commit in the repository: **38 commits, no leaks, exit 0**.

Before the allowlist there was exactly one finding, and it is worth recording because the
reason is not obvious: the generic-api-key rule reads `var keys = new[] { prefs.TgjuKey1,
prefs.TgjuKey2 };` as a credential assignment. Those are tgju feed *field names*
(`price_dollar_rl`, `price_eur`) that `CONFIGURATION.md` publishes as defaults -
configuration, not a secret. `.gitleaks.toml` allowlists that rule against that file and
nothing else, with the reason written into the file, so the next person does not have to
re-derive it and a real key written anywhere else still fails the scan.

The scan runs against committed history, so it is re-run after each batch of work; this
one covers everything through the widget-gating commit.
## 2026-12-09 - The guide works: a fresh agent added a widget, and told us where the guide lies

**The acceptance run (plan 13.4).** A session with no prior context was given the
repository and the guide's own copy-paste prompt. It produced **`pc-battery`** - the
laptop's charge and whether it is on mains - registered, given rectangles in all three
presets, demo data, 13 tests, settings rows and documentation, in one pass with 0 warnings
and every verification command green. The off-means-off requirement was met too: with the
widget off, `widget.log` has no battery lines at all and the dump reports the card
`visible=False`.

**What the run found in the guide** (the plan says fix the guide, not the agent):

1. Classic is 100 % packed, so any new card must take height from an existing one - and
   the task also said "do not modify other widgets". The guide now says this outright and
   tells the author to pick one donor and record it.
2. `--dump-layout` does not exit (the code says so) while `CONFIGURATION.md` claimed it
   does; the doc was wrong and is corrected.
3. The bare `Amberpane.exe` path in the guide's snippet does not exist; it now names the
   real build output.
4. The dump contains element names, not widget ids - the guide said "your card's id".
5. Demo mode correctly suppresses a stage, so "check the log for its absence" needs a
   non-demo run; the guide says which.
6. There was no scripted check for "off in every preset"; the guide now points at the
   dump for each preset.
7. `IsWidgetEnabled` lives in `MainWindow.Earbuds.cs`, which the guide never mentioned.

## 2026-12-09 - A widget that is off does no work (decision: the contract is checkable)

Until now only the earbuds stage asked `IsWidgetEnabled`; the phone poll, the timeline, the
AI-usage poll, the browser-profile disk scan, the metric sampler and the process pass all
kept running for cards that were not on the screen.

`WidgetProviders.cs` turns the rule into something a test can hold: every catalog widget
declares the provider it switches off, or is listed as display-only, and
`WidgetProvidersTests` fails when a card declares neither - which is exactly what would
have happened to `pc-battery` an hour later. The stages take their groups from the same
table, so the declaration is load-bearing rather than a comment.

**Proved from outside:** `tools/e2e-zero-requests.ps1` reads the widget list out of
`Widgets.cs` (so a widget added later is covered without anyone remembering), turns all 18
off, and counts what reaches a fake NectarLink: **0 requests**, against 8 with defaults -
the control run is what makes the zero mean something.

Verified: 0 warnings, 143/143 tests (9 new), scrub clean, e2e-zero PASS.
## 2026-12-08 - On-screen privacy and hide-on-lock (D16)

Two gaps the checklist had named as the biggest user-visible ones left.

**On-screen privacy (decision: `off` by default, the owner reads his own panel).**
`Privacy.cs` is the whole rule: `mask` puts a bullet where every visible character was
and keeps the whitespace, so a message and its mask occupy the same line and the strip
does not jump when the setting changes; `blur` leaves the string alone and lets a
`BlurEffect` do the work, which stops a glance but not a determined screenshot - and the
docs say so rather than implying otherwise. It is applied at the single place
notification bodies and chat notes are drawn, so no surface can be private while another
is open by accident; the `CHAT` chip, the clock and the panel's own words never carried
phone content and are drawn normally in every mode. The file tooltip, which repeats a
path, is dropped under mask (opening the file still works - that is the owner acting on
his own row). A settings change invalidates the received-row cache, so the new mode
applies to rows already on screen.

**Hide-on-lock (on by default).** The panel registers for `WM_WTSSESSION_CHANGE` and
answers it on the hook that already answers the hotkey: on lock it hides and records
only that the lock is what hid it, on unlock it shows and re-asserts the topmost band -
nothing else. The rule that matters is the one the test pins down: a panel the user had
already hidden with the hotkey stays hidden through a lock and is not resurrected by the
unlock. Registration failure logs once and leaves the panel exactly as it was before.

**A wording bug found on the way.** The connection checklist (and the offline card)
said "NectarLink data folder missing" whenever the `agents` subfolder was absent - even
with the folder present and an install that had simply never had an agent added. That
sent people to reinstall. It now distinguishes no-install from no-agent, and the
checklist's token row gained an "Open it" button, because opening NectarLink is the fix.

**Verified:** 0 warnings; 121/121 tests (16 new for `Privacy`); scrub clean; docs updated
(CONFIGURATION.md keys and a section, PRIVACY.md "On your screen"); `tools/e2e-privacy.ps1`
runs six cases end to end against `tools/fake-nectarlink.ps1` - mask, off, blur, lock,
lock-off, lock-hidden - every one PASS, with screenshots and pixel crops in the run
folders. The blur claim is answered from the files: the same text element, cropped in
both runs, drops from 52.6 to 8.2 mean edge energy.
## 2026-12-08 - First-run connection checklist, and four overlays that were in the wrong column

**The checklist (plan 6.0).** An offline card with no explanation is the worst first-run
experience this panel can offer, so it now opens a checklist once on a first run where the
phone half cannot work yet, and re-runs on demand from Settings -> Integrations. Every line
is checked against the real state rather than assumed: NectarLink installed (its executable,
found where it actually lives), running, agent token read, `/v2/status` answered, phone
paired and online. Each row says why in plain language and carries a button where a button
can help - open NectarLink, open the releases page. The summary counts the misses. It never
reopens on its own after the first run, and the PC half is explicitly stated to work with
none of it.

**A pre-existing layout bug found on the way.** The checklist rendered inside the right-hand
rail. Tracing the nesting showed the cause was not the new overlay: `claudeOverlay`,
`profileOverlay`, `addSiteOverlay` and the new `connectOverlay` were all nested inside
`rightCol` - a single-column rail - so the profile menu, the add-site dialog and the Claude
panel had been squeezed into that column all along. All four were moved to panel level with
an explicit `Grid.ColumnSpan`, and the checklist now covers the whole panel.

**Verified:** built with 0 warnings; 105/105 tests; scrub clean; screenshots in both states
(NectarLink present: 4 green with the phone offline and named; empty data folder: token and
API rows fail with the real reason), plus a log line recording what the checklist saw so a
future disagreement between state and drawing can be settled from the file rather than a
preview.
## 2026-12-08 - SoundcoreDesk: the dependency is now the public MIT library

The owner published the Soundcore client as
[SoundcoreDesk](https://github.com/luuucciiffeerr/SoundcoreDesk) under **MIT**, which
settles decision D13 completely: the earbuds widget is built on a normal open-source
dependency with a normal obligation (reproduce the permission notice where a copy is
distributed), and `THIRD-PARTY-NOTICES.md` now carries the full MIT text with the
copyright line.

**Amberpane was switched over to it:**

- **Build.** The project reference, the namespaces (`SoundcoreDesk.Core.*`) and the
  compile define (`SOUNDCOREDESK`) all moved. `Directory.Build.props` looks in three
  places, in order: a sibling `SoundcoreDesk` checkout (what a contributor clones),
  the author's own layout, and the older `LibertyDesk` checkout the project was renamed
  from - so every machine that could build before can still build, and a stranger's clone
  now has a documented `git clone` line in the README. The API turned out to be
  compatible: no code changes beyond names were needed.
- **Runtime.** This was the real compatibility work: the panel stood down by looking for a
  process called `LibertyDesk`, and the public app is `SoundcoreDesk.exe` - so it would
  have missed it and fought the user's own app for the single control channel. Detection
  now checks **both** process names, the locator searches **both** install layouts and
  **both** checkout names, and the card names whichever one is actually holding the
  earbuds instead of guessing. User-facing strings and the settings action say
  SoundcoreDesk.
- **Proven live**, with the owner's SoundcoreDesk running: the panel logged
  `earbuds: SoundcoreDeskBusy - SoundcoreDesk is controlling the earbuds. Close it to read
  them here.` and disabled the mode buttons - exactly the intended stand-down, against the
  published app.
- **Scrub allowlist.** The repository URL now appears in the README, the notices, the
  decisions and the packager, so `scrub-check` gained `tools/scrub-allow.txt`: a line
  matching a pattern is still reported unless it contains one of a few deliberate, public
  references (currently `github.com/luuucciiffeerr/`). The allowlist file itself is
  excluded from its own scan, and anything else that matches is still a leak.

**Verification:** 0 warnings in both variants; **105/105 tests** with the dependency,
**87/87** without; scrub clean; 23/23 links; e2e chat PASS.

## 2026-12-08 - Phases 5, 9 and 10 closed out; the publish checklist written

**LibertyDesk (owner's clarification).** It is his own software, written for personal use
and authorised here, so decision D13 is closed: the dependency is cleared for this project,
`package-release.ps1` includes it by default and *says so* on every run instead of
refusing, and `-NoEarbuds` builds without it. Whether LibertyDesk itself ever gets a
LICENSE file and goes public remains his separate call.

**Phase 5 - the settings surface.**
- **Motion page**: level (Full / Reduced / Off / Follow Windows), speed (0.5-2) and a
  Preview that fades the panel once. `MotionGate` turns the level plus the Windows switch
  into one decision, every duration now runs through the speed multiplier, and Reduced keeps
  the fade while dropping movement and capping itself at 83 ms.
- **Shortcuts page**: a global show/hide hotkey (letters, digits, F1-F24 with modifiers),
  registered on request, refused politely when another program owns it, unregistered at
  exit - the same toggle the tray already uses. `Ctrl+Alt+Space` is deliberately not offered.
- **Advanced page**: reset everything (the reversible `.bak` move), open the logs, and a
  pointer at `--safe-mode`.
- **`SettingsDocumentationTests`**: every key the documentation shows in JSON must exist in
  the model at the level the document puts it. It found real drift on its first run (a
  monitor name read as a key; a plaintext token still documented in `prefs.json` after it
  moved to the secret store) - both fixed. Dictionary keys are the user's own, so only their
  values are checked.

**Phase 9 - the stranger-facing docs.** `GETTING-STARTED` (zip to panel), `TROUBLESHOOTING`
(three commands, then symptom tables for the phone, the panel and the earbuds),
`COMPATIBILITY`, `LAYOUT-AND-FORM-FACTORS`, `MOTION`, `PRIVACY` (every file, every host,
every default). `CODE_OF_CONDUCT` (Contributor Covenant 2.1). `tools/check-links.ps1` now
runs in CI: **23 local links across 30 files, all resolve**, so a renamed doc cannot leave a
dead link behind.

**Phase 10 - repository health.** Issue forms for bugs, features and widget requests (they
ask for the version, Windows build, NectarLink version, monitors/DPI and the redacted
diagnostics bundle), a pull request template that demands the verification that was actually
run, CODEOWNERS, dependabot. `scrub-check` skips CODEOWNERS: naming the repository owner is
the file's purpose and the handle is public by construction there.

**Deliverables.** `PUBLISH_CHECKLIST.md` mirrors the Definition of Done item by item with
evidence and names the gaps; `private/DRAFTS.md` holds the Discussion post and the issue
draft for the NectarLink project, ready but **not posted** - that is the owner's call.

**Verification (all green):** 0 warnings in both build variants; **93/93 tests** with
LibertyDesk.Core, **75/75** without; scrub clean; 23/23 links; `e2e-chat` chat and fallback
PASS; release package 72.4 MB with `SHA256SUMS`.

**Still open** (tracked in `PUBLISH_CHECKLIST.md`): the first-run connection checklist,
privacy mode and hide-on-lock, the rest of the settings matrix and the key-to-control half
of the parity test, unit tests for the flash trigger, the full motion catalogue, the sprite
pipeline for the cat, the full-history secret scan before any push, CI on a real remote, the
"fresh agent adds a widget" run, and everything in `MANUAL_QA.md`.

## 2026-12-08 - Phase 5 (first slice), release guard, contributor guide

- **Settings search.** A box in the header filters **every page at once** by label or help
  text and renders the hits as a real page, so a hit is edited with the same getter and
  setter it has on its own page; its help says which page it came from, and clearing the box
  goes back to where you were.
- **Revert, per row and per window.** Every row shows a `↺` glyph while it differs from
  how it was when the window opened; **Revert** in the footer puts all of them back. Both
  work without knowing the factory default, which is what makes a settings window safe to
  experiment in.
- **Export / Import.** One JSON file holds both documents (`prefs` and `settings`); import
  applies it to the **running** panel - layout, placement and integrations refresh without
  a restart. Tokens are not in the file (the secret store is not part of the document) and a
  test asserts that. Four `SettingsRoundTripTests` cover both documents, a partial file
  from an older build, and the token exclusion.
- **A layout bug the search found.** Nine anchor pills in one row squeezed the label column
  to 15 px and wrapped its help text into a 2800 px column. Choices now wrap, labels keep a
  minimum width and controls a maximum one; the window's minimum width went 780 -> 900.
- **The package cannot ship the unlicensed dependency by accident.** `package-release.ps1`
  now refuses to build while `LibertyDesk.Core` is in the build (decision D13) unless you
  pass `-AllowEarbuds`, and says exactly what to do instead. Verified both ways: refuses
  with a clear message, and packages with the flag (72.4 MB zip, SHA256 recorded).
- **`docs/ADDING-A-WIDGET.md`** - the ten-step recipe with the earbuds card as the worked
  example, the rules, the checklist and a copy-paste prompt for an agent, plus the exact
  verification commands. It is explicit that the `IWidget` / `SettingDescriptor` path is
  declared but **not wired yet**, so nobody registers a factory and wonders why nothing
  renders.
- **`docs/MANUAL_QA.md`** gains the owner's checks for the earbuds (including the
  LibertyDesk stand-down), the four form factors (drag, resize, hover, pin, keep-clear,
  150 %) and the settings actions.

**Verification:** 71/71 tests, 0 warnings, scrub clean, `e2e-chat` chat and fallback PASS,
release package produced (and refused without the flag).

**Still open for Phase 5:** the rest of the settings matrix (Motion, Shortcuts and Advanced
pages), descriptor-driven widget options, and the schema-parity test that fails when a key
has no UI. Then Phases 6-8 (features, motion, UX), 9 (remaining docs pages), 10 (CI on a
real remote), 11 (QA matrix) and 12 (publication).

## 2026-12-08 - Phase 4: four form factors, one placement calculation

- **`WindowPlacement.cs`** does every placement as a pure function of the settings (no
  Win32, no screens, no WPF): four modes, nine anchors, three size modes, offsets, margin,
  keep-clear zones, per-monitor remembered rectangles and DPI scaling in one place. Four
  ad-hoc placement routines would have disagreed with each other and with the work area.
- **Wallpaper** is unchanged - a settings file with no `Mode` resolves through its own
  `FillMonitor` switch and computes exactly the old rectangle (test + real dump: the
  same rectangle as before, to the pixel).
- **Floating**: a normal window that is dragged by a 48 px header band and resized from a
  6 px edge band, answered through `WM_NCHITTEST` (a borderless window has no built-in
  chrome). The header band refuses to swallow a click on anything interactive, and the
  rectangle is remembered **per monitor** when the drag ends.
- **Dock bar**: a bar along the top or bottom edge showing the Strip row. The canvas now sits
  in a host the size of the visible band, so a 209 px bar shows the 209 px row at its own
  proportions instead of squashing the whole panel into a strip; the panel header is hidden
  in this mode because a squeezed header is not a bar.
- **Island**: a pill clipped with `SetWindowRgn` (pixels *and* hit testing, no layered
  window - decision D6), parked with `WS_EX_NOACTIVATE` so hovering never steals focus, that
  opens on a deliberate 250 ms hover and closes 600 ms after a real departure, with an 8 px
  hysteresis band. It opens at the panel's own aspect so nothing stretches, and clicking the
  pill pins it open (Esc closes). The hover rules live in `IslandHover`, a pure state
  machine, so they are tested without a window.
- **Keep-clear rectangles** shrink the window by the cheapest side and never move it; a zone
  that cannot be satisfied is left alone rather than making the panel vanish.

**Verification**

- **67/67 tests** (placement math, keep-clear trimming, anchors/margins at 100 % and 150 %,
  island hover timing, plus everything from Phase 3); the build without LibertyDesk.Core is
  green too (**49 tests**), 0 warnings both ways.
- **Placement dumps on the real machine** (two monitors): legacy, wallpaper, floating, dock,
  island and percentage size all land on the exact expected rectangle on the secondary
  monitor at 100 %; wallpaper, floating, dock and island also verified on the primary at
  **150 % DPI** (e.g. floating 900x600 DIP -> 1350x900 px at 15,15 with a 10 px margin).
- **Click safety**: `e2e-chat.ps1` **PASS in floating mode** (new `-PreSettings` argument
  seeds the profile's placement), proving the custom hit-test does not swallow the Send
  button or the composer; chat and fallback still PASS in wallpaper mode.
- **Island, live**: a real cursor moved onto the pill opened it (`260x44` -> `1120x580`,
  the panel's own aspect) and moving away collapsed it back, with `island expanded` /
  `island collapsed` in `events.log`.
- **Layout unchanged**: classic 17/17 and compact 17/17 against the preset tables; strip
  8/8 visible plus 9/9 once enabled (they are hidden by design in that preset).
- **Idle**: **0.85 %** CPU over the documented 30 s warmup + 60 s window (baseline
  **0.94 %**), 261 MB, GDI 54, and **no layout flapping** in a passive soak - the island's
  100 ms hover watch runs only in island mode, so wallpaper mode pays nothing for it.
- **Screenshots**: wallpaper, floating, dock bar (phone, clock, music and all six metric
  cards in the bar) and the island pill (dot, time, phone battery).

**Left for the owner (handing to `docs/MANUAL_QA.md`)**: the 10-minute soak with the
taskbar auto-hide toggled (it changes the shell's work area, which is the owner's machine to
touch), and the island's click-to-pin and Esc on real hardware.

**Next:** Phase 5 (the full settings matrix with schema-parity tests), then the motion
catalogue, QA and the release package.

## 2026-12-08 - Phase 3: widget framework, layout presets, earbuds widget

- **Widget framework.** `Widgets.cs` defines a catalog entry (id, title, glyph, category,
  default/min size, element name) and `WidgetCatalog` holds the 17 cards the panel already
  draws, including `earbuds`. A widget off in the active preset does no work at all - no
  poll, no radio, no timer - which is what "disable" has to mean.
- **Layout engine and presets.** `LayoutPresets.cs` ships four layouts as explicit,
  reviewable tables: **Classic** (the original fixed grid, never moved), **Compact**
  (tighter margins, wider main column), **Strip** (one row for an edge bar; everything
  outside the row off by default) and **Custom** (starts as a copy of Classic).
  `LayoutEngine.cs` enters/leaves the canvas, restores origin and margin, and keeps the
  preset's visibility authority. User edits are stored **per preset**, so switching layouts
  cannot throw away work done in another one.
- **Settings > Widgets.** Preset picker, a per-widget enable toggle for the active preset,
  and "Reset this preset" (clears only that preset's edits).
- **Earbuds widget (Soundcore, via the owner's `LibertyDesk` library).** `Earbuds.cs`
  owns the RFCOMM connection and publishes an `EarbudsSnapshot`; `MainWindow.Earbuds.cs`
  draws the card (device, state, left/right/case battery, ANC mode buttons, mode detail).
  The card honours the owner's rule that the earbuds take one control client: while
  `LibertyDesk` is running the service stands down and the card says
  **"Controlled by LibertyDesk"** with the mode buttons disabled, rather than fighting it
  for the radio. Settings has a device-name field, poll interval, case/detail toggles and
  an "Open LibertyDesk" action (`LibertyDeskLocator` finds it by process, shortcut or
  install folder - never a guessed path).
- **Diagnosis over guesswork.** `EarbudsService` now logs one line **per state change**
  (not per poll), so "why does the card say that" is answered by the log instead of a
  re-run. This is how the earlier "No paired Soundcore earbuds" reading during a
  LibertyDesk conflict was settled: re-running showed `LibertyDeskBusy` as expected.
- **Verification.** Release build 0 warnings; **37/37 tests** (the new `EarbudsTests`
  cover mode wording, clamping, honest battery text, device choice and the non-Soundcore
  refusal); `e2e-chat.ps1` **chat and fallback both PASS**; `scrub-check.ps1` clean;
  **dump-vs-table 17/17 for all three presets** (`--dump-layout` against the tables in
  `LayoutPresets.cs` - Strip's nine default-hidden widgets were verified by enabling them
  the way Settings does, then re-dumping: all match).
- **Screenshots.** Demo capture shows the card with synthetic data; a real-mode capture
  with `LibertyDesk` running shows the honest stand-down state.
- **The dependency does not break anyone else's build.** `Directory.Build.props` looks for
  the sibling `LibertyDesk.Core` project and defines `LIBERTYDESK` only when it is there.
  Without it (a stranger's clone, CI) the earbuds radio code is not compiled at all, the
  card reads "Not built into this copy." and nothing else changes - no hole in the rail, no
  control that silently does nothing. Verified both ways: `-p:AmberpaneNoEarbuds=true`
  builds with **0 warnings / 19 tests**, the normal build with **0 warnings / 37 tests**.
  This also narrows decision D13: the missing LibertyDesk license gates the earbuds widget,
  not the application.
- **Next:** Phase 4 (form factors), Phase 5 (full settings matrix), motion catalogue, QA,
  release package.

## 2026-12-08 - Phase 2: safe mode, demo mode, screenshot, idle re-check

- `--safe-mode` starts with no integrations and no motion; `--demo` fills the panel with
  visibly synthetic data (DEMO badge, "Demo Phone", sample notifications, demo process
  names) and fetches nothing; `--screenshot <png>` renders the window once and exits.
  Together they produce documentation and CI captures without a phone or personal data.
- Animation and network gates share one `App.NetworkOff`, so a demo or diagnostic start
  cannot silently reach a phone or a web endpoint.
- Fixed a real UI bug found by the demo capture: a notification arriving between phone
  polls was drawn on top of the stale "no notifications" line. `ApplyNotifications` now
  settles the empty-state text itself instead of waiting for the next poll.
- Idle re-measured with the documented method (30 s warmup, 60 s window, same session,
  fresh profile): **0.94 %** for this build vs **0.96 %** for the baseline build; 425 MB vs
  418 MB. The earlier 1.5 % sample used an 8 s warmup and is not comparable.

## 2026-12-08 - Phase 2: test project, secret store, safer prefs

- **Tests.** `tests/Amberpane.Tests` (xunit, 10 tests) and `Amberpane.slnx`; `dotnet build`
  and `dotnet test` at the repository root now cover the app and the tests. Covered:
  atomic write (content, overwrite, no `.tmp` left, missing folders), legacy migration
  (copies, leaves the source, never overwrites, writes the marker), prefs round-trip,
  unknown-key preservation, plaintext-token migration, secret round-trip/removal.
- **Secrets (rule 9).** `Secrets.cs` stores values with DPAPI for the current user in
  `secrets.dat`. `ClaudeMonitorToken` is no longer serialized to `prefs.json`; a plaintext
  value in an older file is moved out on load. The tests assert it appears in neither file.
- **Forward compatibility.** Unknown keys in `prefs.json` survive a save
  (`JsonExtensionData`), so upgrading and downgrading cannot silently drop settings.
- **CLI.** `--version` prints the informational version (redirect stdout to capture it from
  a GUI-subsystem exe). `--reset-settings` moves `prefs.json`, `settings.json` and
  `secrets.dat` to timestamped `.bak` files, so the reset is reversible.
- Verified: solution build 0 warnings, 10/10 tests, `e2e-chat.ps1` chat and fallback both
  PASS, scrub-check clean.

## 2026-12-08 - M1: real-phone chat confirmed

- The composer delivered a real chat note through a local NectarLink build carrying the
  `POST /v1/chat` patch (local API level 3): the route answered `200` with an id, and the
  note arrived on a paired phone as a message bubble. This closes the chat goal at the
  device level; the automated harness (`tools/e2e-chat.ps1`) covers the transport.

## 2026-12-08 - M1: chat proved end to end, no phone needed

- The composer was exercised against a stand-in NectarLink (`tools/fake-nectarlink.ps1`) that
  speaks the same loopback contract, so the whole path is now reproducible on any machine:
  - **chat mode:** `POST /v1/chat` -> `Sent to <phone> as a chat note`, nothing sent as a
    file, and the note appears in the `FROM THIS PHONE` strip as `CHAT`.
  - **fallback mode:** the stand-in answers `404`, the app writes `e2e-....txt` and posts it
    through `/v1/send` -> `Sent as e2e-....txt - this NectarLink has no chat route`.
  `tools/e2e-chat.ps1` drives both (UI Automation types the note and clicks Send) and prints
  PASS/FAIL; both modes pass.
- New `--nectar-dir <dir>` argument reads the local-API token and port from a chosen folder
  instead of the real NectarLink install, so the test never reads or changes the owner's
  files. Documented in `docs/CONFIGURATION.md`.

## 2026-12-08 - M1: NectarLink chat patch verified, "Open NectarLink" affordance

- The upstream patch on `feat/local-api-chat` (`POST /v1/chat`, API level 3) builds and its
  tests pass: `cargo test -p nectarlink-desktop local_api` -> **24 passed, 0 failed** after a
  5m31s cold build of the Qt/cxx-qt desktop crate (MSVC 18 BuildTools + Qt 6.12.0 msvc2022_64).
  The four chat assertions (blank text, oversized text, no paired phone -> `no_device`,
  malformed JSON, named-phone isolation) are folded into the existing auth/route test and all
  pass. Nothing is pushed; the branch is local until the owner says go.
- The panel now offers to open NectarLink instead of leaving a dead end. `NectarLocator.cs`
  finds the exe without hard-coding a path (running process -> uninstall registry ->
  Start Menu shortcut -> usual install folders), focuses the running window or starts it, and
  returns a message the header button and the tray item both surface through a toast and the
  log. Verified by driving the header button through UI Automation with the fresh profile:

  ```
  [nectar] NectarLink is running, but it has no window to show (it may be in the tray).
  ```

  which is the honest answer here (NectarLink was running tray-only), so no process was
  started behind the owner's back.

## 2026-12-08 - M1: real chat text (send path)

- The composer now sends through `POST /v1/chat` when the NectarLink build has it, so the
  text arrives as a **message bubble** on the phone instead of a `.txt` file. When the
  route answers 404 (`ApiResult.RouteMissing`), it falls back to the file route and the
  status line says so honestly instead of pretending.
- Receiving was already correct: `GET /v1/timeline` returns notes as kind `message` with
  the text in `detail`, and the received strip renders them (verified in
  `ReceivedKinds`/`ReceivedBody`).
- Against the installed NectarLink the route answers **404**, which is exactly the case the
  fallback and its log line cover (`[chat] note sent ... as a file (this NectarLink has no
  /v1/chat)`).
- Upstream: `POST /v1/chat` implemented in a NectarLink clone (route, handler, API level 3,
  `docs/api.md` section, four tests). Branch and DCO-signed commit prepared; nothing is
  pushed.

## 2026-12-08 - M1: .NET 10, settings window, baseline tooling

- **Retargeted to `net10.0-windows`** (D4). SDK 10.0.404 installed; `global.json` pins it,
  `Directory.Build.props` turns warnings into errors, and the build is clean with **0
  warnings**. `System.Diagnostics.PerformanceCounter` no longer needs a PackageReference
  (net10 ships it; NU1510 failed the build until it was removed). WFAC010/WFO0003 (a
  Windows Forms analyzer asking for DPI settings out of the manifest) is suppressed with a
  comment: this is a WPF-first app and per-monitor-v2 in the manifest is the supported path.
- **Parity:** the net10 build dumps the same 16 card rectangles as the net8 baseline -
  **0 of 16 rects differ**. Idle CPU 0.98 % vs 0.83 % (+0.15 points, inside the +0.3 rule),
  working set 266 MB vs 259 MB, handles 1481 vs 1464.
- **`--dump-layout [file]`** writes card rectangles + the live palette to JSON
  (`LayoutDump.cs`); `docs/baseline/layout.json` is the Classic preset's source of truth.
- **Baseline tooling:** `tools/measure-idle.ps1` (60 s window, normalised by core count),
  `tools/capture-window.ps1` (PrintWindow, optional title filter),
  `docs/baseline/inventory.md` (hosts, timers, files written, processes started).
- **Settings window** (`SettingsWindow.xaml`): pages are lists of typed fields rendered by
  one routine, so a new option is a field rather than a screen. Pages: Integrations
  (weather + city search, rate provider, AI usage), Layout (monitor, fill, size, margin,
  topmost), Appearance (secondary calendar), About (version, data folder, licenses).
  Changes apply to the running panel immediately (debounced save) via
  `MainWindow.Settings.cs`; opened from the tray menu or `--settings`.
- Verified: window opens at 940x660, all four pages render, and the panel keeps its
  placement. Screenshot kept in `private/baseline/settings.png`.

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