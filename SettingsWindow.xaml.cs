using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    private enum FieldKind { Toggle, Text, Secret, Number, Choice, Action }

    private sealed class Field
    {
        public string Label = "";
        public string Help = "";
        public FieldKind Kind;
        public Func<object?> Get = () => null;
        public Action<object?> Set = _ => { };
        public string[] Choices = Array.Empty<string>();
        public Action? Act;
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

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };

        BuildPages();
        nav.ItemsSource = _pages.Select(p => p.Glyph + "   " + p.Title).ToList();
        nav.SelectionChanged += (_, _) => { if (nav.SelectedIndex >= 0) Render(_pages[nav.SelectedIndex]); };
        nav.SelectedIndex = 0;
        SetStatus("Changes apply immediately.");
    }

    // ---------------- pages ----------------

    private void BuildPages()
    {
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
                    SearchCity),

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

                Text("AI usage URL", "claude-monitor compatible /export/all endpoint. Empty keeps the card off.",
                    () => _panel.Prefs.ClaudeMonitorUrl, v => _panel.Prefs.ClaudeMonitorUrl = v),
                Secret("AI usage token", "Shared secret for a hosted monitor.",
                    () => _panel.Prefs.ClaudeMonitorToken, v => _panel.Prefs.ClaudeMonitorToken = v),
                Text("AI usage status file", "Optional fallback: a status.json on this PC.",
                    () => _panel.Prefs.ClaudeStatusPath, v => _panel.Prefs.ClaudeStatusPath = v),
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
                Toggle("Fill the monitor's work area", "Wallpaper mode: never covers the taskbar or a dock.",
                    () => _panel.Config.FillMonitor, v => _panel.Config.FillMonitor = v),
                Number("Width", "Only used when fill is off.",
                    () => _panel.Config.Width, v => _panel.Config.Width = v),
                Number("Height", "Only used when fill is off.",
                    () => _panel.Config.Height, v => _panel.Config.Height = v),
                Number("Margin", "Gap around a fixed-size window.",
                    () => _panel.Config.Margin, v => _panel.Config.Margin = v),
                Toggle("Always on top", "Off is the wallpaper behaviour; the tray menu toggles it live.",
                    () => _panel.Config.Topmost, v => _panel.Config.Topmost = v),
            },
        });

        _pages.Add(new Page
        {
            Title = "Appearance",
            Glyph = "\uE790",
            Fields =
            {
                Choice("Secondary calendar", "Gregorian and ISO week are always shown; Persian adds the Solar Hijri date and strip.",
                    new[] { "none", "persian" },
                    () => _panel.Prefs.Calendar.Secondary,
                    v => { _panel.Prefs.Calendar.Secondary = v; _panel.RefreshCalendar(); }),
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
                Action("Data folder", AppData.Dir, () => OpenFolder(AppData.Dir)),
                Action("Licenses", "MIT. Data: Open-Meteo, LRCLIB, frankfurter.dev, tgju (unofficial feed).",
                    () => { }),
            },
        });
    }

    private static string Version =>
        typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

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

    private Field Action(string label, string help, Action act) =>
        new() { Label = label, Help = help, Kind = FieldKind.Action, Act = act };

    // ---------------- rendering ----------------

    private void Render(Page page)
    {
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
    }

    private FrameworkElement BuildRow(Field field)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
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

        var control = BuildControl(field);
        Grid.SetColumn(control, 1);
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
                    IsChecked = field.Get() is bool on && on,
                    MinWidth = 24,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                check.Checked += (_, _) => Apply(field, true);
                check.Unchecked += (_, _) => Apply(field, false);
                return check;
            }
            case FieldKind.Choice:
            {
                var combo = new ComboBox { Width = 200, ItemsSource = field.Choices };
                combo.SelectedItem = field.Get() as string ?? field.Choices.FirstOrDefault();
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is string choice) Apply(field, choice);
                };
                return combo;
            }
            case FieldKind.Action:
            {
                bool informational = field.Label == "Version" || field.Label == "Licenses";
                var button = new Button
                {
                    Style = (Style)FindResource("PillButton"),
                    Content = informational ? "Info" : "Open",
                    Visibility = informational ? Visibility.Collapsed : Visibility.Visible,
                    MinWidth = 72,
                };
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

    private void DataFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(AppData.Dir);

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
