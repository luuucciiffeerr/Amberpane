/**
 * Telegram Reminder + Gemini AI Chat Bot (Google Apps Script)
 * ---------------------------------------------------------
 * 100% free, serverless bot hosted on Google Apps Script + Google Sheets.
 *
 * Script Properties (Project Settings -> Script Properties):
 *   TELEGRAM_BOT_TOKEN  (required) Token from @BotFather
 *   GEMINI_API_KEY      (required for AI chat / natural language reminders)
 *   ALLOWED_CHAT_ID     (recommended) Your numeric Telegram user/chat ID
 *   WEB_APP_URL         (required for setWebhook) Your deployed Web App /exec URL
 *   WEBHOOK_SECRET      (optional) Random string checked via ?secret=...
 *   TIMEZONE            (optional) e.g. Europe/Amsterdam (defaults to Sheet/script TZ)
 *   GEMINI_MODEL        (optional) Defaults to gemini-3.5-flash-lite
 *   WIDGET_TOKEN        (optional) Shared secret for the read-only mailbox the Amberpane
 *                        panel polls: GET ?action=mailbox&token=... ; empty = disabled
 */

const REMINDERS_SHEET_NAME = 'Reminders';
const HISTORY_SHEET_NAME = 'ChatHistory';
const MAILBOX_SHEET_NAME = 'Mailbox';
const MAX_HISTORY_MESSAGES = 16; // 8 turns of user/model context
const MAX_TELEGRAM_LEN = 4000;

const REMINDER_HEADERS = [
  'ID',
  'Message',
  'Due At (ISO)',
  'Due At (Local)',
  'Recurrence',
  'Status',
  'Chat ID',
  'Created At',
];

const HISTORY_HEADERS = ['Timestamp', 'Chat ID', 'Role', 'Text'];

// One row per fired reminder, read (never written) by the Amberpane panel.
// Delivery ID = "<reminder id>|<due ISO>": stable across retries, new on snooze or the
// next occurrence of a recurring reminder.
const MAILBOX_HEADERS = [
  'Delivery ID',
  'Reminder ID',
  'Message',
  'Due At (ISO)',
  'Due At (Local)',
  'Fired At (ISO)',
  'Recurrence',
];

// ============================================================
// CONFIG HELPERS
// ============================================================

function getConfig_() {
  const props = PropertiesService.getScriptProperties();
  const tz =
    props.getProperty('TIMEZONE') ||
    SpreadsheetApp.getActiveSpreadsheet().getSpreadsheetTimeZone() ||
    Session.getScriptTimeZone() ||
    'Europe/Amsterdam';

  return {
    telegramToken: (props.getProperty('TELEGRAM_BOT_TOKEN') || '').trim(),
    geminiApiKey: (props.getProperty('GEMINI_API_KEY') || '').trim(),
    allowedChatId: (props.getProperty('ALLOWED_CHAT_ID') || '').trim(),
    webAppUrl: (props.getProperty('WEB_APP_URL') || '').trim(),
    webhookSecret: (props.getProperty('WEBHOOK_SECRET') || '').trim(),
    timezone: tz,
    geminiModel: (props.getProperty('GEMINI_MODEL') || 'gemini-3.5-flash-lite').trim(),
    widgetToken: (props.getProperty('WIDGET_TOKEN') || '').trim(),
  };
}

// ============================================================
// ONE-CLICK SETUP FUNCTIONS (Run from Apps Script Editor)
// ============================================================

/**
 * Creates and formats the Reminders and ChatHistory sheets.
 */
function setupSheet() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();

  let remSheet = ss.getSheetByName(REMINDERS_SHEET_NAME);
  if (!remSheet) {
    remSheet = ss.insertSheet(REMINDERS_SHEET_NAME);
  }
  if (remSheet.getLastRow() === 0) {
    remSheet.appendRow(REMINDER_HEADERS);
    remSheet.getRange(1, 1, 1, REMINDER_HEADERS.length).setFontWeight('bold');
    remSheet.setFrozenRows(1);
    remSheet.setColumnWidth(1, 55);
    remSheet.setColumnWidth(2, 260);
    remSheet.setColumnWidth(3, 200);
    remSheet.setColumnWidth(4, 190);
    remSheet.setColumnWidth(5, 95);
    remSheet.setColumnWidth(6, 85);
    remSheet.setColumnWidth(7, 120);
    remSheet.setColumnWidth(8, 190);
  }

  let histSheet = ss.getSheetByName(HISTORY_SHEET_NAME);
  if (!histSheet) {
    histSheet = ss.insertSheet(HISTORY_SHEET_NAME);
  }
  if (histSheet.getLastRow() === 0) {
    histSheet.appendRow(HISTORY_HEADERS);
    histSheet.getRange(1, 1, 1, HISTORY_HEADERS.length).setFontWeight('bold');
    histSheet.setFrozenRows(1);
    histSheet.setColumnWidth(1, 190);
    histSheet.setColumnWidth(2, 120);
    histSheet.setColumnWidth(3, 75);
    histSheet.setColumnWidth(4, 420);
  }

  let boxSheet = ss.getSheetByName(MAILBOX_SHEET_NAME);
  if (!boxSheet) {
    boxSheet = ss.insertSheet(MAILBOX_SHEET_NAME);
  }
  if (boxSheet.getLastRow() === 0) {
    boxSheet.appendRow(MAILBOX_HEADERS);
    boxSheet.getRange(1, 1, 1, MAILBOX_HEADERS.length).setFontWeight('bold');
    boxSheet.setFrozenRows(1);
    boxSheet.setColumnWidth(1, 230);
    boxSheet.setColumnWidth(2, 75);
    boxSheet.setColumnWidth(3, 260);
    boxSheet.setColumnWidth(4, 210);
    boxSheet.setColumnWidth(5, 185);
    boxSheet.setColumnWidth(6, 210);
    boxSheet.setColumnWidth(7, 95);
  }

  Logger.log('Sheets are ready: %s, %s, %s', REMINDERS_SHEET_NAME, HISTORY_SHEET_NAME, MAILBOX_SHEET_NAME);
}

