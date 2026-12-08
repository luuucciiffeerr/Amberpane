using System;

namespace Amberpane;

/// <summary>
/// When the island opens and closes. A pointer that merely passes over the edge of the
/// screen must not throw a panel at the user, and a pointer that flickers at the boundary
/// must not make the panel flicker with it, so opening waits for a deliberate hover and
/// closing waits for a real departure, with a hysteresis band between the two.
///
/// Delays come from Fluent's guidance (open 250 ms, close slower than open) and the band
/// from the island spec: 8 DIP of forgiveness on each side. Kept free of timers and UI so
/// the whole rule can be tested without a window.
/// </summary>
public sealed class IslandHover
{
    public const int EnterDelayMs = 250;
    public const int LeaveDelayMs = 600;
    public const double HysteresisDip = 8;

    private int _hoverMs;
    private int _leaveMs;

    /// <summary>True while the island shows the full panel rather than the pill.</summary>
    public bool Expanded { get; private set; }

    /// <summary>True once the user clicked it open on purpose; it then ignores the pointer.</summary>
    public bool Pinned { get; private set; }

    public enum Action
    {
        None,
        Expand,
        Collapse,
    }

    /// <summary>
    /// One observation. <paramref name="inside"/> says whether the pointer is within the
    /// current rectangle inflated by the hysteresis band; <paramref name="elapsedMs"/> is
    /// the time since the previous observation.
    /// </summary>
    public Action Tick(bool inside, int elapsedMs)
    {
        if (elapsedMs < 0) elapsedMs = 0;

        if (Pinned) return Action.None;         // the user asked for it to stay

        if (!Expanded)
        {
            if (!inside) { _hoverMs = 0; return Action.None; }
            _hoverMs += elapsedMs;
            if (_hoverMs < EnterDelayMs) return Action.None;
            _hoverMs = 0;
            _leaveMs = 0;
            Expanded = true;
            return Action.Expand;
        }

        if (inside) { _leaveMs = 0; return Action.None; }
        _leaveMs += elapsedMs;
        if (_leaveMs < LeaveDelayMs) return Action.None;
        _leaveMs = 0;
        _hoverMs = 0;
        Expanded = false;
        return Action.Collapse;
    }

    /// <summary>Clicking the pill opens it and keeps it open; clicking again lets it go.</summary>
    public Action TogglePin()
    {
        if (Pinned)
        {
            Pinned = false;
            return Collapse();
        }
        Pinned = true;
        Expanded = true;
        _hoverMs = 0;
        _leaveMs = 0;
        return Action.Expand;
    }

    /// <summary>Esc, or a mode change: close now, whatever the pointer is doing.</summary>
    public Action Collapse()
    {
        Pinned = false;
        _hoverMs = 0;
        _leaveMs = 0;
        if (!Expanded) return Action.None;
        Expanded = false;
        return Action.Collapse;
    }

    /// <summary>Forget the running timers when the island is switched off.</summary>
    public void Reset()
    {
        Pinned = false;
        Expanded = false;
        _hoverMs = 0;
        _leaveMs = 0;
    }
}
