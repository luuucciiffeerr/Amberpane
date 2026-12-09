# NectarLink patches

Amberpane talks to NectarLink only over its **local automation API** on loopback. Some of
what the panel needs is newer than the local API in released NectarLink builds, so it lives
here as a patch against the NectarLink repository. The patched build is published on the
owner's fork, **[luuucciiffeerr/nectarlink](https://github.com/luuucciiffeerr/nectarlink)**,
rebased on upstream's current `main` - the panel is paired with that fork, and nothing is
vendored here.

Read this file **before** changing anything that talks to NectarLink, and read it again if
a NectarLink update breaks chat: section 3 is the recipe for putting the patch back.

> The patch is public on the fork, but it has **not** been offered upstream: no PR, issue or
> discussion exists. Offering it is the owner's decision (see `docs/DECISIONS.md` and the
> drafts in the private folder). Do not open one on your own.

## 1. The patches

| # | Patch | NectarLink files | Panel side | Status |
|---|-------|------------------|------------|--------|
| P1 | `POST /v1/chat` - send a chat note that lands as a message bubble | `desktop/app/src/local_api.rs`, `docs/api.md` | `NectarClient.LocalChatAsync` | on the fork's `main`, commit `b4cf609e`, rebased on upstream `main`; **not offered upstream** |

The patch started life as one commit on a local branch (`48e0e7c`, superseded by the rebased
`b4cf609e`). It applies cleanly to today's upstream `main`: `git diff main...HEAD` in the
NectarLink checkout is 104 added lines and 3 changed, in those two files. That was checked
again later, against upstream `main` at `8a5c7c50` - 65 commits on - and it still applies with
`git apply -3`, no conflicts, even though two of the helpers it calls changed shape (section
3 lists them). `Node::send_chat`, which the route uses, has been upstream all along; only the
route itself is ours.

It is also on the fork as a **patch file and a guide** (commit `2c8d6846`), which is the
faster way back in when upstream moves:

* `patches/nectarlink-chat-route.patch` - the diff on its own, `git apply -3`; and
* `PATCHING.md` - the run-through, including the traps that cost real time: the database
  schema only ever moves forward, a build run from a folder removes the start-with-Windows
  entry (the installed copy puts it back), and Windows 11 has no programmatic taskbar pin.

One caveat about a plain commit range: upstream's pull requests are squashed on arrival, so
`origin/main..fork/main` lists thousands of commits whose *content* is already upstream. The
patch file is the patch - not the range.

If you need to re-derive it, `feat/local-api-chat` still exists locally, and the fork's `main`
is the version that is published.

## 2. Why the panel needs it, and what it does without it

NectarLink's local API can send files, links and clipboard text to a paired phone, but
until P1 there was no route that puts a **note in the device chat**:

- `POST /v1/send` with `text` reaches the phone's **clipboard** (`Node::send_clipboard`).
  The phone shows it as a copy, not as a message.
- `chat.reply` in the *agent* API is for notification chats (WhatsApp/Telegram), not the
  device-to-device chat.

The panel already sends files, so the composer works either way:

1. `SendText_Click` calls `Nectar.LocalChatAsync(device, text)`.
2. If the route exists, the note arrives as a message bubble and the phone's own reply
   comes back through `GET /v1/timeline` with kind `message`.
3. If NectarLink answers **404**, the result carries `ApiResult.RouteMissing = true` and the
   composer falls back to sending the text as a `.txt` file through `POST /v1/send`, and
   logs which happened:
   `events.log` -> `[chat] note sent to <device> as a file (this NectarLink has no /v1/chat)`.

So a broken or reverted patch is **a downgrade, not a failure** - the owner can still send
text, it just arrives as a file. That is deliberate: the panel must never depend on a route
the installed NectarLink may not have.

## 3. Re-applying the patch after a NectarLink update

The same recipe, as shell commands and with the traps written down, is `PATCHING.md` on the
fork; this section is the reasoning behind it.

Work in a checkout of `thtbee/nectarlink`. Read their `CONTRIBUTING.md` and `DCO.txt`
first; every commit is signed off (`git commit -s`). When it is ready, push it to the
**fork's `main`** (`git push fork HEAD:main`, a fast-forward because it sits on upstream's
tip) so the published build Amberpane pairs with stays current; offering it upstream is a
separate decision, and not one to take on your own.

1. **Start from a working tree.** `git switch -c feat/local-api-chat` (or reuse the
   branch). Note the upstream commit you branched from.
2. **Find the two anchors** in `desktop/app/src/local_api.rs`:
   ```
   rg -n 'API_LEVEL|"/v1/send"|fn handle_post_send|fn no_device|fn target_device|fn try_node' desktop/app/src/local_api.rs
   ```
   If those names no longer exist, the patch has to be re-expressed rather than pasted:
   - `API_LEVEL` - the advertised level, bumped by 1 (it was 2, the patch makes it 3).
   - the route table - the `match (req.method, req.path)` block; add one arm.
   - `target_device(Option<&str>)` - resolves the phone. Upstream has since changed it to
     return `Result<Option<DeviceId>, NoSuchDevice>` (it used to hand back `Option<&Device>`);
     the patched call site already matches that shape, `(Ok(Some(device)), Some(node))`.
   - `try_node()` - the running app, `None` when it is not. It now yields an owned
     `nectarlink_core::Node` rather than an `Arc<Node>` - the call site does not care which.
   - `no_device()` - the existing 409 `no_device` reply, reused so every route answers the
     same way.
