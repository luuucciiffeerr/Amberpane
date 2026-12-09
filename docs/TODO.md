# The to-do panel

Amberpane can show the list from [todo](https://github.com/luuucciiffeerr/TODO) - the small
CLI task manager - as an expanded panel. Press **To-do** in the panel header (or
*To-do...* in the tray menu). It opens its own window, never a tab inside the dashboard:
the dashboard's rectangles are preset-tested, and a list that scrolls does not belong in one.

![The to-do panel](todo.png)

## Why there is no "sync"

The tool keeps everything in one file:

```
%APPDATA%\todo\tasks.json
```

The CLI, the tool's local server and this panel all read and write **that file**, so there is
nothing to synchronise. Add a task in the panel and `todo` shows it in the terminal; tick one
off in the terminal and the panel shows it on the next refresh. Amberpane does not start a
service, open a port or take a copy - and the panel works when none of the tool's programs are
running, because it only needs the file.

The file is written the way the tool writes it: the same field names, the same nulls for "no
priority" and "no due date", the same UTF-8 without escaping. Unknown fields written by a
newer version of the tool are carried through untouched.

## What the panel can do

| Operation | How |
| --- | --- |
| Add a task | type in the box and press Enter |
| Priority | `!1`, `!2`, `!3` in the text (same as the CLI) |
| Due date | `@2026-01-31` in the text |
| Tag | `#work` in the text; `#work/dev` for a tag inside a tag |
| Tick off / un-tick | the circle on the left |
| Edit text, priority or due | the pencil; the box accepts the same inline syntax |
| Delete | the bin |
| Clear finished tasks | *Clear completed*, in every list |
| Filter | *Open* / *All*, and the search box (matches text or tag) |
| Refresh | *Refresh*, when the CLI changed something while the window was open |

**One deliberate limit:** a task inside a **nested** tag (`#work/dev`) is drawn read-only.
The tool's HTTP API can only address a task in the root list or in a top-level tag, so the
panel does not offer a button that would fail. Move it to a top-level tag with the CLI if you
need to tick it from here.

## Optional pieces, and the one-click installs

The panel needs **nothing** installed: it edits the file directly. The rest is for the
terminal workflow, the phone and encrypted data. **Settings > To-do** shows each one's state
and installs it with one button; nothing is installed silently and every download says where
it comes from.

| Piece | Needed for | Installed by |
| --- | --- | --- |
| **todo** itself (`todo.py`, `todo-server.py`) | the `todo` command, the phone web UI | downloads `github.com/luuucciiffeerr/TODO` (MIT) as a zip and unpacks it |
| **Python 3.8+** | running those two scripts | `winget install Python.Python.3.12` (Windows shows its own permission prompt) |
| **cryptography** | only if the list is encrypted (`todo --encrypt`) | `python -m pip install --user cryptography` |
| **cloudflared** | the phone reaching the list while you are away from home | `winget install Cloudflare.cloudflared` |

Detection looks for the tool in this order: the folder set in **Settings > To-do > Tool folder**,
`%LOCALAPPDATA%\Amberpane\todo`, `%USERPROFILE%\tools\TO-DO`, `C:\tools\TO-DO`. The install
target is whichever of those already holds `todo.py`, else the first one; *Update* re-downloads
over it.

The tool's **local server** (port 8420, the phone web UI and the REST API) is started from the
same page: *Check*, *Start*, *Open*.

### If the list is encrypted

An encrypted `tasks.json` is not JSON, and neither the CLI nor the panel can read it without the
password. The panel says so instead of showing an empty list; unlock it with
`todo --decrypt` (or run `todo` once and enter the password, which leaves it encrypted again on
save). There is no password box in the panel on purpose: the key is derived from a password and
a salt the tool owns, and half an implementation would be worse than an honest refusal.

## Privacy

- The to-do panel makes **no network call** of its own. It reads and writes one local file.
- Nothing about the list is logged, and nothing about it leaves the PC.
- The installs are the only downloads, and only when a button is pressed.
- `tasks.json` is the tool's file, not Amberpane's: it is not in Amberpane's data folder, not in
  any export, and not touched by *Reset settings*.

## Command-line reference (the tool)

```powershell
todo                      # the list
todo -a buy milk !1 @2026-01-31 #work
todo -d 2                 # tick off task 2
todo -e 3 new text        # edit task 3
todo -r 3                 # remove task 3
todo -s milk              # search
todo --all                # include finished tasks
todo -i                   # interactive mode
todo --encrypt / --decrypt
todo --sync push|pull     # with a sync server, see the tool's API.md
```

The panel's add box, edit box and tag handling follow exactly those rules; the two programs
disagree about nothing because the rules live in one place - `Todo.ParseInput` mirrors the CLI's
`parse_task_input` and `extract_tags_and_text`.
