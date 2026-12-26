#if SOUNDCOREDESK
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SoundcoreDesk.Core;
using SoundcoreDesk.Core.Bluetooth;
using SoundcoreDesk.Core.Protocol;

namespace Amberpane;

/// <summary>Why the card is or is not showing live earbud data, in the user's words.</summary>
public enum EarbudsState
{
    /// <summary>Nothing has been attempted yet.</summary>
    Unknown,
    Disabled,
    SafeMode,
    BluetoothOff,
    /// <summary>SoundcoreDesk owns the single control channel the earbuds allow.</summary>
    SoundcoreDeskBusy,
    NoDevice,
    NotConnected,
    Connected,
}

/// <summary>One reading of the earbuds, already turned into something to display.</summary>
public sealed class EarbudsSnapshot
{
    public EarbudsState State { get; init; } = EarbudsState.Unknown;
    public string Detail { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public int Left { get; init; } = -1;
    public int Right { get; init; } = -1;
    public int Case { get; init; } = -1;
    public bool LeftCharging { get; init; }
    public bool RightCharging { get; init; }
    public bool TwsConnected { get; init; }
    public string Ambient { get; init; } = "";
    public string ModeDetail { get; init; } = "";
    public bool WindNoise { get; init; }

    /// <summary>Low-latency mode: the earbuds trade range and power for a shorter delay.</summary>
    public bool GamingMode { get; init; }

    /// <summary>Spatial / 3D sound, as the Soundcore app calls it "surround sound".</summary>
    public bool SurroundSound { get; init; }
    public string Firmware { get; init; } = "";

    public bool IsLive => State == EarbudsState.Connected;

    public static EarbudsSnapshot Of(EarbudsState state, string detail) =>
        new() { State = state, Detail = detail };
}

/// <summary>
/// Turns protocol values into text. Kept separate from <see cref="EarbudsService"/> so every
/// word on the card can be unit-tested without a pair of earbuds on the desk.
/// </summary>
public static class EarbudsPresentation
{
    public static string AmbientText(AmbientSoundMode mode) => mode switch
    {
        AmbientSoundMode.NoiseCanceling => "Noise cancelling",
        AmbientSoundMode.Transparency => "Transparency",
        AmbientSoundMode.Normal => "Normal",
        _ => "Unknown",
    };

    /// <summary>The second line under the mode: which flavour of it is active.</summary>
    public static string ModeDetailText(SoundModes modes)
    {
        if (modes.Ambient == AmbientSoundMode.NoiseCanceling)
        {
            if (modes.NoiseCancelingMode == NoiseCancelingMode.Manual)
                return "Manual " + Math.Clamp(modes.ManualNoiseCanceling, 0, 5);
            if (modes.NoiseCancelingMode == NoiseCancelingMode.Adaptive)
                return "Adaptive";
            return "Transport: " + TransportText(modes.Transportation);
        }

        if (modes.Ambient == AmbientSoundMode.Transparency)
            return modes.Transparency == TransparencyMode.VocalMode ? "Vocal mode" : "Full";

        return "";
    }

    private static string TransportText(TransportationMode mode) => mode switch
    {
        TransportationMode.Plane => "Plane",
        TransportationMode.Train => "Train",
        TransportationMode.Bus => "Bus",
        TransportationMode.Car => "Car",
        _ => "Transport",
    };

    /// <summary>
    /// The Soundcore protocol reports battery as six coarse steps (0-5), not percent:
    /// the official SoundcoreDesk app shows the same value as Clamp(step, 0, 5) * 20.
    /// A negative step means the earbuds did not report that side at all.
    /// </summary>
    public static int BatteryPercent(int step) =>
        step < 0 ? -1 : Math.Clamp(step, 0, 5) * 20;

    /// <summary>0-100, or "--" when the earbuds did not report that side.</summary>
    public static string BatteryText(int value) => value < 0 ? "--" : value + "%";

    /// <summary>What the card shows for the three battery figures, joined for a tooltip.</summary>
    public static string BatterySummary(EarbudsSnapshot s)
    {
        var left = (s.LeftCharging ? "charging " : "") + BatteryText(s.Left);
        var right = (s.RightCharging ? "charging " : "") + BatteryText(s.Right);
        return "Left " + left + ", right " + right +
               (s.Case >= 0 ? ", case " + BatteryText(s.Case) : "");
    }

