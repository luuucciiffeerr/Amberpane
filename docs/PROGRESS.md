# Progress log

Newest first. One entry per phase/commit of substance: what was done, what was verified,
what is next.

## 2026-12-26 - Text and number readability over the pale backdrop

The owner asked for the numbers and text in the UI to be more readable over the pale
(glowing) background by raising their opacity.

**Palette and surfaces:** `Theme.DarkRamp` now uses brighter primary ink (L 0.97), a much
brighter secondary/dim ink (L 0.70, clearing 7:1 on a card instead of ~4.8:1 before any
opacity), and a brighter accent text (L 0.70, fills unchanged). The light theme's dim ink
also moved to L 0.29. `ApplyThemeColors` paints surfaces nearly opaque (surface 244, card
242, cardAlt 246, chip 248, hover 250, line 205, lineSoft 190) so the aurora glows behind a
card cannot wash the ink out; state text colours were lifted (good 0.74, warn/bad 0.70).
`App.xaml`'s default brushes were updated to match.

**Removed dimming multipliers:** every text-only `Opacity` (0.65-0.8) in `MainWindow.xaml`
(hints, captions, status lines, music app, table hints, clock secondary date) and the three
in `MainWindow.Panels.cs` (profile host, weather timestamps) were removed so text paints at
full opacity; decorative/animation opacity values were left alone.

**Verified:** build 0 warnings, 331 tests green (`ThemeTests` secondary-ink bar raised to
AAA 7:1 across four hues), format and scrub clean. Published and deployed to the Startup exe;
live screenshot confirms labels, table numbers and secondary text are clearly legible over
the glow.

## 2026-12-26 - Animated second accent removed; random per-launch backdrop restored

The owner reported the breathing second sheen (D21) as an unsmooth pale wash that made the
whole panel hard to read, and asked for it to be removed and for a new random pattern on
every launch, as before.

**Removed:** `sheenSecond` from `MainWindow.xaml`; `BuildLiquidAccent`,
`ApplyLiquidMotion`, `StepLiquidAccent`, `SecondAccentShift`, `_sheenSecondStop`,
`_liquidTimer`, `_liquidPhase` from `MainWindow.Panels.cs`; and the `Motion.Changed`
event and `Motion.Stretch` helper that existed only for it (`Motion.Paused` is a plain
property again). No background timer or per-frame work is left.

**Random per-launch backdrop:** the original aurora is back as a pure generator,
`AuroraPattern.Generate` in `Appearance.cs`: four large soft glows at random positions,
sizes (360-680), alpha (22-42) and hue offsets (-34..+34), painted once at launch behind the
single static accent sheen band. `AuroraPatternTests` pins different seeds -> different
patterns, same seed -> same pattern, and every orb in bounds.

**Verified:** build 0 warnings, 330 tests green, format + scrub clean. Published to dist,
deployed to the Startup exe. Two consecutive launches differed across the backdrop (mean
absolute channel difference 4.37 on a 6 px sample grid) while both screenshots stayed dark
with readable text; no pale wash. Idle after warmup: 0.62 % average CPU over 20 s, 435 MB
working set; `reminders: mailbox reachable` still logged. Docs D21 marked superseded, D27
added, MOTION and PUBLISH_CHECKLIST updated.

## 2026-12-26 - Premium UI/UX pass, compact fit fix, until ring centred, runtime trims

**Compact fit.** The Compact preset's first row started at y=34, under the 40 px header line,
so the runtime clearance shift pushed the whole canvas down and left the bottom cards flush
with the window edge (process tables and the Claude card cut mid-row). `CompactRects` now
starts at y=44 and ends at y=812 on the 828 canvas: 12 px gaps in the left column, 10 px in
the middle and right rail, 16 px of clear air at the bottom, the AI usage card took height
from pinned apps (which sizes to its rows). Two layout tests pin this down: every Compact
card starts below the header line, ends above the bottom air, and no two overlap. Live
`--dump-layout` shows all bottom cards ending at 812 and the screenshot shows the window
background below them.

**Until ring centred.** The countdown ring under the music player was right-aligned past the
queue area. `untilHost` now lives between two equal star columns, so it sits on the music
column's midline under the controls and progress bar; the queue/lyrics text wraps in the
space to its left.

**Design system polish (UI/UX Pro Max principles, existing identity kept).**
- App-wide keyboard focus ring: `FocusVisualStyle` keyed to `SystemParameters.FocusVisualStyleKey`
  (2 px accent outline, -3 margin, no layout shift) applies to every focusable control;
  `InputBox` also lights its border on hover/focus and uses the accent selection brush.
- `HoverBrush` palette token (accent-tinted, one step above `ChipBrush`), set in
  `ApplyThemeColors` for both dark and light ramps; list/tile hover states use it.
- `PillButton` and `TileButton` hover as a translucent state layer over the control's own
  fill (the TextBrush veil at 0.08) instead of replacing the background, so accent-filled
  buttons stay accent under the pointer; disabled buttons dim to 0.45.
