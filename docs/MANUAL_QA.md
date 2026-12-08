# Manual QA (owner only)

Things an agent cannot prove from a desktop session. Run these on the machine with the
real phone and the real panel; record the date and the build. Nothing here is optional for
a release.

## 1. Chat notes (real bubbles, both directions)

Needs: NectarLink with the local API on, a paired phone online, the phone unlocked once.

1. Open the panel's composer, type `hello from the panel`, press Enter.
2. Expected on the panel: `Sent to <phone> as a chat note`.
   - If it says `Sent as hello from the panel.txt - this NectarLink has no chat route`, the
     installed NectarLink predates API level 3 (see `docs/CONFIGURATION.md`); the note still
     arrives, as a file.
3. Expected on the phone: the text appears in the device chat as a **message bubble**, not
   as a file attachment.
4. On the phone, open the chat and reply `got it`.
5. Expected on the panel within ~5 s: the `FROM THIS PHONE` strip shows `CHAT  got it` and
   keeps up to four recent notes.
6. Proof at the API level, from a shell:
   ```powershell
   powershell -File tools/chat-probe.ps1 -Text "probe"
   ```
   Expect `ok: {"ok":true,"id":"<32 hex>"}`. `HTTP 404` means the route is not in the
   installed build; `HTTP 409 no_device` means no paired phone; `409 device_offline` means
   the phone is not connected.


### Automating section 1 without a phone

`tools/e2e-chat.ps1` starts a stand-in NectarLink (`tools/fake-nectarlink.ps1`), points
the app at it with `--nectar-dir` (the real NectarLink files are never touched), types a
note into the composer and presses Send:

```powershell
powershell -File tools/e2e-chat.ps1 -Mode chat       # POST /v1/chat -> a chat note
powershell -File tools/e2e-chat.ps1 -Mode fallback   # no /v1/chat -> a .txt file
```

Each run prints PASS/FAIL, the app's `[chat]` log line, what the stand-in received, the
composer status line, and saves `window.png`. This proves the transport and the fallback.
Only a real phone can prove the bubble actually appears in the phone's chat, so steps 1-5
above are still required for a release.

## 2. Notification flash (when it lands)

1. With the panel visible and the phone online, trigger a notification (send yourself an SMS
   or a Telegram message).
2. Expected: one soft pulse inside the panel, under a second, no flashing, no sound.
3. While a fullscreen game is running: no pulse.
4. With the phone in Do Not Disturb: no pulse.
5. Restart the panel: no pulse for notifications that already existed.

## 3. Shell stability soak

1. Play a game for 30 minutes with the panel on the second monitor.
2. Open and close a few Explorer windows on that monitor.
3. Toggle the taskbar auto-hide twice; restore it.
4. Expected: no freeze, the dock strip never covered, `events.log` shows no
   `[layout] flapping` and no `[shell] explorer restarted` during the session.

## 4. Music cover

1. Play a track that publishes album art (Spotify or a local player).
2. Expected: the cover sits centred on the progress bar, transport buttons work, the
   progress advances, and the cover disappears for a radio stream with no artwork.

## 5. First run on a clean profile

1. `Amberpane.exe --fresh-profile C:\Temp\amberpane-clean`
2. Expected: no personal city, rates off, AI usage off, calendar Gregorian, panel fills the
   chosen monitor's work area and never covers the dock.
3. In the settings window, set a city by search, enable weather, pick a rate provider, and
   confirm the panel updates without a restart.

## 6. Claude usage card

1. With a claude.ai tab open in a profile that runs the monitor extension, wait for a report.
2. Expected: 5h/7d bars with reset countdowns, `live` plus the time in the card header.
3. Stop the server: the card says offline with the exact error, and the rest of the panel
   keeps updating.
