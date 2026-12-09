using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Amberpane;

public partial class MainWindow
{
    private string _lastNotifSignature = "";
    private int _statusCounter;

    // ---------------- wake/sleep between refreshes ----------------

    internal void Wake()
    {
        var t = _wakeTcs;
        _wakeTcs = null;
        t?.TrySetResult(true);
    }

    /// <summary>Sleeps up to <paramref name="ms"/> but returns early when Wake() is called.</summary>
    private async Task WaitAsync(int ms, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _wakeTcs = tcs;
        using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        var delay = Task.Delay(ms, ct);
        await Task.WhenAny(tcs.Task, delay).ConfigureAwait(false);
        _wakeTcs = null;
    }

    // ---------------- phone poll loop ----------------

    private async Task NectarLoopAsync()
    {
        // Safe mode never talks to a phone: the card shows the offline state and the
        // rest of the panel (clock, metrics, processes) still proves the layout.
        if (App.NetworkOff) return;

        bool first = true;
        while (!Cts.IsCancellationRequested)
        {
            try { await RefreshPhonesAsync(first).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.Write("phone refresh failed: " + ex); }
            first = false;
            await WaitAsync(3000, Cts.Token).ConfigureAwait(false);
        }
    }

    private async Task RefreshPhonesAsync(bool first)
    {
        // One poll feeds three cards (foreground phone, second phone, received strip). With
        // all of them off the panel has no reason to talk to NectarLink at all - no status,
        // no device list, no notification counts - so it does not.
        if (!WidgetProviders.AnyEnabled(IsWidgetEnabled, WidgetProviders.PhoneSide)) return;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ct = Cts.Token;
        if (first || !Nectar.AgentReady) Nectar.RefreshDiscovery();

        if (Nectar.AgentReady && (_statusCounter++ % 10 == 0))
        {
            var st = await Nectar.GetStatusAsync(ct).ConfigureAwait(false);
            if (!st.Ok && st.Code is "UNAUTHENTICATED" or "NO_AGENT")
                Nectar.RefreshDiscovery();
        }

        ApiResult local = new();
        try { local = await Nectar.LocalDevicesAsync(ct).ConfigureAwait(false); } catch { }

        ApiResult agentDevices = new();
        if (Nectar.AgentReady)
        {
            try { agentDevices = await Nectar.AgentAsync("devices.list", null, ct).ConfigureAwait(false); } catch { }
        }

        var merged = NectarClient.MergePhones(local, agentDevices);
        List<PhoneState> snapshot;
        lock (PhoneLock)
        {
            Phones.Clear();
            Phones.AddRange(merged);
            if (ForegroundPhone == null || merged.All(x => x.Id != ForegroundPhone.Id))
                ForegroundPhone = merged.FirstOrDefault(x => x.Online) ?? merged.FirstOrDefault();
            snapshot = Phones.ToList();
        }

        var fg = ForegroundPhone;
        var bg = snapshot.FirstOrDefault(x => x.Id != fg?.Id);

        if (fg != null && fg.Online && Nectar.AgentReady)
        {
            await PullDetailsAsync(fg, ct).ConfigureAwait(false);
            var text = await FetchNotificationsAsync(fg, ct).ConfigureAwait(false);
            Ui(() => ApplyNotifications(text));
        }

        if (bg != null && bg.Online && Nectar.AgentReady)
            await PullDetailsAsync(bg, ct).ConfigureAwait(false);

        if (bg != null && bg.Online && Nectar.AgentReady)
        {
            var bn = await Nectar.AgentAsync("notifications.list",
                new Dictionary<string, object?> { ["device"] = bg.Id, ["limit"] = 100 }, ct).ConfigureAwait(false);
            bg.NotificationCount = NectarClient.CountNotifications(bn);
        }

        Ui(() =>
        {
            ApplyPhoneCards(fg, bg, local.Ok);
            UpdateConnectionDot(fg, bg, agentDevices, local);
        });
        Perf.Add("phones", sw.Elapsed.TotalMilliseconds);
    }

