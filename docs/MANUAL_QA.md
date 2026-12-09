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

## 7. Earbuds (needs the real pair)

Needs: Soundcore earbuds paired in Windows, and `SoundcoreDesk` either closed or open.

1. Close SoundcoreDesk, put the earbuds in your ears, open the panel.
2. Expected within one poll: the card shows the device name, `L`/`R` percentages, the case
   level if the model reports one, and the active mode.
3. Press **Noise cancelling**, then **Transparency**, then **Normal**.
   Expected: the mode changes on the earbuds within a second, the pressed button goes bold
   and full-opacity (never colour alone), and the detail line says `Adaptive`, `Manual 1-5`
   or `Transport: ...` as appropriate.
4. Put one earbud in the case: the card reports `One earbud connected` rather than a 0 %.
5. Start SoundcoreDesk: within one poll the card reads **Controlled by SoundcoreDesk**, the mode
   buttons disable, and nothing is sent to the earbuds. Settings > Integrations > **Open
   SoundcoreDesk** brings its window forward.
6. Close SoundcoreDesk again: the reading comes back without restarting the panel.
7. Switch the widget off in Settings > Widgets: the card hides and `widget.log` shows no
   further earbuds lines (no radio work at all).

## 8. Form factors (the four layouts)

Needs: the real monitors. Record which preset was active for each step.

1. **Wallpaper** (the default): the panel fills the work area of the chosen monitor, sits
   behind windows, has no taskbar entry, and never covers the DisplayFusion dock or the
   taskbar. Drag a window across it - nothing moves.
2. **Floating**: Settings > Layout > Form factor > Floating window. Drag it by the header
   band (the top ~48 px, but not over a button); resize from any edge or corner. Move it to
   the other monitor and back, then restart: it returns where you left it, per monitor.
3. **Dock bar**: Form factor > Dock bar. Expected: a bar along the top edge showing the
   phone card, clock, music and the six metric cards at their own proportions - not
   squashed. Change **Edge** to Bottom and **Bar thickness** and the bar follows.
4. **Island**: Form factor > Island. Expected: a pill at the top edge showing the status
   dot, the time and the phone battery. Hover it for a quarter second: it opens to the
   panel; move away: it closes after a moment; click it: it stays open; `Esc`: it closes.
   Hovering must not steal focus from what you were typing in (that is what
   `WS_EX_NOACTIVATE` is for) - type into another app first, then hover the pill.
5. **Keep-clear**: in Settings > Layout, set `Keep-clear zones` to a strip along the bottom
   (for example `0,700,1600,128`) with Wallpaper selected. Expected: the panel shrinks
   from the nearest edge instead of covering that strip, and nothing jumps off-screen.
6. **150 % monitor**: repeat 2 and 4 on the scaled monitor. Text stays crisp, the pill and
   the floating window keep their pixel sizes in device pixels, and nothing is clipped.

## 11. Earbuds switches (with the buds on your desk)

1. With the earbuds connected, the card shows the battery line with any charging side
   ("left charging") and the noise-mode buttons.
2. **Gaming mode** and **3D sound** show as on (bright, bold) or off (dim) and one click
   flips them; the state reads back from the earbuds, so a refusal appears as a toast and
   the button does not pretend to have changed.
3. Turn gaming mode on in the Soundcore app first: the card must already show it on when it
   next reads the earbuds.

## 10. Staying behind (the panel and whatever you keep in front of it)

1. Put another window on top of the panel on the same monitor - Smart Notch, a browser,
   anything - then click the panel where the two overlap: the other window must stay in
   front, and the panel must not come forward. Click a toggle on the panel: it must still
   answer, still without coming forward.
2. Click into the composer box: now the panel does come forward, because typing needs it.
   Type a letter, then click any card on the panel: the panel must drop back behind the
   other window at once, and the other window must be usable again.
3. Click a notification's **Reply** box: same behaviour as the composer.

## 9. Settings (search, revert, export, import)

1. Open Settings, type part of a setting's name in the search box: every page is searched
   and each hit says which page it belongs to; clearing the box returns to the page you
   were on.
2. Change two settings: each changed row grows a `↺` glyph. Click one: only that row goes
   back. Click **Revert**: both go back.
3. **Export** to a file, change a setting, **Import** the file: the setting comes back and
   applies without a restart. The exported file must not contain a token (open it and look).
4. Keyboard only: `Tab` reaches the search box, the nav, every control and the footer;
   `Space`/arrows operate toggles and segmented choices; `Esc` does not lose unsaved work
   (changes save on a short debounce).