- `TextOptions.TextFormattingMode="Display"` on the main window (already on Settings/Todo).
- Reminder cards: 440 px wide, 14/10 padding, 16 radius, GPU drop shadow (`RenderingBias.Performance`),
  13 px title, 36x36 tick button (was 32), named automation peers.
- Automation names added for the Settings revert button; the music play/pause button keeps
  its name in sync with its glyph.

**Runtime.**
- `SystemMetrics.SampleNet` caches the chosen adapter for 15 s (and re-picks on read failure)
  instead of enumerating `NetworkInterface.GetAllNetworkInterfaces()` every second.
- `RingBuffer.Max()` scales the net sparkline without a `Snapshot()` copy each tick.
- Sparkline slide animation is skipped when motion is off or reduced.
- Measured idle after restart: 0.73% average CPU over 20 s (16 cores), 440 MB working set.

**Verified:** build 0 warnings, 327 tests green (two new layout tests), `dotnet format`
clean, scrub clean. Published to dist, deployed to the Startup exe, restarted; screenshot
confirms the compact layout, centred until ring, and bottom air; settings/docs regenerated.

## 2026-12-26 - Earbud battery, music cover, until timer, overlay z-order, pins drop, reminder pop-ups

**Earbud battery.** `Earbuds.cs` now maps the Soundcore protocol's raw 0-5 battery steps to
percent in `From()` (`BatteryPercent`: `Clamp(step, 0, 5) * 20`, negative stays missing),
the same conversion SoundcoreDesk.App uses. `NectarClient` phone-battery parsing is untouched.

**Music cover.** The album art moved out of `musicTrack` (where it sat centred on the 6 px
progress bar) into its own header row: [42x42 art] [title / artist / app] [Queue]. Apps with
no cover keep the placeholder note; the bar row has only controls, bar and time.

**Until-date timer.** `UntilTimer.cs` (pure date math) + `UntilTimerPrefs` seeded on first
use: start = first-run day (2026-12-26), target = next 6 May (16 Ordibehesht, 2027-05-06).
`UpdateUntil` draws a 68 px ring in the clock card under the music player (percent centre,
days left, `16 Ordibehesht · 6 May`), redrawn only when the day or settings change. Settings →
General exposes on/off and both dates. Docs table regenerated.

**Open-in-profile overlay.** `panelBody` got `Panel.ZIndex="56"` so in Compact/Custom/Strip
the in-panel dialogs (profile menu, add-site, Claude settings, checklist) paint and hit-test
above the canvas cards (ZIndex 50). Empty panel body space still passes clicks through.

**Pinned apps drop.** `PinDrop.cs` resolves `FileDrop` onto `cardPins` (`.lnk`, `.exe`,
`.url`, `.bat`, `.cmd`; deduped case-insensitively); card border lights with the accent while
a valid drag hovers; drop saves, rebuilds, toasts. Empty state mentions dropping.

**Reminder interrupts.** `reminder/Code.gs`: new `Mailbox` tab (created by `setupSheet`),
written by `checkAndSendReminders` right after the Telegram send with delivery ID = reminder
id + due instant (deduped, recurring/snooze get new IDs, pruned to newest 300). Read-only
`doGet?action=mailbox&token=...` gated by new `WIDGET_TOKEN` Script Property; no write
endpoint. Panel: `Reminders.cs` (prefs, parser, HTTP client, local store in
`reminders.json`, formatter), `MainWindow.Reminders.cs` (poll stage piggybacking the panels
loop with backoff, zero calls when unconfigured/network off, titles never logged; overlay in
the root Grid at ZIndex 80 outside every layout preset; bottom-centre cards stacking upward,
title + local 24h time + accent tick; `Motion.EnterFromBelow` entry and `FadeOut` on tick;
no auto-dismiss; cards persist across restarts; hidden in dock/island-collapsed). Settings →
Integrations: URL, token (DPAPI `reminder-mailbox-token`), poll seconds, Test.

**Verified:** build 0 warnings, 325 tests green, `dotnet format` clean, scrub clean. Deployed
to the Startup exe and restarted: window placed on the second monitor's full work area, `Until`
seeded, music cover and ring visible in Compact, profile overlay opened above the Compact cards
and closed with its X.
Reminder mailbox exercised against a local loopback mock (two cards appeared, newest at the
bottom; ticking via UIA removed one card and wrote `Dismissed`; it stayed erased on the next
poll; restart restored the remaining card). Test prefs/store were cleaned up afterwards.

**Next:** real Apps Script URL + token in Settings for a live reminder; final UI/UX Pro Max
design-system and runtime-optimisation pass.

## 2026-12-18 - ARMOURY CRATE profile buttons under the battery indicator

The owner asked for three compact buttons - Silent, Performance, Turbo - that show the active
ARMOURY CRATE profile and switch it on click, then specified where: on the battery card,
under the battery indicator. They sit there as a segmented strip (`ProfileButton`, 10.5 px,
10,2 padding) in a new Auto row at the bottom of `cardBattery`. The battery's row in the
right rail grows 74 -> 106 px and the launcher row gives up exactly that much (238 -> 206),