    private async Task PullDetailsAsync(PhoneState phone, CancellationToken ct)
    {
        if (!Nectar.AgentReady) return;
        var res = await Nectar.AgentAsync("phone.settings",
            new Dictionary<string, object?> { ["device"] = phone.Id }, ct).ConfigureAwait(false);
        if (!res.Ok || res.Result is not JsonElement r || r.ValueKind != JsonValueKind.Object) return;

        phone.HasToggles = true;
        phone.Wifi = NectarClient.Bool(r, "wifi");
        phone.Bluetooth = NectarClient.Bool(r, "bluetooth");
        phone.Dnd = NectarClient.Bool(r, "dnd");
        phone.Flashlight = NectarClient.Bool(r, "flashlight");
        phone.Ringer = NectarClient.Str(r, "ringer");
        phone.Volume = NectarClient.Int(r, "volume");
        phone.Brightness = NectarClient.Int(r, "brightness");
    }

    private async Task<List<NotificationItem>> FetchNotificationsAsync(PhoneState phone, CancellationToken ct)
    {
        if (!Nectar.AgentReady) return new List<NotificationItem>();
        var res = await Nectar.AgentAsync("notifications.list",
            new Dictionary<string, object?> { ["device"] = phone.Id, ["limit"] = 10 }, ct).ConfigureAwait(false);
        phone.NotificationCount = NectarClient.CountNotifications(res);
        return NectarClient.ParseNotifications(res, phone.Id);
    }

    // ---------------- notifications list sync ----------------

    private static string NotifSig(NotificationItem n) =>
        n.Key + "\u0001" + n.Title + "\u0001" + n.Body + "\u0001" + n.AppName + "\u0001" + n.Posted +
        "\u0001" + string.Join(",", n.Actions.Select(a => a.Id + "=" + a.Label));

    private void ApplyNotifications(List<NotificationItem> incoming)
    {
        var signature = string.Join("|", incoming.Select(NotifSig));
        if (signature == _lastNotifSignature) return;

        // If the set changed but a reply is in progress, keep that item alive.
        var busy = Notifications.Where(n => n.IsReplying).ToList();
        _lastNotifSignature = signature;

        var previous = Notifications.ToList();

        // Log arrivals: on the user's crash reports the trigger always looked like
        // "a notification arrived", so the events log needs to show them.
        var arrivals = incoming.Where(i => previous.All(p => p.Key != i.Key)).ToList();
        foreach (var item in arrivals)
        {
            var app = string.IsNullOrWhiteSpace(item.AppName) ? "?" : item.AppName;
            var detail = Prefs.LogNotificationTitles ? ": " + Trim(item.Title, 48) : " (title hidden)";
            Log.Event("notif", "new from " + app + detail);
        }
        OnNotificationArrivals(arrivals.Count, ForegroundPhone);
        var keep = new List<NotificationItem>();
        foreach (var item in incoming)
        {
            var existing = previous.FirstOrDefault(n => n.Key == item.Key);
            if (existing != null && existing.IsReplying)
            {
                existing.Title = item.Title;
                existing.Body = item.Body;
                existing.AppName = item.AppName;
                keep.Add(existing);
            }
            else keep.Add(existing != null && NotifSig(existing) == NotifSig(item) ? existing : item);
        }
        foreach (var b in busy.Where(b => keep.All(k => k.Key != b.Key))) b.IsReplying = false;

        // Reconcile instead of clearing, so only a genuinely new card plays the
        // slide-in animation and the rest of the list stays put.
        for (int i = 0; i < keep.Count; i++)
        {
            if (i < Notifications.Count && ReferenceEquals(Notifications[i], keep[i])) continue;
            int from = -1;
            for (int j = i + 1; j < Notifications.Count; j++)
                if (ReferenceEquals(Notifications[j], keep[i])) { from = j; break; }
            if (from >= 0) Notifications.Move(from, i);
            else Notifications.Insert(i, keep[i]);
        }
        while (Notifications.Count > keep.Count) Notifications.RemoveAt(Notifications.Count - 1);

        // The empty-state line is decided in ApplyPhoneCards, which runs on the phone
        // poll (every few seconds). A notification that arrives in between must not be
        // drawn on top of the old "no notifications" text, so close that gap here.
        if (ForegroundPhone != null)
        {
            notifEmpty.Visibility = Notifications.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (Notifications.Count == 0)
                notifEmpty.Text = ForegroundPhone.Online
                    ? "No notifications right now."
                    : "Phone offline - notifications appear when it reconnects.";
        }
    }