/**
 * Registers your deployed Web App URL with Telegram as the webhook.
 * Set WEB_APP_URL (and optionally WEBHOOK_SECRET) in Script Properties first.
 */
function setWebhook() {
  const cfg = getConfig_();
  if (!cfg.telegramToken) throw new Error('Missing TELEGRAM_BOT_TOKEN in Script Properties.');
  if (!cfg.webAppUrl) throw new Error('Missing WEB_APP_URL in Script Properties.');

  let targetUrl = cfg.webAppUrl;
  if (cfg.webhookSecret) {
    const sep = targetUrl.indexOf('?') === -1 ? '?' : '&';
    targetUrl += sep + 'secret=' + encodeURIComponent(cfg.webhookSecret);
  }

  const res = callTelegram_(cfg.telegramToken, 'setWebhook', {
    url: targetUrl,
    allowed_updates: ['message', 'callback_query'],
    drop_pending_updates: true,
  });
  Logger.log('setWebhook result: %s', JSON.stringify(res));
}

/**
 * Removes the current Telegram webhook.
 */
function deleteWebhook() {
  const cfg = getConfig_();
  if (!cfg.telegramToken) throw new Error('Missing TELEGRAM_BOT_TOKEN in Script Properties.');
  const res = callTelegram_(cfg.telegramToken, 'deleteWebhook', {});
  Logger.log('deleteWebhook result: %s', JSON.stringify(res));
}

/**
 * Logs Telegram's current webhook status for troubleshooting.
 */
function getWebhookInfo() {
  const cfg = getConfig_();
  if (!cfg.telegramToken) throw new Error('Missing TELEGRAM_BOT_TOKEN in Script Properties.');
  const res = callTelegram_(cfg.telegramToken, 'getWebhookInfo', {});
  Logger.log('getWebhookInfo result: %s', JSON.stringify(res));
}

/**
 * Creates a time-driven trigger to run checkAndSendReminders every minute.
 * Removes any previous duplicate triggers for checkAndSendReminders first.
 */
function setupTrigger() {
  const triggers = ScriptApp.getProjectTriggers();
  triggers.forEach((t) => {
    if (t.getHandlerFunction() === 'checkAndSendReminders') {
      ScriptApp.deleteTrigger(t);
    }
  });

  ScriptApp.newTrigger('checkAndSendReminders')
    .timeBased()
    .everyMinutes(1)
    .create();

  Logger.log('Trigger created: checkAndSendReminders every 1 minute.');
}

/**
 * Switches the bot to reliable polling mode (recommended on Google Apps Script).
 * Deletes any Telegram webhook (eliminating 302 Found errors completely),
 * clears stuck pending updates, enables POLLING_MODE, and installs the 1-minute trigger.
 */
function enablePollingMode() {
  const cfg = getConfig_();
  if (!cfg.telegramToken) throw new Error('Missing TELEGRAM_BOT_TOKEN in Script Properties.');

  const res = callTelegram_(cfg.telegramToken, 'deleteWebhook', {
    drop_pending_updates: true,
  });
  Logger.log('deleteWebhook result: %s', JSON.stringify(res));

  const props = PropertiesService.getScriptProperties();
  props.setProperty('POLLING_MODE', 'true');
  props.deleteProperty('LAST_UPDATE_ID');

  setupTrigger();
  Logger.log('Polling mode enabled! Messages and reminders will now be checked every 1 minute.');
}

/**
 * Sends a test message to ALLOWED_CHAT_ID to verify your bot token and chat ID.
 */
function sendTestMessage() {
  const cfg = getConfig_();
  if (!cfg.telegramToken) throw new Error('Missing TELEGRAM_BOT_TOKEN.');
  if (!cfg.allowedChatId) throw new Error('Missing ALLOWED_CHAT_ID.');
  sendTelegramMessage_(
    cfg.telegramToken,
    cfg.allowedChatId,
    '✅ Test notification! Your Telegram Reminder + Gemini bot is connected.'
  );
  Logger.log('Test message sent to chat %s', cfg.allowedChatId);
}

