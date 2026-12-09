# Compatibility

## Windows

| | |
| --- | --- |
| Supported | Windows 10 build 19041 (version 2004) and later, and Windows 11 |
| Framework | .NET 10 LTS (supported to November 2028); the release package carries its own runtime |
| DPI | Per-monitor v2: verified at 100 % and 150 % on two monitors with mixed scaling |
| Architecture | x64 (the release package); build from source for others |

Nothing needs admin rights: no driver, no service, no scheduled task, no shell extension.
The one optional extra is the Startup shortcut, which `install-autostart.ps1` writes to your
own profile.

## NectarLink

NectarLink is **pre-1.0**, so its local API changes; the panel is written to detect what
your build actually offers rather than assume it.

| Feature | Needs | If it is missing |
| --- | --- | --- |
| PC dashboard (CPU, RAM, processes, clock, calendar) | nothing | always works |
| Phone card, battery, quick toggles | NectarLink running, phone paired and online | card says `Phone offline` |
| Notifications | the local automation API enabled (loopback, off by default) | `NectarLink: searching...` |
| Drag a file to the phone | `POST /v1/send` | button disabled with the reason |
| Chat note (a real message bubble) | `POST /v1/chat` - API level 3 | falls back to sending a `.txt`, and the status line says which one it used |
| AI usage card | any claude-monitor compatible endpoint, or a `status.json` | card says `AI usage is off` |

The panel never claims something it did not do: if a route is absent you get the file and
the words "this NectarLink has no chat route", not a lie about a bubble.

## Other software on the machine

- **DisplayFusion / docks / taskbars** - they reserve work area, and the panel re-fits
  itself with hysteresis so an auto-hiding taskbar is never fought with. Nothing reserves
  space in turn: the panel is a normal window, not an appbar.
- **SoundcoreDesk** - the companion app for the same earbuds. The earbuds accept one control
  client, so while SoundcoreDesk is running the panel stands down and says so.
- **VPN, routes, DNS, adapters** - never touched, by rule. This app has no networking
  opinions beyond its own outbound HTTP.

## Deliberate limits

- Unsigned builds: SmartScreen will ask (see [GETTING-STARTED](GETTING-STARTED.md)).
- Single user: settings live in your profile; there is no multi-user synchronisation.
- Music: transport and now-playing come from Windows' own media session, so whatever the
  player exposes is what you get - the queue is not exposed by Windows at all.

## Linux (Debian / Ubuntu): verdict

**This is a port, not a build target.** There is no flag, runtime or compatibility package
that turns this source into a Linux build; the honest answer is a second UI layer over a
shared core, and that is a separate project.

What is in the way, measured rather than guessed:

- **The UI is WPF.** Four XAML files, and 24 of the 56 source files touch `System.Windows`.
  WPF has no Linux runtime, and Mono's implementation stopped long before the APIs used
  here. Wine can host some WPF applications, but then it is a Windows program in a
  compatibility layer - and the window behaviour below is what Wine handles worst.
- **58 `DllImport`s** reach into `user32`, `gdi32`, `dwmapi`, `kernel32` and `advapi32`: the
  style bit that makes the panel non-activating, the foreground and z-order juggling,
  `PrintWindow` for the off-screen captures, the media-session and session-lock hooks, and
  the Startup shortcut.
- **Three Windows services** stand in for things Linux does differently: `PerformanceCounter`
  for CPU/RAM (Linux: `/proc`), DPAPI for `secrets.dat` (Linux: Secret Service /
  `libsecret`), and the uninstall registry key used to find NectarLink (Linux: `$PATH`,
  `which`, `.desktop`).
- **One thing does carry over:** NVML ships for Linux as `libnvidia-ml.so`, and the metrics
  the panel reads all have Linux sources. The *sources* travel; the drawing and the window
  contract do not.

The decisive blocker is not the toolkit, it is the **window contract**. The panel exists to be
the most background window on its monitor, to never activate when clicked, and to keep
answering the controls anyway (D20). On Wayland a client cannot put itself at the bottom of
the z-order, cannot reliably be non-activating, and cannot capture its own window without a
portal prompt; on X11 an override-redirect window with `input=false` approximates it, but the
compositor's stacking policy still has the last word, so the guarantee weakens from "is" to
"usually".

What a real Linux version would take:

1. Extract the toolkit-free core into a library: preferences and their schema, the theme
   maths, the layout presets and engine, the Nectar client and its JSON, the to-do reader and
   writer, the clock maths, the metric model. Most of that is already written and tested as if
   it were portable, because it is.
2. Rebuild the four surfaces in Avalonia, the closest thing to WPF's XAML and bindings.
3. Replace the window layer with either an X11 override-redirect panel (`_NET_WM_WINDOW_TYPE`,
   `input=false`, kept behind by the window manager) or a Wayland `zwlr_layer_shell_v1`
   surface at `layer=background` - the one protocol that actually offers "behind everything",
   on the compositors that implement it.
4. Rebuild the proof: `tools/ui-smoke.ps1` and `tools/e2e-behind.ps1` drive Windows UI
   Automation. Avalonia has its own automation tree, and "stays behind" becomes an assertion
   about the compositor rather than about `WS_EX_NOACTIVATE`.

So: **not trivial, and not a switch**. If a Linux panel is ever wanted, an Avalonia build
sharing this core is the sane route - but it is its own project with its own window contract,
not a configuration of this one.
