# Progress log

Newest first. One entry per phase/commit of substance: what was done, what was verified,
what is next.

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
to the Startup exe and restarted: window at -1600,0 1600x828, `Until` seeded, music cover and
ring visible in Compact, profile overlay opened above the Compact cards and closed with its X.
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