using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Amberpane;

/// <summary>
/// Reminder interrupts: fired reminders arrive from the Telegram bot's read-only mailbox
/// and appear as bottom-of-screen cards that stack upward. Each card shows the reminder
/// title, its time and a tick button that erases it. Nothing here lives in the layout
/// catalogue or in any preset, so no space is reserved on the panel, and no timer ever
/// removes a card: it stays until ticked (across restarts too).
/// </summary>
public partial class MainWindow
{
    private ReminderStore _reminderStore = new();
    private DateTime _lastReminderPoll = DateTime.MinValue;
    private int _reminderFailures;
    private bool _reminderOkLogged;

    private void InitReminders()
    {
        _reminderStore = ReminderStore.Load();
        foreach (var item in _reminderStore.Active)
            AddReminderCard(item, animate: false);
        UpdateRemindersVisibility();
    }

    /// <summary>The overlay is shown wherever the panel itself is shown: not while the
    /// window is parked as the island pill or reduced to the dock bar.</summary>
    private void UpdateRemindersVisibility()
    {
        bool panelShowing = Mode != WindowPlacement.Dock &&
                            (Mode != WindowPlacement.Island || _islandExpanded);
        bool any = _reminderStore.Active.Count > 0;
        if (remindersLayer is null) return;
        remindersLayer.Visibility = panelShowing && any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddReminderCard(ReminderItem item, bool animate)
    {
        var accent = (Brush)FindResource("AccentBrush");
        var text = (Brush)FindResource("TextBrush");
        var dim = (Brush)FindResource("DimBrush");

        // Left accent bar.
        var bar = new Border
        {
            Width = 4,
            CornerRadius = new CornerRadius(2),
            Background = accent,
            Margin = new Thickness(0, 2, 12, 2),
        };

        var title = new TextBlock
        {
            Text = item.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = text,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 56,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var when = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 0),
        };
        when.Children.Add(new TextBlock
        {
            Text = "\uE823",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 10.5,
            Foreground = dim,
            VerticalAlignment = VerticalAlignment.Center,
        });
        when.Children.Add(new TextBlock
        {
            Text = ReminderFormat.When(item),
            FontSize = 11,
            Foreground = dim,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(title);
        body.Children.Add(when);

        var tick = new Button
        {
            Style = (Style)FindResource("PillButton"),
            Content = "\uE73E",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A)),
            Background = (Brush)FindResource("AccentFillBrush"),
            BorderBrush = Brushes.Transparent,
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Done \u2014 erase this reminder",
        };
        AutomationProperties.SetName(tick, "Dismiss reminder: " + item.Title);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(bar);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        Grid.SetColumn(tick, 2);
        grid.Children.Add(tick);

        var card = new Border
        {
            Width = 440,
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(14, 12, 10, 12),
            CornerRadius = new CornerRadius(16),
            Background = (Brush)FindResource("CardAltBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Tag = item.Id,
            Child = grid,
            // A soft drop shadow lifts the card off the panel behind it. RenderingBias is
            // Performance so the blur runs on the GPU; there are only as many shadows as
            // cards waiting to be ticked.
            Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = 0.45,
                Color = Colors.Black,
                RenderingBias = RenderingBias.Performance,
            },
        };
        tick.Click += (_, _) => DismissReminder(item.Id, card);

        remindersHost.Children.Add(card);
        if (animate) Motion.EnterFromBelow(card);
        UpdateRemindersVisibility();
    }

    private void DismissReminder(string id, Border card)
    {
        if (!_reminderStore.Dismiss(id)) { UpdateRemindersVisibility(); return; }
        _reminderStore.Save();
        Log.Event("reminders", "card ticked and erased");
        Motion.FadeOut(card, null, () =>
        {
            remindersHost.Children.Remove(card);
            UpdateRemindersVisibility();
        });
    }

    private void ApplyReminders(MailboxResult result)
    {
        if (!result.Ok)
        {
            _reminderFailures++;
            if (!_reminderOkLogged && _reminderFailures == 1)
                Log.Write("reminders: " + result.Error);
            return;
        }
        _reminderFailures = 0;
        if (!_reminderOkLogged)
        {
            _reminderOkLogged = true;
            Log.Write("reminders: mailbox reachable");
        }

        var added = _reminderStore.Apply(result.Items);
        if (added.Count == 0) return;
        _reminderStore.Save();
        foreach (var item in added) AddReminderCard(item, animate: true);
        // Count and IDs only: reminder titles stay out of logs, the same rule as notifications.
        Log.Event("reminders", "mailbox delivered " + added.Count + " card" + (added.Count == 1 ? "" : "s"));
    }

    /// <summary>
    /// Polls the mailbox on its own schedule. It is off when no URL is set and silent
    /// when the network is off; failures back off up to five minutes and never disturb
    /// any other panel.
    /// </summary>
    private async System.Threading.Tasks.Task RemindersStageAsync(System.Threading.CancellationToken ct)
    {
        if (App.NetworkOff) return;
        var cfg = Prefs.Reminders;
        if (!cfg.IsConfigured) return;

        double wait = cfg.EffectivePollSeconds;
        if (_reminderFailures > 0)
            wait = Math.Min(300, wait * Math.Pow(2, Math.Min(_reminderFailures, 4)));
        if ((DateTime.UtcNow - _lastReminderPoll).TotalSeconds < wait) return;
        _lastReminderPoll = DateTime.UtcNow;

        var result = await RemindersClient.FetchAsync(cfg.Url, Prefs.RemindersToken, ct).ConfigureAwait(false);
        Ui(() => ApplyReminders(result));
    }
}