// ============================================================
// WEBHOOK ENTRYPOINTS
// ============================================================

function doGet(e) {
  const action = String((e && e.parameter && e.parameter.action) || '').trim().toLowerCase();
  if (action === 'mailbox' || action === 'ping') {
    const cfg = getConfig_();
    const provided = String((e && e.parameter && e.parameter.token) || '').trim();
    // The mailbox is read-only from outside: there is no write action at all, and a
    // missing WIDGET_TOKEN turns the endpoint off rather than leaving it open.
    if (!cfg.widgetToken || provided !== cfg.widgetToken) {
      return jsonOut_({ ok: false, error: 'unauthorized' });
    }
    if (action === 'ping') return jsonOut_({ ok: true, service: 'reminder-mailbox' });
    return jsonOut_(readMailbox_());
  }
  return ContentService.createTextOutput(
    JSON.stringify({ ok: true, service: 'Telegram Reminder + Gemini Bot' })
  ).setMimeType(ContentService.MimeType.JSON);
}

function doPost(e) {
  try {
    const cfg = getConfig_();

    // Optional URL query secret check (?secret=...)
    // Note: Google Apps Script does not expose custom HTTP headers in doPost().
    if (cfg.webhookSecret) {
      const provided = (e && e.parameter && e.parameter.secret) || '';
      if (provided !== cfg.webhookSecret) {
        return okResponse_();
      }
    }

    if (!e || !e.postData || !e.postData.contents) {
      return okResponse_();
    }

    const update = JSON.parse(e.postData.contents);

    // Deduplicate retries using Telegram's update_id (prevents duplicate replies)
    if (update.update_id !== undefined && update.update_id !== null) {
      const cache = CacheService.getScriptCache();
      const dedupeKey = 'upd_' + update.update_id;
      if (cache.get(dedupeKey)) {
        return okResponse_();
      }
      cache.put(dedupeKey, '1', 3600); // remember for 1 hour
    }

    if (update.callback_query) {
      handleCallbackQuery_(update.callback_query, cfg);
    } else if (update.message) {
      handleMessage_(update.message, cfg);
    }
  } catch (err) {
    console.error('doPost error:', err && err.stack ? err.stack : err);
  }
  return okResponse_();
}

function okResponse_() {
  // Use HtmlService instead of ContentService so Google Apps Script responds
  // with HTTP 200 OK instead of a 302 redirect (which Telegram rejects).
  return HtmlService.createHtmlOutput('OK');
}

// ============================================================
// MESSAGE & COMMAND HANDLERS
// ============================================================

function handleMessage_(msg, cfg) {
  const chatId = String(msg.chat.id);
  const text = (msg.text || '').trim();
  if (!text) return;

  // Always allow /start so the owner can easily discover their Chat ID.
  if (text.startsWith('/start')) {
    const authorized = cfg.allowedChatId && chatId === cfg.allowedChatId;
    if (!cfg.allowedChatId) {
      sendTelegramMessage_(
        cfg.telegramToken,
        chatId,
        '👋 Welcome!\n\n' +
          'Your Telegram Chat ID is:\n' +
          '`' + chatId + '`\n\n' +
          'Next step: add `ALLOWED_CHAT_ID` = `' + chatId + '` in Apps Script → Project Settings → Script Properties to lock this bot to your account.',
        { parse_mode: 'Markdown' }
      );
      return;
    }
    if (!authorized) {
      return;
    }
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      '👋 Hey! I\'m your personal reminder & AI assistant.\n\n' +
        'Just chat naturally:\n' +
        '• "Remind me to stretch in 30 minutes"\n' +
        '• "Every Monday at 9am remind me to check emails"\n' +
        '• Or ask me any question!\n\n' +
        'Commands:\n' +
        '/list — pending reminders\n' +
        '/done <id> — mark reminder done\n' +
        '/delete <id> — delete reminder\n' +
        '/clear — remove done/sent rows\n' +
        '/reset — clear AI chat history\n' +
        '/help — show this menu'
    );
    return;
  }

  // Enforce single-owner security for everything else.
  if (!cfg.allowedChatId || chatId !== cfg.allowedChatId) {
    return;
  }

  // Slash commands
  if (text.startsWith('/help')) {
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      'Commands:\n' +
        '/list — list pending reminders\n' +
        '/done <id> — mark a reminder done\n' +
        '/delete <id> — delete a reminder\n' +
        '/clear — remove completed & sent reminders\n' +
        '/reset — clear recent Gemini chat history\n' +
        '/tz — show current timezone\n\n' +
        'You can also just type naturally, e.g. "Remind me tomorrow at 10:30 to call Alex".'
    );
    return;
  }

  if (text.startsWith('/tz')) {
    const nowLocal = formatLocal_(new Date(), cfg.timezone);
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      'Timezone: ' + cfg.timezone + '\nCurrent local time: ' + nowLocal
    );
    return;
  }

  if (text.startsWith('/list')) {
    sendTelegramMessage_(cfg.telegramToken, chatId, formatPendingReminders_(cfg.timezone));
    return;
  }

  if (text.startsWith('/done')) {
    const id = parseCommandArg_(text);
    if (!id) {
      sendTelegramMessage_(cfg.telegramToken, chatId, 'Usage: /done <id> (see /list for IDs)');
      return;
    }
    const ok = updateReminderStatus_(id, 'done');
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      ok ? '✅ Marked reminder #' + id + ' as done.' : 'Couldn\'t find reminder #' + id + '.'
    );
    return;
  }

  if (text.startsWith('/delete')) {
    const id = parseCommandArg_(text);
    if (!id) {
      sendTelegramMessage_(cfg.telegramToken, chatId, 'Usage: /delete <id> (see /list for IDs)');
      return;
    }
    const ok = deleteReminder_(id);
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      ok ? '🗑️ Deleted reminder #' + id + '.' : 'Couldn\'t find reminder #' + id + '.'
    );
    return;
  }

  if (text.startsWith('/clear')) {
    const count = clearFinishedReminders_();
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      count > 0 ? '🧹 Cleared ' + count + ' finished reminder(s).' : 'No finished reminders to clear.'
    );
    return;
  }

  if (text.startsWith('/reset')) {
    clearChatHistory_(chatId);
    sendTelegramMessage_(cfg.telegramToken, chatId, '🔄 Chat history cleared.');
    return;
  }

  // Otherwise, route to Gemini AI for chat + natural-language reminders
  if (!cfg.geminiApiKey) {
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      '⚠️ GEMINI_API_KEY is not set in Script Properties yet.\nAdd it to enable AI chat and natural-language reminders.'
    );
    return;
  }

  callTelegram_(cfg.telegramToken, 'sendChatAction', {
    chat_id: chatId,
    action: 'typing',
  });

  handleAiMessage_(chatId, text, cfg);
}

