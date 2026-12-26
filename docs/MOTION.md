# Motion

One token layer decides how the panel moves. Nothing animates with a literal duration, and
nothing animates forever.

## Levels and speed (Settings → Motion)

| Level | Effect |
| --- | --- |
| **Full** | every animation, as designed |
| **Reduced** | fades only: no translation, no scale, capped at 83 ms |
| **Off** | every change is instant - states still change, they just do not travel |
| **Follow Windows** (default) | does what the system's "animation effects" switch says |

**Speed** (0.5 to 2) divides every duration: 2 is twice as fast, 0.5 is half. The level and
speed are read on each animation, so a change applies to the next frame without a restart.

The panel also honours Windows' own setting independently of its level: when the system
says no animations and the level is *Follow Windows*, nothing moves.

## Tokens (`Motion.cs`)

| Token | Value | Used for |
| --- | --- | --- |
| `Durations.Fast` | 120 ms | small enter/exit, tooltips |
| `Durations.Normal` | 180 ms | card enter, page change |
| `Durations.Slow` | 260 ms | the panel's own entrance |
| `Durations.Settle` | 320 ms | a layout settling into place |
| `Decelerate` | cubic ease-out | anything entering |
| `Accelerate` | cubic ease-in | anything leaving |
| `Standard` | cubic ease-in-out | moves between two positions |

All durations pass through the speed multiplier; nothing else may compute a duration.

## Rules

1. **Animate `Opacity` and `RenderTransform` only.** Never `Width`, `Height`,
   `Margin`, `Canvas.Left` or a blur radius - those are layout, and animating layout
   costs a re-measure per frame.
2. **Every animation ends, and then releases.** On completion the helper clears the
   animation (`BeginAnimation(prop, null)`), resets the property and drops any
   `CacheMode`, so the compositor goes idle instead of holding a clock.
3. **Nothing loops.** The only continuous motion in the product is the optional background
   drift and the loading shimmer, both opt-in or capped.
4. **Colour is never the only signal.** The active mode changes weight as well as colour; a
   pressed button does not rely on hue alone.
5. **Reduced means reduced.** Helpers check the level themselves, so a caller cannot
   accidentally translate something while the user asked for fades only.

## Adding an animation

Use the helpers; do not build a storyboard by hand at a call site:

```csharp
Motion.FadeSlideIn(card);                 // enter: fade + a small lift
Motion.FadeOut(card, done: () => ...);    // leave, then clean up
```

Then check: does it still end cleanly at level **Off** (instant state, no leftover
opacity)? Does it still read correctly at **Reduced**? Does the panel's idle CPU stay where
it was?

## Ambient background (static)

The backdrop is painted once at launch from a random pattern: four large soft colour glows
(`AuroraPattern.Generate`) at random positions, sizes and hue offsets, behind one static
accent sheen band. Nothing in the background moves and no timer drives it, so the idle
budget is untouched.

The animated "second accent" (D21) was removed on 2026-12-26 at the owner's request: the
stepped pale band read as an unsmooth wash that made the whole panel hard to read. See D27
in `docs/DECISIONS.md`.

## Performance

- Idle CPU is the gate: **0.85 %** measured over a 30 s warmup and a 60 s window against a
  **0.94 %** baseline, with animations idle.
- No `CompositionTarget.Rendering` handler is left subscribed after an animation ends.
- Elements get `CacheMode = BitmapCache` only for the duration of an animation, never
  permanently.
