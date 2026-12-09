using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Amberpane;

/// <summary>
/// The first-run connection checklist: what is actually missing between this panel and the
/// phone, checked live rather than assumed, with a button that fixes or explains each line.
///
/// It is the answer to an offline card with no explanation - the panel already knows how to
/// degrade honestly, and this says what would make it stop degrading. Shown once on a first
/// run where something is missing, and re-runnable from Settings -> Integrations for as
/// long as it is useful.
/// </summary>
public partial class MainWindow
{
    private bool _checklistBusy;

    /// <summary>Opens the checklist over the panel (first run, or Settings -> Integrations).</summary>
    internal async void ShowConnectionChecklist(string? title = null)
    {
        if (connectOverlay.Visibility == Visibility.Visible)
        {
            await RefreshConnectionChecklistAsync();
            return;
        }

        connectTitle.Text = string.IsNullOrWhiteSpace(title) ? "Connecting to NectarLink" : title;
        connectOverlay.Visibility = Visibility.Visible;
        Motion.FadeSlideIn(connectOverlay, Motion.Durations.Normal, 8);
        await RefreshConnectionChecklistAsync();
    }

    private void ConnectClose_Click(object sender, RoutedEventArgs e)
    {
        connectOverlay.Visibility = Visibility.Collapsed;
        if (!Prefs.ConnectionChecklistSeen)
        {
            Prefs.ConnectionChecklistSeen = true;
            Prefs.Save();
        }
    }

    private async void ConnectRetry_Click(object sender, RoutedEventArgs e) =>
        await RefreshConnectionChecklistAsync();

    private void ConnectNectar_Click(object sender, RoutedEventArgs e)
    {
        bool ok = NectarLocator.Open(out var message);
        Log.Event("nectar", "checklist: " + message);
        Toast(message);
        if (ok) _ = RefreshConnectionChecklistAsync();
    }

    /// <summary>Runs every check against the real state and redraws the list.</summary>
    private async Task RefreshConnectionChecklistAsync()
    {
        if (_checklistBusy) return;
        _checklistBusy = true;
        try
        {
            connectList.Children.Clear();
            Log.Event("nectar", "checklist: agentReady=" + Nectar.AgentReady
                + " localReady=" + Nectar.LocalReady + " note=" + Nectar.Note);

            var exe = NectarLocator.FindExecutable();
            AddCheck("NectarLink installed", exe is not null,
                exe ?? "Not found on this PC.",
                exe is null ? "Get it" : null,
                OpenNectarReleases);

            bool running = false;
            try { running = Process.GetProcessesByName("nectarlink-desktop").Length > 0; }
            catch { /* cannot enumerate: report as not running rather than crash */ }
            AddCheck("NectarLink running", running,
                running ? "The desktop app is up."
                        : "Start it - the panel talks to it over loopback only.",
                running ? null : "Open it",
                () => ConnectNectar_Click(this, new RoutedEventArgs()));

            AddCheck("Agent token found", Nectar.AgentReady,
                Nectar.AgentReady
                    ? "Token and port read from NectarLink's own data folder."
                    : string.IsNullOrWhiteSpace(Nectar.Note)
                        ? "No token yet. Create one in NectarLink, then re-check."
                        : Nectar.Note,
                Nectar.AgentReady ? null : "Open it",
                () => ConnectNectar_Click(this, new RoutedEventArgs()));

            ApiResult status;
            try { status = await Nectar.GetStatusAsync(CancellationToken.None).ConfigureAwait(true); }
            catch (Exception ex) { status = new ApiResult { Code = "THREW", Message = ex.Message }; }

            AddCheck("Local automation API", status.Ok,
                status.Ok
                    ? "Answered /v2/status" + (Nectar.AgentVersion is null ? "." : " (version " + Nectar.AgentVersion + ").")
                    : status.Explain,
                null, null);

            var phone = ForegroundPhone;
            AddCheck("Phone paired and online", phone?.Online == true,
                phone is null
                    ? "No phone has reported yet."
                    : phone.Online
                        ? phone.Name + " is online."
                        : phone.Name + " is offline - open NectarLink and check the pairing.",
                null, null);

            int missing = 0;
            foreach (UIElement child in connectList.Children)
                if (child is Border { Tag: false }) missing++;

            connectIntro.Text = missing == 0
                ? "Everything the phone half needs is in place. The PC half works either way."
                : missing + " of 5 need attention before notifications, chat and toggles work. "
                  + "The PC half of the panel works with none of this.";
        }
        finally
        {
            _checklistBusy = false;
        }
    }

    private static void OpenNectarReleases()
    {
        if (App.NetworkOff) return;   // demo/safe mode: never open a browser
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/thtbee/nectarlink/releases")
            { UseShellExecute = true });
        }
        catch { /* a browser that will not open is not a checklist failure */ }
    }

    /// <summary>One line: a mark, the name, why, and a button when one can fix it.</summary>
    private void AddCheck(string title, bool ok, string detail, string? actionLabel, Action? action)
    {
        var mark = new TextBlock
        {
            Text = ok ? "\u2713" : "\u2020",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(ok ? "GreenBrush" : "YellowBrush"),
            Width = 22,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
        });
        lines.Children.Add(new TextBlock
        {
            Text = detail,
            FontSize = 10.5,
            Foreground = (Brush)FindResource("DimBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(mark, 0);
        Grid.SetColumn(lines, 1);
        grid.Children.Add(mark);
        grid.Children.Add(lines);

        if (actionLabel is not null && action is not null)
        {
            var button = new Button
            {
                Content = actionLabel,
                Style = (Style)FindResource("MiniButton"),
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            button.Click += (_, _) => action();
            Grid.SetColumn(button, 2);
            grid.Children.Add(button);
        }

        // Tag carries the result so the summary can count the misses without a second list.
        connectList.Children.Add(new Border
        {
            Tag = ok,
            Background = (Brush)FindResource("CardBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid,
        });
    }
}
