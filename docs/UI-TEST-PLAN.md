# UI/UX test plan

This is the plan the automated smoke test (`tools/ui-smoke.ps1`) implements. It exists
so that "the panel looked fine on my desk" is never the only evidence: every control on
every surface is driven, and each one has to produce an observable result.

    powershell -NoProfile -File tools/ui-smoke.ps1
    powershell -NoProfile -File tools/ui-smoke.ps1 -NoSweep     # named flows only

Exit code 0 means every assertion passed; the report is `ui-smoke-report.txt` in the run
folder. It needs a Release build and a second monitor is not required, but the panel must
be the topmost window at the points it clicks, so the tool pushes the foreground window
aside first (never the panel: it is non-activating by design).

A control without a *named* flow still gets Phase C, and any control that produces no
visible change at all in demo mode is listed as a NOTE rather than a failure - a control
can legitimately do nothing until its precondition exists (a phone, a real pair of buds).
The named flows are the ones that carry real assertions.

It complements, and does not replace, `docs/MANUAL_QA.md`. Manual QA covers the things a
machine cannot feel (a phone that is really in the room, earbuds that are really on the
desk, "does it stay behind other windows"). This plan covers everything else.

## 1. What is in scope

| Surface | Window | How it is reached |
| --- | --- | --- |
| Panel | `Amberpane` | the app itself |
| Settings | `Amberpane settings` | header **Settings**, tray menu |
| To-do | `Amberpane to-do` | header **To-do**, tray menu |
| Connection checklist | in-panel `connectOverlay` | first run, Settings → Integrations |
| Profile menu | in-panel `profileOverlay` | clicking a launcher tile |
| Add-site dialog | in-panel `addSiteOverlay` | **+ Add** in *Open in profile* |
| Claude server panel | in-panel `claudeOverlay` | gear on the Claude card |
| Modal dialogs | OS dialogs | file pickers, "End task?" confirmation |

## 2. What "pass" means

A control passes when all of these hold:

1. It is **reachable**: enabled, not offscreen, has a non-zero rectangle, and the pointer
   can land on it (not covered by another element).
2. It **does something**: invoking it changes the UIA tree, opens a window, flips a
   toggle, or writes a log line. A control that swallows the click is a failure, not a
   pass — this is exactly the class of bug the panel had (overlays opened off to the left
   because a `Border` stretched to the full width).
3. The app **survives**: the process stays alive and responding, and no unhandled
   exception reaches the log.
4. **Nothing leaks**: it never changes the real `prefs.json` or the real to-do file.

## 3. Isolation (so the test can never hurt the owner)

Every run uses a throwaway profile:

```
Amberpane.exe --fresh-profile <tmp>\profile ^
              --nectar-dir   <tmp>\nectar ^
              --todo-file    <tmp>\tasks.json ^
              --demo
```

* `--demo` swaps the phone, notifications, earbuds, battery and process list for sample
  data and turns network access off (`networkOff = safeMode || demo`). Sending is disabled.
* `--nectar-dir` points at an empty folder, so there is no NectarLink token: even if a
  handler tried to talk to a phone, it has nothing to talk to.
* `--fresh-profile` keeps every write inside the temp folder.
* Before the run the harness hashes the real `%LOCALAPPDATA%\Amberpane\prefs.json` and the
  real to-do file; after the run it hashes them again and fails loudly if either moved.

## 4. Test phases

### Phase A — coverage audit (no clicking)

Enumerate every element that advertises `Invoke`, `Toggle`, `SelectionItem`,
`ExpandCollapse` or `Value`. For each:

* must be `IsEnabled`;
* must not be `IsOffscreen`;
* must have a name, an `AutomationId`, or be on the known icon-only allow-list
  (transport controls, gear, refresh).

Failures here mean a control exists in XAML but a user could never find or reach it.

### Phase B — flows (driven, targeted)

Each flow is a script with an explicit expectation.

**Header**
1. **Settings** opens `Amberpane settings`; every nav page renders without an empty body;
   the page title matches the nav item; **Done** closes it.
2. **To-do** opens `Amberpane to-do`; type a task, **Add**, assert it appears in the list;
   tick it complete, assert the tick stuck; delete it, assert the list is back; **Close**.
3. **NectarLink** does not crash and leaves a status line (open or toast).
3a. **ARMOURY CRATE profiles** Silent / Performance / Turbo are present, at most one is
   `Active`, and a demo click is logged as ignored without changing the highlight.

**Phone card**
4. Wi-Fi, Bluetooth, DND, Ringer, Torch: click each, assert its state flips, click again,
   assert it flips back. (Demo phone has `HasToggles`.)
5. Brightness / volume sliders move and clamp (owner profile only — skipped in demo).

**Notifications**
6. **Expand** toggles the taller list.
7. **Dismiss** on one row removes exactly that row.
8. **Clear all** empties the list and the header count.

**Chat**
9. **Reply** opens the composer; **Cancel** closes it and keeps the draft.
10. Typing and **Send** in demo either sends to the demo phone or reports "sending is off"
    in `sendStatus`; it must not throw.

