using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Amberpane;

/// <summary>
/// The settings surface. A page is a list of <see cref="Field"/> objects rendered by one
/// routine, so a new option is a field, not a screen. Changes apply to the running panel
/// immediately and are written after a short debounce.
///
/// The same descriptor idea is what the widget framework will use: a widget publishes its
/// fields and this renderer draws them, with no per-widget settings XAML.
/// </summary>
public partial class SettingsWindow : Window
{
    private enum FieldKind { Toggle, Text, Secret, Number, Choice, Action, Custom }

    private sealed class Field
    {
        public string Label = "";
        public string Help = "";
        public FieldKind Kind;
        public Func<object?> Get = () => null;
        public Action<object?> Set = _ => { };
        public string[] Choices = Array.Empty<string>();
        public Action? Act;
        public string ActionLabel = "";

        /// <summary>For <see cref="FieldKind.Custom"/>: a row that draws itself (a dependency, say).</summary>
        public Func<FrameworkElement>? BuildControl;
    }

    private sealed class Page
    {
        public string Title = "";
        public string Glyph = "";
        public List<Field> Fields = new();
    }

    private readonly MainWindow _panel;
    private readonly List<Page> _pages = new();
    private readonly DispatcherTimer _saveTimer;

    public SettingsWindow(MainWindow panel)
    {
        InitializeComponent();
        _panel = panel;

        // The default size is in device-independent pixels, and at 150% scaling a 660 unit
        // window is taller than a 960 px screen. Fit the work area instead of hanging off
        // the bottom of it.
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(720, work.Width - 80));
        Height = Math.Min(Height, Math.Max(480, work.Height - 80));

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };

        BuildPages();
        foreach (var page in _pages)
            foreach (var field in page.Fields)
                _openValues[field] = SafeGet(field);

        nav.ItemsSource = _pages.Select(p => p.Title).ToList();
        nav.SelectionChanged += (_, _) => { if (nav.SelectedIndex >= 0) Render(_pages[nav.SelectedIndex]); };
        nav.SelectedIndex = 0;
        SetStatus("Changes apply immediately. Revert puts them back.");
    }

    /// <summary>What each row said when the window opened; Revert and the row glyph use it.</summary>
    private readonly Dictionary<Field, object?> _openValues = new();

    private static object? SafeGet(Field field)
    {
        try { return field.Get(); }
        catch { return null; }
    }

    /// <summary>True when a row has been changed since the window opened.</summary>
    private bool IsChanged(Field field)
    {
        if (!_openValues.TryGetValue(field, out var open)) return false;
        try { return !Equals(open, field.Get()); }
        catch { return false; }
    }

    // ---------------- pages ----------------

    private void BuildPages()
    {
        _pages.Add(new Page
        {
            Title = "General",
            Glyph = "\uE713",
            Fields =
            {
                Toggle("Start with Windows",
                    "Adds a shortcut to your Startup folder. No admin rights and no service; turn it off any time.",
                    () => Autostart.Enabled,
                    v =>
                    {
                        bool ok = v ? Autostart.Enable(out var message) : Autostart.Disable(out message);
                        SetStatus((ok ? "" : "Failed: ") + message);
                    }),
                Action("Copy diagnostics", "Version, OS, monitor count and the last event lines. Notification titles stay hidden.",
                    CopyDiagnostics, "Copy"),
                Action("Open the data folder", "Preferences, the encrypted secret store and the logs live here.",
                    () => OpenFolder(AppData.Dir), "Open folder"),
                Toggle("Show the until-date timer",
                    "The round countdown ring in the clock card, under the music player.",
                    () => _panel.Prefs.Until.Enabled, v => _panel.Prefs.Until.Enabled = v),
                Text("Until timer start date",
                    "yyyy-MM-dd. Seeded with the first day the panel ran.",
                    () => _panel.Prefs.Until.StartDate, v => _panel.Prefs.Until.StartDate = v),
                Text("Until timer target date",
                    "yyyy-MM-dd. Defaults to the next 6 May, which is 16 Ordibehesht.",
                    () => _panel.Prefs.Until.TargetDate, v => _panel.Prefs.Until.TargetDate = v),
            },
        });

        _pages.Add(new Page
        {
            Title = "Integrations",
            Glyph = "\uE774",
            Fields =
            {
                Toggle("Show weather", "Off by default. Needs a location (search below) and a connection.",
                    () => _panel.Prefs.Weather.Enabled, v => _panel.Prefs.Weather.Enabled = v),
                Number("Latitude", "Decimal degrees, e.g. 36.297.",
                    () => _panel.Prefs.Weather.Latitude, v => _panel.Prefs.Weather.Latitude = v),
                Number("Longitude", "Decimal degrees, e.g. 59.606.",
                    () => _panel.Prefs.Weather.Longitude, v => _panel.Prefs.Weather.Longitude = v),
                Text("Place name", "What the card shows, e.g. the city name. Set by the search.",
                    () => _panel.Prefs.Weather.Name, v => _panel.Prefs.Weather.Name = v),
                Text("Time zone", "Leave empty to let Open-Meteo resolve it from the coordinates.",
                    () => _panel.Prefs.Weather.TimeZone, v => _panel.Prefs.Weather.TimeZone = v),
                Action("Search a city", "Fills the location fields from Open-Meteo's geocoding search.",
                    SearchCity, "Search"),
                Number("Weather refresh minutes", "5 to 180. The forecast moves slowly; polling faster only warms the network.",
                    () => _panel.Prefs.Weather.RefreshMinutes,
                    v => _panel.Prefs.Weather.RefreshMinutes = (int)Math.Round(Math.Clamp(v, 5, 180))),

                Choice("Rate provider", "Who supplies the rates card. Off makes no network call at all.",
                    new[] { "off", "tgju", "ecb" }, () => _panel.Prefs.Rates.Provider, v => _panel.Prefs.Rates.Provider = v),
                Text("tgju key 1", "First feed key, e.g. price_dollar_rl.",
                    () => _panel.Prefs.Rates.TgjuKey1, v => _panel.Prefs.Rates.TgjuKey1 = v),
                Text("tgju key 2", "Second feed key, e.g. price_eur.",
                    () => _panel.Prefs.Rates.TgjuKey2, v => _panel.Prefs.Rates.TgjuKey2 = v),
                Text("ECB base", "Base currency for the reference rates.",
                    () => _panel.Prefs.Rates.EcbBase, v => _panel.Prefs.Rates.EcbBase = v),
                Text("ECB target 1", "First quote currency, e.g. USD.",
                    () => _panel.Prefs.Rates.EcbTarget1, v => _panel.Prefs.Rates.EcbTarget1 = v),
                Text("ECB target 2", "Second quote currency, e.g. GBP.",
                    () => _panel.Prefs.Rates.EcbTarget2, v => _panel.Prefs.Rates.EcbTarget2 = v),
                Number("Rates refresh minutes", "5 to 180. Both feeds publish daily, so faster polling cannot show anything new.",
                    () => _panel.Prefs.Rates.RefreshMinutes,
                    v => _panel.Prefs.Rates.RefreshMinutes = (int)Math.Round(Math.Clamp(v, 5, 180))),

                Text("AI usage URL", "claude-monitor compatible /export/all endpoint. Empty keeps the card off.",
                    () => _panel.Prefs.ClaudeMonitorUrl, v => _panel.Prefs.ClaudeMonitorUrl = v),
                Secret("AI usage token", "Shared secret for a hosted monitor.",
                    () => _panel.Prefs.ClaudeMonitorToken, v => _panel.Prefs.ClaudeMonitorToken = v),
                Text("AI usage status file", "Optional fallback: a status.json on this PC.",
                    () => _panel.Prefs.ClaudeStatusPath, v => _panel.Prefs.ClaudeStatusPath = v),

                Text("Reminder mailbox URL", "The reminder bot's Apps Script /exec URL. Empty keeps the mailbox off and makes no request.",
                    () => _panel.Prefs.Reminders.Url, v => _panel.Prefs.Reminders.Url = v),
                Secret("Reminder mailbox token", "Matches WIDGET_TOKEN in the bot's Script Properties. Stored encrypted, never in prefs.json.",
                    () => _panel.Prefs.RemindersToken, v => _panel.Prefs.RemindersToken = v),
                Number("Reminder poll seconds", "10 to 300. How often the panel checks the read-only mailbox for fired reminders.",
                    () => _panel.Prefs.Reminders.PollSeconds,
                    v => _panel.Prefs.Reminders.PollSeconds = (int)Math.Round(Math.Clamp(v, 10, 300))),
                Action("Test reminder mailbox", "Asks the mailbox for its recent items and reports how many came back (never the titles).",
                    () => _ = TestRemindersAsync(), "Test"),

                Action("Connection checklist",
                    "Shows, line by line, what is missing between this panel and the phone: installed, running, token, API, and whether the phone answers.",
                    () => _panel.ShowConnectionChecklist("Connection checklist"), "Show"),

#if SOUNDCOREDESK
                Text("Earbuds device", "Leave empty to use whatever paired Soundcore device Windows reports.",
                    () => _panel.Prefs.Earbuds.DeviceName, v => _panel.Prefs.Earbuds.DeviceName = v),
                Number("Earbuds poll seconds", "How often to ask the earbuds for a reading (10 to 600).",
                    () => _panel.Prefs.Earbuds.PollSeconds,
                    v => _panel.Prefs.Earbuds.PollSeconds = (int)Math.Round(v)),
                Toggle("Show the case battery", "The charging case reports its own level on some models.",
                    () => _panel.Prefs.Earbuds.ShowCase, v => _panel.Prefs.Earbuds.ShowCase = v),
                Toggle("Show the noise detail", "The line under the mode: Adaptive, Manual 1-5 or Transport.",
                    () => _panel.Prefs.Earbuds.ShowDetail, v => _panel.Prefs.Earbuds.ShowDetail = v),
                Action("Open SoundcoreDesk",
                    "The earbuds allow one control client. Close SoundcoreDesk to let this panel read them, or open it to take full control.",
                    OpenSoundcoreDesk, "Open"),
#endif
            },
        });

        _pages.Add(new Page
        {
            Title = "To-do",
            Glyph = "\uE8FD",
            Fields =
            {
                Action("Open the to-do panel",
                    "The list the todo CLI shows, with the same syntax, priorities, due dates and tags. This panel edits the tool's own file, so the two are always the same list and nothing has to be running.",
                    () => ((App)Application.Current).OpenTodo(), "Open"),
                Action("Open the to-do data folder",
                    "tasks.json is here, with the tool's salt and sync settings beside it.",
                    () => OpenFolder(Todo.Folder), "Open folder"),
                Text("Tool folder",
                    "Where todo.py lives. Empty means: look in the usual places. Used by the install below and by the server buttons.",
                    () => _panel.Prefs.Todo.ToolFolder, v => _panel.Prefs.Todo.ToolFolder = v),

                Custom("The to-do tool",
                    "todo.py and todo-server.py from github.com/luuucciiffeerr/TODO (MIT). Needed for the terminal and the phone web UI; the panel above does not need it.",
                    ToolRow()),
                Custom("Python 3.8 or newer",
                    "Runs the tool and its server. Installed through winget, so Windows shows its own permission prompt.",
                    PythonDepRow()),
                Custom("cryptography",
                    "Optional. Only needed if the list is encrypted with todo --encrypt; without it the tool and this panel still work on a plain file.",
                    CryptoDepRow()),
                Custom("cloudflared",
                    "Optional. Gives the phone a public URL when you are away from home, without opening a port.",
                    CloudflaredDepRow()),
                Custom("To-do server",
                    "The tool's own server on port 8420, which serves the phone web UI. Start it here and open it in a browser.",
                    ServerRow()),
            },
        });

        _pages.Add(new Page
        {
            Title = "Layout",
            Glyph = "\uE7C4",
            Fields =
            {
                Number("Monitor index", "-1 = first non-primary monitor, otherwise the screen index.",
                    () => _panel.Config.MonitorIndex, v => _panel.Config.MonitorIndex = (int)Math.Round(v)),
                Choice("Form factor",
                    "Wallpaper fills the work area behind everything (the original behaviour). Floating is a normal window you move and resize. Island is a pill at a screen edge that opens on hover. Dock is a thin bar along an edge.",
                    new[] { "Wallpaper", "Floating window", "Island", "Dock bar" },
                    () => _panel.ModeTitle(),
                    v => { _panel.SetMode(v); SetStatus("Form factor: " + v + "."); }),
                Number("Width", "Fixed size, when size is not set to fill or a percentage.",
                    () => _panel.Config.Width, v => _panel.Config.Width = v),
                Number("Height", "Fixed size, when size is not set to fill or a percentage.",
                    () => _panel.Config.Height, v => _panel.Config.Height = v),
                Choice("Size",
                    "Fill uses the whole work area. Fixed uses Width and Height. Percentage is a share of the work area.",
                    new[] { "Fill the work area", "Fixed size", "Percentage" },
                    () => _panel.Config.SizeType switch
                    {
                        "fixed" => "Fixed size",
                        "percent" => "Percentage",
                        _ => "Fill the work area",
                    },
                    v => _panel.Config.SizeType = v switch
                    {
                        "Fixed size" => "fixed",
                        "Percentage" => "percent",
                        _ => "fillworkarea",
                    }),
                Number("Percentage", "Used by the percentage size, and by how far the island opens (10 to 100).",
                    () => _panel.Config.Percent, v => _panel.Config.Percent = Math.Clamp(v, 10, 100)),
                Choice("Anchor",
                    "Where a fixed or percentage window sits inside the work area. Wallpaper fills it, and dock and island use their edge instead.",
                    new[] { "Top left", "Top", "Top right", "Left", "Centre", "Right", "Bottom left", "Bottom", "Bottom right" },
                    () => _panel.Config.Anchor switch
                    {
                        "topleft" => "Top left", "top" => "Top", "topright" => "Top right",
                        "left" => "Left", "right" => "Right", "bottomleft" => "Bottom left",
                        "bottom" => "Bottom", "bottomright" => "Bottom right",
                        _ => "Centre",
                    },
                    v => _panel.Config.Anchor = v == "Centre" ? "center" : v.Replace(" ", "").ToLowerInvariant()),
                Number("Offset X", "Slides the window sideways from its anchor, in pixels.",
                    () => _panel.Config.OffsetX, v => _panel.Config.OffsetX = v),
                Number("Offset Y", "Slides the window up or down from its anchor, in pixels.",
                    () => _panel.Config.OffsetY, v => _panel.Config.OffsetY = v),
                Number("Margin", "Gap around a window that does not fill the work area.",
                    () => _panel.Config.Margin, v => _panel.Config.Margin = v),
                Choice("Edge",
                    "Which screen edge the dock bar sits on, and which edge the island parks against. Top and bottom only for now: a bar down the side needs a portrait layout, which is not shipped yet.",
                    new[] { "Top", "Bottom" },
                    () => char.ToUpperInvariant(_panel.Config.Edge[0]) + _panel.Config.Edge[1..],
                    v => _panel.Config.Edge = v.ToLowerInvariant()),
                Number("Bar thickness", "How deep the dock bar is, in pixels (24 to 400).",
                    () => _panel.Config.BarThickness, v => _panel.Config.BarThickness = Math.Clamp(v, 24, 400)),
                Number("Island opens to", "How much of the work area the island covers when it opens (10 to 100).",
                    () => _panel.Config.IslandExpandPercent, v => _panel.Config.IslandExpandPercent = Math.Clamp(v, 10, 100)),
                Number("Island pill width", "How wide the island is before it opens, in pixels (120 to 800).",
                    () => _panel.Config.PillWidth, v => _panel.Config.PillWidth = Math.Clamp(v, 120, 800)),
                Number("Island pill height", "How tall the island is, in pixels (28 to 200).",
                    () => _panel.Config.PillHeight, v => _panel.Config.PillHeight = Math.Clamp(v, 28, 200)),
                Text("Keep-clear zones",
                    "Rectangles the panel shrinks away from instead of covering, written as x,y,w,h in work-area pixels separated by semicolons - for example 0,700,1600,128 for a strip along the bottom.",
                    () => string.Join("; ", _panel.Config.KeepClear.Select(z =>
                        FormattableString.Invariant($"{z.X},{z.Y},{z.W},{z.H}"))),
                    v => _panel.Config.KeepClear = ParseKeepClear(v)),
                Toggle("Always on top", "Off is the wallpaper behaviour; the tray menu toggles it live. The island is always on top so it can be hovered.",
                    () => _panel.Config.Topmost, v => _panel.Config.Topmost = v),
            },
        });

        var widgetsPage = new Page { Title = "Widgets", Glyph = "\uE71D" };
        widgetsPage.Fields.Add(Choice("Layout preset",
            "Classic is the original fixed grid. The others place every card on a 1600 x 828 canvas, so changing it needs no restart and rearranges only what the preset says.",
            LayoutPresets.All.Select(p => p.Title).ToArray(),
            () => _panel.Prefs.Layout.ActivePreset.Title,
            v =>
            {
                var preset = LayoutPresets.All
                    .FirstOrDefault(p => string.Equals(p.Title, v, StringComparison.OrdinalIgnoreCase));
                if (preset is null) return;
                _panel.Prefs.Layout.Preset = preset.Id;
                _panel.ApplyLayout();
                SetStatus(preset.Help);
            }));
        widgetsPage.Fields.Add(Action("Reset this preset",
            "Drops your edits to the current preset and returns it to the layout it shipped with. Other presets keep their own edits.",
            () =>
            {
                var id = _panel.Prefs.Layout.Preset;
                _panel.Prefs.Layout.ClearEdits(id);
                _panel.ApplyLayout();
                SetStatus("The " + _panel.Prefs.Layout.ActivePreset.Title + " preset is back to its shipped layout.");
            }, "Reset"));
        widgetsPage.Fields.Add(Number("Received items", "How many recent items the notifications card lists (1 to 8). A conversation shows twice as many, up to eight.",
            () => _panel.Prefs.Notifications.StripItems,
            v =>
            {
                _panel.Prefs.Notifications.StripItems = (int)Math.Round(Math.Clamp(v, 1, 8));
                _panel.RefreshReceived();
            }));
        widgetsPage.Fields.Add(Number("Received poll seconds", "How often the strip asks NectarLink for new items (2 to 120).",
            () => _panel.Prefs.Notifications.PollSeconds,
            v => _panel.Prefs.Notifications.PollSeconds = (int)Math.Round(Math.Clamp(v, 2, 120))));
        widgetsPage.Fields.Add(Number("Process refresh seconds", "How often the two process tables re-enumerate (1 to 30).",
            () => _panel.Prefs.Tables.RefreshSeconds,
            v => _panel.Prefs.Tables.RefreshSeconds = (int)Math.Round(Math.Clamp(v, 1, 30))));
        widgetsPage.Fields.Add(Toggle("Process icons", "On by default. Each icon is a disk read and a decode; off is quieter on a slow drive.",
            () => _panel.Prefs.Tables.ShowIcons,
            v =>
            {
                _panel.Prefs.Tables.ShowIcons = v;
                _panel.Processes.ShowIcons = v;
            }));
        widgetsPage.Fields.Add(Number("Metric sample seconds", "How often the CPU, RAM, GPU and disk cards sample (1 to 10).",
            () => _panel.Prefs.Metrics.SampleSeconds,
            v => _panel.Prefs.Metrics.SampleSeconds = (int)Math.Round(Math.Clamp(v, 1, 10))));

        foreach (var widget in WidgetCatalog.All)
        {
            var definition = widget;
            widgetsPage.Fields.Add(Toggle(definition.Descriptor.Title,
                definition.Descriptor.Category + " widget. Turning it off hides it in every preset; on a canvas preset it also leaves no gap.",
                () => Placement(definition).Enabled,
                v =>
                {
                    EditPlacement(definition, p => p.Enabled = v);
                    _panel.ApplyLayout();
                }));
        }
        // Options for one widget, sitting with the switch that turns it on.
        widgetsPage.Fields.Add(Number("Battery poll seconds",
            "How often the battery card reads this PC, in seconds (5 to 600).",
            () => _panel.Prefs.Battery.PollSeconds,
            v => _panel.Prefs.Battery.PollSeconds = (int)Math.Round(Math.Clamp(v, 5, 600))));
        widgetsPage.Fields.Add(Number("Battery low warning",
            "At or below this percentage the card says low and turns yellow. 0 never warns (0 to 100).",
            () => _panel.Prefs.Battery.WarnBelow,
            v => _panel.Prefs.Battery.WarnBelow = (int)Math.Round(Math.Clamp(v, 0, 100))));
        _pages.Add(widgetsPage);

        _pages.Add(new Page
        {
            Title = "Feedback",
            Glyph = "\uEA8F",
            Fields =
            {
                Toggle("Flash on new notifications", "One soft pulse inside the panel. Silent in fullscreen, in Do Not Disturb and when Windows animations are off.",
                    () => _panel.Prefs.Flash.Enabled, v => _panel.Prefs.Flash.Enabled = v),
                Number("Peak intensity", "0.10 to 0.50 (0.28 is the default). Higher is more visible and more distracting.",
                    () => _panel.Prefs.Flash.Peak, v => _panel.Prefs.Flash.Peak = Math.Clamp(v, 0.05, 0.6)),
                Number("Duration (ms)", "300 to 1500 ms for the whole pulse.",
                    () => _panel.Prefs.Flash.DurationMs, v => _panel.Prefs.Flash.DurationMs = (int)Math.Round(Math.Clamp(v, 300, 1500))),
                Number("Cooldown (ms)", "A burst of notifications within this window becomes one pulse.",
                    () => _panel.Prefs.Flash.CooldownMs, v => _panel.Prefs.Flash.CooldownMs = (int)Math.Round(Math.Clamp(v, 300, 10000))),
                Action("Preview the effect", "Plays the animation only; nothing is added to the notification list.",
                    () => _panel.PreviewFlash(), "Preview"),
            },
        });

        _pages.Add(new Page
        {
            Title = "Appearance",
            Glyph = "\uE790",
            Fields =
            {
                Choice("Theme",
                    "Dark is what the panel has always looked like. Light suits a bright room or a light desktop. System follows the Windows light/dark setting, and changes with it while the panel is running.",
                    new[] { "dark", "light", "system" },
                    () => Theme.Normalise(_panel.Prefs.Theme),
                    v => { _panel.Prefs.Theme = v; _panel.ApplyThemeSetting(); Win32.SetDarkTitleBar(this, !Theme.IsLight(v)); }),
                Number("Content opacity",
                    "0.55 to 1. Fades the panel's contents towards its own background: a quiet night panel. It is not window transparency - that would need a layered window and would disturb the panel staying behind other apps.",
                    () => _panel.Prefs.Appearance.ContentOpacity,
                    v => { _panel.Prefs.Appearance.ContentOpacity = Math.Clamp(v, 0.55, 1.0); _panel.ApplyAppearance(); }),
                Choice("Background",
                    "What is painted behind the cards. Wash is the shipped diagonal tint from the accent, Flat is one plain colour, Deep pools the light in the middle and lets the corners fall away. All three are paint, not transparency.",
                    new[] { "Wash", "Flat", "Deep" },
                    () => _panel.Prefs.Appearance.EffectiveBackground switch
                    {
                        PanelBackground.Flat => "Flat",
                        PanelBackground.Deep => "Deep",
                        _ => "Wash",
                    },
                    v =>
                    {
                        _panel.Prefs.Appearance.Background = v switch
                        {
                            "Flat" => PanelBackground.Flat,
                            "Deep" => PanelBackground.Deep,
                            _ => PanelBackground.Wash,
                        };
                        _panel.ApplyAppearance();
                    }),
                Number("Card corner",
                    "6 to 20 pixels of corner radius, shared by every card so the panel stays of a piece. It also sets the roundness of the rails and the dialogs.",
                    () => _panel.Prefs.Appearance.EffectiveCardRadius,
                    v => { _panel.Prefs.Appearance.CardRadius = Math.Clamp(v, PanelBackground.MinCardRadius, PanelBackground.MaxCardRadius); _panel.ApplyAppearance(); }),
                Text("Font",
                    "Empty keeps the shipped stack (Segoe UI Variable Text, then Segoe UI). Any installed family name works; the panel falls back rather than failing.",
                    () => _panel.Prefs.Appearance.FontFamily,
                    v => { _panel.Prefs.Appearance.FontFamily = v; _panel.ApplyAppearance(); }),
                Toggle("Tabular numbers",
                    "Figures of equal width, so a column of numbers does not shift sideways as its values change.",
                    () => _panel.Prefs.Appearance.TabularNumbers,
                    v => { _panel.Prefs.Appearance.TabularNumbers = v; _panel.ApplyAppearance(); }),
                Choice("Secondary calendar", "Gregorian and ISO week are always shown; Persian adds the Solar Hijri date and strip.",
                    new[] { "none", "persian" },
                    () => _panel.Prefs.Calendar.Secondary,
                    v => { _panel.Prefs.Calendar.Secondary = v; _panel.RefreshCalendar(); }),
                Number("Accent hue", "-1 derives a colour from the phone, so each device keeps its own. 0 to 359 picks one: 0 red, 60 yellow, 120 green, 180 cyan, 240 blue, 300 violet.",
                    () => _panel.Prefs.AccentHue,
                    v => _panel.Prefs.AccentHue = (int)Math.Round(Math.Clamp(v, -1, 359))),
                Number("Colour for this phone",
                    "The whole panel takes its colour from whichever phone is in front, so setting this and then tapping the other phone's card switches between them. -1 follows the accent; 0 to 359 picks one (120 green, 240 blue). Other phones keep their own colours.",
                    () => (int)Math.Round(_panel.ForegroundPhoneHue() ?? -1),
                    v => _panel.SetForegroundPhoneHue((int)Math.Round(Math.Clamp(v, -1, 359)))),
                Toggle("Pixel cat", "A small cat patrols the card borders, sits for a while and naps. It stands down in full-screen apps and in the island and dock form factors.",
                    () => _panel.Prefs.Cat.Enabled,
                    v => { _panel.Prefs.Cat.Enabled = v; _panel.ApplyCatSettings(); }),
                Number("Cat speed", "0.5 to 2. Half is a slow stroll, double is brisk, 1 is the rhythm the art was drawn for.",
                    () => _panel.Prefs.Cat.Speed, v => _panel.Prefs.Cat.Speed = Math.Clamp(v, 0.5, 2)),
                Choice("Cat behaviour",
                    "Walk, sit and nap is the shipped rhythm. Patrol never stops walking. Mostly sitting spends most of its time dozing.",
                    new[] { "Walk, sit and nap", "Patrol only", "Mostly sitting" },
                    () => _panel.Prefs.Cat.Behaviour switch
                    {
                        CatAnimation.BehaviourPatrol => "Patrol only",
                        CatAnimation.BehaviourQuiet => "Mostly sitting",
                        _ => "Walk, sit and nap",
                    },
                    v =>
                    {
                        _panel.Prefs.Cat.Behaviour = v switch
                        {
                            "Patrol only" => CatAnimation.BehaviourPatrol,
                            "Mostly sitting" => CatAnimation.BehaviourQuiet,
                            _ => CatAnimation.BehaviourFull,
                        };
                    }),
                Choice("Cat size", "How large it is drawn. The art is 24x24 pixels and is always scaled by whole pixels, so the edges stay crisp at any monitor scale.",
                    new[] { "1x", "2x", "3x", "4x" },
                    () => _panel.Prefs.Cat.Size + "x",
                    v =>
                    {
                        if (int.TryParse(v.TrimEnd('x'), out var n))
                        {
                            _panel.Prefs.Cat.Size = Math.Clamp(n, 1, 4);
                            _panel.ApplyCatSettings();
                        }
                    }),
            },
        });

        _pages.Add(new Page
        {
            Title = "Motion",
            Glyph = "\uE70E",
            Fields =
            {
                Choice("Animation level",
                    "Full plays everything. Reduced keeps the fades and drops the movement. Off makes every change instant. Follow Windows does what the system's animation setting says.",
                    new[] { "Full", "Reduced", "Off", "Follow Windows" },
                    () => _panel.Prefs.Motion.Level switch
                    {
                        MotionGate.Full => "Full",
                        MotionGate.Reduced => "Reduced",
                        MotionGate.Off => "Off",
                        _ => "Follow Windows",
                    },
                    v => _panel.Prefs.Motion.Level = v switch
                    {
                        "Full" => MotionGate.Full,
                        "Reduced" => MotionGate.Reduced,
                        "Off" => MotionGate.Off,
                        _ => MotionGate.FollowWindows,
                    }),
                Number("Speed", "0.5 to 2. Half is deliberate, double is brisk, 1 is normal.",
                    () => _panel.Prefs.Motion.EffectiveSpeed,
                    v => _panel.Prefs.Motion.Speed = Math.Clamp(v, 0.5, 2)),
                Action("Preview", "Fades the panel once so you can see the level and speed you just set.",
                    _panel.PreviewMotion, "Play"),
            },
        });

        _pages.Add(new Page
        {
            Title = "Shortcuts",
            Glyph = "\uE736",
            Fields =
            {
                Choice("Show or hide the panel",
                    "A global combination, working while another program has the focus. None by default. Ctrl+Alt+Space is not offered: that belongs to NectarLink's command palette.",
                    new[] { "None", "Ctrl+Alt+A", "Ctrl+Alt+P", "Ctrl+Alt+W", "Ctrl+Alt+M", "Ctrl+Alt+I" },
                    () => string.IsNullOrWhiteSpace(_panel.Config.ShowHotkey) ? "None" : _panel.Config.ShowHotkey,
                    v =>
                    {
                        _panel.Config.ShowHotkey = v == "None" ? "" : v;
                        _panel.ApplyHotkeys();
                    }),
                Choice("Open NectarLink",
                    "A global combination that opens NectarLink, or focuses it when it is already running. None by default: two global combinations are two chances to collide, so this one has to be asked for.",
                    new[] { "None", "Ctrl+Alt+N", "Ctrl+Alt+L", "Ctrl+Alt+O", "Ctrl+Alt+K" },
                    () => string.IsNullOrWhiteSpace(_panel.Config.OpenNectarHotkey) ? "None" : _panel.Config.OpenNectarHotkey,
                    v =>
                    {
                        _panel.Config.OpenNectarHotkey = v == "None" ? "" : v;
                        _panel.ApplyHotkeys();
                    }),
                Action("What is already taken",
                    "Windows and other programs keep their own combinations; if the one you pick is taken, the status line says so and the panel keeps working without it.",
                    () => SetStatus("If a combination is refused it is because another program has it - pick a different one."), "Explain"),
            },
        });

        _pages.Add(new Page
        {
            Title = "Advanced",
            Glyph = "\uE9F5",
            Fields =
            {
                Action("Reset everything",
                    "Moves prefs.json, settings.json and the secret store aside (kept as .bak files, nothing is deleted) so the next start is factory defaults.",
                    () =>
                    {
                        App.ResetAllSettings();
                        SetStatus("Moved aside. Restart the panel to come back on defaults; the old files are kept as .bak.");
                    }, "Reset"),
                Action("Open the logs", "widget.log for the running detail, events.log for the notable moments.",
                    () => OpenFolder(AppData.Dir), "Open folder"),
                Action("Safe mode",
                    "Start with --safe-mode for no integrations, no animation and defaults - the way to see whether a problem follows your settings or the app.",
                    () => { }),
            },
        });

        _pages.Add(new Page
        {
            Title = "Privacy",
            Glyph = "\uE72E",
            Fields =
            {
                Toggle("Include notification titles in the event log",
                    "Off by default. The log records which app posted and when, not the message text.",
                    () => _panel.Prefs.LogNotificationTitles, v => _panel.Prefs.LogNotificationTitles = v),
                Choice("On-screen privacy",
                    "How phone text - notification bodies, chat notes, file names - is drawn. Off shows it as it arrives. Blur keeps the shape but blurs it, so a glance cannot read it. Mask puts a bullet in place of every character. The chip, the clock and the panel's own words carry no phone content and are drawn normally in every mode.",
                    Privacy.Modes.Select(Privacy.Label).ToArray(),
                    () => Privacy.Label(_panel.Prefs.PrivacyMode),
                    v =>
                    {
                        _panel.Prefs.PrivacyMode = Privacy.Normalise(v);
                        _panel.RefreshReceived();
                        SetStatus(Privacy.Describe(_panel.Prefs.PrivacyMode));
                    }),
                Toggle("Hide when Windows locks",
                    "On by default: the panel steps aside when you lock the PC and comes back exactly as it was when you unlock. A panel you had already hidden with the hotkey stays hidden.",
                    () => _panel.Prefs.HideOnLock, v => _panel.Prefs.HideOnLock = v),
                Action("Open the data folder", "Preferences, the encrypted secret store and the logs live here. Nothing is written elsewhere.",
                    () => OpenFolder(AppData.Dir), "Open folder"),
                Action("Open the event log", "What the app recorded. Message text appears only if the switch above is on.",
                    () => OpenFolder(Log.EventPath), "Open log"),
            },
        });

        _pages.Add(new Page
        {
            Title = "About",
            Glyph = "\uE946",
            Fields =
            {
                Action("Version", "Amberpane " + Version + " - an independent, MIT licensed companion for NectarLink.",
                    () => { }),
                Action("Project page", "Source, issues and releases. " + ProjectUrl,
                    () => OpenUrl(ProjectUrl), "Open"),
                Action("NectarLink", "The panel talks to NectarLink's local API. This build is paired with the patched fork that adds chat notes: " + NectarForkUrl,
                    () => OpenUrl(NectarForkUrl), "Open"),
                Action("Data folder", AppData.Dir, () => OpenFolder(AppData.Dir)),
                Action("Licenses", "MIT. Data: Open-Meteo, LRCLIB, frankfurter.dev, tgju (unofficial feed).",
                    () => { }),
            },
        });
    }

    /// <summary>Opens on a named page; the tray's "Edit layout" lands on Widgets.</summary>
    /// <summary>Paints the window into a PNG. Used by `--settings-shot` for the docs.</summary>
    public void CaptureTo(string path) => Capture.ToPng(this, path);

    internal void OpenPage(string title)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            if (!string.Equals(_pages[i].Title, title, StringComparison.OrdinalIgnoreCase)) continue;
            nav.SelectedIndex = i;
            return;
        }
        Log.Event("settings", "no page called " + title);
    }

    /// <summary>The effective placement for a widget in the active preset.</summary>
    private WidgetPlacement Placement(WidgetDefinition widget) =>
        _panel.Prefs.Layout.PlacementFor(widget);

    /// <summary>
    /// Stores an edit for one widget in the active preset. The stock rectangle is copied
    /// first, so an edit never leaks into another preset or into the shipped default.
    /// </summary>
    private void EditPlacement(WidgetDefinition widget, Action<WidgetPlacement> edit)
    {
        var layout = _panel.Prefs.Layout;
        var copy = layout.PlacementFor(widget).Copy();
        edit(copy);
        layout.SetEdit(layout.Preset, widget.Descriptor.Id, copy);
    }

    /// <summary>
    /// Reads the keep-clear field: zones of x,y,w,h separated by semicolons. Anything that
    /// does not parse is dropped rather than thrown, and an empty field means "no zones",
    /// so the field can never leave the panel in a state it cannot read back.
    /// </summary>
    internal static List<KeepClearZone> ParseKeepClear(string text)
    {
        var zones = new List<KeepClearZone>();
        foreach (var chunk in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = chunk.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 4) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) continue;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) continue;
            if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)) continue;
            if (w <= 0 || h <= 0) continue;
            zones.Add(new KeepClearZone { X = x, Y = y, W = w, H = h });
        }
        return zones;
    }

