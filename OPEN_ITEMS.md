# Open Items

Lucifer's live request tracker for Amberpane. Source of truth: this folder (`C:\github\Amberpane`).

**Convention:** every new request is added here as an unchecked item. An item is only ticked and
removed (moved to **Done** at the bottom) after it is implemented, builds green, tests pass, and
the running panel visibly shows it.

## Open

- [ ] **Earbud battery wrong** — fixed in `Earbuds.cs` (protocol steps 0–5 → 20% each, the same
  mapping SoundcoreDesk uses) and covered by tests. Waiting for a live check with Bluetooth on
  (Windows had Bluetooth off during verification).
- [ ] **Pinned apps drag and drop** — implemented: drag a shortcut/program (.lnk, .exe, .url,
  .bat, .cmd) onto the **Pinned apps** card to pin it; unit-tested. Live drag check still to do.
- [ ] **Reminder interrupts from the Telegram bot** — bot `Mailbox` tab + read-only
  `doGet?action=mailbox` and the panel overlay built and verified against a local mock (cards
  stack upward bottom-centre, tick erases locally and stays dismissed, cards survive restart,
  no timer). Waiting for the real Apps Script URL + token in Settings and one real reminder.
- [ ] **Premium design system + UI/UX pass (UI/UX Pro Max)** — next: analyze the app, establish
  a premium design system, improve typography, spacing, hierarchy, colour, micro-interactions,
  responsive layouts and accessibility without losing any functionality; add runtime/hardware
  optimisations that keep every feature.

## Done

- [x] **Music player cover bug** — album art moved into its own header row above the progress
  bar; bar now has its row to itself (verified on the running panel).
- [x] **Until-date timer (16 Ordibehesht / 6 May)** — round progress ring under the music
  player in the clock card: percent in the ring, days left, `16 Ordibehesht · 6 May`. Seeded
  start 2026-12-26, target 2027-05-06; editable in Settings → General (verified on the running
  panel).
- [x] **Open-in-profile overlay under the layout** — `panelBody` (which holds the in-panel
  dialogs) now sits above the canvas layout surface; in Compact the profile menu renders above
  the cards and its buttons receive clicks (verified live).
