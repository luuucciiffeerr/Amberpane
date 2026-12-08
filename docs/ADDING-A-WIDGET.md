# Adding a widget

A widget is one card on the panel. This is the whole path, in the order you will actually
walk it, with the **earbuds card** as the worked example because it is the most recent one
and it went through every step.

> **Two paths exist; one is wired.** A widget is either a XAML element referenced by name
> (`ElementName`), or a code widget implementing `IWidget` with a `WidgetViewFactory`.
> The XAML path is what all 17 shipped widgets use and what this guide teaches. The
> `IWidget` / `SettingDescriptor` contract is declared in `Widgets.cs` but **the host does
> not call it yet** - registering a factory today will not render anything. If you need a
> code widget, open an issue first and wire the host path as part of the change.

## 1. Mental model

| Piece | Where | What it decides |
| --- | --- | --- |
| `WidgetDescriptor` | `Widgets.cs` | id, title, glyph, category, default/min size, whether it is on by default. **The `Id` is the public contract**: it goes into `prefs.json` and must never be re-spelled. |
| `WidgetDefinition` | `Widgets.cs` | the descriptor plus the element name the layout engine moves around. |
| `WidgetCatalog.All` | `Widgets.cs` | the explicit list. No reflection: a trimmed single-file build cannot see a type nobody named, and a forgotten registration must be visible in review. |
| Preset tables | `LayoutPresets.cs` | where the card sits in **Classic, Compact and Strip**, in window coordinates. Classic is measured, not designed: get it from `--dump-layout`. |
| The card itself | `MainWindow.xaml` | the markup. Give every interactive child a name if code needs it, and `AutomationProperties.Name` on anything clickable. |
| Code-behind | `MainWindow.<Area>.cs` | rendering and user actions. Radio, disk and network work belongs in a service class (`Earbuds.cs`), not in the window. |
| Settings fields | `SettingsWindow.xaml.cs` | one row per option, on the page that fits (integrations, layout, ...). |
| Demo data | `ApplyDemo()` in `MainWindow.Panels.cs` | what `--demo` shows. Every shipped screenshot comes from here, so it has to be unmistakably synthetic. |
| Tests | `tests/Amberpane.Tests` | anything that is a pure function of data (wording, maths, choices) is testable without the widget ever being on screen. |

**A widget that is off does no work.** The layout engine is the single authority on
visibility; `IsWidgetEnabled(id)` is what a polling stage checks before it touches the
network or the radio (it lives in `MainWindow.Earbuds.cs` beside the stage that needed it
first, and `WidgetProviders.cs` is where your widget must declare which provider it gates -
a test fails otherwise). Disabling a widget must mean zero subscriptions and zero requests.

## 2. The ten steps

The example builds the earbuds card; substitute your own content.

1. **Draw the card** in `MainWindow.xaml`. Give the border a stable `x:Name`
   (`cardEarbuds`) - that name is what the catalog refers to. Keep to the existing card
   style (`Style="{StaticResource Card}"`) and the existing type ramp; do not invent a
   font size or a corner radius.
2. **Register it** in `WidgetCatalog.All`:
   ```csharp
   Xaml("earbuds", "Earbuds", "\uE702", "Audio", "cardEarbuds", 300, 150, 240, 120),
   // id        title       glyph     category element        w   h   minW minH
   ```
   Minima are not decorative: they are the smallest size the card can render without
   clipping, measured from what the card actually needs.
3. **Give it a rectangle in every preset** in `LayoutPresets.cs`.

   > **Classic has no slack.** Every column's rows sum to exactly the canvas height, so a
   > new card *must* take height from an existing one - "do not modify other widgets" and
   > "add a widget" cannot both be literal here. Take it from a single donor that has room
   > (an empty lower half is ideal), move only that rectangle, and say which one and why in
   > the commit message. Moving one row by hand is right; redesigning the preset is not.

   For Classic, measure rather than guess:
   ```powershell
   Amberpane.exe --fresh-profile $env:TEMP\ap --demo --dump-layout $env:TEMP\ap.json
   ```
   then read your card's row out of `cards` and transcribe it. Canvas presets are designed
   by hand; Classic is copied. If the card should be hidden in a preset (Strip hides most
   of the panel), add its id to that preset's `HiddenByDefault` set.
4. **Wire the data.** Put the acquisition in a service class with its own cancellation and
   its own schedule; call one `Stage` method from `PanelsLoopAsync`. Never create a timer
   in a widget - the panel's loop is the only scheduler.
