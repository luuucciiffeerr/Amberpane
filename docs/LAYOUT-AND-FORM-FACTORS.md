# Layout and form factors

One setting decides what kind of thing the panel is; everything else is detail about where
it sits.

## Form factors (Settings → Layout → Form factor)

| Mode | What it is | Z-order | Drag / resize |
| --- | --- | --- | --- |
| **Wallpaper** (default) | Fills the chosen monitor's **work area**, edge to edge | behind normal windows | no - it is placed, not moved |
| **Floating** | a normal window at a size and anchor you choose | behind (or on top, if you ask) | drag the top 48 px; resize from any 6 px edge |
| **Island** | a small pill parked at a screen edge that opens into the panel on hover | topmost, so it can be reached | drag the pill; click to pin, `Esc` to close |
| **Dock bar** | a bar along the top or bottom edge showing one row of cards | behind (or on top) | placed by settings |

**Wallpaper never covers anything.** It fills the work area - the space left after the
taskbar, docks and appbars have taken theirs - and it is never topmost by default, never in
the taskbar, and never an appbar (an appbar would push the shell into a feedback loop, which
is exactly the bug this design avoids).

**The island is the one mode that is topmost by default**, because a pill you cannot reach
is not a pill. It carries `WS_EX_NOACTIVATE` while parked, so hovering it never takes focus
away from what you were typing; it drops that only when it opens, because the composer
inside needs a real keystroke focus. Its shape is a window *region* (pixels and hit testing
clipped together), not a layered window - layering is what broke clicks before.

## Placement

| Setting | Meaning |
| --- | --- |
| Monitor index | `-1` = first non-primary; otherwise the index in `Screen.AllScreens` |
| Size | **Fill** the work area, a **fixed** width/height, or a **percentage** of it |
| Anchor | nine positions plus offsets, for fixed and percentage sizes |
| Margin | the gap kept on the sides the anchor touches |
| Edge, bar thickness | which edge the dock bar and island use, and how deep the bar is |
| Keep-clear zones | rectangles the panel shrinks away from instead of covering |

Keep-clear zones are written `x,y,w,h` in work-area pixels (semicolon-separated in
Settings). The panel trims the **cheapest side** rather than moving, so it stays where you
anchored it; a zone that cannot be satisfied is left alone rather than making the panel
vanish.

**Top and bottom edges only** for the bar and the island: a bar down the side needs a
portrait layout that has not been shipped yet, and offering it would mean shipping
something broken.

## Layout presets (Settings → Widgets)

| Preset | What it is |
| --- | --- |
| **Classic** | the original fixed grid. Nothing is moved - this is the layout to compare a new version against |
| **Compact** | the same cards with tighter margins and the right-hand rail folded in |
| **Strip** | one row, for a bar along an edge; everything outside the row is off until you turn it on |
| **Custom** | starts identical to Classic; change a card and only that card moves |

Presets are explicit tables of rectangles in window coordinates, so a canvas preset matches
Classic exactly at the panel's native size. **Your edits are stored per preset**: switching
layouts cannot throw away work you did in another one, and *Reset this preset* puts back
only the one you are looking at.

A card turned off in the active preset is hidden in every preset, and it does no work at
all - no polling, no radio, no timers. Disabling a widget means zero subscriptions.

## Multi-monitor and DPI

- The panel re-fits when the work area changes (a taskbar appearing, a dock resizing), with
  hysteresis: it shrinks at once and only grows once the change has held, so an auto-hiding
  taskbar can always come back.
- Per-monitor DPI v2: the window is measured in device pixels on the monitor it is on, so a
  150 % display gets a correctly sized window rather than a scaled guess.
- A floating window remembers where you left it **per monitor**, so moving it to the other
  screen and back does not shuffle it.
- If the chosen monitor disappears, the panel falls back rather than sitting off-screen.

## Not shipped yet

- **Edit layout mode** (drag cards with handles, snapping, undo) - the rectangles are
  editable numerically in `settings.json` and the preset tables are designed in code.
- **Portrait / side-bar preset** for vertical edges.
- **Aspect-specific presets** that reflow rather than scale.
