# Privacy

No telemetry, no account, no analytics, no advertising identifier. Everything the panel
knows is on your machine, and this page lists all of it.

## What is stored, and where

Everything lives in one folder - **Settings → Open data folder** (by default
`%LOCALAPPDATA%\Amberpane`):

| File | Contents | Leaves the PC? |
| --- | --- | --- |
| `prefs.json` | your preferences: sites, pins, integrations, layout, motion, earbuds | no |
| `settings.json` | window placement: monitor, mode, size, hotkey, keep-clear zones, remembered rectangles | no |
| `secrets.dat` | tokens, encrypted for your Windows user with DPAPI | no |
| `widget.log` | running detail, with tokens redacted | no |
| `events.log` | notable moments; **notification titles and bodies are not written by default** | no |
| `icons\` | cached favicons | no |

Nothing is written next to the executable (it may be read-only under Program Files), and
nothing is written outside that folder.

**Tokens never touch `prefs.json`.** A plaintext token found in an older file is moved into
the encrypted store the first time it is read. Export (Settings → Export) leaves tokens out
entirely - a test asserts it.

## What does leave the PC

Only when you turn the feature on, and only to the service that feature needs:

| Host | Why | When |
| --- | --- | --- |
| `api.open-meteo.com`, `geocoding-api.open-meteo.com` | weather and the city search | only if you set a location |
| `api.frankfurter.app` | exchange rates (ECB reference rates) | only if you pick that provider |
| `call1.tgju.org` | exchange rates (an unofficial feed; it may break) | only if you pick that provider |
| `lrclib.net` | song lyrics | only while lyrics are shown |
| `www.google.com/s2/favicons` | a small icon for a site you added | when the launcher fetches an icon |
| `127.0.0.1` (NectarLink) | your own local API, loopback only | whenever NectarLink features are on |
| whatever URL you give the AI card | your own monitor endpoint or status file | only if you configure it |

Weather, rates and AI usage are **off by default**, so a fresh install makes no requests at
all beyond NectarLink's own loopback. Every request carries a descriptive user-agent (name,
version, repository) and nothing else - no identifier, no install id.

## What is hidden by default

- **Notification text**: the event log records which app posted and when, not what it said.
  Settings → Privacy turns titles on if you want them.
- **Diagnostics**: Settings → General → Copy diagnostics deliberately leaves notification
  text and tokens out, so what you paste into a bug report is safe.
- **Demo mode**: synthetic data is labelled `DEMO` and never fetched from anywhere; all
  documentation screenshots come from it, so no real notification or name can leak.

## On your screen

- The panel sits **behind** your windows and never enters the taskbar, so it is not a
  second thing demanding attention.
- Nothing it shows is sent anywhere: the phone card, notifications, processes and files
  stay on the machine.
- **Hide on lock** (on by default): the panel steps aside when you lock the PC and comes
  back exactly as it was when you unlock. If you had it hidden with the show/hide hotkey,
  it stays hidden - unlock does not bring it back.
- **On-screen privacy** (off by default, Settings  Privacy): *blur* blurs phone text so a
  glance cannot read it, *mask* puts a bullet in place of every character. It applies to
  notification bodies, chat notes and file names; the chip, the clock and the panel's own
  words never carried phone text. Blur keeps the text itself - it is a rendering effect,
  not a rewrite - so mask is the one to use when the screen should reveal nothing.

## Wipe everything

1. Settings → **Advanced → Reset everything** (files are moved aside as `.bak`), or
2. Close the panel and delete the data folder.

Both are complete: there is no other copy, no registry residue beyond the optional Startup
shortcut (`install-autostart.ps1 -Uninstall` removes it), and no cloud component to log
into to ask for deletion.