function handleCallbackQuery_(cb, cfg) {
  const chatId = String(cb.message && cb.message.chat ? cb.message.chat.id : '');
  const messageId = cb.message ? cb.message.message_id : null;
  const data = cb.data || '';

  // Always answer callback query so Telegram clears the button spinner
  callTelegram_(cfg.telegramToken, 'answerCallbackQuery', {
    callback_query_id: cb.id,
  });

  if (!cfg.allowedChatId || chatId !== cfg.allowedChatId) {
    return;
  }

  const parts = data.split(':');
  const action = parts[0];
  const id = parts[1];

  if (action === 'done' && id) {
    updateReminderStatus_(id, 'done');
    if (messageId) {
      callTelegram_(cfg.telegramToken, 'editMessageReplyMarkup', {
        chat_id: chatId,
        message_id: messageId,
        reply_markup: { inline_keyboard: [] },
      });
    }
    sendTelegramMessage_(cfg.telegramToken, chatId, '✅ Reminder #' + id + ' marked done.');
  } else if (action === 'snooze' && id) {
    const minutes = parseInt(parts[2] || '15', 10);
    const nextDue = new Date(Date.now() + minutes * 60 * 1000);
    const updated = snoozeReminder_(id, nextDue, cfg.timezone);
    if (updated) {
      if (messageId) {
        callTelegram_(cfg.telegramToken, 'editMessageReplyMarkup', {
          chat_id: chatId,
          message_id: messageId,
          reply_markup: { inline_keyboard: [] },
        });
      }
      sendTelegramMessage_(
        cfg.telegramToken,
        chatId,
        '⏰ Snoozed reminder #' + id + ' for ' + minutes + ' min (' + formatLocal_(nextDue, cfg.timezone) + ').'
      );
    }
  }
}

// ============================================================
// GEMINI AI INTEGRATION
// ============================================================