    // ---------------- UI application ----------------

    private void ApplyPhoneCards(PhoneState? fg, PhoneState? bg, bool localOk)
    {
        if (fg == null)
        {
            // A phone's colour leaves with the phone: the panel goes back to the accent the
            // owner chose rather than keeping the last handset's hue. Guarded, because this
            // runs on every refresh.
            if (_accentPhoneId.Length > 0)
            {
                _accentPhoneId = "";
                ApplyThemeColors(IdleHue());
            }

            txtPhoneName.Text = "No phone";
            txtPhoneStatus.Text = Nectar.AgentReady ? "waiting for a paired phone" : (Nectar.Note.Length > 0 ? Nectar.Note : "NectarLink agent is off");
            fgStatusText.Text = "OFFLINE";
            fgStatusPill.Background = (Brush)FindResource("RedBrush");
            fgStatusText.Foreground = (Brush)FindResource("TextBrush");
            sendTarget.Text = "Chat with phone";
            RenderReceived();
            SetBatteryRing(null);
            txtCharging.Text = "";
            txtNotifCount.Text = "";
            _lastNotifSignature = "";
            Notifications.Clear();
            notifEmpty.Text = "No phone connected. Pair one in NectarLink.";
            notifEmpty.Visibility = Visibility.Visible;
        }
        else
        {
            if (fg.Id != _accentPhoneId) ApplyPhoneAccent(fg);

            txtPhoneName.Text = string.IsNullOrWhiteSpace(fg.Name) ? "Phone" : fg.Name;
            fgStatusText.Text = fg.Online ? "ONLINE" : "OFFLINE";
            fgStatusPill.Background = fg.Online ? AccentLive : (Brush)FindResource("RedBrush");
            fgStatusText.Foreground = fg.Online ? new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A))
                                               : (Brush)FindResource("TextBrush");
            txtPhoneStatus.Text = Describe(fg);
            sendTarget.Text = "Chat with " + (string.IsNullOrWhiteSpace(fg.Name) ? "phone" : fg.Name);
            RenderReceived();
            SetBattery(fg.Battery);
            txtCharging.Text = fg.Charging == true ? "\u26A1" : "";
            txtCharging.ToolTip = fg.Charging == true ? "Charging" : null;
            txtNotifCount.Text = fg.Online
                ? (fg.NotificationCount >= 10 ? "10 of " + fg.NotificationCount : fg.NotificationCount + " active")
                : "";
            SetToggles(fg);