#if SOUNDCOREDESK
    private void OpenSoundcoreDesk()
    {
        bool ok = SoundcoreDeskLocator.Open(out var message);
        Log.Event("earbuds", "settings: " + message);
        SetStatus(message);
    }
#endif

    private static string Version =>
        typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    // ---------------- window chrome ----------------

    /// <summary>The stock title bar is light on a dark window; ask DWM for the one that matches.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.SetDarkTitleBar(this, !Theme.IsLight(_panel.Prefs.Theme));
    }

    // ---------------- typed field helpers ----------------

    private Field Text(string label, string help, Func<string> get, Action<string> set) =>
        new() { Label = label, Help = help, Kind = FieldKind.Text, Get = () => get(), Set = v => set(v as string ?? "") };

    private Field Secret(string label, string help, Func<string> get, Action<string> set) =>
        new() { Label = label, Help = help, Kind = FieldKind.Secret, Get = () => get(), Set = v => set(v as string ?? "") };

    private Field Number(string label, string help, Func<double> get, Action<double> set) =>
        new() { Label = label, Help = help, Kind = FieldKind.Number, Get = () => get(), Set = v => set(v is double d ? d : 0) };

    private Field Toggle(string label, string help, Func<bool> get, Action<bool> set) =>
        new() { Label = label, Help = help, Kind = FieldKind.Toggle, Get = () => get(), Set = v => set(v is true) };

    private Field Choice(string label, string help, string[] choices, Func<string> get, Action<string> set) =>
        new() { Label = label, Help = help, Kind = FieldKind.Choice, Choices = choices, Get = () => get(), Set = v => set(v as string ?? choices[0]) };

    /// <summary>A row whose control is built by the page itself; used for the dependency rows.</summary>
    private static Field Custom(string label, string help, Func<FrameworkElement> build) =>
        new() { Label = label, Help = help, Kind = FieldKind.Custom, BuildControl = build };

    /// <summary>
    /// A dependency: what it looks like now, and one button that installs it. The install runs
    /// off the UI thread and reports to the status line, so a slow pip or winget run cannot
    /// freeze the window.
    /// </summary>
    private Func<FrameworkElement> Dependency(
        Func<ToolCheck> check,
        Func<Action<string>, Task<ToolCheck>> install,
        string action = "Install")
    {
        return () =>
        {
            var state = new TextBlock
            {
                FontSize = 11,
                Foreground = (Brush)FindResource("DimBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                MaxWidth = 250,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var button = new Button
            {
                Style = (Style)FindResource("PillButton"),
                Content = action,
                MinWidth = 74,
            };

            void Recheck()
            {
                ToolCheck now;
                try { now = check(); } catch (Exception ex) { now = new ToolCheck(false, ex.Message); }
                state.Text = now.Detail;
                state.ToolTip = now.Detail;
                state.Foreground = (Brush)FindResource(now.Ok ? "GoodTextBrush" : "DimBrush");
                button.Content = now.Ok ? "Update" : action;
            }
            Recheck();

            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                button.Content = "Working...";
                try
                {
                    var result = await install(message => SetStatus(message));
                    SetStatus((result.Ok ? "" : "Failed: ") + result.Detail);
                }
                catch (Exception ex) { SetStatus("Failed: " + ex.Message); }
                finally { button.IsEnabled = true; Recheck(); }
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(state);
            row.Children.Add(button);
            return row;
        };
    }

    private string ToolInstallFolder =>
        TodoSetup.FindTool(_panel.Prefs.Todo.ToolFolder) ?? TodoSetup.DefaultFolder;

    private Func<FrameworkElement> ToolRow() => Dependency(
        () => TodoSetup.Tool(_panel.Prefs.Todo.ToolFolder),
        report => TodoSetup.InstallToolAsync(ToolInstallFolder, report, CancellationToken.None));

    private Func<FrameworkElement> PythonDepRow() => Dependency(
        () => TodoSetup.Python().Check,
        report => TodoSetup.InstallPythonAsync(report, CancellationToken.None));

    private Func<FrameworkElement> CryptoDepRow() => Dependency(
        () => TodoSetup.Cryptography(),
        report => TodoSetup.InstallCryptographyAsync(report, CancellationToken.None));

    private Func<FrameworkElement> CloudflaredDepRow() => Dependency(
        () => TodoSetup.Cloudflared(),
        report => TodoSetup.InstallCloudflaredAsync(report, CancellationToken.None));

    /// <summary>The tool's local server: check it, start it, open the phone web UI.</summary>
    private Func<FrameworkElement> ServerRow() => () =>
    {
        var state = new TextBlock
        {
            Text = "not checked",
            FontSize = 11,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            MaxWidth = 190,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        Button Make(string text) => new()
        {
            Style = (Style)FindResource("PillButton"),
            Content = text,
            Margin = new Thickness(4, 0, 0, 0),
            MinWidth = 58,
        };

        var check = Make("Check");
        var start = Make("Start");
        var open = Make("Open");

        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            try
            {
                var now = await TodoSetup.ServerAsync(CancellationToken.None);
                state.Text = now.Detail;
                state.Foreground = (Brush)FindResource(now.Ok ? "GoodTextBrush" : "DimBrush");
                SetStatus(now.Detail);
            }
            catch (Exception ex) { SetStatus("Failed: " + ex.Message); }
            finally { check.IsEnabled = true; }
        };

        start.Click += (_, _) =>
        {
            var result = TodoSetup.StartServer(_panel.Prefs.Todo.ToolFolder);
            state.Text = result.Detail;
            SetStatus(result.Detail);
        };

        open.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "http://127.0.0.1:8420",
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(state);
        row.Children.Add(check);
        row.Children.Add(start);
        row.Children.Add(open);
        return row;
    };

    private Field Action(string label, string help, Action act, string actionLabel = "") =>
        new() { Label = label, Help = help, Kind = FieldKind.Action, Act = act, ActionLabel = actionLabel };

    // ---------------- rendering ----------------

    /// <summary>
    /// Filters every page at once by label or help text. The result is a real page, so a
    /// hit is edited exactly as it would be on its own page - the same getter and setter,
    /// not a copy of the value.
    /// </summary>
    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = searchBox.Text.Trim();
        if (query.Length == 0)
        {
            if (nav.SelectedIndex >= 0) Render(_pages[nav.SelectedIndex]);
            return;
        }

        var results = new Page { Title = "Search: " + query };
        foreach (var page in _pages)
        {
            foreach (var field in page.Fields)
            {
                bool hit = field.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                           field.Help.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!hit) continue;
                results.Fields.Add(new Field
                {
                    Label = field.Label,
                    Help = "[" + page.Title + "] " + field.Help,
                    Kind = field.Kind,
                    Get = field.Get,
                    Set = field.Set,
                    Choices = field.Choices,
                    Act = field.Act,
                    ActionLabel = field.ActionLabel,
                });
            }
        }
        Render(results);
        SetStatus(results.Fields.Count == 0
            ? "Nothing matches " + query + "."
            : results.Fields.Count + " setting" + (results.Fields.Count == 1 ? "" : "s") + " match " + query + ".");
    }

    private Page? _shown;

    private void Render(Page page)
    {
        _shown = page;
        pageHost.Children.Clear();

        pageHost.Children.Add(new TextBlock
        {
            Text = page.Title,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 14),
        });

        foreach (var field in page.Fields)
            pageHost.Children.Add(BuildRow(field));

        // One motion system for page changes: a short fade with a small lift, and nothing
        // at all when Windows animations are off.
        Motion.FadeSlideIn(pageHost, Motion.Durations.Fast, 10);
    }

    /// <summary>Redraws the page after the values changed underneath it (revert, import).</summary>
    private void Rerender()
    {
        if (_shown is not null) Render(_shown);
    }

    /// <summary>Puts one row back. Shown only while the row differs from how it opened.</summary>
    private void RevertRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Field field }) return;
        try { field.Set(_openValues[field]); }
        catch (Exception ex) { SetStatus(field.Label + " could not be reverted: " + ex.Message); return; }
        Save();
        Rerender();
        SetStatus(field.Label + " is back to how it was.");
    }

    private FrameworkElement BuildRow(Field field)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
            MinWidth = 180,
        };
        labels.Children.Add(new TextBlock { Text = field.Label, FontSize = 13, FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrWhiteSpace(field.Help))
            labels.Children.Add(new TextBlock
            {
                Text = field.Help,
                FontSize = 10.5,
                Foreground = (Brush)FindResource("DimBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0),
                MaxWidth = 520,
            });
        grid.Children.Add(labels);

        if (IsChanged(field))
        {
            var revert = new Button
            {
                Content = "\u21BA",
                Tag = field,
                FontSize = 13,
                Padding = new Thickness(7, 1, 7, 1),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource("PillButton"),
                ToolTip = "Put this setting back to how it was when the window opened",
            };
            System.Windows.Automation.AutomationProperties.SetName(revert, "Revert " + field.Label);
            revert.Click += RevertRow_Click;
            Grid.SetColumn(revert, 1);
            grid.Children.Add(revert);
        }

        var control = BuildControl(field);
        // Never wider than its column can afford: a control that takes everything leaves
        // the label nothing, and the help text then wraps into a thousands-of-pixels column.
        control.MaxWidth = 420;
        Grid.SetColumn(control, 2);
        control.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(control);

        return new Border
        {
            Background = (Brush)FindResource("CardBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid,
        };
    }

    private FrameworkElement BuildControl(Field field)
    {
        switch (field.Kind)
        {
            case FieldKind.Toggle:
                {
                    var check = new CheckBox
                    {
                        Style = (Style)FindResource("Switch"),
                        IsChecked = field.Get() is bool on && on,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    check.Checked += (_, _) => Apply(field, true);
                    check.Unchecked += (_, _) => Apply(field, false);
                    return check;
                }
            case FieldKind.Choice:
                {
                    // A segmented control instead of a ComboBox: the stock WPF combo is light
                    // and cannot be made to fit with a few setters. It wraps, because a row of
                    // nine anchors must come back inside the column rather than squeeze the
                    // label next to it down to nothing.
                    var segments = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 420 };
                    var current = field.Get() as string ?? field.Choices.FirstOrDefault();
                    string group = "seg-" + field.Label;
                    foreach (var choice in field.Choices)
                    {
                        var segment = new RadioButton
                        {
                            Style = (Style)FindResource("Segment"),
                            Content = choice,
                            GroupName = group,
                            IsChecked = string.Equals(choice, current, StringComparison.OrdinalIgnoreCase),
                        };
                        segment.Checked += (_, _) => { if (segment.IsChecked == true) Apply(field, choice); };
                        segments.Children.Add(segment);
                    }
                    return segments;
                }
            case FieldKind.Custom:
                return field.BuildControl?.Invoke() ?? new StackPanel();
            case FieldKind.Action:
                {
                    bool informational = field.Label == "Version" || field.Label == "Licenses";
                    var button = new Button
                    {
                        Style = (Style)FindResource("PillButton"),
                        Content = field.ActionLabel.Length > 0 ? field.ActionLabel : (informational ? "Info" : "Open"),
                        Visibility = informational ? Visibility.Collapsed : Visibility.Visible,
                        MinWidth = 72,
                    };
                    System.Windows.Automation.AutomationProperties.SetName(button,
                        field.ActionLabel.Length > 0 ? field.ActionLabel : field.Label);
                    button.Click += (_, _) => field.Act?.Invoke();
                    return button;
                }
            default:
                {
                    var box = new TextBox
                    {
                        Style = (Style)FindResource("InputBox"),
                        Width = 260,
                        Text = FormatValue(field),
                    };
                    box.TextChanged += (_, _) => ApplyText(field, box.Text);
                    return box;
                }
        }
    }

    private static string FormatValue(Field field)
    {
        var value = field.Get();
        return field.Kind == FieldKind.Number && value is double d
            ? d.ToString("0.####", CultureInfo.CurrentCulture)
            : value?.ToString() ?? "";
    }

    private void ApplyText(Field field, string text)
    {
        if (field.Kind != FieldKind.Number)
        {
            Apply(field, text);
            return;
        }

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number))
            Apply(field, number);
        else
            SetStatus(field.Label + ": enter a number");
    }

    private void Apply(Field field, object value)
    {
        try
        {
            field.Set(value);
            SetStatus("Saved.");
            _saveTimer.Stop();
            _saveTimer.Start();
        }
        catch (Exception ex)
        {
            SetStatus(field.Label + " was not saved: " + ex.Message);
        }
    }

    private void Save()
    {
        try
        {
            _panel.Prefs.Save();
            var configError = _panel.SaveConfig();
            _panel.RefreshIntegrationState();
            _panel.ApplyLayout();
            _panel.ApplyPlacement();
            SetStatus(configError == null
                ? "Saved to " + AppData.Dir
                : "Preferences saved; placement needs a writable folder: " + configError);
        }
        catch (Exception ex)
        {
            SetStatus("Could not save: " + ex.Message);
        }
    }

    // ---------------- actions ----------------

    /// <summary>The Settings "Test" button for the reminder mailbox: one request, a count
    /// in the status line, and never a reminder title.</summary>
    private async Task TestRemindersAsync()
    {
        SetStatus("Checking the reminder mailbox...");
        try
        {
            var res = await RemindersClient.FetchAsync(_panel.Prefs.Reminders.Url, _panel.Prefs.RemindersToken, CancellationToken.None);
            SetStatus(res.Ok
                ? "Reminder mailbox answered: " + res.Items.Count + " item" + (res.Items.Count == 1 ? "" : "s") + " waiting."
                : "Reminder mailbox: " + res.Error);
        }
        catch (Exception ex)
        {
            SetStatus("Reminder mailbox: " + ex.Message);
        }
        _panel.RefreshIntegrationState();
    }

    private void SearchCity()
    {
        var stack = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Owner = this,
            Title = "Search a city",
            Width = 430,
            Height = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = this.Background,
            Foreground = this.Foreground,
            Content = stack,
        };

        stack.Children.Add(new TextBlock { Text = "City name", FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });
        var query = new TextBox { Style = (Style)FindResource("InputBox") };
        stack.Children.Add(query);

        var results = new ListBox
        {
            Height = 150,
            Margin = new Thickness(0, 10, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        stack.Children.Add(results);

        var search = new Button
        {
            Style = (Style)FindResource("PillButton"),
            Content = "Search",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
        };
        stack.Children.Add(search);

        List<GeoPlace> found = new();
        search.Click += async (_, _) =>
        {
            found = await WebInfo.SearchPlacesAsync(query.Text, _panel.Cts.Token);
            results.ItemsSource = found.Select(p => p.Label).ToList();
            SetStatus(found.Count == 0 ? "No place found." : found.Count + " place(s) - double-click one.");
        };

        results.MouseDoubleClick += (_, _) =>
        {
            int index = results.SelectedIndex;
            if (index < 0 || index >= found.Count) return;

            var place = found[index];
            _panel.Prefs.Weather.Name = place.Name;
            _panel.Prefs.Weather.Latitude = place.Latitude;
            _panel.Prefs.Weather.Longitude = place.Longitude;
            _panel.Prefs.Weather.TimeZone = place.TimeZone;
            _panel.Prefs.Weather.Enabled = true;
            Save();
            Render(_pages[0]);
            results.SelectedItem = null;
            SetStatus("Weather location set to " + place.Label + ".");
        };

        dialog.ShowDialog();
    }

    private void OpenFolder(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("Could not open the folder: " + ex.Message);
        }
    }

    private void SetStatus(string text) => statusText.Text = text;

    /// <summary>
    /// Copies what a support answer needs, and nothing that is private: the version, the
    /// OS, the monitor count and the last event lines (titles are already redacted by
    /// default). No paths inside the user profile beyond the data folder.
    /// </summary>
    private void CopyDiagnostics()
    {
        try
        {
            var lines = new List<string>
            {
                "Amberpane " + Version,
                Environment.OSVersion.VersionString ?? "unknown OS",
                "monitors=" + System.Windows.Forms.Screen.AllScreens.Length,
                "data=" + AppData.Dir,
                "",
            };
            if (File.Exists(Log.EventPath))
                lines.AddRange(File.ReadLines(Log.EventPath).TakeLast(20));
            System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, lines));
            SetStatus("Diagnostics copied to the clipboard.");
        }
        catch (Exception ex)
        {
            SetStatus("Could not copy diagnostics: " + ex.Message);
        }
    }

    /// <summary>Puts every row back to what it said when the window opened.</summary>
    private void Revert_Click(object sender, RoutedEventArgs e)
    {
        int restored = 0;
        foreach (var page in _pages)
            foreach (var field in page.Fields)
            {
                if (!IsChanged(field)) continue;
                try { field.Set(_openValues[field]); restored++; }
                catch { /* one row that refuses must not stop the rest */ }
            }
        Save();
        Rerender();
        SetStatus(restored == 0
            ? "Nothing to revert."
            : "Reverted " + restored + " change" + (restored == 1 ? "" : "s") + ".");
    }

    /// <summary>Writes both settings documents to one file the user chooses.</summary>
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = "amberpane-settings.json",
                Filter = "Amberpane settings (*.json)|*.json|All files (*.*)|*.*",
                DefaultExt = ".json",
            };
            if (dlg.ShowDialog(this) != true) return;

            var payload = new Dictionary<string, object> { ["prefs"] = _panel.Prefs, ["settings"] = _panel.Config };
            File.WriteAllText(dlg.FileName,
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            SetStatus("Exported to " + dlg.FileName + " (tokens stay out of the file).");
        }
        catch (Exception ex) { SetStatus("Export failed: " + ex.Message); }
    }

    /// <summary>Reads an exported file back and applies it to the running panel.</summary>
    private void Import_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            { Filter = "Amberpane settings (*.json)|*.json|All files (*.*)|*.*" };
            if (dlg.ShowDialog(this) != true) return;

            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            using var doc = JsonDocument.Parse(File.ReadAllText(dlg.FileName));
            int applied = 0;

            if (doc.RootElement.TryGetProperty("prefs", out var prefsElement))
            {
                var prefs = JsonSerializer.Deserialize<UserPrefs>(prefsElement.GetRawText(), opts);
                if (prefs is not null) { CopyInto(_panel.Prefs, prefs); applied++; }
            }
            if (doc.RootElement.TryGetProperty("settings", out var settingsElement))
            {
                var config = JsonSerializer.Deserialize<WidgetConfig>(settingsElement.GetRawText(), opts);
                if (config is not null) { CopyInto(_panel.Config, config); applied++; }
            }
            if (applied == 0) { SetStatus("That file holds no Amberpane settings."); return; }

            _panel.Prefs.Save();
            var error = _panel.SaveConfig();
            _panel.RefreshIntegrationState();
            _panel.ApplyLayout();
            _panel.ApplyPlacement();
            Rerender();
            SetStatus(error is null
                ? "Imported and applied."
                : "Imported; the placement could not be saved: " + error);
        }
        catch (Exception ex) { SetStatus("Import failed: " + ex.Message); }
    }

    /// <summary>
    /// Copies an imported document onto the objects the panel is already holding, so the
    /// change is live rather than waiting for a restart. Properties only - the panel's
    /// own bookkeeping is never touched.
    /// </summary>
    internal static void CopyInto(object target, object source)
    {
        foreach (var property in source.GetType().GetProperties())
        {
            if (!property.CanRead || !property.CanWrite) continue;
            if (property.GetIndexParameters().Length > 0) continue;
            try { property.SetValue(target, property.GetValue(source)); }
            catch { /* a property that will not take the value must not fail the import */ }
        }
    }

    private void DataFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(AppData.Dir);

    internal const string ProjectUrl = "https://github.com/luuucciiffeerr/Amberpane";
    internal const string NectarForkUrl = "https://github.com/luuucciiffeerr/nectarlink";

    /// <summary>
    /// Opens a link, except in demo and safe mode, which promise no side effects at all -
    /// the same rule the panel's NectarLink button follows.
    /// </summary>
    private void OpenUrl(string url)
    {
        if (App.NetworkOff) { SetStatus("Demo/safe mode: not opening a browser."); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("Could not open the browser: " + ex.Message);
        }
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