    /// <summary>
    /// The battery state in one short line for the card, charging included. Empty when
    /// there is no live reading, so the card never shows a stale or invented figure.
    /// </summary>
    public static string BatteryStatus(EarbudsSnapshot s)
    {
        if (!s.IsLive) return "";
        var charging = (s.LeftCharging, s.RightCharging) switch
        {
            (true, true) => "both charging",
            (true, false) => "left charging",
            (false, true) => "right charging",
            _ => "",
        };
        var bodies = "L " + BatteryText(s.Left) + "  R " + BatteryText(s.Right);
        if (s.Case >= 0) bodies += "  case " + BatteryText(s.Case);
        return charging.Length == 0 ? bodies : bodies + "  -  " + charging;
    }

    /// <summary>Maps a protocol snapshot to the card. Pure: no I/O, no clock.</summary>
    public static EarbudsSnapshot From(DeviceState state, string deviceName)
    {
        var modes = state.SoundModes ?? new SoundModes();
        return new EarbudsSnapshot
        {
            State = EarbudsState.Connected,
            Detail = state.TwsConnected ? "Both earbuds connected" : "One earbud connected",
            DeviceName = deviceName,
            // Raw protocol steps (0-5), converted here so every display path sees percent
            // and the card agrees with SoundcoreDesk (100%, not 5%).
            Left = BatteryPercent(state.LeftBattery),
            Right = BatteryPercent(state.RightBattery),
            Case = BatteryPercent(state.CaseBattery),
            LeftCharging = state.LeftCharging,
            RightCharging = state.RightCharging,
            TwsConnected = state.TwsConnected,
            Ambient = AmbientText(modes.Ambient),
            ModeDetail = ModeDetailText(modes),
            WindNoise = modes.WindNoiseSuppression,
            GamingMode = state.GamingMode,
            SurroundSound = state.SurroundSound,
            Firmware = state.FirmwareLeft ?? "",
        };
    }

    /// <summary>Picks the device to talk to: a connected Soundcore first, then any paired one.</summary>
    public static BluetoothDeviceInfo? Choose(System.Collections.Generic.IReadOnlyList<BluetoothDeviceInfo> devices, string preferredName)
    {
        if (devices.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            var wanted = devices.FirstOrDefault(d =>
                string.Equals(d.Name, preferredName, StringComparison.OrdinalIgnoreCase));
            if (wanted is not null) return wanted;
        }

        return devices.FirstOrDefault(d => d.Connected && d.LooksLikeSoundcore)
               ?? devices.FirstOrDefault(d => d.LooksLikeSoundcore);
    }
}

/// <summary>
/// Holds the one RFCOMM connection to the earbuds. The earbuds accept a single control
/// client, so this class deliberately stands down while SoundcoreDesk is running rather than
/// fighting it for the channel; the card says so instead of showing a stale reading.
/// </summary>
public sealed class EarbudsService : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SoundcoreDevice? _device;
    private string? _deviceId;

    public EarbudsSnapshot Snapshot { get; private set; } =
        EarbudsSnapshot.Of(EarbudsState.Unknown, "Not read yet.");

    public event Action<EarbudsSnapshot>? Updated;

    /// <summary>
    /// The companion app that normally owns the earbuds, if it is running: SoundcoreDesk
    /// (the public build) or LibertyDesk (the older local name it was published under).
    /// Both are checked because the earbuds allow one control client and standing down for
    /// the wrong name would mean fighting the user's own app for the radio.
    /// </summary>
    public static string? CompanionRunning()
    {
        try
        {
            foreach (var name in new[] { "SoundcoreDesk", "LibertyDesk" })
                if (Process.GetProcessesByName(name).Length > 0) return name;
        }
        catch { /* not our business to enumerate */ }
        return null;
    }