function handleAiMessage_(chatId, userText, cfg) {
  const now = new Date();
  const nowIso = Utilities.formatDate(now, cfg.timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");
  const nowLocal = formatLocal_(now, cfg.timezone);
  const pendingSummary = formatPendingRemindersCompact_(cfg.timezone);
  const history = getChatHistory_(chatId);

  const systemPrompt =
    'You are a concise, helpful personal assistant and reminder manager on Telegram.\n' +
    'Current time: ' + nowLocal + '\n' +
    'Current ISO timestamp: ' + nowIso + '\n' +
    'User timezone: ' + cfg.timezone + '\n\n' +
    'Currently pending reminders:\n' + pendingSummary + '\n\n' +
    'Respond ONLY with a valid JSON object matching this schema:\n' +
    '{\n' +
    '  "reply": "Short, friendly message to send back to the user",\n' +
    '  "actions": [\n' +
    '    {\n' +
    '      "type": "add_reminder" | "complete_reminder" | "delete_reminder",\n' +
    '      "text": "Reminder text (for add_reminder)",\n' +
    '      "due_at_iso": "ISO-8601 timestamp with timezone offset (for add_reminder, e.g. 2026-12-22T15:30:00+01:00)",\n' +
    '      "recurrence": "none" | "daily" | "weekly" | "monthly",\n' +
    '      "id": "Numeric reminder ID string (for complete_reminder or delete_reminder)"\n' +
    '    }\n' +
    '  ]\n' +
    '}\n\n' +
    'Rules:\n' +
    '- Always calculate exact due_at_iso relative to the current ISO timestamp and timezone.\n' +
    '- If the user just wants to chat or ask a question, return "actions": [].\n' +
    '- If the user asks to list reminders, read from the pending reminders above and return "actions": [].\n' +
    '- If the user says to mark a reminder done/completed or delete it, include complete_reminder or delete_reminder with the matching ID.\n' +
    '- If the user asks for a reminder without specifying a time, ask a quick clarifying question instead of inventing a time.';

  const contents = [];
  history.forEach((h) => {
    contents.push({
      role: h.role === 'model' ? 'model' : 'user',
      parts: [{ text: h.text }],
    });
  });
  contents.push({ role: 'user', parts: [{ text: userText }] });

  const url =
    'https://generativelanguage.googleapis.com/v1beta/models/' +
    encodeURIComponent(cfg.geminiModel) +
    ':generateContent';

  const payload = {
    systemInstruction: { parts: [{ text: systemPrompt }] },
    contents: contents,
    generationConfig: {
      responseMimeType: 'application/json',
      temperature: 0.4,
    },
  };

  const response = UrlFetchApp.fetch(url, {
    method: 'post',
    contentType: 'application/json',
    headers: { 'x-goog-api-key': cfg.geminiApiKey },
    payload: JSON.stringify(payload),
    muteHttpExceptions: true,
  });

  const status = response.getResponseCode();
  const body = response.getContentText();
  if (status < 200 || status >= 300) {
    console.error('Gemini API error %s: %s', status, body);
    sendTelegramMessage_(
      cfg.telegramToken,
      chatId,
      '⚠️ Gemini returned an error (HTTP ' + status + '). Please try again in a moment.'
    );
    return;
  }

  let rawText = '';
  try {
    const json = JSON.parse(body);
    rawText = json.candidates[0].content.parts[0].text || '';
  } catch (err) {
    console.error('Failed to read Gemini candidate:', err, body);
    sendTelegramMessage_(cfg.telegramToken, chatId, '⚠️ Could not parse Gemini response.');
    return;
  }

  let replyText = rawText;
  let actions = [];
  try {
    const parsed = JSON.parse(rawText);
    if (parsed && typeof parsed.reply === 'string') {
      replyText = parsed.reply;
    }
    if (parsed && Array.isArray(parsed.actions)) {
      actions = parsed.actions;
    }
  } catch (err) {
    // Fallback: send raw text as reply
    actions = [];
  }

  // Execute any reminder actions requested by Gemini
  const notes = [];
  actions.forEach((act) => {
    if (!act || !act.type) return;
    if (act.type === 'add_reminder' && act.text && act.due_at_iso) {
      const dueDate = new Date(act.due_at_iso);
      if (isNaN(dueDate.getTime())) {
        notes.push('⚠️ Couldn\'t parse reminder time: ' + act.due_at_iso);
        return;
      }
      const rec = normalizeRecurrence_(act.recurrence);
      const id = addReminder_(act.text, dueDate, rec, chatId, cfg.timezone);
      const recLabel = rec !== 'none' ? ' (' + rec + ')' : '';
      notes.push(
        '📌 Saved #' + id + ': "' + act.text + '" — ' + formatLocal_(dueDate, cfg.timezone) + recLabel
      );
    } else if (act.type === 'complete_reminder' && act.id) {
      const ok = updateReminderStatus_(String(act.id), 'done');
      notes.push(ok ? '✅ Marked #' + act.id + ' done.' : '⚠️ Reminder #' + act.id + ' not found.');
    } else if (act.type === 'delete_reminder' && act.id) {
      const ok = deleteReminder_(String(act.id));
      notes.push(ok ? '🗑️ Deleted #' + act.id + '.' : '⚠️ Reminder #' + act.id + ' not found.');
    }
  });

  const finalReply = notes.length > 0 ? replyText + '\n\n' + notes.join('\n') : replyText;
  appendChatHistory_(chatId, 'user', userText);
  appendChatHistory_(chatId, 'model', finalReply);
  sendTelegramMessage_(cfg.telegramToken, chatId, finalReply);
}

// ============================================================
// TIME-DRIVEN REMINDER CHECKER (Runs every 1 minute)
// ============================================================

function pollTelegramUpdates_(cfg) {
  const props = PropertiesService.getScriptProperties();
  if (props.getProperty('POLLING_MODE') !== 'true') {
    return;
  }

  const lastIdRaw = props.getProperty('LAST_UPDATE_ID');
  const payload = {
    allowed_updates: ['message', 'callback_query'],
    limit: 20,
    timeout: 0,
  };
  if (lastIdRaw) {
    const parsed = parseInt(lastIdRaw, 10);
    if (!isNaN(parsed)) {
      payload.offset = parsed + 1;
    }
  }

  const res = callTelegram_(cfg.telegramToken, 'getUpdates', payload);
  if (!res || !res.ok || !Array.isArray(res.result) || res.result.length === 0) {
    if (res && !res.ok) {
      console.error('getUpdates error:', JSON.stringify(res));
    }
    return;
  }

  let maxUpdateId = lastIdRaw ? parseInt(lastIdRaw, 10) : -1;
  res.result.forEach((update) => {
    if (update.update_id !== undefined && update.update_id > maxUpdateId) {
      maxUpdateId = update.update_id;
    }
    // Save offset before handling so slow Gemini calls never cause duplicate replays
    if (maxUpdateId >= 0) {
      props.setProperty('LAST_UPDATE_ID', String(maxUpdateId));
    }
    try {
      if (update.callback_query) {
        handleCallbackQuery_(update.callback_query, cfg);
      } else if (update.message) {
        handleMessage_(update.message, cfg);
      }
    } catch (err) {
      console.error('poll update error:', err && err.stack ? err.stack : err);
    }
  });
}

function checkAndSendReminders() {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(15000)) {
    return;
  }

  try {
    const cfg = getConfig_();
    if (!cfg.telegramToken) return;

    // In polling mode, fetch & reply to incoming Telegram messages every minute
    pollTelegramUpdates_(cfg);

    const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
    const lastRow = sheet.getLastRow();
    if (lastRow < 2) return;

    const range = sheet.getRange(2, 1, lastRow - 1, REMINDER_HEADERS.length);
    const rows = range.getValues();
    const now = new Date();
    let changed = false;

    for (let i = 0; i < rows.length; i++) {
      const row = rows[i];
      const id = String(row[0] || '').trim();
      const message = String(row[1] || '').trim();
      const dueRaw = row[2];
      const recurrence = normalizeRecurrence_(row[4]);
      const status = String(row[5] || '').trim().toLowerCase();
      const chatId = String(row[6] || cfg.allowedChatId || '').trim();

      if (status !== 'pending' || !message || !dueRaw || !chatId) {
        continue;
      }

      const dueDate = dueRaw instanceof Date ? dueRaw : new Date(String(dueRaw));
      if (isNaN(dueDate.getTime())) continue;

      if (dueDate.getTime() <= now.getTime()) {
        const prefix = id ? '⏰ *Reminder #' + id + '*\n' : '⏰ *Reminder*\n';
        const recNote = recurrence !== 'none' ? '\n_Repeats: ' + recurrence + '_' : '';
        const keyboard = id
          ? {
              inline_keyboard: [
                [
                  { text: '✅ Done', callback_data: 'done:' + id },
                  { text: 'Snooze 15m', callback_data: 'snooze:' + id + ':15' },
                  { text: 'Snooze 1h', callback_data: 'snooze:' + id + ':60' },
                ],
              ],
            }
          : undefined;

        sendTelegramMessage_(cfg.telegramToken, chatId, prefix + message + recNote, {
          parse_mode: 'Markdown',
          reply_markup: keyboard,
        });

        // Both channels together: the same fired reminder also lands in the laptop's
        // read-only mailbox. Delivery ID = reminder + due instant, so a retry cannot
        // queue it twice and a snooze or the next occurrence queues a fresh card.
        const dueIso = Utilities.formatDate(dueDate, cfg.timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");
        const dueLocalRaw = row[3];
        const dueLocal = dueLocalRaw instanceof Date
          ? formatLocal_(dueLocalRaw, cfg.timezone)
          : String(dueLocalRaw || '').trim();
        queueMailbox_(id, message, dueIso, dueLocal, recurrence);

        if (recurrence !== 'none') {
          const nextDue = advanceDate_(dueDate, recurrence, now);
          row[2] = Utilities.formatDate(nextDue, cfg.timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");
          row[3] = formatLocal_(nextDue, cfg.timezone);
          row[5] = 'pending';
        } else {
          row[5] = 'sent';
        }
        changed = true;
      }
    }

    if (changed) {
      range.setValues(rows);
    }
  } catch (err) {
    console.error('checkAndSendReminders error:', err && err.stack ? err.stack : err);
  } finally {
    lock.releaseLock();
  }
}

// ============================================================
// WIDGET MAILBOX (read-only toward the Amberpane panel)
// ============================================================

function jsonOut_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj)).setMimeType(ContentService.MimeType.JSON);
}