            if (!fg.Online)
            {
                notifEmpty.Text = "Phone offline - notifications appear when it reconnects.";
                notifEmpty.Visibility = Visibility.Visible;
            }
            else if (Notifications.Count == 0)
            {
                notifEmpty.Text = "No notifications right now.";
                notifEmpty.Visibility = Visibility.Visible;
            }
            else notifEmpty.Visibility = Visibility.Collapsed;
        }

        if (_lastFgOnline != (fg?.Online ?? false))
        {
            _lastFgOnline = fg?.Online ?? false;
            Log.Event("phone", (string.IsNullOrWhiteSpace(fg?.Name) ? "foreground phone" : fg!.Name) +
                                " -> " + (_lastFgOnline == true ? "online" : "offline") +
                                (fg != null && fg.Link.Length > 0 ? " via " + LinkLabel(fg.Link) : "") +
                                (fg?.Battery is int fb ? "  battery=" + fb + "%" : ""));
        }

        _lastBgPhone = bg;
        if (bg == null)
        {
            bgName.Text = "No second phone";
            bgDetail.Text = "pair another phone to see its notifications";
            bgBattery.Text = "--%";
            bgStatusText.Text = "OFFLINE";
            bgStatusPill.Background = (Brush)FindResource("RedBrush");
            bgWifi.Foreground = (Brush)FindResource("DimBrush");
            bgBt.Foreground = (Brush)FindResource("DimBrush");
        }
        else
        {
            if (_lastBgOnline != bg.Online)
            {
                _lastBgOnline = bg.Online;
                Log.Event("phone", bg.Name + " -> " + (bg.Online ? "online" : "offline") +
                                    (bg.Link.Length > 0 ? " via " + LinkLabel(bg.Link) : "") +
                                    (bg.Battery is int bb ? "  battery=" + bb + "%" : ""));
            }
            bgName.Text = string.IsNullOrWhiteSpace(bg.Name) ? "Second phone" : bg.Name;
            bgStatusText.Text = bg.Online ? "ONLINE" : "OFFLINE";
            bgStatusPill.Background = bg.Online ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("RedBrush");
            bgStatusText.Foreground = bg.Online ? new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A))
                                               : (Brush)FindResource("TextBrush");
            var link = LinkLabel(bg.Link);
            var count = bg.NotificationCount >= 100 ? "100+" : bg.NotificationCount.ToString();
            bgDetail.Text = bg.Online
                ? link + "  -  " + count + (bg.NotificationCount == 1 ? " notification" : " notifications")
                : "offline  -  last seen with " + count + (bg.NotificationCount == 1 ? " notification" : " notifications");
            bgBattery.Text = bg.Battery is int lvl ? lvl + "%" : "--%";
            bgWifi.Foreground = (Brush)FindResource(bg.Online && bg.Wifi ? "GreenBrush" : "DimBrush");
            bgBt.Foreground = (Brush)FindResource(bg.Online && bg.Bluetooth ? "AccentBrush" : "DimBrush");
        }

        // The card's own colour, not the panel's: see PaintSecondPhoneAccent.
        PaintSecondPhoneAccent();
    }

    private static string Describe(PhoneState p)
    {
        var parts = new List<string>();
        parts.Add(p.Online ? "online" : "offline");
        if (p.Online) parts.Add(LinkLabel(p.Link));
        if (p.Os.Length > 0) parts.Add(p.Os);
        if (p.Battery is int b) parts.Add(b + "%");
        if (p.Brightness is int br) parts.Add("brightness " + br + "%");
        return string.Join("  -  ", parts);
    }

    private static string LinkLabel(string link) => link switch
    {
        "lan" => "Wi-Fi/LAN",
        "internet" => "relay",
        "bluetooth" => "Bluetooth",
        "offline" => "offline",
        _ => string.IsNullOrEmpty(link) ? "unknown" : link,
    };

    private void SetBattery(int? level) => SetBatteryRing(level);

    private void SetToggles(PhoneState p)
    {
        if (!p.Online || !p.HasToggles)
        {
            SetPillUnknown(btnWifi, "Wi-Fi");
            SetPillUnknown(btnBt, "Bluetooth");
            SetPillUnknown(btnDnd, "DND");
            SetPillUnknown(btnRinger, "Ringer");
            SetPillUnknown(btnFlash, "Torch");
            return;
        }
        SetPill(btnWifi, p.Wifi, "Wi-Fi");
        SetPill(btnBt, p.Bluetooth, "Bluetooth");
        SetPill(btnDnd, p.Dnd, "DND");
        btnRinger.Content = "Ringer: " + (string.IsNullOrEmpty(p.Ringer) ? "?" : p.Ringer);
        bool ring = p.Ringer == "ring";
        TintPill(btnRinger, FindColor(ring ? "AccentFillBrush" : "CardAltBrush"),
                  ring ? Color.FromRgb(0x0B, 0x12, 0x0A) : FindColor("TextBrush"));
        SetPill(btnFlash, p.Flashlight, "Torch");
    }

    private void SetPillUnknown(System.Windows.Controls.Button b, string label)
    {
        b.Content = label;
        TintPill(b, FindColor("CardAltBrush"), FindColor("DimBrush"));
        b.ToolTip = "Waiting for the phone to share its quick settings";
    }

    private void UpdateConnectionDot(PhoneState? fg, PhoneState? bg, ApiResult agentDevices, ApiResult local)
    {
        bool agentOk = Nectar.AgentReady && agentDevices.Ok;
        bool anyOnline = (fg?.Online ?? false) || (bg?.Online ?? false);
        string msg;
        if (agentOk && anyOnline)
            msg = "connected" + (Nectar.ReadOnlyMode ? " (read-only)" : "") + "  -  agent " + (Nectar.AgentVersion ?? "?");
        else if (agentOk && !anyOnline)
            msg = "agent up, no phone online";
        else if (Nectar.AgentReady)
            msg = "agent error: " + (agentDevices.Explain);
        else if (!local.Ok && !Nectar.LocalReady)
            msg = Nectar.Note.Length > 0 ? Nectar.Note : "agent access is off";
        else
            msg = "agent access unavailable (battery only)";

        if (local.Ok && !agentOk) msg += "  -  local API ok";
        SetNectarStatus(agentOk && anyOnline, msg);

        if (msg != _lastLinkLabel)
        {
            _lastLinkLabel = msg;
            Log.Event("link", msg);
        }
    }

    private string _lastLinkLabel = "";
    private bool? _lastFgOnline;
    private bool? _lastBgOnline;

    /// <summary>
    /// Opens NectarLink, or brings its window forward when it is already running. The
    /// status line and the log say what happened, so "nothing happened" is impossible.
    /// </summary>
    private void NectarOpen_Click(object sender, System.Windows.RoutedEventArgs e) => OpenNectar();

    /// <summary>
    /// The tooltip tells the truth at the moment it is asked for. A button that says
    /// "Open NectarLink" on a machine that has never had it is a promise the click cannot
    /// keep, so it says what will actually happen instead.
    /// </summary>
    private void BtnOpenNectar_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        btnOpenNectar.ToolTip = NectarLocator.FindExecutable() is null
            ? "NectarLink is not installed on this PC. Click to open the download page."
            : "Open NectarLink, or bring it forward if it is already running.";
    }

    /// <summary>
    /// The one way this panel opens NectarLink - button, tray and hotkey all end here, so
    /// "nothing happened" is impossible: the status line and the log always say.
    /// </summary>
    internal void OpenNectar()
    {
        // Not installed: the honest action is the download page rather than a click that
        // only says so. The tray and the hotkey end here too, so all three behave alike.
        if (NectarLocator.FindExecutable() is null)
        {
            Log.Event("nectar", "not installed: opening the download page instead");
            Toast("NectarLink is not installed - opening the download page.");
            OpenNectarReleases();
            return;
        }

        bool ok = NectarLocator.Open(out var message);
        Log.Event("nectar", message);
        Toast(message);
        if (!ok) Log.Write("open nectarlink: " + message);
    }

    private static string Trim(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "...");

    // ---------------- actions ----------------

    private async Task RunActionAsync(string action, Dictionary<string, object?> args, NotificationItem n)
    {
        n.BusyText = "Sending...";
        var r = await Nectar.AgentWithConfirmationAsync(action, args, s => Ui(() => n.BusyText = s), Cts.Token)
                               .ConfigureAwait(false);
        Ui(() =>
        {
            if (r.Ok)
            {
                n.BusyText = "";
                n.IsReplying = false;
                SetActStatus("Done");
            }
            else n.BusyText = r.Explain;
        });
        Log.Event("action", action + " -> " + (r.Ok ? "ok" : r.Code + " (" + r.Explain + ")") +
                            (n.AppName.Length > 0 ? "  [" + n.AppName + "]" : ""));
        if (r.Ok) Wake();
    }
}