**Music**
11. **Queue/Mode** cycles; **Play**, **Next**, **Prev** each invoke without throwing.

**Process lists**
12. Selecting a row selects exactly one row.
13. Right-click → the context menu contains **End task**; **Escape** dismisses it and no
    process is ended.
14. The "End task?" confirmation defaults to **No** and cancelling leaves the process alive.

**Launcher / overlays (the regression that started this)**
15. Click a launcher tile → the profile menu opens, and its card starts in the **right
    half** of the panel (`card left edge > panel midpoint`), never over the phone column.
16. **+ Add** → the add-site dialog opens, also on the right; **Cancel** closes it.
17. Fill name + URL → **Add site** → a new tile with that name appears; delete it again.
18. Claude gear → the Claude panel opens on the right; **Cancel** closes it.
19. **Close** on the profile menu closes it and returns the panel to its normal tree.

**Earbuds**
20. Noise cancelling / Transparency / Normal each select; Gaming mode and 3D sound toggle.

**Claude**
21. **Refresh** runs without throwing (network is off in demo, so it reports unreachable).

**Connection checklist**
22. **Re-check** re-runs and leaves the list populated; **Close** hides it.

**Settings deep pass**
23. For every page: click the nav item, assert the body is non-empty, and assert no
    exception. Toggle every switch twice and confirm the value round-trips into the
    isolated `prefs.json`.
24. Change the theme (dark → light → system) and confirm `Theme` lands in the isolated
    prefs and the panel repaints (root background colour changes).
25. Change accent hue and confirm `AccentHue` is written.
26. Layout page: switch through Island, Dock, Compact, Classic; assert the window is still
    responsive and the rectangle changes for at least the non-Classic modes; return to
    Classic.
27. **Revert** puts settings back; **Export** / **Import** open a file dialog that the
    harness cancels (no file written outside the temp folder).

**To-do deep pass**
28. Add two tasks, complete one, delete the other, assert the file matches the UI.
29. "All" / "Open" segment switches the filter.

**Form factors**
30. Enter Island: the window becomes a pill (rect smaller than the work area); click the
    pill to expand; leave. Enter Dock: the window is a strip at the chosen edge. Return to
    Classic. No crash, no orphan window.

### Phase C — leftover sweep

Any actionable element not covered by a named flow above is invoked once, with a generic
assertion: the app survives and something in the tree changes. Elements that open a modal
are auto-cancelled. This is the safety net that catches a newly added button nobody wrote
a flow for yet.

## 5. Block-list (clicked with care, never blindly)

These are exercised, but with the side effect neutralised:

| Control | Why | How it is contained |
| --- | --- | --- |
| **End task** | kills a real process | demo process list, and the confirm dialog is answered **No** |
| File pickers (**+ Add** pin, **Send files**, Export, Import) | modal, blocks the UI | detected as a dialog window and cancelled with Escape |
| Links (**Open NectarLink**, **Open it**) | could launch a browser | demo mode never opens one; if a window appears it is closed |
| Media transport | would pause the owner's music | invoked and allowed, but only in demo; noted in the report |

## 6. Output

`tools/ui-smoke.ps1` writes `ui-smoke-report.txt` next to its output folder with
`PASS/FAIL/SKIP` per assertion, the failing element's name and rectangle, a screenshot of
the panel on any failure, and a final summary line:

```
RESULT: 0 failed, 1 skipped, 86 passed
```

A non-zero exit code means at least one failure. CI and the release checklist run it.

### What this harness cannot see

Two limits, both of which hid a real bug for a while (the header went unclickable in a canvas
preset and every run stayed green):

- **It drives controls through UIA `Invoke`, which bypasses hit testing.** An element covered
  by an invisible surface still answers the pattern, so "the button works" and "a person can
  press the button" are different claims. A click that has to travel through the visual tree
  belongs in `e2e-behind.ps1`, which uses real mouse input - and it now does that for the three
  header buttons, asserting that a real click opens the window each one promises.
- **It needs the owner's panel stopped.** `--fresh-profile` does not bypass the single-instance
  mutex, so with a second copy running the harness finds no window of its own and reports
  `0 passed` rather than failing loudly. Same for `e2e-behind.ps1`, whose clicks otherwise land
  on the other panel.

`e2e-behind.ps1` pins one DPI awareness for the whole run (per-monitor v2) before it measures
anything. Without that, a probe on this desk reads physical coordinates from some calls and
virtualised 1.5x ones from others - the same point measured two ways - so a click worked out
from a UIA rectangle misses. Keep the `SetProcessDpiAwarenessContext` at the top if you edit it.

## 7. Known exclusions (manual QA only)

* Tapping a second real phone to recolour the page (needs two real phones).
* Earbuds radio/ANC (needs the real pair).
* "Stays behind other windows" (needs a real foreground app; partially covered by
  `tools/e2e-behind.ps1`).
* First-run migration from the old app's data folder.