function cellIso_(v) {
  if (v instanceof Date) return v.toISOString();
  return String(v || '').trim();
}

function queueMailbox_(reminderId, message, dueIso, dueLocal, recurrence) {
  const sheet = getOrCreateSheet_(MAILBOX_SHEET_NAME, MAILBOX_HEADERS);
  const deliveryId = (reminderId || 'x') + '|' + dueIso;

  const lastRow = sheet.getLastRow();
  if (lastRow >= 2) {
    const ids = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
    for (let i = 0; i < ids.length; i++) {
      if (String(ids[i][0] || '').trim() === deliveryId) return false;
    }
  }

  sheet.appendRow([
    deliveryId,
    reminderId || '',
    message || '',
    dueIso,
    dueLocal || '',
    new Date().toISOString(),
    recurrence || 'none',
  ]);

  // The tab only needs recent history: keep the header plus the newest 300 rows.
  const rows = sheet.getLastRow();
  if (rows > 400) sheet.deleteRows(2, rows - 301);
  return true;
}

function readMailbox_() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const sheet = ss.getSheetByName(MAILBOX_SHEET_NAME);
  if (!sheet) return { ok: true, items: [] };
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return { ok: true, items: [] };

  const rows = sheet.getRange(2, 1, lastRow - 1, MAILBOX_HEADERS.length).getValues();
  const items = [];
  // Newest first, capped at 50: the panel keeps its own local list of what it has shown
  // and dismissed, so this is only the recent window it can catch up from.
  for (let i = rows.length - 1; i >= 0 && items.length < 50; i--) {
    const r = rows[i];
    const id = String(r[0] || '').trim();
    const text = String(r[2] || '').trim();
    if (!id || !text) continue;
    items.push({
      id: id,
      reminderId: String(r[1] || '').trim(),
      title: text,
      dueAt: cellIso_(r[3]),
      dueLocal: String(r[4] || '').trim(),
      firedAt: cellIso_(r[5]),
      recurrence: String(r[6] || 'none').trim(),
    });
  }
  return { ok: true, items: items };
}