5. **Make "off" mean off**: the stage returns before any I/O when
   `!IsWidgetEnabled("<id>")`, and in demo/network-off modes.
6. **Add settings**, one `Field` per option, with a label a stranger understands and one
   line of help that says what happens, not what the key is called. Clamp numbers in the
   setter.
7. **Add demo data** in `ApplyDemo()`: a badge-free but obviously synthetic card
   ("Demo Buds", `firmware = "demo"`). If your widget shows a personal value in real use,
   the demo value must not be that value.
8. **Test what is testable**: wording, maths, clamping, choices and state transitions go in
   a test class. UI-only behaviour gets a scripted check at worst (see `tools/e2e-chat.ps1`
   for the pattern).
9. **Document it**: a line in `docs/CONFIGURATION.md` for every setting, a row in
   `docs/PROGRESS.md`, and a decision in `docs/DECISIONS.md` if you chose one.
10. **Verify** with the commands below, then commit.

## 3. Rules

- **No I/O in a constructor**, no work in a `Loaded` handler beyond scheduling. The window
  must appear before anything slow happens.
- **Never block the UI thread.** `await` with `ConfigureAwait(false)` in the service, and
  marshal back with `Ui(...)` for anything that touches a control.
- **Cancellation**: only `when (ct.IsCancellationRequested)` may end a loop. An
  `OperationCanceledException` from an `HttpClient` or a socket is a timeout, not a
  shutdown - swallow it and say so honestly ("could not reach ..."), never let it look like
  a clean exit.
- **Honest states.** Unavailable means "unavailable" with the reason; a stale number is
  worse than a gap. Never show 0 % for a device that did not answer.
- **No per-frame layout animation.** Animate `Opacity` and `RenderTransform`, finish the
  animation, then release it (`BeginAnimation(prop, null)`, drop `CacheMode`).
- **Privacy**: personal values stay out of the repository (decision D7/D8). Anything a user
  types (tokens) goes through `Secrets`, never into `prefs.json` or a log line.
- **The panel stays where it is**: never make it topmost by default, never cover the
  taskbar or the dock, never add a taskbar entry.

## 4. Checklist

- [ ] Card named, registered in `WidgetCatalog.All`, with real min sizes
- [ ] Rectangles in Classic (measured), Compact and Strip; `HiddenByDefault` where needed
- [ ] Data path has one stage in `PanelsLoopAsync` and does nothing when the widget is off
- [ ] Settings rows with help text, clamped numbers
- [ ] `--demo` shows something synthetic and obvious
- [ ] Tests for the pure parts; `dotnet test` green
- [ ] `CONFIGURATION.md`, `PROGRESS.md` updated; `DECISIONS.md` if a choice was made
- [ ] Screenshots from `--demo`, never from real data
- [ ] `tools/scrub-check.ps1` clean

## 5. For an agent

Paste this prompt into a fresh session with this repository:

> Add a widget named **Battery of this PC** that shows the laptop battery percentage and
> whether it is charging. Follow `docs/ADDING-A-WIDGET.md`; do not modify other widgets;
> run the verification commands below; report the diff summary.

Verification commands (all must pass):

```powershell
dotnet build Amberpane.slnx -c Release          # 0 warnings, 0 errors
dotnet test  Amberpane.slnx -c Release          # all green
powershell -File tools/scrub-check.ps1          # clean
powershell -File tools/e2e-chat.ps1 -Mode chat  # PASS (your change did not break the panel)
```

Then prove the card renders and can be turned off:

```powershell
$exe = "bin\Release\net10.0-windows10.0.19041.0\Amberpane.exe"   # there is no exe at the repo root
& $exe --fresh-profile $env:TEMP\ap --demo --screenshot $env:TEMP\ap.png
& $exe --fresh-profile $env:TEMP\ap --demo --dump-layout $env:TEMP\ap.json   # keeps running: read it, then kill it
```

The dump lists cards by **element name** (`cardBattery`), not by widget id - the id lives
in `WidgetCatalog`, so match the element your descriptor registers. Its rectangle must be
the one your preset table claims, and the screenshot must show the card.

Turning the widget off in Settings > Widgets must hide it in every preset: run the dump once
per preset and confirm your element reports `visible=False` while the other rectangles stay
put. Check `widget.log` for the absence of its lines in a **normal** run - demo mode
already suppresses the stage, so a demo run proves nothing about it.
