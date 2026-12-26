using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Amberpane;

public partial class MainWindow
{
    private List<BrowserProfile> _profiles = new();
    private LauncherSite? _profileSite;

    private MediaState _mediaState = new();
    private DateTime _mediaAt = DateTime.UtcNow;
    private string _mediaMode = "queue";
    private List<LyricLine>? _lyrics;
    private string _lyricsKey = "";
    private readonly List<TextBlock> _lyricTexts = new();
    private DispatcherTimer? _mediaTimer;
    private DispatcherTimer? _catTimer;

    /// <summary>
    /// The hue in force. Before the first paint it is replaced by <see cref="IdleHue"/>, so the
    /// panel never opens on the shipped hue while an accent it was told about is still unused.
    /// </summary>
    private double _themeHue = PhoneHue.ShippedHue;
    private readonly List<AuroraOrb> _orbs = new();
    private Canvas? _aurora;
    private GradientStop? _sheenStop;
    private GradientStop? _sheenSecondStop;

    /// <summary>The slow, stepped drift behind the second accent. See ApplyLiquidMotion.</summary>
    private DispatcherTimer? _liquidTimer;
    private double _liquidPhase;
    private readonly Random _rng = new();

    private sealed class AuroraOrb
    {
        public Ellipse Shape = null!;
        public double Alpha;
        public double HueOffset;
    }

    private Image? _catBody;
    private CatState _catState = CatState.Walk;
    private int _catTick;
    private int _catSleep;
    private int _catProbe;
    private bool _catFullscreen;
    private int _catScale = 1;

    private DateTime _calendarDay = DateTime.MinValue;
    private string _untilKey = "";
    private DateTime _lastWeather = DateTime.MinValue;
    private DateTime _lastRates = DateTime.MinValue;
    private bool _weatherIdleShown;               // "not configured" is drawn once, not every poll
    private bool _ratesIdleShown;
    private bool _claudeIdleShown;
    private DateTime _lastClaude = DateTime.MinValue;
    private DateTime _lastProfiles = DateTime.MinValue;
    private DateTime _lastReceived = DateTime.MinValue;
    private Task<MediaState>? _mediaPoll;     // at most one SMTC poll in flight
    private bool _mediaStallLogged;
    private DateTime _lastMediaPoll = DateTime.MinValue;
    private bool? _mediaThrottled;

