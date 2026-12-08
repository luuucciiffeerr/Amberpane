# Troubleshooting

Start with these three; they answer most questions.

```powershell
# 1. What is it doing right now?
notepad "$env:LOCALAPPDATA\Amberpane\widget.log"

# 2. What has it decided was notable?
notepad "$env:LOCALAPPDATA\Amberpane\events.log"

# 3. Does it still happen with no settings and no integrations?
Amberpane.exe --safe-mode
```

`--safe-mode` starts with defaults, no integrations and no animation. If the problem
disappears there, it is in your settings; Settings → **Advanced → Reset everything** puts
them back to factory (old files kept as `.bak`). If it stays, it is the build - keep the
log and say what you did.

Settings → **General → Copy diagnostics** puts the version, OS, monitor count and the last
log lines on the clipboard, with notification titles left out. That is what to paste into a
bug report.

## The phone half

| Symptom | What it means | What to do |
| --- | --- | --- |
| `Phone offline` | NectarLink is not running, not paired, or the API is off | Open NectarLink; check the local automation API is enabled |
| `NectarLink: searching...` | No local API found on the usual ports | Start NectarLink, then Settings → Integrations → test |
| Chat says `Sent as ....txt` | Your NectarLink predates the chat route (`POST /v1/chat`) | The note still arrives, as a file; update NectarLink when a release carries the route |
| `no_device` / `device_offline` | No paired phone, or it is not connected | Pair the phone in NectarLink; keep it awake once |
| Notifications never arrive | The panel only shows what NectarLink reports | Check `events.log` for `[nectar]` lines |

## The panel itself

| Symptom | What it means | What to do |
| --- | --- | --- |
| It covers my taskbar or dock | It should never: it fills the **work area** only | Settings → Layout: check the monitor index; if a dock reserves no work area, add a keep-clear zone |
| It is on the wrong monitor | `monitorIndex` is an index, and monitors are not ordered the way you expect | Settings → Layout → Monitor index; `-1` means first non-primary |
| It will not move or resize | That is Wallpaper mode: it is placed, not dragged | Settings → Layout → Form factor → Floating window |
| A hotkey does nothing | Another program owns that combination | Pick a different one; the status line says when one is refused |
| The island pill does not open | Hover for a quarter second, or click it | Settings → Layout → Island; if it never appears, check `events.log` for `[layout]` |
| It feels sluggish | Animation or a poll interval | Settings → Motion → Off; Settings → Widgets: turn off cards you do not watch |
| It woke up my fans | A card polling too often | Settings → Integrations: raise the poll intervals |

## The earbuds

| Symptom | What it means | What to do |
| --- | --- | --- |
| `Controlled by SoundcoreDesk` | SoundcoreDesk has the connection - the earbuds allow one client | Close SoundcoreDesk, or use it and leave the panel showing the status |
| `No paired Soundcore earbuds` | Windows does not know them | Pair them in Windows Settings → Bluetooth first |
| `Could not reach the earbuds` | Sleeping in the case | Put them in your ears; the next poll retries |
| The card says `Not built into this copy` | That build has no SoundcoreDesk.Core next to it | Build from a checkout with the library, or ignore the card |

## Reporting

Open an issue with: version (`Amberpane.exe --version`), Windows build, monitor layout and
DPI, NectarLink version, what you expected, what happened, and the redacted diagnostics.
Please do not paste notification text or tokens - the diagnostics copy already leaves them
out.
