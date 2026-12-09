using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Amberpane;

/// <summary>Where one widget sits on the logical canvas, in logical units.</summary>
public sealed class WidgetPlacement
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public bool Enabled { get; set; } = true;
    public int Z { get; set; }

    public WidgetPlacement Copy() => new() { X = X, Y = Y, W = W, H = H, Enabled = Enabled, Z = Z };
}

/// <summary>
/// The layout choice. Which preset is active, plus the user's own edits to each preset.
/// Edits are stored per preset on purpose: picking another preset must not throw away work
/// done in this one (rule 10, be reversible).
/// </summary>
public sealed class LayoutPrefs
{
    public string Preset { get; set; } = LayoutPresets.Classic;

    /// <summary>preset id -> widget id -> the user's own placement for it.</summary>
    public Dictionary<string, Dictionary<string, WidgetPlacement>> Edits { get; set; } = new();

    public PresetDefinition ActivePreset =>
        LayoutPresets.Find(Preset) ?? LayoutPresets.ClassicDefinition;

    /// <summary>True when the preset is drawn on the canvas rather than the original grid.</summary>
    public bool UsesCanvas => ActivePreset.UsesCanvas;

    /// <summary>Stores one widget's placement for the given preset.</summary>
    public void SetEdit(string presetId, string widgetId, WidgetPlacement placement)
    {
        if (!Edits.TryGetValue(presetId, out var map))
        {
            map = new Dictionary<string, WidgetPlacement>(StringComparer.Ordinal);
            Edits[presetId] = map;
        }
        map[widgetId] = placement;
    }

    /// <summary>Removes every edit made in a preset, returning it to its stock layout.</summary>
    public void ClearEdits(string presetId) => Edits.Remove(presetId);

    /// <summary>
    /// The placement for a widget: the user's edit if there is one, otherwise the active
    /// preset's rectangle, otherwise the catalog default size at the origin.
    /// </summary>
    public WidgetPlacement PlacementFor(WidgetDefinition widget)
    {
        var preset = ActivePreset;
        var id = widget.Descriptor.Id;

        if (Edits.TryGetValue(preset.Id, out var map) &&
            map.TryGetValue(id, out var placed) &&
            placed.W > 0 && placed.H > 0)
            return placed;

        var i = IndexOf(widget);
        if (preset.Rects.TryGetValue(id, out var rect))
            return new WidgetPlacement
            {
                X = rect.X,
                Y = rect.Y,
                W = rect.W,
                H = rect.H,
                Enabled = preset.IsShownByDefault(id) && widget.Descriptor.EnabledByDefault,
                Z = i,
            };

        var size = widget.Descriptor.DefaultSize;
        return new WidgetPlacement
        {
            X = 0,
            Y = 0,
            W = size.Width,
            H = size.Height,
            Enabled = widget.Descriptor.EnabledByDefault,
            Z = i,
        };
    }

    private static int IndexOf(WidgetDefinition widget)
    {
        for (int i = 0; i < WidgetCatalog.All.Count; i++)
            if (ReferenceEquals(WidgetCatalog.All[i], widget)) return i;
        return 0;
    }
}

/// <summary>
/// Moves the existing card elements onto the canvas for a canvas preset and puts them back
/// for Classic. The original parent and index are remembered the first time a card moves,
/// so returning to Classic is exact rather than approximate.
/// </summary>
public sealed class LayoutEngine
{
    private readonly Dictionary<string, FrameworkElement> _elements = new();
    private readonly Dictionary<FrameworkElement, (Panel Parent, int Index, Thickness Margin)> _origin = new();
    private Canvas? _canvas;
    private Viewbox? _view;

    public bool IsCanvasMode { get; private set; }

    /// <summary>
    /// Binds the engine to the live visual tree. The resolver turns a catalog element name
    /// into the real control (the window's FindName in production, a dictionary in tests).
    /// </summary>
    public void Initialize(Func<string, FrameworkElement?> resolve, Canvas canvas, Viewbox view)
    {
        _canvas = canvas;
        _view = view;
        _elements.Clear();
        foreach (var widget in WidgetCatalog.All)
        {
            if (string.IsNullOrEmpty(widget.ElementName)) continue;
            if (resolve(widget.ElementName) is FrameworkElement element)
                _elements[widget.Descriptor.Id] = element;
        }
    }

    public void Apply(LayoutPrefs prefs)
    {
        if (_canvas is null || _view is null) return;
        if (prefs.UsesCanvas) Enter(prefs);
        else Leave();
        ApplyVisibility(prefs);
    }

    /// <summary>
    /// A widget turned off is hidden in every preset. The named cards are never hidden by
    /// any other code (checked when this was written), so this is the single authority on
    /// whether a widget is drawn.
    /// </summary>
    private void ApplyVisibility(LayoutPrefs prefs)
    {
        foreach (var widget in WidgetCatalog.All)
        {
            if (!_elements.TryGetValue(widget.Descriptor.Id, out var element)) continue;
            element.Visibility = prefs.PlacementFor(widget).Enabled
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void Enter(LayoutPrefs prefs)
    {
        IsCanvasMode = true;
        _view!.Visibility = Visibility.Visible;

        // Record every origin before moving anything: removing a control shifts the index of
        // every control still in that panel, so reading indices one by one records wrong ones.
        foreach (var widget in WidgetCatalog.All)
        {
            if (!_elements.TryGetValue(widget.Descriptor.Id, out var element)) continue;
            if (!_origin.ContainsKey(element) && element.Parent is Panel parent)
                _origin[element] = (parent, parent.Children.IndexOf(element), element.Margin);
        }

        foreach (var widget in WidgetCatalog.All)
        {
            if (!_elements.TryGetValue(widget.Descriptor.Id, out var element)) continue;
            var placement = prefs.PlacementFor(widget);

            if (element.Parent is Panel current) current.Children.Remove(element);
            if (!_canvas!.Children.Contains(element)) _canvas.Children.Add(element);

            // A grid margin is added to a canvas position, so a card that carries one (the
            // notification, calendar and pins cards do) would land 12 units low. The seeded
            // rectangles are the card's *rendered* rect, so drop the margin here and put the
            // original back on Leave.
            element.Margin = new Thickness(0);

            element.Width = Math.Max(widget.Descriptor.MinSize.Width, placement.W);
            element.Height = Math.Max(widget.Descriptor.MinSize.Height, placement.H);
            Canvas.SetLeft(element, placement.X);
            Canvas.SetTop(element, placement.Y);
            Panel.SetZIndex(element, placement.Z);
        }
    }

    private void Leave()
    {
        if (!IsCanvasMode) { _view!.Visibility = Visibility.Collapsed; return; }
        IsCanvasMode = false;

        // Detach everything first, then re-insert in original order. Inserting while the
        // others are still in place would shift each other's indices.
        var restore = new List<(FrameworkElement Element, Panel Parent, int Index, Thickness Margin)>();
        foreach (var (element, origin) in _origin)
        {
            _canvas!.Children.Remove(element);
            element.ClearValue(FrameworkElement.WidthProperty);
            element.ClearValue(FrameworkElement.HeightProperty);
            element.ClearValue(Canvas.LeftProperty);
            element.ClearValue(Canvas.TopProperty);
            element.Margin = origin.Margin;
            restore.Add((element, origin.Parent, origin.Index, origin.Margin));
        }
        _origin.Clear();

        foreach (var item in restore.OrderBy(r => r.Index))
            item.Parent.Children.Insert(Math.Clamp(item.Index, 0, item.Parent.Children.Count), item.Element);


        _view!.Visibility = Visibility.Collapsed;
    }
}
