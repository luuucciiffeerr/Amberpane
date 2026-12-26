# Free Telegram Reminder + Gemini AI Chat Bot

A **100% free, serverless** Telegram bot hosted on **Google Apps Script** and backed by **Google Sheets**.

## What it does
- **Natural-language reminders:** *"Remind me to stretch in 30 minutes"* or *"Every Monday at 9am remind me to check emails"*
- **AI chat:** Powered by Gemini (`gemini-2.5-flash` free tier) with short-term conversation memory
- **Automatic Telegram notifications:** Time-driven trigger checks every minute and sends reminders with **Done**, **Snooze 15m**, and **Snooze 1h** buttons
- **Two-way with Antigravity:** Once you connect the Google Sheets plugin, you can tell Antigravity to add, check, or clear rows in the `Reminders` sheet and your Telegram bot will send them automatically
- **Private by default:** Locked to your `ALLOWED_CHAT_ID`

## Files
- `Code.gs` — Paste this into Google Apps Script

## Setup (about 5 minutes)

### 1. Create your Telegram bot
1. Open Telegram and message **@BotFather**
2. Send `/newbot` and follow the prompts
3. Copy the **HTTP API token** (looks like `123456789:ABC...`)

### 2. Get a free Gemini API key
1. Go to [Google AI Studio](https://aistudio.google.com/apikey)
2. Click **Create API key** and copy it

### 3. Create the Google Sheet & Apps Script
1. Create a new Google Sheet (e.g., `Telegram Reminders`)
2. Open **Extensions → Apps Script**
3. Delete any starter code in `Code.gs` and paste the entire contents of `Code.gs` from this folder
4. Save (`Ctrl+S` / `Cmd+S`)

### 4. Add Script Properties
In Apps Script, open **Project Settings (gear icon) → Script Properties → Add script property** and add:

| Property | Value |
| :--- | :--- |
| `TELEGRAM_BOT_TOKEN` | Your token from `@BotFather` |
| `GEMINI_API_KEY` | Your key from Google AI Studio |
| `TIMEZONE` | e.g. `Europe/Amsterdam` |
| `WEBHOOK_SECRET` | Optional random string (e.g. `my_secret_9x2k`) |
| `GEMINI_MODEL` | Optional, defaults to `gemini-2.5-flash` |
| `WIDGET_TOKEN` | Optional random string. Enables the read-only mailbox the Amberpane panel polls (`?action=mailbox&token=...`). Leave it out and the endpoint stays off. |

*(You will add `ALLOWED_CHAT_ID` and `WEB_APP_URL` right after deploying.)*

### 5. Set up sheets & deploy as Web App
1. In the Apps Script editor, select **`setupSheet`** from the function dropdown and click **Run** (approve permissions when prompted)
2. Click **Deploy → New deployment**
3. Type: **Web app**
   - Execute as: **Me**
   - Who has access: **Anyone** *(required so Telegram can deliver webhooks)*
4. Click **Deploy** and copy the **Web app URL** (ends with `/exec`)
5. Add that URL to Script Properties as `WEB_APP_URL`

### 6. Connect Telegram webhook & 1-minute trigger
1. Select **`setWebhook`** in the function dropdown and click **Run**
2. Select **`setupTrigger`** in the function dropdown and click **Run**
3. Open your bot in Telegram and send **`/start`** — it will reply with your numeric **Chat ID**
4. Add that number to Script Properties as **`ALLOWED_CHAT_ID`**
5. Optional: run **`sendTestMessage`** to verify

## Commands in Telegram
- `/list` — show pending reminders
- `/done <id>` — mark a reminder done
- `/delete <id>` — delete a reminder
- `/clear` — remove finished/sent rows
- `/reset` — clear short-term AI chat history
- `/tz` — check active timezone
- `/help` — show help

## Sheet Schema (`Reminders` tab)
| Col | Header | Notes |
| :--- | :--- | :--- |
| A | `ID` | Integer (`1`, `2`, `3`, ...) |
| B | `Message` | Reminder text |
| C | `Due At (ISO)` | e.g. `2026-12-22T15:30:00+01:00` |
| D | `Due At (Local)` | Human-readable display (optional if added externally) |
| E | `Recurrence` | `none`, `daily`, `weekly`, or `monthly` |
| F | `Status` | `pending`, `sent`, or `done` |
| G | `Chat ID` | Optional (falls back to `ALLOWED_CHAT_ID`) |
| H | `Created At` | ISO timestamp |

## Laptop mailbox (Amberpane panel)

When a reminder fires, the bot sends the Telegram message **and** appends one row to the
`Mailbox` tab in the same pass, so Telegram and the Amberpane pop-up arrive together.

- Run `setupSheet` once after updating the code so the `Mailbox` tab is created.
- Add a random `WIDGET_TOKEN` to Script Properties, then **Deploy → Manage deployments →
  Edit → New version** so the new `doGet` goes live.
- The panel reads only: `GET <web app URL>?action=mailbox&token=<WIDGET_TOKEN>` returns
  `{ ok: true, items: [...] }` (newest first, at most 50). `?action=ping&token=...` checks
  the URL and token. There is no write endpoint.
- Each item has `id` (delivery ID = reminder id + due instant), `reminderId`, `title`,
  `dueAt` (ISO), `dueLocal`, `firedAt` (ISO), `recurrence`. A snooze or the next
  occurrence of a recurring reminder gets a new delivery ID, so it pops up again.
- The panel only erases its own on-screen card when ticked; it never edits the sheet or
  Telegram.

## Troubleshooting
- Run **`getWebhookInfo`** in Apps Script to check if Telegram sees errors delivering updates.
- Make sure your Web App deployment access is **Anyone** and you deployed a **New version** after any code edits.
- If reminders fire at the wrong time, verify `TIMEZONE` in Script Properties and run `/tz` in Telegram.