    /// <summary>A hosted monitor is polled less often than a loopback one.</summary>
    private int ClaudePollSeconds =>
        Prefs.ClaudeMonitorUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
        Prefs.ClaudeMonitorUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase) ? 15 : 25;

    private List<ReceivedItem> _received = new();
    private string _recvSignature = "";
    private long _lastReceivedTopId;   // only a genuinely new top row animates in
    private bool _hoverLogged;          // one line proving hover events reach the panel
    private bool _pressLogged;          // and one proving a press reaches it too

    // ---------------- lifecycle ----------------

    private void InitPanels()
    {
        BuildSites();
        BuildPins();
        BuildClaudeCard();
        BuildCalendar();
        BuildBackgroundAnimation();
        InitCat();
        InitReminders();
        CleanOutbox();

        profileOverlay.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, profileOverlay)) profileOverlay.Visibility = Visibility.Collapsed;
        };

        addSiteOverlay.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, addSiteOverlay)) addSiteOverlay.Visibility = Visibility.Collapsed;
        };

        claudeOverlay.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, claudeOverlay)) claudeOverlay.Visibility = Visibility.Collapsed;
        };

        _mediaTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        _mediaTimer.Tick += (_, _) => UpdateMediaProgress();
        _mediaTimer.Start();

        _profiles = BrowserProfiles.Discover();
        Log.Write("browser profiles discovered: " + _profiles.Count + " (" +
                  string.Join(", ", _profiles.GroupBy(p => p.Browser).Select(g => g.Key + " " + g.Count())) + ")");
        _ = Task.Run(PanelsLoopAsync);
    }

    private void ShutdownPanels()
    {
        _mediaTimer?.Stop();
        _catTimer?.Stop();
    }

    /// <summary>Runs a stage of the panels loop under its own time budget, so one
    /// unresponsive subsystem (SMTC, a local API that accepts but never answers)
    /// cannot freeze every other panel. The underlying task is left to finish on its
    /// own; only its result is dropped.</summary>
    private static async Task<T?> Within<T>(Task<T> task, int seconds, CancellationToken ct)
    {
        try { return await task.WaitAsync(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false); }
        catch (TimeoutException) { throw new TimeoutException("stage timed out after " + seconds + "s"); }
    }

    private async Task PanelsLoopAsync()
    {
        var ct = Cts.Token;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                // Windows can wedge an SMTC query after a reboot. Keep at most one
                // poll in flight (a new one every 2 s would pile up), give it 6 s,
                // and move on: no other panel should wait for the media session.
                // While a fullscreen app is up the panel is hidden anyway, so the
                // query drops to roughly once every 12 s.
                bool mediaFullscreen = Win32.IsFullscreenAppActive();
                if (_mediaThrottled != mediaFullscreen)
                {
                    _mediaThrottled = mediaFullscreen;
                    Log.Event("perf", mediaFullscreen ? "fullscreen app detected: media polling slowed"
                                                      : "fullscreen app gone: media polling normal");
                }
                if (mediaFullscreen && (DateTime.UtcNow - _lastMediaPoll).TotalSeconds < 12)
                    goto skipMedia;
                _lastMediaPoll = DateTime.UtcNow;
                _mediaPoll ??= MediaSession.PollAsync();
                if (_mediaPoll.IsCompleted)
                {
                    var media = await _mediaPoll.ConfigureAwait(false);
                    _mediaPoll = null;
                    _mediaStallLogged = false;
                    Ui(() => ApplyMedia(media));
                }
                else
                {
                    try
                    {
                        var media = await _mediaPoll.WaitAsync(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
                        _mediaPoll = null;
                        _mediaStallLogged = false;
                        Ui(() => ApplyMedia(media));
                    }
                    catch (TimeoutException)
                    {
                        if (!_mediaStallLogged)
                        {
                            _mediaStallLogged = true;
                            Log.Write("media: SMTC query still pending after 6s; other panels continue");
                        }
                    }
                }
            skipMedia:;

                if (IsWidgetEnabled("launcher-profiles") &&
                    (DateTime.UtcNow - _lastProfiles).TotalMinutes > 5)
                {
                    _lastProfiles = DateTime.UtcNow;
                    var profs = BrowserProfiles.Discover();
                    Ui(() => _profiles = profs);
                }

                // Weather and rates are opt-in: an integration that was never
                // configured makes no request at all, and says so once.
                if ((DateTime.UtcNow - _lastWeather).TotalMinutes > Prefs.Weather.EffectiveRefreshMinutes)
                {
                    _lastWeather = DateTime.UtcNow;
                    var place = Prefs.Weather;
                    if (!App.NetworkOff && place.IsConfigured)
                    {
                        var w = await WebInfo.WeatherAsync(place.Latitude, place.Longitude, place.TimeZone, ct).ConfigureAwait(false);
                        Ui(() => ApplyWeather(w));
                    }
                    else if (!_weatherIdleShown)
                    {
                        _weatherIdleShown = true;
                        Ui(ApplyWeatherNotConfigured);
                    }
                }

                if ((DateTime.UtcNow - _lastRates).TotalMinutes > Prefs.Rates.EffectiveRefreshMinutes)
                {
                    _lastRates = DateTime.UtcNow;
                    if (!App.NetworkOff && Prefs.Rates.Configured)
                    {
                        var rows = await WebInfo.RatesAsync(Prefs.Rates, ct).ConfigureAwait(false);
                        Ui(() => ApplyRates(rows));
                    }
                    else if (!_ratesIdleShown)
                    {
                        _ratesIdleShown = true;
                        Ui(ApplyRatesNotConfigured);
                    }
                }

                // Configured is not enough: the card also has to be on. An integration the
                // user turned off in Settings stops polling the moment its card is hidden.
                bool claudeConfigured = IsWidgetEnabled("ai-usage") && !App.NetworkOff &&
                                        (!string.IsNullOrWhiteSpace(Prefs.ClaudeMonitorUrl) ||
                                         !string.IsNullOrWhiteSpace(Prefs.ClaudeStatusPath));
                if (claudeConfigured && (DateTime.UtcNow - _lastClaude).TotalSeconds > ClaudePollSeconds)
                {
                    _lastClaude = DateTime.UtcNow;
                    var snap = await ClaudeUsage.FetchAsync(Prefs.ClaudeMonitorUrl, Prefs.ClaudeMonitorToken, Prefs.ClaudeStatusPath, ct).ConfigureAwait(false);
                    if (!snap.Ok) Log.Write("claude: " + snap.Error);
                    Ui(() => ApplyClaude(snap));
                }
                else if (!claudeConfigured && !_claudeIdleShown)
                {
                    _claudeIdleShown = true;
                    Ui(ApplyClaudeNotConfigured);
                }

                // Local Bluetooth, not the network: its own schedule, so a sleeping pair of
                // earbuds or a wedged radio cannot hold up any other panel. It is a no-op
                // when the widget is off, which is what "disabled" has to mean.
                await EarbudsStageAsync(ct).ConfigureAwait(false);

                // One more local reading, on its own schedule: the battery costs one
                // kernel call and does nothing at all while its widget is off.
                await BatteryStageAsync(ct).ConfigureAwait(false);

                // The Telegram bot's read-only reminder mailbox. Off until a URL is set,
                // on its own schedule, and it can never hold up another panel.
                await RemindersStageAsync(ct).ConfigureAwait(false);

                if (!App.NetworkOff && IsWidgetEnabled("notifications") &&
                    (DateTime.UtcNow - _lastReceived).TotalSeconds > Prefs.Notifications.EffectivePollSeconds)
                {
                    _lastReceived = DateTime.UtcNow;
                    // NectarClient has no timeout of its own (approval flows can be
                    // slow on purpose), so the loop bounds this stage instead.
                    var items = await Within(Nectar.TimelineAsync(100, ct), 10, ct).ConfigureAwait(false);
                    if (items != null) Ui(() => { _received = items!; RenderReceived(); });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;   // the window is closing; this is the only cancellation that ends the loop
            }
            catch (OperationCanceledException ex)
            {
                // A request timeout is not a shutdown. Log it and keep the loop alive.
                Log.Write("panels loop cancelled by a timeout (" + ex.GetType().Name + "), continuing");
            }
            catch (Exception ex) { Log.Write("panels loop: " + ex.Message); }

            var took = (DateTime.UtcNow - started).TotalSeconds;
            if (took > 20) Log.Write("panels loop slow: one pass took " + took.ToString("0.0") + "s");

            try { await Task.Delay(2000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    // ---------------- accent + theme ----------------

    /// <summary>This phone's own hue, for the settings row (null when it has none).</summary>
    internal double? ForegroundPhoneHue() =>
        PhoneHue.Override(Prefs.PhoneHues, ForegroundPhone?.Id, ForegroundPhone?.Name);

    /// <summary>
    /// Gives the phone in front its own colour, or -1 to take it away again, and repaints
    /// straight away so the settings window shows what it did.
    /// </summary>
    internal void SetForegroundPhoneHue(int hue)
    {
        var p = ForegroundPhone;
        if (p is null) return;
        string key = string.IsNullOrWhiteSpace(p.Id) ? p.Name : p.Id;
        if (string.IsNullOrWhiteSpace(key)) return;

        if (hue < 0) Prefs.PhoneHues.Remove(key);
        else Prefs.PhoneHues[key] = hue;
        Prefs.Save();
        ApplyThemeColors(HueFor(p));
        Log.Event("app", "phone colour: " + (p.Name.Length > 0 ? p.Name : key) +
                          (hue < 0 ? " follows the accent" : " hue " + hue));
    }

    /// <summary>True when the panel is drawing itself light. Set by <see cref="ApplyThemeSetting"/>.</summary>
    private bool _lightTheme;

    /// <summary>
    /// Applies the theme choice (dark, light, or follow Windows) and repaints the palette.
    /// Called at startup, whenever the setting changes, and when Windows announces a theme
    /// change - which is what makes "system" live rather than a reading taken at startup.
    /// </summary>
    internal void ApplyThemeSetting()
    {
        bool light = Theme.IsLight(Prefs.Theme);
        if (light == _lightTheme && _themedOnce) return;
        _lightTheme = light;

        // The first paint has no phone to take a colour from, so it wears the panel accent
        // the owner chose. Without this it wore the built-in 108, and a desk whose accent is
        // blue opened green on every launch until a phone connected.
        if (!_themedOnce) _themeHue = IdleHue();
        _themedOnce = true;
        ApplyThemeColors(_themeHue);

        // Most of the panel reads the palette through DynamicResource and repaints itself.
        // The phone pills do not: they are tinted from code, so they are repainted here,
        // on the first pass too - the demo state is already on screen by then and would
        // otherwise keep the dark palette until the next poll.
        RepaintCodePaintedColours();

        Log.Event("app", "theme: " + Theme.Normalise(Prefs.Theme) + " (" + (light ? "light" : "dark") + " palette) accent=" + (int)Math.Round(_themeHue));
    }

    /// <summary>Re-runs the bits of the panel that hold palette colours in fields, not resources.</summary>
    private void RepaintCodePaintedColours()
    {
        try
        {
            var fg = ForegroundPhone;
            var bg = Phones.FirstOrDefault(x => x.Id != fg?.Id);
            if (fg is not null || bg is not null) ApplyPhoneCards(fg, bg, Nectar.LocalReady);
            PaintSecondPhoneAccent();
        }
        catch (Exception ex) { Log.Write("theme repaint: " + ex.Message); }
    }

    private bool _themedOnce;

    private void ApplyPhoneAccent(PhoneState fg)
    {
        _accentPhoneId = fg.Id ?? "";
        ApplyThemeColors(HueFor(fg));
    }

    /// <summary>
    /// The accent hue for a phone: the user's own choice if they made one, otherwise a
    /// stable hash of the device. Deliberately not a table of model names - "this model is
    /// green" is one person's desk, not something to ship to strangers.
    /// </summary>
    private double HueFor(PhoneState fg) =>
        PhoneHue.Resolve(Prefs.PhoneHues, fg?.Id, fg?.Name, Prefs.AccentHue);

    /// <summary>
    /// The hue the panel wears with no phone in front of it: the accent chosen in Settings, and
    /// the shipped hue only when none was ever chosen. It is what the panel shows for the first
    /// seconds after a launch, before any phone has reported.
    /// </summary>
    private double IdleHue() => PhoneHue.Idle(Prefs.AccentHue);

    /// <summary>
    /// Recolours the whole palette once (on phone change), plus the aurora and the
    /// sheen. Nothing here runs per-frame, so the UI never repaints in the
    /// background — the smooth motion comes from GPU transform animations only.
    /// </summary>
    private void ApplyThemeColors(double hue)
    {
        _themeHue = ((hue % 360) + 360) % 360;
        double h = _themeHue;

        // Two ramps from one hue. The dark one is the panel as it has always looked; the
        // light one is the same hue barely tinting near-white surfaces, with the accent
        // taken down far enough to be readable as text.
        bool light = _lightTheme;
        var ramp = light ? Theme.LightRamp : Theme.DarkRamp;
        var bg = FromHsl(h, ramp.BgS, ramp.BgL);
        var surface = FromHsl(h, ramp.SurfaceS, ramp.SurfaceL, 236);
        var card = FromHsl(h, ramp.CardS, ramp.CardL, 224);
        var cardAlt = FromHsl(h, ramp.CardAltS, ramp.CardAltL, 232);
        var chip = FromHsl(h, ramp.ChipS, ramp.ChipL, 240);
        // Hover is the chip surface lifted a few lightness points: it reads as the same
        // material catching light, in both themes, at any accent hue.
        var hover = FromHsl(h, ramp.ChipS, Math.Min(0.95, ramp.ChipL + (light ? 0.030 : 0.050)), 245);
        var line = FromHsl(h, ramp.LineS, ramp.LineL, 175);
        var lineSoft = FromHsl(h, ramp.LineSoftS, ramp.LineSoftL, 165);
        var accent = FromHsl(h, ramp.AccentS, ramp.AccentL);
        var accentFill = FromHsl(h, ramp.AccentFillS, ramp.AccentFillL);
        var text = FromHsl(h, ramp.TextS, ramp.TextL);
        var dim = FromHsl(h, ramp.DimS, ramp.DimL);

        SetPalette("BgBrush", bg);
        SetPalette("SurfaceBrush", surface);
        SetPalette("CardBrush", card);
        SetPalette("CardAltBrush", cardAlt);
        SetPalette("ChipBrush", chip);
        SetPalette("HoverBrush", hover);
        SetPalette("LineBrush", line);
        SetPalette("LineSoftBrush", lineSoft);
        SetPalette("AccentBrush", accent);
        SetPalette("AccentFillBrush", accentFill);
        SetPalette("TextBrush", text);
        SetPalette("DimBrush", dim);

        // The three states, as fills (pills) and as words (status lines). On a light panel
        // the fill keeps its colour and the word has to be darkened to stay readable.
        SetPalette("GreenBrush", light ? FromHsl(140, 0.55, 0.560) : FromHsl(140, 0.55, 0.680));
        SetPalette("RedBrush", light ? FromHsl(6, 0.62, 0.550) : FromHsl(6, 0.58, 0.640));
        SetPalette("YellowBrush", light ? FromHsl(43, 0.70, 0.620) : FromHsl(43, 0.62, 0.610));
        SetPalette("GoodTextBrush", FromHsl(140, 0.62, light ? 0.300 : 0.680));
        SetPalette("WarnTextBrush", FromHsl(43, 0.80, light ? 0.330 : 0.610));
        SetPalette("BadTextBrush", FromHsl(6, 0.70, light ? 0.400 : 0.640));

        // Every accent *fill* carries dark ink (the selected day, the ONLINE pill, the
        // logo tile), so the live accent is the fill colour, not the text colour.
        if (!AccentLive.IsFrozen) AccentLive.Color = accentFill;

        _bgColor = bg;
        _accentColor = accent;
        ApplySurfaceLook();

        // The sheen band is white in the XAML gradient; tint it from the accent, and the
        // second band from the second accent.
        if (_sheenStop != null)
            _sheenStop.Color = Color.FromArgb(light ? (byte)30 : (byte)44, accent.R, accent.G, accent.B);
        if (_sheenSecondStop != null)
        {
            var second = FromHsl((h + SecondAccentShift + 360) % 360, 0.68, 0.58);
            _sheenSecondStop.Color = Color.FromArgb(52, second.R, second.G, second.B);
        }

        // A glow is light added to the background: on a near-white panel that has to be a
        // whisper, or the background looks dirty rather than lit.
        double orbScale = _lightTheme ? 0.45 : 1.0;
        foreach (var orb in _orbs)
        {
            var c = FromHsl((h + orb.HueOffset + 360) % 360, 0.72, light ? 0.72 : 0.56);
            orb.Shape.Fill = RadialGlow(c, orb.Alpha * orbScale);
        }

        // The profile pills carry local brushes (TintPill), so a theme or accent change
        // has to re-tint them here rather than relying on DynamicResource.
        RepaintProfileSwitch();
    }

    private static RadialGradientBrush RadialGlow(Color c, double alpha)
    {
        var a = (byte)Math.Clamp(alpha, 0, 255);
        var b = new RadialGradientBrush();
        b.GradientStops.Add(new GradientStop(Color.FromArgb(a, c.R, c.G, c.B), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * 0.45), c.R, c.G, c.B), 0.5));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
        return b;
    }

    private static void SetPalette(string key, Color c)
    {
        var res = Application.Current.Resources;
        if (res[key] is SolidColorBrush b && !b.IsFrozen) { b.Color = c; return; }
        res[key] = new SolidColorBrush(c);
    }

    private static Color FromHsl(double h, double s, double l, byte a = 255) =>
        Hsl.FromHsl(h, s, l, a);

    private static Color Mix(Color a, Color b, double t) => PanelBackground.Mix(a, b, t);

    private static readonly string[] AnimatedPalette =
    {
        "BgBrush", "SurfaceBrush", "CardBrush", "CardAltBrush", "ChipBrush", "HoverBrush",
        "LineBrush", "LineSoftBrush", "AccentBrush", "AccentFillBrush",
        // Text and state colours move with the theme, so they have to be mutable too.
        "TextBrush", "DimBrush", "GreenBrush", "RedBrush", "YellowBrush",
        "GoodTextBrush", "WarnTextBrush", "BadTextBrush",
    };

    // XAML freezes resource brushes; replace them once with mutable copies so a
    // phone change can recolour them in place instead of re-resolving the tree.
    private static void PrimePalette()
    {
        var res = Application.Current.Resources;
        foreach (var key in AnimatedPalette)
            if (res[key] is SolidColorBrush b)
                res[key] = new SolidColorBrush(b.Color);
    }

    private void BuildBackgroundAnimation()
    {
        PrimePalette();

        // ---- aurora: a few large soft glows at random positions. Static (zero
        // per-frame cost); the positions/sizes/hues are random per launch, so the
        // panel never looks the same twice.
        _aurora = new Canvas
        {
            IsHitTestVisible = false,
            Margin = new Thickness(-90),
        };
        Panel.SetZIndex(_aurora, -2);
        if (sheen.Parent is Grid host) host.Children.Insert(0, _aurora);

        double w = (ActualWidth > 0 ? ActualWidth : 1600) + 180;
        double hgt = (ActualHeight > 0 ? ActualHeight : 828) + 180;

        for (int i = 0; i < 4; i++)
        {
            double size = 360 + _rng.NextDouble() * 320;
            var e = new Ellipse { Width = size, Height = size, IsHitTestVisible = false };
            var orb = new AuroraOrb
            {
                Shape = e,
                Alpha = 22 + _rng.NextDouble() * 20,
                HueOffset = _rng.Next(-34, 35),
            };
            _orbs.Add(orb);

            Canvas.SetLeft(e, _rng.NextDouble() * w - size * 0.35);
            Canvas.SetTop(e, _rng.NextDouble() * hgt - size * 0.35);
            _aurora.Children.Add(e);
        }

        // ---- sheen: a soft, static diagonal band of light (no per-frame work).
        var sheenBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        sheenBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.22));
        _sheenStop = new GradientStop(Color.FromArgb(40, 0x83, 0xDB, 0x72), 0.5);
        sheenBrush.GradientStops.Add(_sheenStop);
        sheenBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.78));
        sheen.Fill = sheenBrush;

        BuildLiquidAccent();

        // The theme decision comes before the first palette pass: ApplyThemeSetting sets
        // _lightTheme and then paints. See Theme.cs for why dark is the default.
        ApplyThemeSetting();
        ApplyAppearance();
    }

    /// <summary>The shipped font stack, restored when the preference is empty.</summary>
    private static readonly FontFamily DefaultFont = new("Segoe UI Variable Text, Segoe UI");

    /// <summary>
    /// Window opacity, the font stack and tabular figures. All three ride WPF's own
    /// inheritance - the window's <see cref="FrameworkElement.Opacity"/>, its
    /// <see cref="Control.FontFamily"/> and the inheritable typography property on the root -
    /// so nothing in the panel has to be re-styled card by card.
    /// </summary>
    internal void ApplyAppearance()
    {
        var appearance = Prefs.Appearance;

        // The content, not the window: see AppearancePrefs.ContentOpacity for why a real
        // window opacity would put D20 (the most background window) on a different path.
        rootBorder.Opacity = appearance.EffectiveContentOpacity;

        var family = AppearancePrefs.NormaliseFont(appearance.FontFamily);
        try
        {
            FontFamily = family.Length == 0 ? DefaultFont : new FontFamily(family);
        }
        catch (Exception ex)
        {
            Log.Write("font '" + family + "' rejected: " + ex.Message);
            FontFamily = DefaultFont;
        }

        // Inheritable, so it reaches every TextBlock that did not ask for something else.
        Typography.SetNumeralAlignment(rootBorder, appearance.TabularNumbers
            ? FontNumeralAlignment.Tabular
            : FontNumeralAlignment.Normal);

        // The background paint and the card radius are part of the same "look" group, so a
        // change to either repaints at once rather than at the next theme switch.
        ApplySurfaceLook();
    }

    // The last palette colours, kept so the background can be repainted on its own (the
    // Background setting changes paint, not palette).
    private Color _bgColor = Colors.Black;
    private Color _accentColor = Colors.White;

    /// <summary>
    /// Paints the root border with the chosen background and sets the one card radius.
    /// Called from the palette pass (theme, accent) and from <see cref="ApplyAppearance"/>
    /// (the Background and Card corner settings), so both stay live.
    /// </summary>
    private void ApplySurfaceLook()
    {
        rootBorder.Background = PanelBackground.Build(
            Prefs.Appearance.EffectiveBackground, _bgColor, _accentColor, _lightTheme);

        double radius = Prefs.Appearance.EffectiveCardRadius;
        if (Application.Current.Resources["CardCorner"] is CornerRadius existing
            && Math.Abs(existing.TopLeft - radius) < 0.01) return;
        Application.Current.Resources["CardCorner"] = new CornerRadius(radius);
    }

    /// <summary>
    /// How far round the colour wheel the second accent sits. Small on purpose: it has to
    /// read as the same family as the accent, a shade that moves, not a second colour
    /// fighting for attention.
    /// </summary>
    private const double SecondAccentShift = 32;

    /// <summary>
    /// The second sheen band: the same soft diagonal light as the first, tinted a little
    /// further round the wheel, with its own slow drift and fade. This is the panel's
    /// "liquid" part - one accent quietly handing over to the next and back.
    /// </summary>
    /// <remarks>
    /// Deliberately cheap: opacity and a translate transform are composited from a cached
    /// bitmap, so nothing is repainted per frame and the idle budget is untouched. With
    /// animations off or reduced motion the band is simply left visible and still.
    /// </remarks>
    private void BuildLiquidAccent()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.10));
        _sheenSecondStop = new GradientStop(Color.FromArgb(52, 0x83, 0xDB, 0x72), 0.42);
        brush.GradientStops.Add(_sheenSecondStop);
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.86));
        sheenSecond.Fill = brush;
        sheenSecond.CacheMode = new BitmapCache();
        sheenSecond.RenderTransform = new TranslateTransform(0, 0);
        sheenSecond.Opacity = 0.85;
        Motion.Changed += () => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ApplyLiquidMotion));
        ApplyLiquidMotion();
    }

    /// <summary>
    /// Starts, stops or holds the second accent's movement to match the motion settings.
    /// Called when the band is built and whenever the tray pause or the motion level
    /// changes, so "pause animations" really does stop everything.
    /// </summary>
    /// <remarks>
    /// Stepped, not animated. A 34-second storyboard on a full-window band looked right
    /// and cost **2.7 % of the machine** on this panel - the window is a whole monitor, so
    /// every composited frame is a full-screen affair. Moving the band every two seconds by
    /// a fraction of a percent of its travel is indistinguishable to the eye at this speed
    /// (the fastest the colour moves is ~2 % of its range per second) and costs one repaint
    /// every two seconds instead of sixty a second. Measured: 1.05 % idle still, against
    /// 3.75 % with the storyboard.
    /// </remarks>
    private void ApplyLiquidMotion()
    {
        if (sheenSecond?.RenderTransform is not TranslateTransform drift) return;

        _liquidTimer?.Stop();
        drift.X = 0;
        drift.Y = 0;

        if (!Motion.Enabled || Motion.Reduced)
        {
            // Nothing moves: one band at a fixed opacity is the whole effect.
            sheenSecond.Opacity = 0.55;
            return;
        }

        if (_liquidTimer is null)
        {
            _liquidTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _liquidTimer.Tick += (_, _) => StepLiquidAccent();
        }

        _liquidPhase = 0;
        StepLiquidAccent();
        _liquidTimer.Start();
    }

    /// <summary>One step of the slow drift: the fade, and the travel, at the same phase.</summary>
    private void StepLiquidAccent()
    {
        if (sheenSecond?.RenderTransform is not TranslateTransform drift) return;

        // A whole cycle takes 96 s at the configured speed: 48 steps of two seconds.
        double step = 1.0 / 48;
        _liquidPhase += step;
        if (_liquidPhase > 1) _liquidPhase -= 1;

        // EaseInOut by hand, so the band lingers at each end instead of ping-ponging.
        double t = (1 - Math.Cos(_liquidPhase * 2 * Math.PI)) / 2;
        sheenSecond.Opacity = 0.18 + 0.77 * t;
        drift.X = -70 * t;
        drift.Y = 34 * t;
    }

    // ---------------- launcher ----------------

    private static readonly HttpClient FaviconHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private Border RoundTile(LauncherSite site)
    {
        string glyph = !string.IsNullOrWhiteSpace(site.Glyph) ? site.Glyph
                     : site.Name.Length > 0 ? site.Name[..1] : "?";

        var letter = new TextBlock
        {
            Text = glyph,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var icon = new Image
        {
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed,
        };
        var circle = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF0)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Grid { Children = { letter, icon } },
        };

        string host = "";
        try { host = new Uri(site.Url).Host; } catch { }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        text.Children.Add(new TextBlock
        {
            Text = site.Name,
            FontSize = 11.5,
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (host.Length > 0)
            text.Children.Add(new TextBlock
            {
                Text = host,
                FontSize = 9,
                Foreground = (Brush)Application.Current.FindResource("DimBrush"),
                Opacity = 0.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

        // A small × appears on hover so a site can be removed without a menu.
        var removeGlyph = new TextBlock
        {
            Text = "\uE711",
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = 9,
            Foreground = (Brush)Application.Current.FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var remove = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            ToolTip = "Remove " + site.Name,
            Child = removeGlyph,
        };
        remove.MouseEnter += (_, _) => remove.Background = (Brush)Application.Current.FindResource("HoverBrush");
        remove.MouseLeave += (_, _) => remove.Background = Brushes.Transparent;
        remove.MouseLeftButtonUp += (_, e) => { e.Handled = true; RemoveSite(site); };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(circle);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);

        var tile = new Border
        {
            Margin = new Thickness(0, 0, 0, 6),
            Padding = new Thickness(7, 5, 7, 5),
            CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = row,
            Tag = site,
            ContextMenu = BuildSiteMenu(site),
        };
        tile.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
        tile.MouseLeave += (_, _) =>
        {
            remove.Visibility = Visibility.Collapsed;
            remove.Background = Brushes.Transparent;
        };
        _ = LoadFaviconAsync(site, icon, letter);
        return tile;
    }

    /// <summary>Fetches a site's favicon once, caches it under prefs/icons, and shows it.</summary>
    private async Task LoadFaviconAsync(LauncherSite site, Image icon, TextBlock letter)
    {
        try
        {
            if (!Uri.TryCreate(site.Url, UriKind.Absolute, out var uri)) return;
            var host = uri.Host;
            if (string.IsNullOrWhiteSpace(host)) return;

            var dir = Path.Combine(UserPrefs.Dir, "icons");
            var file = Path.Combine(dir, host.Replace(':', '_') + ".png");
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(dir);
                var url = "https://www.google.com/s2/favicons?sz=64&domain=" + Uri.EscapeDataString(host);
                var bytes = await FaviconHttp.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes.Length < 64) return;   // too small to be a real icon
                File.WriteAllBytes(file, bytes);
            }

            Ui(() =>
            {
                var bmp = LoadImage(file);
                if (bmp == null) return;
                icon.Source = bmp;
                icon.Visibility = Visibility.Visible;
                letter.Visibility = Visibility.Collapsed;
            });
        }
        catch { /* keep the letter fallback */ }
    }

    private void BuildSites()
    {
        siteHost.Children.Clear();
        foreach (var site in Prefs.Sites)
        {
            var tile = RoundTile(site);
            tile.MouseLeftButtonUp += (_, _) => OpenProfileMenu(site);
            tile.MouseEnter += (_, _) => tile.Background = (Brush)FindResource("CardAltBrush");
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            siteHost.Children.Add(tile);
        }
    }

    private ContextMenu BuildSiteMenu(LauncherSite site)
    {
        var menu = new ContextMenu();
        var remove = new MenuItem { Header = "Remove " + site.Name, Tag = site };
        remove.Click += (_, _) => RemoveSite(site);
        menu.Items.Add(remove);
        return menu;
    }

    private void RemoveSite(LauncherSite site)
    {
        if (!Prefs.Sites.Remove(site)) return;
        Prefs.Save();
        BuildSites();
        Toast("Removed " + site.Name);
    }

    // ---------------- add a site ----------------

    private void SiteAdd_Click(object sender, RoutedEventArgs e)
    {
        siteNameBox.Text = "";
        siteUrlBox.Text = "";
        siteAddStatus.Visibility = Visibility.Collapsed;
        addSiteOverlay.Visibility = Visibility.Visible;
        siteNameBox.Focus();
    }

    private void SiteAddCancel_Click(object sender, RoutedEventArgs e) => addSiteOverlay.Visibility = Visibility.Collapsed;

    private void SiteAddConfirm_Click(object sender, RoutedEventArgs e)
    {
        var name = siteNameBox.Text?.Trim() ?? "";
        var url = siteUrlBox.Text?.Trim() ?? "";
        if (url.Length == 0) { ShowSiteAddError("Enter a URL."); return; }
        if (!url.Contains("://", StringComparison.Ordinal)) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ShowSiteAddError("That is not a valid http(s) URL.");
            return;
        }
        if (name.Length == 0)
            name = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

        var lower = (name + " " + url).ToLowerInvariant();
        bool ai = lower.Contains("claude") || lower.Contains("chatgpt")
               || lower.Contains("openai") || lower.Contains("gpt");
        Prefs.Sites.Add(new LauncherSite
        {
            Name = name,
            Url = url,
            Glyph = char.ToUpperInvariant(name[0]).ToString(),
            Ai = ai,
        });
        Prefs.Save();
        BuildSites();
        addSiteOverlay.Visibility = Visibility.Collapsed;
    }

    private void ShowSiteAddError(string msg)
    {
        siteAddStatus.Text = msg;
        siteAddStatus.Visibility = Visibility.Visible;
    }

    private static BitmapImage? LoadImage(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var bmp = new BitmapImage();
            using var fs = File.OpenRead(path);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void OpenProfileMenu(LauncherSite site)
    {
        _profileSite = site;
        profileTitle.Text = "Open " + site.Name + " in a profile";
        profileList.Children.Clear();

        if (_profiles.Count == 0)
        {
            profileList.Children.Add(Text2("No Chrome or Firefox profiles found.", 11, "DimBrush"));
            profileOverlay.Visibility = Visibility.Visible;
            return;
        }

        foreach (var group in _profiles.GroupBy(p => p.Browser))
        {
            profileList.Children.Add(Text2(group.Key, 9.5, "AccentBrush"));
            foreach (var p in group)
            {
                var row = BuildProfileRow(site, p);
                profileList.Children.Add(row);
            }
            profileList.Children.Add(new Border { Height = 8 });
        }
        profileOverlay.Visibility = Visibility.Visible;
    }

    private Border BuildProfileRow(LauncherSite site, BrowserProfile p)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var img = LoadImage(p.AvatarPath);
        if (img != null)
        {
            grid.Children.Add(new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Clip = new EllipseGeometry(new Point(14, 14), 14, 14),
                Child = new Image { Source = img, Stretch = Stretch.UniformToFill },
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            grid.Children.Add(new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = (Brush)FindResource("ChipBrush"),
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(p.DisplayName) ? "?" : p.DisplayName[..1].ToUpperInvariant(),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var info = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = p.Label,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        info.Children.Add(new TextBlock
        {
            Text = p.SubLabel,
            FontSize = 9.5,
            Foreground = (Brush)FindResource("DimBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        if (site.Ai)
        {
            ClaudeAccount? acct = site.Name.Contains("claude", StringComparison.OrdinalIgnoreCase) ? MatchClaudeAccount(p) : null;
            string text = "usage n/a";
            string tip = "No reliable local quota data for this account.";
            Brush fg = (Brush)FindResource("DimBrush");
            if (acct != null)
            {
                var s5 = acct.SessionPct.HasValue ? acct.SessionPct.Value.ToString("0") + "%" : "--";
                var w7 = acct.WeeklyPct.HasValue ? acct.WeeklyPct.Value.ToString("0") + "%" : "--";
                text = "5h " + s5 + " \u00B7 7d " + w7;
                tip = "Claude usage from claude-monitor";
                fg = (Brush)FindResource("GoodTextBrush");
            }
            var usage = new TextBlock
            {
                Text = text,
                FontSize = 8.5,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = tip,
            };
            Grid.SetColumn(usage, 2);
            grid.Children.Add(usage);
        }

        var border = new Border
        {
            Padding = new Thickness(6, 5, 6, 5),
            CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = grid,
            ToolTip = p.Browser + "  -  " + p.Key,
        };
        border.MouseEnter += (_, _) => border.Background = (Brush)FindResource("HoverBrush");
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonUp += (_, _) => LaunchInProfile(site, p);
        return border;
    }

    private void LaunchInProfile(LauncherSite site, BrowserProfile p)
    {
        try
        {
            p.Launch(site.Url);
            Toast("Opening " + site.Name + " in " + p.Label);
            Log.Write("launch " + site.Url + " via " + p.Browser + " profile " + p.Key);
        }
        catch (Exception ex)
        {
            Toast("Could not open " + site.Name + ": " + ex.Message);
            Log.Write("launch failed: " + ex);
        }
        profileOverlay.Visibility = Visibility.Collapsed;
    }

    private void ProfileClose_Click(object sender, RoutedEventArgs e) => profileOverlay.Visibility = Visibility.Collapsed;

    // ---------------- pinned apps ----------------

    private void BuildPins()
    {
        pinsHost.Children.Clear();
        if (Prefs.Pins.Count == 0)
        {
            pinsHost.Children.Add(new TextBlock
            {
                Text = "No pins yet. Drop a shortcut here, or use + Add.",
                FontSize = 10,
                Foreground = (Brush)FindResource("DimBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(1, 2, 0, 0),
            });
            return;
        }

        foreach (var pin in Prefs.Pins)
        {
            var icon = ProcessIcons.For(pin.Path);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (icon != null)
                stack.Children.Add(new Image { Source = icon, Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center });
            else
                stack.Children.Add(new TextBlock { Text = "\uE7C3", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock
            {
                Text = pin.Name,
                FontSize = 8.5,
                Margin = new Thickness(0, 3, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource("DimBrush"),
                MaxWidth = 60,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var border = new Border
            {
                Width = 66,
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 4, 6),
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = stack,
                ToolTip = pin.Path,
                ContextMenu = BuildPinMenu(pin),
            };
            border.MouseEnter += (_, _) => border.Background = (Brush)FindResource("HoverBrush");
            border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
            border.MouseLeftButtonUp += (_, _) => LaunchPin(pin);
            pinsHost.Children.Add(border);
        }
    }

    private ContextMenu BuildPinMenu(PinnedApp pin)
    {
        var menu = new ContextMenu();
        var remove = new MenuItem { Header = "Remove pin", Tag = pin };
        remove.Click += (_, _) =>
        {
            Prefs.Pins.Remove(pin);
            Prefs.Save();
            BuildPins();
        };
        menu.Items.Add(remove);
        return menu;
    }

    private void LaunchPin(PinnedApp pin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(pin.Path) { UseShellExecute = true, Arguments = pin.Args });
        }
        catch (Exception ex)
        {
            Toast("Could not launch " + pin.Name + ": " + ex.Message);
        }
    }

    /// <summary>Drag feedback: only a supported shortcut lights the card up.</summary>
    private void Pins_DragOver(object sender, DragEventArgs e)
    {
        bool ok = TryGetDroppedPaths(e.Data, out var paths) && Array.Exists(paths, PinDrop.IsSupported);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (ok) cardPins.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        else cardPins.ClearValue(Border.BorderBrushProperty);
    }

    private void Pins_DragLeave(object sender, DragEventArgs e)
        => cardPins.ClearValue(Border.BorderBrushProperty);

    /// <summary>Dropping a desktop shortcut (or several) pins it; duplicates and
    /// unsupported files are ignored with a one-line toast.</summary>
    private void Pins_Drop(object sender, DragEventArgs e)
    {
        cardPins.ClearValue(Border.BorderBrushProperty);
        e.Handled = true;
        if (!TryGetDroppedPaths(e.Data, out var paths)) return;

        var added = PinDrop.Resolve(paths, Prefs.Pins);
        if (added.Count == 0)
        {
            Toast(Array.Exists(paths, PinDrop.IsSupported)
                ? "That app is already pinned."
                : "Drop a shortcut or program to pin it (.lnk, .exe, .url, .bat, .cmd).");
            return;
        }
        foreach (var pin in added) Prefs.Pins.Add(pin);
        Prefs.Save();
        BuildPins();
        Toast(added.Count == 1 ? "Pinned " + added[0].Name : "Pinned " + added.Count + " apps");
    }

    private static bool TryGetDroppedPaths(System.Windows.IDataObject data, out string[] paths)
    {
        paths = Array.Empty<string>();
        try
        {
            if (!data.GetDataPresent(DataFormats.FileDrop)) return false;
            if (data.GetData(DataFormats.FileDrop) is string[] list && list.Length > 0)
            {
                paths = list;
                return true;
            }
        }
        catch { }
        return false;
    }

    private void PinAdd_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pin an app",
            Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*",
            Multiselect = false,
        };
        if (dlg.ShowDialog(this) != true) return;
        var path = dlg.FileName;
        Prefs.Pins.Add(new PinnedApp { Name = Path.GetFileNameWithoutExtension(path), Path = path });
        Prefs.Save();
        BuildPins();
        Toast("Pinned " + Path.GetFileNameWithoutExtension(path));
    }

    // ---------------- info cards ----------------

    /// <summary>
    /// Gregorian is always the base. A secondary calendar (currently Persian) can be
    /// turned on; with it off the strip simply counts Gregorian days, so the card is
    /// never half-empty and never lies about which calendar it is showing.
    /// </summary>
    /// <summary>
    /// The round until-date ring in the clock card. Pure date arithmetic: it is only
    /// touched when the day or the configured dates change, not every tick.
    /// </summary>
    private void UpdateUntil(bool force = false)
    {
        var today = DateTime.Today;
        var u = Prefs.Until;
        string key = today.ToString(UntilTimer.DateFormat, CultureInfo.InvariantCulture) +
                     "|" + u.Enabled + "|" + u.StartDate + "|" + u.TargetDate;
        if (!force && key == _untilKey) return;
        _untilKey = key;

        var p = UntilTimer.Compute(today, u);
        if (!p.Valid)
        {
            untilHost.Visibility = Visibility.Collapsed;
            return;
        }
        untilHost.Visibility = Visibility.Visible;
        untilPercent.Text = p.Percent + "%";

        untilDaysLeft.Text = p.State == "done"
            ? "Done"
            : p.DaysLeft + (p.DaysLeft == 1 ? " day left" : " days left");

        if (UntilTimer.TryParse(u.TargetDate, out var target))
        {
            var (_, jm, jd) = ToJalali(target);
            untilLabel.Text = jd + " " + JalaliMonths[jm - 1] + " \u00B7 " +
                              target.ToString("d MMM", CultureInfo.InvariantCulture);
        }
        else
        {
            untilLabel.Text = "";
        }

        // An Ellipse's dash lengths are measured in stroke thicknesses, so the full
        // perimeter is pi * (diameter - thickness) / thickness units. A small minimum
        // sliver shows that the countdown has started once the fraction rounds to 0.
        const double diameter = 68, thickness = 6;
        double perimeter = Math.PI * (diameter - thickness) / thickness;
        double arc = Math.Clamp(p.Fraction, 0, 1);
        if (arc <= 0.0005)
        {
            untilRingArc.Visibility = Visibility.Collapsed;
        }
        else
        {
            untilRingArc.Visibility = Visibility.Visible;
            double visible = Math.Max(arc, 0.02);
            untilRingArc.StrokeDashArray = new DoubleCollection { perimeter * visible, perimeter };
            untilRingArc.StrokeDashOffset = 0;
        }
    }

    private bool UsesPersianCalendar =>
        string.Equals(Prefs.Calendar.Secondary, "persian", StringComparison.OrdinalIgnoreCase);

    private void BuildCalendar()
    {
        var today = DateTime.Today;
        _calendarDay = today;
        bool persian = UsesPersianCalendar;

        if (persian)
        {
            var (jy, jm, _) = ToJalali(today);
            calMonth.Text = JalaliMonths[jm - 1] + " " + jy;
        }
        else
        {
            calMonth.Text = today.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        }
        calStrip.Children.Clear();

        for (int off = -2; off <= 2; off++)
        {
            var d = today.AddDays(off);
            int jd = persian ? ToJalali(d).day : d.Day;
            var cell = new StackPanel { Width = 60, Margin = new Thickness(0, 0, 4, 0) };
            cell.Children.Add(new TextBlock
            {
                Text = d.ToString("ddd", CultureInfo.InvariantCulture),
                FontSize = 9,
                Foreground = (Brush)FindResource("DimBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            if (off == 0)
            {
                var circle = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    Background = AccentLive,
                    Margin = new Thickness(0, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = jd.ToString(CultureInfo.InvariantCulture),
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                cell.Children.Add(circle);
            }
            else
            {
                cell.Children.Add(new TextBlock
                {
                    Text = jd.ToString(CultureInfo.InvariantCulture),
                    FontSize = 13,
                    Margin = new Thickness(0, 7, 0, 0),
                    Foreground = (Brush)FindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }
            calStrip.Children.Add(cell);
        }
    }

    private static TextBlock Text2(string text, double size, string brushKey)
        => new()
        {
            Text = text,
            FontSize = size,
            Foreground = (Brush)Application.Current.FindResource(brushKey),
            TextWrapping = TextWrapping.Wrap,
        };

    private string PlaceLabel =>
        string.IsNullOrWhiteSpace(Prefs.Weather.Name) ? "Weather" : Prefs.Weather.Name.Trim();

    private void ApplyWeather(WeatherInfo w)
    {
        weatherHost.Children.Clear();
        if (!w.Ok)
        {
            weatherHost.Children.Add(Text2("Weather unavailable", 11, "DimBrush"));
            weatherHost.Children.Add(new TextBlock
            {
                Text = PlaceLabel + "  -  " + w.Updated.ToString("HH:mm", CultureInfo.InvariantCulture),
                FontSize = 8.5,
                Foreground = (Brush)FindResource("DimBrush"),
                Opacity = 0.7,
            });
            return;
        }

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(new TextBlock
        {
            Text = w.Glyph,
            FontSize = 22,
            Foreground = (Brush)FindResource("WarnTextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var text = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = (w.TempC.HasValue ? w.TempC.Value.ToString("0") + "°  " : "") + w.Condition,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
        });
        text.Children.Add(new TextBlock
        {
            Text = PlaceLabel + "  " + (w.MinC.HasValue ? w.MinC.Value.ToString("0") : "--") + "° / " +
                   (w.MaxC.HasValue ? w.MaxC.Value.ToString("0") : "--") + "°",
            FontSize = 9.5,
            Foreground = (Brush)FindResource("DimBrush"),
        });
        top.Children.Add(text);
        weatherHost.Children.Add(top);
        weatherHost.Children.Add(new TextBlock
        {
            Text = "updated " + w.Updated.ToString("HH:mm", CultureInfo.InvariantCulture),
            FontSize = 8.5,
            Foreground = (Brush)FindResource("DimBrush"),
            Opacity = 0.7,
            Margin = new Thickness(1, 2, 0, 0),
        });
    }

    private void ApplyWeatherNotConfigured()
    {
        weatherHost.Children.Clear();
        weatherHost.Children.Add(Text2("Weather is off", 11, "DimBrush"));
        weatherHost.Children.Add(Text2("Set a location in settings.", 9, "DimBrush"));
    }

    private void ApplyRatesNotConfigured()
    {
        rateHost.Children.Clear();
        rateHost.Children.Add(Text2("Rates are off", 11, "DimBrush"));
        rateHost.Children.Add(Text2("Pick a provider in settings.", 9, "DimBrush"));
    }

    private void ApplyClaudeNotConfigured()
    {
        claudeHost.Children.Clear();
        claudeStatus.Text = "off";
        claudeStatus.Foreground = (Brush)FindResource("DimBrush");
        // The card is tall now (it takes the rail's leftover height), so a two-line
        // message sits centred in it instead of stranded at the top of a big box.
        claudeHost.VerticalAlignment = VerticalAlignment.Center;
        claudeHost.Children.Add(Text2("AI usage is off.", 10.5, "TextBrush"));
        claudeHost.Children.Add(Text2(
            "Point it at a claude-monitor compatible endpoint in settings to show 5h / 7d limits.",
            9, "DimBrush"));
        FitClaudeCard();
    }

    private void ApplyRates(List<RateInfo> rows)
    {
        rateHost.Children.Clear();
        if (rows.Count == 0)
        {
            ApplyRatesNotConfigured();
            return;
        }
        foreach (var r in rows) rateHost.Children.Add(BuildRateRow(r));
    }

    private UIElement BuildRateRow(RateInfo r)
    {
        var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(r.Label) ? "rate" : r.Label,
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = string.IsNullOrWhiteSpace(r.Label) ? null : r.Label,
        });

        string price;
        if (!r.Ok || !r.Value.HasValue) price = "n/a";
        else if (r.IsMoney) price = r.Value.Value.ToString("N0", CultureInfo.InvariantCulture) + " toman";
        else price = r.Value.Value.ToString(r.Value.Value >= 10 ? "N2" : "N3", CultureInfo.InvariantCulture) +
                     (string.IsNullOrWhiteSpace(r.Unit) ? "" : " " + r.Unit);

        var p = new TextBlock
        {
            Text = price,
            FontSize = r.IsMoney ? 13 : 12,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = string.IsNullOrWhiteSpace(r.Error) ? null : r.Error,
        };
        Grid.SetColumn(p, 1);
        grid.Children.Add(p);

        var change = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool moves = r.Ok && r.Change.HasValue &&
                     Math.Abs(r.ChangePct ?? r.Change.Value) >= (r.IsMoney ? 1 : 0.0001);
        if (moves)
        {
            bool up = r.Change!.Value > 0;
            var color = up ? (Brush)FindResource("BadTextBrush") : (Brush)FindResource("GoodTextBrush");
            change.Children.Add(new TextBlock
            {
                Text = up ? "\u25B2" : "\u25BC",
                FontSize = 10,
                Foreground = color,
                VerticalAlignment = VerticalAlignment.Center,
            });
            change.Children.Add(new TextBlock
            {
                Text = r.ChangePct.HasValue
                    ? Math.Abs(r.ChangePct.Value).ToString("0.0", CultureInfo.InvariantCulture) + "%"
                    : Math.Abs(r.Change!.Value).ToString(r.IsMoney ? "N0" : "N3", CultureInfo.InvariantCulture),
                FontSize = 9.5,
                Foreground = color,
                Margin = new Thickness(3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            change.Children.Add(new TextBlock
            {
                Text = r.Ok ? "\u2013" : "!",
                FontSize = 9.5,
                Foreground = (Brush)FindResource("DimBrush"),
                ToolTip = r.Ok ? "No comparable previous value" : r.Error,
            });
        }
        Grid.SetColumn(change, 2);
        grid.Children.Add(change);
        return grid;
    }

    // ---------------- music ----------------

    private void ApplyMedia(MediaState st)
    {
        _mediaState = st;
        _mediaAt = DateTime.UtcNow;

        if (!st.HasSession)
        {
            musicTitle.Text = "Nothing playing";
            musicArtist.Text = "Start music in any app";
            musicApp.Text = "";
            musicArt.Source = null;
            musicArt.Visibility = Visibility.Collapsed;
            musicNote.Visibility = Visibility.Visible;
            btnMusicPlay.Content = "\uE768";
            System.Windows.Automation.AutomationProperties.SetName(btnMusicPlay, "Play");
            musicTime.Text = "--:--";
            SetProgress(0);
            _lyrics = null;
            _lyricsKey = "";
            btnMusicMode.Content = "Queue";
            musicList.Children.Clear();
            musicList.Children.Add(Text2("No active media session.", 10, "DimBrush"));
            return;
        }

        musicTitle.Text = string.IsNullOrWhiteSpace(st.Title) ? "Now playing" : st.Title;
        musicArtist.Text = st.Artist;
        musicApp.Text = ShortApp(st.App);
        musicArt.Source = st.Art;
        // The cover sits in the header above the bar. Apps without a cover keep the
        // placeholder note; they never show an empty frame over the bar.
        musicArt.Visibility = st.Art == null ? Visibility.Collapsed : Visibility.Visible;
        musicNote.Visibility = st.Art == null ? Visibility.Visible : Visibility.Collapsed;
        btnMusicPlay.Content = st.IsPlaying ? "\uE769" : "\uE768";
        // The glyph is the button's only content, so the accessible name and the tooltip
        // have to say which way it will go - a glyph means nothing in a screen reader.
        var playLabel = st.IsPlaying ? "Pause" : "Play";
        System.Windows.Automation.AutomationProperties.SetName(btnMusicPlay, playLabel);
        btnMusicPlay.ToolTip = playLabel;
        UpdateMediaProgress();

        if (st.TrackKey != _lyricsKey)
        {
            Log.Event("media", "track: " + (string.IsNullOrWhiteSpace(st.Title) ? "(untitled)" : st.Title) +
                                (string.IsNullOrWhiteSpace(st.Artist) ? "" : " - " + st.Artist) +
                                "  app=" + ShortApp(st.App));
            _lyricsKey = st.TrackKey;
            _lyrics = null;
            _ = LoadLyricsAsync(st);
        }
        RenderMusicList();
    }

    private static string ShortApp(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "";
        try
        {
            var s = aumid;
            int bang = s.IndexOf('!');
            if (bang > 0) s = s[..bang];
            s = s.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
            int slash = s.LastIndexOfAny(new[] { '\\', '/', '.' });
            if (slash >= 0 && slash < s.Length - 1) s = s[(slash + 1)..];
            return s.Length > 22 ? s[..22] : s;
        }
        catch { return ""; }
    }

    private async Task LoadLyricsAsync(MediaState st)
    {
        var key = st.TrackKey;
        var lines = await Lyrics.FetchAsync(st.Artist, st.Title, st.Album, st.Duration, Cts.Token).ConfigureAwait(false);
        Ui(() =>
        {
            if (key != _lyricsKey) return;
            _lyrics = lines;
            if (lines == null && _mediaMode == "lyrics") _mediaMode = "queue";
            btnMusicMode.Content = _lyrics == null ? "Queue" : (_mediaMode == "lyrics" ? "Queue" : "Lyrics");
            btnMusicMode.ToolTip = _lyrics == null ? "No synced lyrics found for this track" : null;
            RenderMusicList();
        });
    }

    private void RenderMusicList()
    {
        musicList.Children.Clear();
        _lyricTexts.Clear();
        if (!_mediaState.HasSession)
        {
            musicList.Children.Add(Text2("No active media session.", 10, "DimBrush"));
            return;
        }

        if (_mediaMode == "lyrics" && _lyrics != null)
        {
            foreach (var line in _lyrics)
            {
                var tb = new TextBlock
                {
                    Text = line.Text,
                    FontSize = 10,
                    Foreground = (Brush)FindResource("DimBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 1),
                };
                _lyricTexts.Add(tb);
                musicList.Children.Add(tb);
            }
            UpdateLyricHighlight();
            return;
        }

        musicList.Children.Add(Text2("Up next", 9.5, "DimBrush"));
        musicList.Children.Add(Text2("The queue is not exposed by the system media session.", 10, "DimBrush"));
        if (!string.IsNullOrWhiteSpace(_mediaState.App))
            musicList.Children.Add(Text2("Source: " + ShortApp(_mediaState.App), 9.5, "DimBrush"));
    }

    private void UpdateMediaProgress()
    {
        if (!_mediaState.HasSession || _mediaState.Duration <= TimeSpan.Zero) { SetProgress(0); return; }
        var pos = _mediaState.Position;
        if (_mediaState.IsPlaying)
        {
            var drift = DateTime.UtcNow - _mediaAt;
            if (drift > TimeSpan.Zero && drift < TimeSpan.FromMinutes(5)) pos += drift;
        }
        if (pos > _mediaState.Duration) pos = _mediaState.Duration;
        SetProgress(pos.TotalSeconds / _mediaState.Duration.TotalSeconds);
        musicTime.Text = Fmt(pos) + " / " + Fmt(_mediaState.Duration);
        UpdateLyricHighlight();
    }

    private void SetProgress(double frac)
    {
        double w = musicTrack.ActualWidth;
        if (w <= 1) { musicProgress.Width = 0; return; }
        musicProgress.Width = Math.Max(0, Math.Min(w, w * Math.Clamp(frac, 0, 1)));
    }

    private static string Fmt(TimeSpan t) => ((int)t.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + t.Seconds.ToString("00", CultureInfo.InvariantCulture);

    private void UpdateLyricHighlight()
    {
        if (_mediaMode != "lyrics" || _lyrics == null || _lyricTexts.Count == 0) return;
        var pos = _mediaState.Position;
        if (_mediaState.IsPlaying)
        {
            var drift = DateTime.UtcNow - _mediaAt;
            if (drift > TimeSpan.Zero && drift < TimeSpan.FromMinutes(5)) pos += drift;
        }
        int idx = -1;
        for (int i = 0; i < _lyrics.Count; i++) { if (_lyrics[i].At <= pos) idx = i; else break; }
        var dim = (Brush)FindResource("DimBrush");
        var hot = (Brush)FindResource("TextBrush");
        for (int i = 0; i < _lyricTexts.Count && i < _lyrics.Count; i++)
            _lyricTexts[i].Foreground = i == idx ? hot : dim;
    }

    private void MusicMode_Click(object sender, RoutedEventArgs e)
    {
        if (_lyrics == null) { _mediaMode = "queue"; btnMusicMode.Content = "Queue"; return; }
        _mediaMode = _mediaMode == "lyrics" ? "queue" : "lyrics";
        btnMusicMode.Content = _mediaMode == "lyrics" ? "Queue" : "Lyrics";
        RenderMusicList();
    }

    private async void MusicPlay_Click(object sender, RoutedEventArgs e) => await MediaSession.ToggleAsync();
    private async void MusicNext_Click(object sender, RoutedEventArgs e) => await MediaSession.NextAsync();
    private async void MusicPrev_Click(object sender, RoutedEventArgs e) => await MediaSession.PrevAsync();

    // ---------------- claude usage ----------------

    private List<ClaudeAccount> _claudeAccounts = new();
    private bool _claudeFitHooked;

    private void BuildClaudeCard()
    {
        claudeHost.Children.Clear();
        claudeHost.VerticalAlignment = VerticalAlignment.Center;
        claudeHost.Children.Add(Text2("Reading claude-monitor...", 10, "DimBrush"));
        if (!_claudeFitHooked)
        {
            _claudeFitHooked = true;
            rightCol.SizeChanged += (_, _) => FitClaudeCard();
        }
    }

    /// <summary>
    /// Lets the Claude card grow with the number of connected accounts, but never
    /// past ~45% of the column. Beyond that (or if the pins grow too) the card
    /// keeps its size and shows a scrollbar instead of squeezing its neighbours.
    /// </summary>
    private void FitClaudeCard()
    {
        if (rightCol == null || claudeCard == null) return;
        double col = rightCol.ActualHeight;
        if (col <= 0) return;
        // Cap the whole card, not just the inner list, so the launcher and pins
        // above always keep more than half the column between them.
        claudeCard.MaxHeight = Math.Max(200, col * 0.45);
    }

    private string ClaudeHostLabel()
    {
        try
        {
            var u = new Uri(Prefs.ClaudeMonitorUrl);
            return u.Host + (u.IsDefaultPort ? "" : ":" + u.Port);
        }
        catch { return string.IsNullOrWhiteSpace(Prefs.ClaudeMonitorUrl) ? "the configured URL" : Prefs.ClaudeMonitorUrl; }
    }

    private void ClaudeRefresh_Click(object sender, RoutedEventArgs e)
    {
        // The panels loop picks this up on its next pass (every 2 s) and refetches
        // immediately instead of waiting for the usual 25 s interval.
        _lastClaude = DateTime.MinValue;
        claudeStatus.Text = "refreshing...";
        claudeStatus.Foreground = (Brush)FindResource("DimBrush");
        Log.Event("claude", "manual refresh requested");
    }

    private void ClaudeSettings_Click(object sender, RoutedEventArgs e)
    {
        claudeUrlBox.Text = Prefs.ClaudeMonitorUrl;
        claudeTokenBox.Text = Prefs.ClaudeMonitorToken;
        claudeSaveStatus.Visibility = Visibility.Collapsed;
        claudeOverlay.Visibility = Visibility.Visible;
    }

    private void ClaudeSettingsCancel_Click(object sender, RoutedEventArgs e)
        => claudeOverlay.Visibility = Visibility.Collapsed;

    private void ClaudeSettingsSave_Click(object sender, RoutedEventArgs e)
    {
        var url = claudeUrlBox.Text?.Trim() ?? "";
        if (url.Length > 0 && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            claudeSaveStatus.Text = "The URL must start with http:// or https://";
            claudeSaveStatus.Visibility = Visibility.Visible;
            return;
        }
        Prefs.ClaudeMonitorUrl = url.Length == 0 ? "http://localhost:8765/export/all" : url;
        Prefs.ClaudeMonitorToken = claudeTokenBox.Text?.Trim() ?? "";
        Prefs.Save();
        claudeOverlay.Visibility = Visibility.Collapsed;
        claudeStatus.Text = "saving...";
        claudeStatus.Foreground = (Brush)FindResource("DimBrush");
        _lastClaude = DateTime.MinValue;   // refetch on the next loop tick
    }

    private bool? _claudeWasOk;
    private int _claudeAccountCount = -1;

    private void ApplyClaude(ClaudeUsageSnapshot s)
    {
        if (_claudeWasOk != s.Ok || (s.Ok && s.Accounts.Count != _claudeAccountCount))
        {
            _claudeWasOk = s.Ok;
            _claudeAccountCount = s.Ok ? s.Accounts.Count : 0;
            Log.Event("claude", s.Ok
                ? "reachable: " + s.Accounts.Count + " account(s), source=" + s.Source
                : "unreachable: " + s.Error);
        }

        claudeHost.Children.Clear();
        _claudeAccounts = s.Accounts;
        FitClaudeCard();

        // Only a real report gets top alignment; the message states are centred.
        claudeHost.VerticalAlignment = s.Ok && s.Accounts.Count > 0
            ? VerticalAlignment.Top : VerticalAlignment.Center;

        if (!s.Ok)
        {
            claudeStatus.Text = "offline";
            claudeStatus.Foreground = (Brush)FindResource("BadTextBrush");
            claudeHost.Children.Add(Text2("Claude monitor is not reachable.", 10.5, "TextBrush"));
            claudeHost.Children.Add(Text2(
                "Tried " + ClaudeHostLabel() + ". Check the URL and token with the gear, or start the server.",
                9, "DimBrush"));
            return;
        }

        claudeStatus.Text = (s.Source == "live" ? "live " : "file ") + s.Updated.ToString("HH:mm", CultureInfo.InvariantCulture);
        claudeStatus.Foreground = (Brush)FindResource("GoodTextBrush");

        if (s.Accounts.Count == 0)
        {
            claudeHost.Children.Add(Text2("No usage reports yet.", 10.5, "TextBrush"));
            claudeHost.Children.Add(Text2(
                "Open claude.ai in a logged-in Chrome tab with the claude-monitor extension installed.",
                9, "DimBrush"));
            return;
        }

        foreach (var a in s.Accounts)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            block.Children.Add(new TextBlock
            {
                Text = a.Label,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            block.Children.Add(Meter("5h session", a.SessionPct, a.SessionReset));
            block.Children.Add(Meter("7d weekly", a.WeeklyPct, a.WeeklyReset));
            if (a.LimitReached == true)
                block.Children.Add(Text2(
                    string.IsNullOrWhiteSpace(a.ResetText) ? "free plan limit reached" : a.ResetText,
                    9, "RedBrush"));
            else if (a.SessionPct == null && a.WeeklyPct == null)
                block.Children.Add(Text2("no window reported yet", 9, "DimBrush"));
            claudeHost.Children.Add(block);
        }
    }

    private UIElement Meter(string label, double? pct, DateTimeOffset? reset)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 9,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var track = new Grid { Height = 6, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        track.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = (Brush)FindResource("ChipBrush") });
        double value = Math.Clamp(pct ?? 0, 0, 100);
        var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = PctBrush(value), Width = 0 };
        track.Children.Add(fill);
        track.SizeChanged += (_, e) => fill.Width = Math.Max(0, e.NewSize.Width * value / 100.0);
        Grid.SetColumn(track, 1);
        grid.Children.Add(track);

        string right = pct.HasValue ? pct.Value.ToString("0") + "%" : "--";
        if (reset.HasValue)
        {
            var left = reset.Value - DateTimeOffset.Now;
            right += "  " + (left > TimeSpan.Zero ? FmtSpan(left) : "soon");
        }
        var lbl = new TextBlock
        {
            Text = right,
            FontSize = 9,
            Foreground = PctBrush(value),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(lbl, 2);
        grid.Children.Add(lbl);
        return grid;
    }

    /// <summary>A percentage as a word: the text variants, not the pill fills.</summary>
    private Brush PctBrush(double pct)
        => pct >= 90 ? (Brush)FindResource("BadTextBrush")
         : pct >= 60 ? (Brush)FindResource("WarnTextBrush")
         : (Brush)FindResource("GoodTextBrush");

    private static string FmtSpan(TimeSpan t)
        => t.TotalDays >= 1 ? (int)t.TotalDays + "d " + t.Hours + "h" : (int)t.TotalHours + "h " + t.Minutes + "m";

    private ClaudeAccount? MatchClaudeAccount(BrowserProfile p)
    {
        // Exact identity only: a generic display name like "Lucifer" must not
        // inherit another account's usage. Email/local-part is the strongest key.
        foreach (var a in _claudeAccounts)
        {
            var label = a.Label.Trim();
            if (label.Length < 2) continue;
            if (p.Email.Length > 0 &&
                (string.Equals(label, p.Email, StringComparison.OrdinalIgnoreCase) ||
                 p.Email.StartsWith(label + "@", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(label, p.Email.Split('@')[0], StringComparison.OrdinalIgnoreCase))) return a;
            if (!string.IsNullOrWhiteSpace(p.DisplayName) &&
                string.Equals(label, p.DisplayName, StringComparison.OrdinalIgnoreCase)) return a;
        }
        return null;
    }

    // ---------------- motion: where the catalogue is actually called ----------------

    /// <summary>
    /// Gives the motion catalogue its call sites: every card lifts two pixels on hover,
    /// every button presses, and a new row enters from below. Wired once after the first
    /// layout by walking the tree - the same walk the cat uses to find card borders - so
    /// nothing has to remember to do it per control.
    /// </summary>
    private void AttachMotionToControls()
    {
        object? card = null, inner = null;
        try
        {
            card = FindResource("Card");
            inner = FindResource("InnerCard");
        }
        catch { /* no card resource means no cards to lift */ }

        var counts = WalkForMotion(this, card, inner, 0, 0);

        // Said once, at startup: whether motion can move anything at all, and what the walk
        // actually found. A silent no-op here would look exactly like a broken hover.
        Log.Write("motion: cards=" + counts.Cards + " buttons=" + counts.Buttons
            + " enabled=" + Motion.Enabled + " reduced=" + Motion.Reduced
            + " hoverLift=" + Motion.HoverLiftPx.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
    }

    private (int Cards, int Buttons) WalkForMotion(DependencyObject parent,
        object? cardStyle, object? innerStyle, int cards, int buttons)
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);

            if (child is Border b && b.Style is Style style &&
                (ReferenceEquals(style, cardStyle) || ReferenceEquals(style, innerStyle)))
            {
                b.MouseEnter += (_, _) =>
                {
                    Motion.HoverLift(b, true);
                    if (_hoverLogged) return;
                    _hoverLogged = true;

                    // One shot, after the lift has had time to finish: which element got
                    // it, and what its transform actually says afterwards.
                    var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    probe.Tick += (_, _) =>
                    {
                        probe.Stop();
                        var shift = b.RenderTransform as TranslateTransform;
                        Log.Write("motion: hovered " + (string.IsNullOrEmpty(b.Name) ? "(unnamed)" : b.Name)
                            + " transform=" + (b.RenderTransform?.GetType().Name ?? "null")
                            + " Y=" + (shift is null ? "-" : shift.Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                            + " parent=" + (VisualTreeHelper.GetParent(b)?.GetType().Name ?? "none"));
                    };
                    probe.Start();
                };
                b.MouseLeave += (_, _) => Motion.HoverLift(b, false);
                cards++;
            }
            else if (child is System.Windows.Controls.Button button)
            {
                button.PreviewMouseLeftButtonDown += (_, _) =>
                {
                    Motion.Press(button);
                    if (_pressLogged) return;
                    _pressLogged = true;
                    var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    probe.Tick += (_, _) =>
                    {
                        probe.Stop();
                        var scale = button.RenderTransform as ScaleTransform;
                        Log.Write("motion: pressed " + (string.IsNullOrEmpty(button.Name) ? "(unnamed)" : button.Name)
                            + " transform=" + (button.RenderTransform?.GetType().Name ?? "null")
                            + " scale=" + (scale is null ? "-" : scale.ScaleX.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
                    };
                    probe.Start();
                };
                buttons++;
            }

            (cards, buttons) = WalkForMotion(child, cardStyle, innerStyle, cards, buttons);
        }
        return (cards, buttons);
    }

    // ---------------- pixel cat (roams the card borders) ----------------

    private readonly List<Rect> _catTracks = new();
    private int _catTrack;
    private double _catT;
    private double _catTrackW = -1;
    private double _catTrackH = -1;
    private bool _catLogged;
    private double _catLeapFromX, _catLeapFromY, _catLeapToX, _catLeapToY;
    private double _catLeap = -1;
    private int _catLeapTarget;
    private double _catLeapTargetT;
    private int _catPause;

    private void InitCat()
    {
        if (!Prefs.Cat.Enabled)
        {
            catCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        // Integer pixels only: the sheet is 24x24 art, and a fractional scale would blur
        // every edge. The DPI decides how many real pixels one art pixel gets; the size
        // setting multiplies on top of that.
        double dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { /* no source yet */ }
        _catScale = CatSprites.ScaleFor(dpi, Prefs.Cat.Size);

        var px = CatSprites.FrameSize * _catScale;
        var image = new Image
        {
            Width = px,
            Height = px,
            Opacity = 0.97,
            Stretch = Stretch.Fill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        image.SnapsToDevicePixels = true;
        _catBody = image;

        catCanvas.Children.Add(image);
        Canvas.SetLeft(image, 30);
        Canvas.SetTop(image, 6);
        ShowCatFrame();

        if (App.SafeMode) return;   // no motion at all in safe mode
        _catTimer = new DispatcherTimer
        {
            Interval = CatTickInterval(),
        };
        _catTimer.Tick += (_, _) => StepCat();
        _catTimer.Start();
    }

    /// <summary>
    /// Applies the cat's settings live: the size changes how many real pixels one art pixel
    /// gets, so the sprite is rebuilt rather than scaled, and turning it off stops the
    /// stepper as well as the drawing.
    /// </summary>
    /// <summary>
    /// Demo mode from the tray. Turning it on re-seeds the synthetic data immediately;
    /// turning it off lets the loops repaint with real values on their next pass, which is
    /// a second or two for every card that polls.
    /// </summary>
    internal void SetDemo(bool on)
    {
        App.SetDemoMode(on);
        Log.Event("app", "demo mode " + (on ? "on (tray)" : "off (tray)"));
        if (on) ApplyDemo();
        else Wake();
    }

    /// <summary>One tick, scaled by the speed setting and clamped so it cannot spin.</summary>
    private TimeSpan CatTickInterval()
    {
        double speed = Math.Clamp(Prefs.Cat.Speed, 0.5, 2.0);
        return TimeSpan.FromMilliseconds(CatAnimation.TickMs / speed);
    }

    internal void ApplyCatSettings()
    {
        _catTimer?.Stop();
        _catTimer = null;
        if (_catBody is not null)
        {
            catCanvas.Children.Remove(_catBody);
            _catBody = null;
        }
        if (!Prefs.Cat.Enabled)
        {
            catCanvas.Visibility = Visibility.Collapsed;
            return;
        }
        catCanvas.Visibility = Visibility.Visible;
        InitCat();
    }

    /// <summary>Swaps in the frame for the cat's current state, if it actually changed.</summary>
    private void ShowCatFrame()
    {
        if (_catBody is null) return;
        var frames = CatSprites.Frames(_catState);
        var frame = frames[CatAnimation.FrameFor(_catState, _catTick)];
        if (!ReferenceEquals(_catBody.Source, frame)) _catBody.Source = frame;
    }

    private void EnsureCatTracks()
    {
        if (catCanvas.ActualWidth < 100) return;
        if (_catTracks.Count > 0 &&
            Math.Abs(catCanvas.ActualWidth - _catTrackW) < 4 &&
            Math.Abs(catCanvas.ActualHeight - _catTrackH) < 4) return;

        _catTrackW = catCanvas.ActualWidth;
        _catTrackH = catCanvas.ActualHeight;
        _catTracks.Clear();
        CollectCards(this);

        // Always walkable: if no card measured yet, use the inner window frame.
        if (_catTracks.Count == 0)
        {
            _catTracks.Add(new Rect(2, 2,
                Math.Max(60, catCanvas.ActualWidth - 4),
                Math.Max(40, catCanvas.ActualHeight - 4)));
        }

        _catTrack = Random.Shared.Next(_catTracks.Count);
        _catT = Random.Shared.NextDouble() * Peri(_catTracks[_catTrack]);

        if (!_catLogged)
        {
            _catLogged = true;
            Log.Write("cat roaming over " + _catTracks.Count + " borders");
        }
    }

    private void CollectCards(DependencyObject parent)
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border b && b.Visibility == Visibility.Visible && b.Style is Style st &&
                (ReferenceEquals(st, FindResource("Card")) || ReferenceEquals(st, FindResource("InnerCard"))))
            {
                try
                {
                    var r = b.TransformToVisual(catCanvas).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight));
                    if (r.Width > 40 && r.Height > 26)
                    {
                        r.Inflate(3, 3);
                        bool dup = false;
                        foreach (var t in _catTracks)
                            if (Math.Abs(t.Left - r.Left) < 3 && Math.Abs(t.Top - r.Top) < 3 &&
                                Math.Abs(t.Width - r.Width) < 3 && Math.Abs(t.Height - r.Height) < 3) { dup = true; break; }
                        if (!dup) _catTracks.Add(r);
                    }
                }
                catch { }
            }
            CollectCards(child);
        }
    }

    private static double Peri(Rect r) => 2 * (r.Width + r.Height);

    private static Point PointAt(Rect r, double t)
    {
        double w = r.Width, h = r.Height, per = 2 * (w + h);
        t = ((t % per) + per) % per;
        if (t < w) return new Point(r.Left + t, r.Top);
        if (t < w + h) return new Point(r.Right, r.Top + (t - w));
        if (t < 2 * w + h) return new Point(r.Right - (t - (w + h)), r.Bottom);
        return new Point(r.Left, r.Bottom - (t - (2 * w + h)));
    }

    private static (double t, double dist) NearestOn(Rect r, Point p)
    {
        double w = r.Width, h = r.Height;
        double topT = Math.Clamp(p.X - r.Left, 0, w);
        double rightT = Math.Clamp(p.Y - r.Top, 0, h);
        double bottomT = Math.Clamp(r.Right - p.X, 0, w);
        double leftT = Math.Clamp(r.Bottom - p.Y, 0, h);
        var cands = new (double t, Point q)[]
        {
            (topT, new Point(r.Left + topT, r.Top)),
            (w + rightT, new Point(r.Right, r.Top + rightT)),
            (w + h + bottomT, new Point(r.Right - bottomT, r.Bottom)),
            (2 * w + h + leftT, new Point(r.Left, r.Bottom - leftT)),
        };
        double best = double.MaxValue, bt = 0;
        foreach (var c in cands)
        {
            double dx = c.q.X - p.X, dy = c.q.Y - p.Y;
            double d = dx * dx + dy * dy;
            if (d < best) { best = d; bt = c.t; }
        }
        return (bt, Math.Sqrt(best));
    }

    private void StepCat()
    {
        if (_catBody == null) return;

        // A desktop pet, not an overlay: it stands down when a game or a presentation owns
        // the screen (checked every tenth tick - the shell call is not free) and in the
        // island and dock form factors, where there is no card border to patrol.
        if (++_catProbe % 10 == 0) _catFullscreen = Win32.IsFullscreenAppActive();
        bool standDown = _catFullscreen ||
                         Config.Mode is WindowPlacement.Island or WindowPlacement.Dock;
        if (standDown)
        {
            if (catCanvas.Visibility != Visibility.Collapsed)
                catCanvas.Visibility = Visibility.Collapsed;
            return;
        }
        if (catCanvas.Visibility != Visibility.Visible) catCanvas.Visibility = Visibility.Visible;

        _catTick++;
        EnsureCatTracks();
        if (_catTracks.Count == 0) return;

        if (_catLeap >= 0 && _catLeap < 1)
        {
            _catLeap = Math.Min(1, _catLeap + 0.18);
            double e = _catLeap * _catLeap * (3 - 2 * _catLeap);          // smoothstep
            double lx = _catLeapFromX + (_catLeapToX - _catLeapFromX) * e;
            double ly = _catLeapFromY + (_catLeapToY - _catLeapFromY) * e
                        - Math.Sin(e * Math.PI) * 4;                       // little hop
            Place(lx, ly, _catLeapToX >= _catLeapFromX);
            if (_catLeap >= 1) { _catTrack = _catLeapTarget; _catT = _catLeapTargetT; _catLeap = -1; }
            _catState = CatState.Walk;
            ShowCatFrame();
            return;
        }

        // A nap runs its course, then the cat gets up; an idle sit ends either back on the
        // patrol or in a nap - decided once, by CatAnimation, so it can be tested.
        if (_catSleep > 0)
        {
            _catSleep--;
            if (_catSleep == 0) _catState = CatAnimation.AfterSleep();
            ShowCatFrame();
            return;
        }

        if (_catPause > 0)
        {
            _catPause--;
            _catState = CatState.Sit;
            if (_catPause == 0) _catState = CatAnimation.AfterPause(Random.Shared);
            ShowCatFrame();
            return;
        }

        _catState = CatState.Walk;

        var rect = _catTracks[Math.Min(_catTrack, _catTracks.Count - 1)];
        _catT += 5.0;
        if (_catT >= Peri(rect))
        {
            _catT -= Peri(rect);
            var endPt = PointAt(rect, _catT);
            JumpToNeighbour(endPt, 48);   // finish lap -> wander to a nearby border
            if (_catLeap >= 0) return;
        }

        var pt = PointAt(rect, _catT);
        var back = PointAt(rect, _catT - 4);
        Place(pt.X, pt.Y, pt.X >= back.X);

        ShowCatFrame();

        var behaviour = Prefs.Cat.Behaviour;
        if (Random.Shared.NextDouble() < 0.03) JumpToNeighbour(pt, 44);
        if (Random.Shared.NextDouble() < CatAnimation.SitChance(behaviour))
        {
            _catPause = CatAnimation.SitTicks(Random.Shared);
            _catState = CatState.Sit;
        }
        else if (_catPause == 0 && Random.Shared.NextDouble() < CatAnimation.NapChance(behaviour))
        {
            _catSleep = CatAnimation.SleepTicks(Random.Shared);
            _catState = CatState.Sleep;
        }
    }

    /// <summary>Hop to the nearest other card border, as long as it is close.</summary>
    private void JumpToNeighbour(Point from, double maxGap)
    {
        double best = maxGap; int target = -1; double tt = 0;
        for (int i = 0; i < _catTracks.Count; i++)
        {
            if (i == _catTrack) continue;
            var (candT, dist) = NearestOn(_catTracks[i], from);
            if (dist < best) { best = dist; target = i; tt = candT; }
        }
        if (target < 0) return;
        var to = PointAt(_catTracks[target], tt);
        _catLeapFromX = from.X; _catLeapFromY = from.Y;
        _catLeapToX = to.X; _catLeapToY = to.Y;
        _catLeap = 0; _catLeapTarget = target; _catLeapTargetT = tt;
    }

    private void Place(double x, double y, bool facingRight)
    {
        if (_catBody == null) return;
        // The art's ground line is row 20 of 24 and the body is centred on column 11, so
        // the cat walks *on* the card border instead of floating across it, and the frame
        // grows with the size setting without changing where the feet land.
        double px = CatSprites.FrameSize * _catScale;
        Canvas.SetLeft(_catBody, x - px * (11.0 / CatSprites.FrameSize));
        Canvas.SetTop(_catBody, y - px * (20.0 / CatSprites.FrameSize));
        if (_catBody.RenderTransform is ScaleTransform sc) sc.ScaleX = facingRight ? 1 : -1;
    }

    // ---------------- notification / send handlers ----------------

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is NotificationItem n) n.IsExpanded = !n.IsExpanded;
    }

    private async void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        var fg = ForegroundPhone;
        if (fg == null || !fg.Online) { SetActStatus("Phone offline - cannot clear notifications."); return; }
        List<NotificationItem> items;
        lock (PhoneLock) items = Notifications.ToList();
        if (items.Count == 0) return;

        int done = 0;
        foreach (var n in items)
        {
            SetActStatus("Clearing " + (done + 1) + " of " + items.Count + "...");
            var args = new Dictionary<string, object?> { ["device"] = n.DeviceId, ["key"] = n.Key };
            var r = await Nectar.AgentWithConfirmationAsync("notification.dismiss", args, s => Ui(() => SetActStatus(s)), Cts.Token);
            // Every failure has to stop the loop. Counting a failed dismissal as "cleared"
            // used to print "Cleared 2 notifications." when the phone had not been touched.
            if (!r.Ok)
            {
                SetActStatus(done == 0
                    ? "Could not clear: " + r.Explain
                    : "Cleared " + done + " of " + items.Count + ", then: " + r.Explain);
                Log.Event("notif", "clear all stopped at " + (done + 1) + "/" + items.Count + " -> " + r.Code);
                return;
            }
            done++;
        }
        SetActStatus("Cleared " + done + " notifications.");
        Log.Event("notif", "clear all -> cleared " + done);
        Wake();
    }

    private async void SendText_Click(object sender, RoutedEventArgs e) => await SendTextAsync();

    private async void SendText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SendTextAsync();
        }
    }

    private async Task SendTextAsync()
    {
        var fg = ForegroundPhone;
        var text = sendText.Text?.Trim() ?? "";
        if (fg == null || !fg.Online) { sendStatus.Text = "No online phone selected."; return; }
        if (text.Length == 0) return;

        sendStatus.Text = "Sending to " + fg.Name + "...";

        // Preferred path: a real chat note (POST /v1/chat), which appears as a text
        // bubble on the phone and comes back through the timeline as kind "message".
        var chat = await Nectar.LocalChatAsync(fg.Id, text, Cts.Token);
        if (chat.Ok)
        {
            Log.Event("chat", "note sent to " + fg.Name + " (" + text.Length + " chars)");
            Ui(() =>
            {
                sendStatus.Text = "Sent to " + fg.Name + " as a chat note";
                sendText.Text = "";
                _lastReceived = DateTime.MinValue;
            });
            return;
        }

        if (!chat.RouteMissing)
        {
            Log.Event("chat", "note failed: " + chat.Explain);
            Ui(() => sendStatus.Text = chat.Explain);
            return;
        }

        // Older NectarLink: no chat route. Its /v1/send puts raw text on the phone
        // clipboard, while files land in the device chat, so the note travels as a
        // .txt file. Say so instead of pretending it is a chat bubble.
        string path;
        try { path = WriteNoteFile(text); }
        catch (Exception ex) { sendStatus.Text = "Cannot write note: " + ex.Message; return; }

        var r = await Nectar.LocalSendAsync(fg.Id, null, new[] { path }, Cts.Token);
        if (r.Ok) Log.Event("chat", "note sent to " + fg.Name + " as a file (this NectarLink has no /v1/chat)");
        Ui(() =>
        {
            if (r.Ok)
            {
                sendStatus.Text = "Sent as " + Path.GetFileName(path) + " - this NectarLink has no chat route";
                sendText.Text = "";
                _lastReceived = DateTime.MinValue;
            }
            else sendStatus.Text = r.Explain;
        });
    }

    /// <summary>Writes the typed note to a .txt named after it, inside the widget's outbox.</summary>
    private static string WriteNoteFile(string text)
    {
        var dir = Path.Combine(UserPrefs.Dir, "outbox");
        Directory.CreateDirectory(dir);
        var line = (text.Split('\n').FirstOrDefault() ?? "").Trim();
        var safe = new string(line.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray())
            .Trim().Trim('.', ' ');
        if (safe.Length > 60) safe = safe[..60].Trim();
        if (safe.Length == 0) safe = "note";
        var path = Path.Combine(dir, safe + ".txt");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, safe + " (" + n + ").txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>Drops outbox notes older than a week so the folder never grows forever.</summary>
    private static void CleanOutbox()
    {
        try
        {
            var dir = Path.Combine(UserPrefs.Dir, "outbox");
            if (!Directory.Exists(dir)) return;
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var f in Directory.GetFiles(dir))
                if (File.GetLastWriteTimeUtc(f) < cutoff) File.Delete(f);
        }
        catch (Exception ex) { Log.Write("outbox cleanup: " + ex.Message); }
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Send files to the phone", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        await SendFilesAsync(dlg.FileNames);
    }

    private void NotifCard_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void NotifCard_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        await SendFilesAsync(files);
    }

    private async Task SendFilesAsync(IEnumerable<string> files)
    {
        var fg = ForegroundPhone;
        if (fg == null || !fg.Online) { sendStatus.Text = "No online phone selected."; return; }
        var list = files.Where(File.Exists).ToArray();
        if (list.Length == 0) { sendStatus.Text = "Nothing to send."; return; }

        sendStatus.Text = list.Length == 1
            ? "Sending " + Path.GetFileName(list[0]) + "..."
            : "Sending " + list.Length + " files...";
        var r = await Nectar.LocalSendAsync(fg.Id, null, list, Cts.Token);
        Ui(() =>
        {
            if (r.Ok) sendStatus.Text = list.Length == 1
                ? "Sent " + Path.GetFileName(list[0])
                : "Sent " + list.Length + " files";
            else sendStatus.Text = "Send failed: " + r.Explain;
        });
    }

    // ---------------- received from this phone ----------------

    private static readonly string[] ReceivedKinds = { "message", "clip", "file", "photo", "recording", "link" };

    private void RenderReceived()
    {
        if (recvPanel == null || recvHost == null) return;
        var fg = ForegroundPhone;
        if (fg == null)
        {
            recvPanel.Visibility = Visibility.Collapsed;
            _recvSignature = "";
            return;
        }

        var hidden = Prefs.HiddenReceived;
        var matching = _received
            .Where(i => i.Direction == "incoming")
            .Where(i => string.Equals(i.DeviceId, fg.Id, StringComparison.OrdinalIgnoreCase))
            .Where(i => ReceivedKinds.Contains(i.Kind))
            .Where(i => !hidden.Contains(i.Id))
            .ToList();

        // A conversation needs more than the base count: when the newest items are chat
        // notes the strip shows twice as many, up to the eight the card can hold.
        int baseItems = Prefs.Notifications.EffectiveStripItems;
        bool chatting = matching.Take(2).Any(i => i.Kind == "message");
        var show = matching.Take(chatting ? Math.Min(baseItems * 2, 8) : baseItems).ToList();

        var sig = fg.Id + "|" + string.Join(",", show.Select(i => i.Id));
        if (sig == _recvSignature) return;
        _recvSignature = sig;

        recvHost.Children.Clear();
        if (show.Count == 0)
        {
            recvPanel.Visibility = Visibility.Collapsed;
            return;
        }

        // Spec 6.2: the newest card enters from below; the rows already on screen keep
        // their place. Only a genuinely new top item animates, so a rebuild caused by
        // hiding a row or changing a setting does not make everything jump.
        bool newTop = show.Count > 0 && show[0].Id != _lastReceivedTopId;
        _lastReceivedTopId = show.Count > 0 ? show[0].Id : 0;

        recvPanel.Visibility = Visibility.Visible;
        recvNote.Text = show.Count == 1 ? "last item" : "last " + show.Count;
        foreach (var item in show)
        {
            var row = ReceivedRow(item);
            if (newTop && item.Id == show[0].Id) Motion.EnterFromBelow(row);
            recvHost.Children.Add(row);
        }
    }

    /// <summary>
    /// Redraws the received rows. The list caches itself against a signature of phone and
    /// item ids, which is right for incoming data and wrong for a settings change: the
    /// privacy mode alters how the same rows are drawn, so the signature is dropped and
    /// the rows are built again.
    /// </summary>
    internal void RefreshReceived()
    {
        _recvSignature = "";
        RenderReceived();
    }

    private UIElement ReceivedRow(ReceivedItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var chip = new Border
        {
            Background = (Brush)FindResource("ChipBrush"),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
            Child = Text2(ReceivedKindLabel(item.Kind), 8, "DimBrush"),
        };
        grid.Children.Add(chip);

        // Phone text passes through Privacy on its way to the screen: bullets under mask,
        // a blur under blur, the text itself otherwise. The chip and the clock carry no
        // phone content, so they are drawn the same in every mode.
        var body = new TextBlock
        {
            Text = Privacy.Apply(ReceivedBody(item), Prefs.PrivacyMode),
            FontSize = 10,
            Foreground = (Brush)FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Privacy.IsBlur(Prefs.PrivacyMode))
            body.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 4 };
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        var time = Text2(item.Timestamp.ToString("HH:mm", CultureInfo.InvariantCulture), 8.5, "DimBrush");
        time.VerticalAlignment = VerticalAlignment.Center;
        time.Margin = new Thickness(7, 0, 4, 0);
        Grid.SetColumn(time, 2);
        grid.Children.Add(time);

        var close = new Button
        {
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Remove from this list",
            Content = new TextBlock
            {
                Text = "\uE711",
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 8,
                Foreground = (Brush)FindResource("DimBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        System.Windows.Automation.AutomationProperties.SetName(close, "Remove received");
        close.MouseEnter += (_, _) => close.Background = (Brush)FindResource("HoverBrush");
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.Click += (_, _) => HideReceived(item);
        Grid.SetColumn(close, 3);
        grid.Children.Add(close);

        var row = new Border
        {
            Background = (Brush)FindResource("CardAltBrush"),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 4, 5, 4),
            Margin = new Thickness(0, 0, 0, 4),
            Child = grid,
        };

        if (item.Kind is "file" or "photo" or "recording" && File.Exists(item.Target))
        {
            row.Cursor = Cursors.Hand;
            // The tooltip repeats the path, which is phone content too: under mask it is
            // left off rather than handing back what the row just refused to show. Opening
            // the file stays - that is the owner acting on his own row, not the panel
            // showing it to whoever is looking.
            if (!Privacy.IsMask(Prefs.PrivacyMode)) row.ToolTip = item.Target;
            row.MouseLeftButtonUp += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(item.Target) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("open received: " + ex.Message); }
            };
        }
        return row;
    }

    private static string ReceivedKindLabel(string kind) => kind switch
    {
        "message" => "CHAT",
        "clip" => "CLIP",
        "file" => "FILE",
        "photo" => "PHOTO",
        "recording" => "REC",
        "link" => "LINK",
        _ => "ITEM",
    };

    private static string ReceivedBody(ReceivedItem item)
    {
        if (item.Kind == "message") return string.IsNullOrWhiteSpace(item.Detail) ? "(note)" : item.Detail;
        if (item.Kind is "file" or "photo" or "recording")
        {
            var name = string.IsNullOrWhiteSpace(item.Title) ? Path.GetFileName(item.Target) : item.Title;
            return item.SizeBytes > 0 ? name + "  " + SizeText(item.SizeBytes) : name;
        }
        return string.IsNullOrWhiteSpace(item.Title) ? "(" + item.Kind + ")" : item.Title;
    }

    private static string SizeText(long bytes)
    {
        if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
        return bytes + " B";
    }

    private void HideReceived(ReceivedItem item)
    {
        if (!Prefs.HiddenReceived.Contains(item.Id))
        {
            Prefs.HiddenReceived.Add(item.Id);
            if (Prefs.HiddenReceived.Count > 300)
                Prefs.HiddenReceived.RemoveRange(0, Prefs.HiddenReceived.Count - 300);
            Prefs.Save();
        }
        _recvSignature = "";
        RenderReceived();
    }

    // ---------------- demo mode ----------------

    /// <summary>
    /// Sample data for screenshots and docs. It is unmistakably fake: a DEMO badge in the
    /// header, a phone called "Demo Phone", notifications that say they are samples, and
    /// process names that no real program uses. Nothing is fetched and nothing is sent.
    /// </summary>
    private void ApplyDemo()
    {
        demoBadge.Visibility = Visibility.Visible;

        var phone = new PhoneState
        {
            Id = "demo-phone",
            Name = "Demo Phone",
            Os = "android",
            Online = true,
            Link = "usb",
            Battery = 76,
            Charging = false,
            HasToggles = true,
            Wifi = true,
            Bluetooth = false,
            Dnd = false,
            Flashlight = false,
            Ringer = "vibrate",
            Volume = 60,
            Brightness = 70,
            NotificationCount = 2,
        };
        lock (PhoneLock)
        {
            Phones.Clear();
            Phones.Add(phone);
            ForegroundPhone = phone;
        }
        ApplyPhoneAccent(phone);
        ApplyPhoneCards(phone, null, true);
        dotNectar.Fill = (Brush)FindResource("AccentBrush");
        nectarStatus.Text = "Demo mode - sample data";

        var now = DateTimeOffset.Now;
        ApplyNotifications(new List<NotificationItem>
        {
            new()
            {
                DeviceId = "demo-phone", Key = "demo-1", App = "demo.messages", AppName = "Messages",
                Title = "Sample notification", Body = "Demo mode: this is not real data.",
                Posted = now.AddMinutes(-3).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            },
            new()
            {
                DeviceId = "demo-phone", Key = "demo-2", App = "demo.music", AppName = "Music",
                Title = "Now playing", Body = "A sample track for the screenshot",
                Posted = now.AddMinutes(-9).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            },
        });

        ApplyDemoEarbuds();
        ApplyDemoBattery();

        lvRam.ItemsSource = DemoProcesses(byRam: true);
        lvCpu.ItemsSource = DemoProcesses(byRam: false);

        sendTarget.Text = "Demo mode";
        sendText.IsEnabled = false;
        sendStatus.Text = "Demo mode: sending is off.";

        Log.Event("app", "demo mode on: sample data, no network");
    }

    private static List<TopProcesses.Proc> DemoProcesses(bool byRam)
    {
        var rows = byRam
            ? new (string Name, long Ram, double Cpu)[]
              {
                  ("demo-editor", 820, 0.4), ("demo-browser", 610, 1.2), ("demo-chat", 480, 0.3),
                  ("demo-music", 410, 0.1), ("demo-shell", 350, 0.2), ("demo-notes", 290, 0.0),
                  ("demo-photos", 240, 0.1), ("demo-terminal", 180, 0.0), ("demo-updater", 120, 0.0),
                  ("demo-sync", 96, 0.0),
              }
            : new (string Name, long Ram, double Cpu)[]
              {
                  ("demo-indexer", 210, 2.4), ("demo-browser", 610, 1.2), ("demo-compiler", 160, 1.1),
                  ("demo-editor", 820, 0.4), ("demo-chat", 480, 0.3), ("demo-shell", 350, 0.2),
                  ("demo-music", 410, 0.1), ("demo-photos", 240, 0.1), ("demo-notes", 290, 0.0),
                  ("demo-sync", 96, 0.0),
              };

        var list = new List<TopProcesses.Proc>();
        var pid = 4000;
        foreach (var (name, ram, cpu) in rows)
            list.Add(new TopProcesses.Proc { Name = name, Pid = pid++, RamMB = ram, Cpu = cpu });
        return list;
    }
}
