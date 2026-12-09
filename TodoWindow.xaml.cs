using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Amberpane;

/// <summary>
/// The expanded to-do panel: the task list the tool shows in a terminal, with the same
/// operations. It reads and writes the tool's own file, so the CLI and this window are
/// never out of step and there is no service to start. Nested tags are drawn read-only,
/// because the tool's API cannot address a task inside one.
/// </summary>
public partial class TodoWindow : Window
{
    private TodoDocument _doc = new();
    private bool _showAll;
    private string _search = "";
    private TodoItem? _editing;

    /// <summary>
    /// True when the panel is on the dark palette, so the title bar matches the window under
    /// it. Set by whoever opens the window; it defaults to dark, which is the shipped theme.
    /// </summary>
    internal bool DarkChrome { get; set; } = true;

    /// <summary>The stock title bar is light on a dark window; ask DWM for the one that matches.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.SetDarkTitleBar(this, DarkChrome);
    }

    public TodoWindow()
    {
        InitializeComponent();

        // A 800 unit window is taller than a 768 px screen at 150 % scaling.
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(560, work.Width - 80));
        Height = Math.Min(Height, Math.Max(440, work.Height - 80));

        Refresh();
        Loaded += (_, _) => addBox.Focus();
    }

    /// <summary>Paints the window into a PNG. Used by `--todo-shot` for the docs.</summary>
    public void CaptureTo(string path) => Capture.ToPng(this, path);

    // ---------------- reading and drawing ----------------

    private void Refresh()
    {
        _doc = Todo.Load();
        Render();
    }

    private void Render()
    {
        todoHost.Children.Clear();

        summaryText.Text = _doc.Usable ? _doc.Summary : "could not be read";
        btnClear.IsEnabled = _doc.Usable && _doc.Done > 0;
        btnAdd.IsEnabled = _doc.Usable;
        addBox.IsEnabled = _doc.Usable;

        if (!_doc.Usable)
        {
            todoHost.Children.Add(Note(_doc.Error, warn: true));
            return;
        }

        if (_doc.Missing)
        {
            todoHost.Children.Add(Note(
                "No to-do file yet. The first task you add is written to the tool's own file, " +
                "so the CLI picks it up. Nothing else has to be installed for this panel.", false));
            return;
        }

        int shown = 0;
        foreach (var group in _doc.Groups)
        {
            var tasks = group.Tasks.Where(Visible).ToList();
            if (tasks.Count == 0) continue;
            shown += tasks.Count;
            todoHost.Children.Add(BuildGroup(group, tasks));
        }

        if (shown == 0)
        {
            todoHost.Children.Add(Note(_search.Length > 0
                ? "Nothing matches \u201c" + _search + "\u201d."
                : _doc.Empty
                    ? "The list is empty. Add a task above."
                    : "Nothing open. Switch to All to see the finished tasks.", false));
        }
    }

    private bool Visible(TodoItem item)
    {
        if (!_showAll && item.Done) return false;
        if (_search.Length == 0) return true;
        return item.Text.Contains(_search, StringComparison.CurrentCultureIgnoreCase)
            || item.Tag.Contains(_search, StringComparison.CurrentCultureIgnoreCase);
    }

    private FrameworkElement BuildGroup(TodoGroup group, List<TodoItem> tasks)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 2) };

        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = group.Path.Length == 0 ? "Inbox" : "#" + string.Join(" / ", group.Path),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(group.Path.Length == 0 ? "TextBrush" : "AccentBrush"),
        };
        head.Children.Add(label);

        var count = new TextBlock
        {
            Text = group.Tasks.Count == 0
                ? "   (empty)"
                : "   " + group.Open + " open / " + group.Tasks.Count,
            FontSize = 10.5,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(count, 1);
        head.Children.Add(count);

        if (group.Nested)
        {
            var ro = new TextBlock
            {
                Text = "   read-only here - the tool only edits top-level tags from its API",
                FontSize = 10,
                Foreground = (Brush)FindResource("DimBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(ro, 1);
            ro.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(ro);
        }

        stack.Children.Add(head);
        foreach (var task in tasks) stack.Children.Add(BuildTask(task, group));
        return stack;
    }

    private FrameworkElement BuildTask(TodoItem item, TodoGroup group)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("CardBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 5),
            Opacity = item.Done ? 0.62 : 1.0,
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tick = new Button
        {
            Style = (Style)FindResource("PillButton"),
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            // Hollow when open, filled with the fill accent when done: the shape says the
            // state before the colour does, which is also what a colour-blind reader needs.
            Background = item.Done ? (Brush)FindResource("AccentFillBrush") : Brushes.Transparent,
            BorderBrush = item.Done ? (Brush)FindResource("AccentFillBrush") : (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1.5),
            Foreground = item.Done
                ? new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A))
                : (Brush)FindResource("DimBrush"),
            Content = new TextBlock
            {
                Text = item.Done ? "\uE73E" : "",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            ToolTip = item.Done ? "Mark as not done" : "Mark as done",
        };
        AutomationProperties.SetName(tick, (item.Done ? "Mark not done: " : "Mark done: ") + item.Text);
        if (!group.Nested) tick.Click += (_, _) => Toggle(item);
        else tick.IsEnabled = false;
        grid.Children.Add(tick);

        var text = new TextBlock
        {
            Text = item.Text,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(item.Done ? "DimBrush" : "TextBrush"),
            TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var meta = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        if (item.Priority.Length > 0)
        {
            meta.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 1, 6, 1),
                Background = (Brush)FindResource(item.Priority == "1" ? "RedBrush" : "YellowBrush"),
                Child = new TextBlock
                {
                    Text = "!" + item.Priority,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x0A)),
                },
            });
        }

        if (item.Due.Length > 0)
        {
            var (label, urgency) = Todo.DueLabel(item.Due, DateTime.Today);
            meta.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(urgency switch
                {
                    TodoUrgency.Overdue => "BadTextBrush",
                    TodoUrgency.Soon => "WarnTextBrush",
                    _ => "DimBrush",
                }),
            });
        }
        Grid.SetColumn(meta, 2);
        grid.Children.Add(meta);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        if (!group.Nested)
        {
            actions.Children.Add(MiniGlyph("\uE70F", "Edit this task", () => BeginEdit(item)));
            actions.Children.Add(MiniGlyph("\uE74D", "Delete this task", () => Delete(item)));
        }
        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);

        card.Child = grid;
        return card;
    }

    private Button MiniGlyph(string glyph, string tip, Action act)
    {
        var button = new Button
        {
            Style = (Style)FindResource("MiniButton"),
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10.5,
                Foreground = (Brush)FindResource("DimBrush"),
            },
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = tip,
        };
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => act();
        return button;
    }

    private FrameworkElement Note(string message, bool warn)
    {
        return new Border
        {
            Background = (Brush)FindResource("CardBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new TextBlock
            {
                Text = message,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource(warn ? "WarnTextBrush" : "DimBrush"),
            },
        };
    }

    // ---------------- actions ----------------

    private void Toggle(TodoItem item)
    {
        if (!Todo.SetDone(item.Path, item.Index, !item.Done, item.Text)) SetStatus(Todo.LastError, warn: true);
        else SetStatus(item.Done ? "Marked not done." : "Done.");
        Refresh();
    }

    private void Delete(TodoItem item)
    {
        if (!Todo.Delete(item.Path, item.Index, item.Text)) { SetStatus(Todo.LastError, warn: true); Refresh(); return; }
        SetStatus("Removed \u201c" + item.Text + "\u201d.");
        Refresh();
    }

    private void AddTask()
    {
        var parsed = Todo.ParseInput(addBox.Text);
        if (parsed.Text.Length == 0) { SetStatus("Type a task first.", warn: true); return; }

        if (!Todo.Add(parsed.Text, parsed.Priority, parsed.Due, parsed.Tags, DateTime.Today))
        {
            SetStatus(Todo.LastError, warn: true);
            return;
        }

        string where = parsed.Tags.Length == 0 ? "" : " to #" + string.Join(" / ", parsed.Tags);
        SetStatus("Added \u201c" + parsed.Text + "\u201d" + where + ".");
        addBox.Clear();
        Refresh();
        addBox.Focus();
    }

    private void BeginEdit(TodoItem item)
    {
        _editing = item;
        editBox.Text = Compose(item);
        editBar.Visibility = Visibility.Visible;
        editBox.Focus();
        editBox.SelectAll();
        SetStatus("Editing \u201c" + item.Text + "\u201d.");
    }

    private static string Compose(TodoItem item)
    {
        var parts = new List<string> { item.Text };
        if (item.Priority.Length > 0) parts.Add("!" + item.Priority);
        if (item.Due.Length > 0) parts.Add("@" + item.Due);
        return string.Join(' ', parts);
    }

    private void SaveEdit()
    {
        if (_editing is null) { CancelEdit(); return; }
        var parsed = Todo.ParseInput(editBox.Text);
        if (parsed.Text.Length == 0) { SetStatus("A task needs some text.", warn: true); return; }

        bool ok = Todo.Update(_editing.Path, _editing.Index, parsed.Text, parsed.Priority, parsed.Due, _editing.Text);
        SetStatus(ok ? "Saved." : Todo.LastError, warn: !ok);
        CancelEdit();
        Refresh();
    }

    private void CancelEdit()
    {
        _editing = null;
        editBar.Visibility = Visibility.Collapsed;
        editBox.Clear();
    }

    private void SetStatus(string message, bool warn = false)
    {
        statusText.Text = message;
        statusText.Foreground = (Brush)FindResource(warn ? "BadTextBrush" : "DimBrush");
    }

    // ---------------- events ----------------

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Refresh();
        SetStatus("Read " + Todo.FilePath);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AddTask();

    private void AddBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddTask(); e.Handled = true; }
    }

    private void EditBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { SaveEdit(); e.Handled = true; }
        else if (e.Key == Key.Escape) { CancelEdit(); e.Handled = true; }
    }

    private void SaveEdit_Click(object sender, RoutedEventArgs e) => SaveEdit();

    private void CancelEdit_Click(object sender, RoutedEventArgs e) => CancelEdit();

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _showAll = segAll?.IsChecked == true;
        Render();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _search = searchBox.Text.Trim();
        Render();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        int removed = Todo.ClearCompleted();
        SetStatus(removed == 0
            ? "Nothing to clear."
            : "Removed " + removed + " finished task" + (removed == 1 ? "" : "s") + ".");
        Refresh();
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Todo.Folder);
            Process.Start(new ProcessStartInfo { FileName = Todo.Folder, UseShellExecute = true });
            SetStatus(Todo.Folder);
        }
        catch (Exception ex) { SetStatus(ex.Message, warn: true); }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
        => ((App)Application.Current).OpenSettings("To-do");

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
