using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Amberpane;

/// <summary>
/// `--dump-layout [file]` writes every card rectangle (device-independent pixels) and
/// the live palette to JSON, then keeps running. Two uses: the Classic preset is
/// generated from this file, and a layout change becomes a reviewable diff instead of
/// a memory. It reads only; it never moves or restyles anything.
/// </summary>
internal static class LayoutDump
{
    /// <summary>The path from the command line, or null when the flag is absent.</summary>
    public static string? RequestedPath()
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--dump-layout", StringComparison.OrdinalIgnoreCase)) continue;
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                return args[i + 1];
            return Path.Combine(AppContext.BaseDirectory, "layout.json");
        }
        return null;
    }

    public static void ScheduleIfRequested(Window window)
    {
        var path = RequestedPath();
        if (path == null) return;

        // ContextIdle runs after measure/arrange, the palette pass and the aurora setup,
        // so the rectangles are the ones the user actually sees.
        window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            try
            {
                Write(window, path);
                Log.Write("layout dumped to " + Path.GetFullPath(path));
            }
            catch (Exception ex)
            {
                Log.Write("layout dump failed: " + ex.Message);
            }
        }));
    }

    private static void Write(Window window, string path)
    {
        var cardStyle = window.TryFindResource("Card") as Style;
        var innerStyle = window.TryFindResource("InnerCard") as Style;

        var cards = new List<object>();
        var named = new List<object>();
        int cardIndex = 0;

        void Visit(DependencyObject node, string pathName)
        {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                var fe = child as FrameworkElement;

                if (fe is Border border && (border.Style == cardStyle || border.Style == innerStyle))
                {
                    var r = RectOf(border, window);
                    cards.Add(new
                    {
                        index = cardIndex++,
                        kind = border.Style == cardStyle ? "card" : "inner",
                        path = pathName + "/" + (string.IsNullOrEmpty(border.Name) ? "border" : border.Name),
                        x = Round(r.X),
                        y = Round(r.Y),
                        w = Round(r.Width),
                        h = Round(r.Height),
                    });
                }

                if (fe != null && !string.IsNullOrEmpty(fe.Name))
                {
                    var r = RectOf(fe, window);
                    named.Add(new
                    {
                        name = fe.Name,
                        type = fe.GetType().Name,
                        x = Round(r.X),
                        y = Round(r.Y),
                        w = Round(r.Width),
                        h = Round(r.Height),
                        visible = fe.Visibility == Visibility.Visible,
                    });
                }

                Visit(child, pathName + "/" + (fe?.GetType().Name ?? "node"));
            }
        }

        Visit(window, "");

        var palette = new Dictionary<string, string>();
        foreach (var key in new[]
                 {
                     "BgBrush", "SurfaceBrush", "CardBrush", "CardAltBrush", "ChipBrush",
                     "LineBrush", "LineSoftBrush", "AccentBrush", "TextBrush", "DimBrush",
                 })
        {
            if (window.TryFindResource(key) is SolidColorBrush brush)
                palette[key] = "#" + brush.Color.R.ToString("X2") + brush.Color.G.ToString("X2") + brush.Color.B.ToString("X2");
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        var document = new
        {
            schema = "amberpane/layout@1",
            captured = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            window = new
            {
                width = Round(window.Width),
                height = Round(window.Height),
                left = Round(window.Left),
                top = Round(window.Top),
                dpiScale = Math.Round(dpi.DpiScaleX, 3),
            },
            palette,
            cards,
            named,
        };

        var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        File.WriteAllText(path, json);
    }

    private static Rect RectOf(FrameworkElement element, Visual ancestor)
    {
        try
        {
            var transform = element.TransformToAncestor(ancestor);
            return transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }
        catch
        {
            return new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        }
    }

    private static double Round(double value) => Math.Round(value, 1);
}