    public async Task PollAsync(CancellationToken ct)
    {
        if (App.SafeMode)
        {
            Publish(EarbudsSnapshot.Of(EarbudsState.SafeMode, "Safe mode is on, so nothing is read."));
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var companion = CompanionRunning();
            if (companion is not null)
            {
                await DropAsync().ConfigureAwait(false);
                Publish(EarbudsSnapshot.Of(EarbudsState.SoundcoreDeskBusy,
                    companion + " is controlling the earbuds. Close it to read them here."));
                return;
            }

            if (!BluetoothDiscovery.IsBluetoothRadioOn())
            {
                await DropAsync().ConfigureAwait(false);
                Publish(EarbudsSnapshot.Of(EarbudsState.BluetoothOff, "Bluetooth is off in Windows."));
                return;
            }

            var paired = await BluetoothDiscovery.GetPairedDevicesAsync().ConfigureAwait(false);
            var choice = EarbudsPresentation.Choose(paired, "");
            if (choice is null)
            {
                await DropAsync().ConfigureAwait(false);
                Publish(EarbudsSnapshot.Of(EarbudsState.NoDevice,
                    "No paired Soundcore earbuds found. Pair them in Windows first."));
                return;
            }

            if (_device is null || _deviceId != choice.Id)
            {
                await DropAsync().ConfigureAwait(false);
                _device = new SoundcoreDevice();
                _deviceId = choice.Id;
                using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connect.CancelAfter(TimeSpan.FromSeconds(12));
                try
                {
                    await _device.ConnectAsync(choice, connect.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Write("earbuds: connect failed: " + ex.Message);
                    await DropAsync().ConfigureAwait(false);
                    Publish(EarbudsSnapshot.Of(EarbudsState.NotConnected,
                        "Could not reach the earbuds. Wake them by putting them in your ears."));
                    return;
                }
            }

            using var refresh = CancellationTokenSource.CreateLinkedTokenSource(ct);
            refresh.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                await _device.RefreshAsync(refresh.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Write("earbuds: refresh failed: " + ex.Message);
                await DropAsync().ConfigureAwait(false);
                Publish(EarbudsSnapshot.Of(EarbudsState.NotConnected,
                    "The earbuds stopped answering. They may have gone back in the case."));
                return;
            }

            var state = _device.State;
            if (state is null)
            {
                Publish(EarbudsSnapshot.Of(EarbudsState.NotConnected, "The earbuds sent no state yet."));
                return;
            }

            Publish(EarbudsPresentation.From(state, choice.Name));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down: not an error, and not a reason to change what the card says.
        }
        catch (Exception ex)
        {
            Log.Write("earbuds: poll failed: " + ex.Message);
            Publish(EarbudsSnapshot.Of(EarbudsState.NotConnected, "Could not read the earbuds: " + ex.Message));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Switches the active noise mode. Returns an error message, or null on success.</summary>
    public async Task<string?> SetAmbientAsync(AmbientSoundMode mode, CancellationToken ct)
    {
        if (_device is null || !_device.IsConnected)
            return "The earbuds are not connected.";

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = _device.State?.SoundModes?.Clone() ?? new SoundModes();
            current.Ambient = mode;
            if (mode == AmbientSoundMode.NoiseCanceling && current.NoiseCancelingMode == NoiseCancelingMode.Manual)
                current.ManualNoiseCanceling = Math.Clamp(current.ManualNoiseCanceling, 0, 5);

            await _device.SetSoundModesAsync(current, ct).ConfigureAwait(false);
            await _device.RefreshAsync(ct).ConfigureAwait(false);
            if (_device.State is not null)
                Publish(EarbudsPresentation.From(_device.State, _device.DeviceInfo?.Name ?? ""));
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Write("earbuds: set mode failed: " + ex.Message);
            return "The earbuds did not accept the change: " + ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Which of the two on/off switches a click is for.</summary>
    public enum EarbudsSwitch { GamingMode, SurroundSound }

    /// <summary>
    /// Flips one of the earbuds' on/off switches (gaming mode, 3D sound) and republishes
    /// the state the earbuds report afterwards, not the value that was asked for.
    /// Returns an error message, or null on success.
    /// </summary>
    public async Task<string?> SetSwitchAsync(EarbudsSwitch which, bool on, CancellationToken ct)
    {
        if (_device is null || !_device.IsConnected)
            return "The earbuds are not connected.";

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var command = which == EarbudsSwitch.GamingMode
                ? SoundcoreCommand.SetGamingMode
                : SoundcoreCommand.SetSurroundSound;
            await _device.SetFlagAsync(command, on, ct).ConfigureAwait(false);
            await _device.RefreshAsync(ct).ConfigureAwait(false);
            if (_device.State is not null)
                Publish(EarbudsPresentation.From(_device.State, _device.DeviceInfo?.Name ?? ""));
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Write("earbuds: set switch failed: " + ex.Message);
            return "The earbuds did not accept the change: " + ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    private EarbudsState _lastLoggedState = (EarbudsState)(-1);

    private void Publish(EarbudsSnapshot snapshot)
    {
        Snapshot = snapshot;

        // One line per change of state, not per poll: the log has to stay small enough to
        // read, while still saying which branch the reader took when someone asks why the
        // card says what it says.
        if (snapshot.State != _lastLoggedState)
        {
            _lastLoggedState = snapshot.State;
            Log.Write("earbuds: " + snapshot.State + " - " + snapshot.Detail);
        }

        Updated?.Invoke(snapshot);
    }

    private async Task DropAsync()
    {
        var device = _device;
        _device = null;
        _deviceId = null;
        if (device is null) return;
        try { await device.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) { Log.Write("earbuds: close failed: " + ex.Message); }
    }

    public async ValueTask DisposeAsync()
    {
        try { await DropAsync().ConfigureAwait(false); }
        catch { /* the radio is already gone */ }
        _gate.Dispose();
    }
}
#endif