// ============================================================
// GOOGLE SHEETS STORAGE HELPERS
// ============================================================

function getOrCreateSheet_(name, headers) {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  let sheet = ss.getSheetByName(name);
  if (!sheet) {
    sheet = ss.insertSheet(name);
    sheet.appendRow(headers);
    sheet.getRange(1, 1, 1, headers.length).setFontWeight('bold');
    sheet.setFrozenRows(1);
  }
  return sheet;
}

function addReminder_(message, dueDate, recurrence, chatId, timezone) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  let nextId = 1;

  if (lastRow >= 2) {
    const ids = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
    ids.forEach((r) => {
      const n = parseInt(r[0], 10);
      if (!isNaN(n) && n >= nextId) nextId = n + 1;
    });
  }

  const now = new Date();
  const dueIso = Utilities.formatDate(dueDate, timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");
  const dueLocal = formatLocal_(dueDate, timezone);
  const createdIso = Utilities.formatDate(now, timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");

  sheet.appendRow([nextId, message, dueIso, dueLocal, recurrence, 'pending', chatId, createdIso]);
  return String(nextId);
}

function updateReminderStatus_(id, newStatus) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return false;

  const ids = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
  for (let i = 0; i < ids.length; i++) {
    if (String(ids[i][0]).trim() === String(id).trim()) {
      sheet.getRange(i + 2, 6).setValue(newStatus);
      return true;
    }
  }
  return false;
}

function snoozeReminder_(id, nextDue, timezone) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return false;

  const ids = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
  for (let i = 0; i < ids.length; i++) {
    if (String(ids[i][0]).trim() === String(id).trim()) {
      const dueIso = Utilities.formatDate(nextDue, timezone, "yyyy-MM-dd'T'HH:mm:ssXXX");
      const dueLocal = formatLocal_(nextDue, timezone);
      sheet.getRange(i + 2, 3, 1, 4).setValues([[dueIso, dueLocal, sheet.getRange(i + 2, 5).getValue(), 'pending']]);
      return true;
    }
  }
  return false;
}

function deleteReminder_(id) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return false;

  const ids = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
  for (let i = 0; i < ids.length; i++) {
    if (String(ids[i][0]).trim() === String(id).trim()) {
      sheet.deleteRow(i + 2);
      return true;
    }
  }
  return false;
}

function clearFinishedReminders_() {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return 0;

  const statuses = sheet.getRange(2, 6, lastRow - 1, 1).getValues();
  let deleted = 0;
  for (let i = statuses.length - 1; i >= 0; i--) {
    const s = String(statuses[i][0] || '').trim().toLowerCase();
    if (s === 'done' || s === 'sent') {
      sheet.deleteRow(i + 2);
      deleted++;
    }
  }
  return deleted;
}

function formatPendingReminders_(timezone) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return 'You have no pending reminders.';

  const rows = sheet.getRange(2, 1, lastRow - 1, REMINDER_HEADERS.length).getValues();
  const pending = rows.filter((r) => String(r[5] || '').trim().toLowerCase() === 'pending');
  if (pending.length === 0) return 'You have no pending reminders.';

  pending.sort((a, b) => new Date(a[2]).getTime() - new Date(b[2]).getTime());
  const lines = pending.map((r) => {
    const due = r[2] instanceof Date ? r[2] : new Date(String(r[2]));
    const when = isNaN(due.getTime()) ? String(r[2]) : formatLocal_(due, timezone);
    const rec = normalizeRecurrence_(r[4]);
    const recLabel = rec !== 'none' ? ' [' + rec + ']' : '';
    return '#' + r[0] + ' — ' + r[1] + '\n    ' + when + recLabel;
  });
  return '📋 Pending reminders (' + pending.length + '):\n\n' + lines.join('\n\n');
}