3. **Add the route arm**, next to `/v1/send`:
   ```rust
   ("POST", "/v1/chat") => handle_post_chat(&req.body).await,
   ```
4. **Add the handler**, after `handle_post_send` (this is the whole of it):
   ```rust
   #[derive(Debug, Default, Deserialize)]
   struct ChatPayload {
       #[serde(default)] device: Option<String>,
       #[serde(default)] text: String,
   }

   const MAX_CHAT_CHARS: usize = 8192;

   async fn handle_post_chat(body: &[u8]) -> Reply {
       let payload: ChatPayload = if body.is_empty() {
           ChatPayload::default()
       } else {
           match serde_json::from_slice(body) {
               Ok(p) => p,
               Err(_) => return (400, "Bad Request", json!({ "ok": false, "error": "invalid_json" })),
           }
       };
       if payload.text.trim().is_empty() || payload.text.chars().count() > MAX_CHAT_CHARS {
           return (400, "Bad Request", json!({ "ok": false, "error": "invalid_text" }));
       }
       let (Ok(Some(device)), Some(node)) = (target_device(payload.device.as_deref()), try_node()) else {
           return no_device();
       };
       match node.send_chat(device, payload.text).await {
           Ok(id) => (200, "OK", json!({ "ok": true, "id": id })),
           Err(nectarlink_core::Error::Unsupported) => (409, "Conflict", json!({ "ok": false, "error": "unsupported" })),
           Err(nectarlink_core::Error::Offline) => (409, "Conflict", json!({ "ok": false, "error": "device_offline" })),
           Err(_) => (502, "Bad Gateway", json!({ "ok": false, "error": "chat_failed" })),
       }
   }
   ```
   The three things that make it a *note* rather than a clipboard write: `node.send_chat`
   (the same call the desktop UI's composer makes), waiting for the phone to keep it before
   answering `ok`, and the error mapping above.
5. **Bump the level** - `pub const API_LEVEL: u32 = 2;` -> `3`, and extend the comment
   above it. The panel does not read the level; it probes the route and falls back on 404,
   so a stale level is a documentation bug, not a break.
6. **Document it** in `docs/api.md`: a `POST /v1/chat` section with the request, the
   response and every error, plus a line under `/v1/send` saying that its `text` only
   reaches the clipboard. The panel's fallback depends on that sentence staying true.
7. **Add the tests** to the local API test module (the same file, `mod tests`):
   blank and whitespace-only text -> `400 invalid_text`; 8193 characters ->
   `400 invalid_text`; a valid note with no phone -> `409 no_device`; an unknown device ->
   `409 no_device`; malformed JSON -> `400 invalid_json`; and add `/v1/chat` to the
   unknown-device and invalid-json loops that already cover `/v1/send`, `/v1/page` and the
   rest.
8. **Build and test** (see section 4).
9. **Commit with sign-off**: `git commit -s -m "feat(local-api): send a chat note with POST /v1/chat"`.

### If upstream restructures the crate

The patch touches one file and one doc. If the local API moves (for example into its own
crate), carry the same three pieces: the route arm, the handler, and the error mapping.
Keep the contract identical - `POST /v1/chat` with `{ device?, text }`, answering
`{ ok, id }` only after the phone kept the note - because the panel asserts that shape.

### If the protocol changes

`node.send_chat` and `docs/protocol/chat.md` are the authority for the limit (8192 Unicode
scalar values) and for `chat.messages` support. If either changes, the constant and the
"unsupported" arm change with it. `rg -n 'send_chat|chat.messages' crates/` finds both.

## 4. Verifying it

**Core and protocol** (no Qt needed - these are where the note is actually sent):

```
cargo test -p nectarlink-protocol -p nectarlink-core
```

**The desktop crate**, which is where the route lives, needs Qt 6.12 and MSVC 2022 x64:

```
cargo test -p nectarlink-desktop local_api
```

Without Qt on the machine this test cannot run; say so, do not skip it silently. The
machine that wrote P1 had no Qt, so the patch ships with the desktop test **written but not
run** - the limitation is stated rather than hidden.

**End to end**, with a paired phone online and your own NectarLink build running:

```
curl -s -X POST http://127.0.0.1:<port>/v1/chat \
     -H "Authorization: Bearer <token>" -H "Content-Type: application/json" \
     -d '{"text":"hello from the API"}'
```

Expect `{"ok":true,"id":...}`, a message bubble on the phone, and the note in
`GET /v1/timeline` with kind `message` and direction `outgoing`. The port and token are in
NectarLink's `api-token.json` in its data folder (the panel reads the same file).

**The panel side**, without a phone: `tools/e2e-chat.ps1` drives the composer against
`tools/fake-nectarlink.ps1`, which serves `/v1/chat`. And to prove the fallback, run the
fake with `-NoChatRoute`: the note must go as a file and `events.log` must say so.

## 5. Where the panel decides

| Question | Answer in the panel |
|---|---|
| Which route does the composer try first? | `MainWindow.Panels.cs`, the send path: `Nectar.LocalChatAsync(...)` |
| What makes it fall back? | `ApiResult.RouteMissing`, set by `NectarClient.LocalChatAsync` on HTTP 404 |
| How do I see which one happened? | `events.log`: `[chat] note sent ... as a file (this NectarLink has no /v1/chat)` |
| Where is the request built? | `NectarClient.SendAsync` (loopback, bearer token from `api-token.json`) |
| What if the token or port is wrong? | `LocalReady` is false and the composer says the local API is off, before any request |

Change the route's field names? Change `LocalChatAsync` and nothing else: it is the single
place the panel spells `/v1/chat`.