function formatPendingRemindersCompact_(timezone) {
  const sheet = getOrCreateSheet_(REMINDERS_SHEET_NAME, REMINDER_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return '(none)';

  const rows = sheet.getRange(2, 1, lastRow - 1, REMINDER_HEADERS.length).getValues();
  const pending = rows.filter((r) => String(r[5] || '').trim().toLowerCase() === 'pending');
  if (pending.length === 0) return '(none)';

  return pending
    .map((r) => {
      const due = r[2] instanceof Date ? r[2] : new Date(String(r[2]));
      const when = isNaN(due.getTime()) ? String(r[2]) : formatLocal_(due, timezone);
      return '#' + r[0] + ': "' + r[1] + '" at ' + when + ' (repeat: ' + normalizeRecurrence_(r[4]) + ')';
    })
    .join('\n');
}

// ============================================================
// CHAT HISTORY HELPERS
// ============================================================

function getChatHistory_(chatId) {
  const sheet = getOrCreateSheet_(HISTORY_SHEET_NAME, HISTORY_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return [];

  const rows = sheet.getRange(2, 1, lastRow - 1, HISTORY_HEADERS.length).getValues();
  const filtered = rows
    .filter((r) => String(r[1]) === String(chatId))
    .map((r) => ({ role: String(r[2]), text: String(r[3]) }));

  return filtered.slice(-MAX_HISTORY_MESSAGES);
}

function appendChatHistory_(chatId, role, text) {
  const sheet = getOrCreateSheet_(HISTORY_SHEET_NAME, HISTORY_HEADERS);
  const clipped = String(text || '').slice(0, 2000);
  sheet.appendRow([new Date().toISOString(), String(chatId), role, clipped]);

  // Keep the sheet tidy so it doesn't grow forever
  const lastRow = sheet.getLastRow();
  const maxRows = 120;
  if (lastRow > maxRows) {
    sheet.deleteRows(2, lastRow - maxRows);
  }
}

function clearChatHistory_(chatId) {
  const sheet = getOrCreateSheet_(HISTORY_SHEET_NAME, HISTORY_HEADERS);
  const lastRow = sheet.getLastRow();
  if (lastRow < 2) return;

  const ids = sheet.getRange(2, 2, lastRow - 1, 1).getValues();
  for (let i = ids.length - 1; i >= 0; i--) {
    if (String(ids[i][0]) === String(chatId)) {
      sheet.deleteRow(i + 2);
    }
  }
}

// ============================================================
// TELEGRAM & DATE HELPERS
// ============================================================

function callTelegram_(token, method, payload) {
  const url = 'https://api.telegram.org/bot' + token + '/' + method;
  const response = UrlFetchApp.fetch(url, {
    method: 'post',
    contentType: 'application/json',
    payload: JSON.stringify(payload || {}),
    muteHttpExceptions: true,
  });
  const text = response.getContentText();
  try {
    return JSON.parse(text);
  } catch (err) {
    return { ok: false, raw: text };
  }
}

function sendTelegramMessage_(token, chatId, text, extra) {
  const body = String(text || '');
  const chunks = [];
  for (let i = 0; i < body.length; i += MAX_TELEGRAM_LEN) {
    chunks.push(body.slice(i, i + MAX_TELEGRAM_LEN));
  }
  if (chunks.length === 0) return;

  chunks.forEach((chunk, idx) => {
    const payload = {
      chat_id: chatId,
      text: chunk,
    };
    if (extra && idx === chunks.length - 1) {
      if (extra.parse_mode) payload.parse_mode = extra.parse_mode;
      if (extra.reply_markup) payload.reply_markup = extra.reply_markup;
    }
    const res = callTelegram_(token, 'sendMessage', payload);
    // Fallback without Markdown if Telegram rejects malformed formatting
    if (!res.ok && payload.parse_mode) {
      delete payload.parse_mode;
      callTelegram_(token, 'sendMessage', payload);
    }
  });
}

function normalizeRecurrence_(val) {
  const s = String(val || 'none').trim().toLowerCase();
  if (s === 'daily' || s === 'weekly' || s === 'monthly') return s;
  return 'none';
}

function advanceDate_(dueDate, recurrence, now) {
  const next = new Date(dueDate.getTime());
  const safetyLimit = 400;
  let count = 0;

  do {
    if (recurrence === 'daily') {
      next.setDate(next.getDate() + 1);
    } else if (recurrence === 'weekly') {
      next.setDate(next.getDate() + 7);
    } else if (recurrence === 'monthly') {
      next.setMonth(next.getMonth() + 1);
    } else {
      break;
    }
    count++;
  } while (next.getTime() <= now.getTime() && count < safetyLimit);

  return next;
}

function formatLocal_(date, timezone) {
  return Utilities.formatDate(date, timezone, 'EEE, dd MMM yyyy HH:mm');
}

function parseCommandArg_(text) {
  const parts = String(text || '').trim().split(/\s+/);
  return parts.length > 1 ? parts[1].trim() : '';
}
