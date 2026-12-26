using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace Amberpane;

/// <summary>Rolling history for the sparklines.</summary>
public sealed class RingBuffer
{
    private readonly double[] _buf;
    private int _i;
    public RingBuffer(int size) { _buf = new double[size]; }
    public int Count { get; private set; }
    public void Push(double v)
    {
        _buf[_i] = double.IsFinite(v) ? v : 0;
        _i = (_i + 1) % _buf.Length;
        if (Count < _buf.Length) Count++;
    }
    public double[] Snapshot()
    {
        var o = new double[_buf.Length];
        for (int k = 0; k < _buf.Length; k++) o[k] = _buf[(_i + k) % _buf.Length];
        return o;
    }
    /// <summary>Largest sample without copying the ring (used to scale the network sparkline).</summary>
    public double Max()
    {
        double m = 0;
        for (int k = 0; k < Count; k++)
            if (_buf[k] > m) m = _buf[k];
        return m;
    }
}

/// <summary>CPU / RAM / GPU / disk / network sampling plus cheap process enumeration.</summary>
public sealed class SystemMetrics : IDisposable
{
    public double Cpu { get; private set; }
    public double Ram { get; private set; }
    public double Gpu { get; private set; }
    public double Disk { get; private set; }
    public double NetMBps { get; private set; }

    public ulong TotalRamBytes { get; private set; }
    public ulong RamUsedBytes => (ulong)(TotalRamBytes * (Ram / 100.0));

    public double? CpuTempC { get; private set; }
    public double? GpuTempC { get; private set; }
    public bool CpuTempAvailable => CpuTempC.HasValue;
    public bool GpuTempAvailable => GpuTempC.HasValue;

    public bool GpuAvailable { get; private set; } = true;
    public bool DiskAvailable { get; private set; } = true;
    public bool NetAvailable { get; private set; } = true;

    public string GpuName { get; private set; } = "";
    public double? GpuVramUsedMB { get; private set; }
    public double? GpuVramTotalMB { get; private set; }
    public bool VramAvailable => GpuVramUsedMB.HasValue && GpuVramTotalMB.HasValue && GpuVramTotalMB > 0;
    public double GpuMemPercent => VramAvailable ? Math.Clamp(GpuVramUsedMB!.Value / GpuVramTotalMB!.Value * 100.0, 0, 100) : 0;

    public string NetInterfaceName { get; private set; } = "";
    public bool NetInterfaceWired { get; private set; }

    private readonly GpuUsage _gpu = new();
    private readonly Nvml _nvml = new();
    private readonly ThermalZoneTemp _thermal = new();
    private PerformanceCounter? _disk;
    private bool _diskTried;

    // network: read one interface's counters directly, preferring wired over Wi-Fi
    private long _prevNetBytes;
    private DateTime _prevNetAt;
    private string _netKey = "";
    private double _netEma;

    private readonly object _lock = new();
    private int _extrasTick;

    private static void SafeDispose(PerformanceCounter? c) { try { c?.Dispose(); } catch { } }

    public void Sample()
    {
        lock (_lock)
        {
            try
            {
                Cpu = Win32.CpuBusyPercent();
                var (total, used) = Win32.MemoryStatus();
                TotalRamBytes = total;
                Ram = Math.Clamp(used, 0, 100);
            }
            catch { }

            SampleGpu();

            // Temperatures and VRAM move slowly; sampling every 3 s keeps the
            // per-second metrics cost near the old budget.
            if (++_extrasTick % 3 == 0) SampleExtras();
        }
    }

    private void SampleGpu()
    {
        if (_gpu.Sample(out var pct)) { Gpu = pct; GpuAvailable = true; }
        else GpuAvailable = false;
    }

    private void SampleExtras()
    {
        if (_thermal.TryRead(out var cpuTemp)) CpuTempC = cpuTemp;
        else CpuTempC = null;

        _nvml.Query(out var temp, out var used, out var total);
        GpuTempC = temp;
        GpuVramUsedMB = used;
        GpuVramTotalMB = total;
        if (GpuName.Length == 0) GpuName = _nvml.Name;
    }

    /// <summary>Disk counters and the selected network interface. Called on the same tick as Sample().</summary>
    public void SampleIo()
    {
        lock (_lock)
        {
            if (!_diskTried)
            {
                _diskTried = true;
                try
                {
                    _disk = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", true);
                    _disk.NextValue();
                }
                catch { _disk = null; DiskAvailable = false; }
            }
            if (_disk != null)
            {
                try { Disk = Math.Clamp(_disk.NextValue(), 0, 100); }
                catch { SafeDispose(_disk); _disk = null; DiskAvailable = false; }
            }

            SampleNet();
        }
    }

    private static bool IsVirtual(NetworkInterface n)
    {
        var tag = (n.Name + " " + n.Description).ToLowerInvariant();
        string[] bad = { "virtual", "vethernet", "loopback", "teredo", "isatap", "bluetooth",
                         "hyper-v", "wan miniport", "pseudo", "tap-", "wireguard", "wiresock", "openvpn", "dco" };
        return bad.Any(b => tag.Contains(b));
    }

    // Re-enumerating every adapter through NetworkInterface.GetAllNetworkInterfaces() once a
    // second was the biggest single cost in the metrics tick (the WMI-backed list builds
    // fresh objects for every NIC, virtual ones included). The adapter choice changes only
    // when a cable is plugged, Wi-Fi switches, or an adapter comes up, so it is picked again
    // every 15 s and immediately on a read failure; byte counters are still read every tick.
    private NetworkInterface? _netNic;
    private DateTime _netPickAt;

    private NetworkInterface? PickNetNic()
    {
        var now = DateTime.UtcNow;
        if (_netNic != null && (now - _netPickAt).TotalSeconds < 15) return _netNic;
        _netPickAt = now;
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .Where(n => n.NetworkInterfaceType is not NetworkInterfaceType.Loopback
                                                and not NetworkInterfaceType.Tunnel)
            .Where(n => !IsVirtual(n))
            .ToList();

        var wired = nics.FirstOrDefault(n => n.NetworkInterfaceType
            is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx);
        _netNic = wired
                  ?? nics.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                  ?? nics.FirstOrDefault();
        return _netNic;
    }

    private void SampleNet()
    {
        try
        {
            var chosen = PickNetNic();

            if (chosen == null) { NetAvailable = false; NetMBps = 0; return; }

            NetInterfaceName = chosen.Name;
            NetInterfaceWired = chosen.NetworkInterfaceType != NetworkInterfaceType.Wireless80211;

            IPInterfaceStatistics stats;
            try { stats = chosen.GetIPStatistics(); }
            catch
            {
                // The cached adapter went away (unplugged, disabled, removed): re-pick next tick.
                _netNic = null;
                _netPickAt = DateTime.MinValue;
                NetAvailable = false;
                NetMBps = 0;
                return;
            }
            long bytes = stats.BytesReceived + stats.BytesSent;
            var now = DateTime.UtcNow;
            string key = chosen.Id;

            if (_netKey != key || _prevNetAt == default)
            {
                _netKey = key;
                _prevNetBytes = bytes;
                _prevNetAt = now;
                NetAvailable = true;
                return;
            }

            double dt = (now - _prevNetAt).TotalSeconds;
            long delta = bytes - _prevNetBytes;
            _prevNetBytes = bytes;
            _prevNetAt = now;
            if (delta < 0 || dt <= 0.05) return;

            double instant = delta / dt / 1_000_000.0;
            // exponential smoothing keeps the number and sparkline from twitching
            _netEma = _netEma <= 0 ? instant : (_netEma * 0.55 + instant * 0.45);
            NetMBps = _netEma;
            NetAvailable = true;
        }
        catch { NetAvailable = false; }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _gpu.Dispose();
            _nvml.Dispose();
            _thermal.Dispose();
            SafeDispose(_disk);
        }
    }
}

/// <summary>Top processes by working set and by CPU share (sampled between ticks).</summary>
public sealed class TopProcesses
{
    public sealed class Proc
    {
        public string Name { get; set; } = "";
        public int Pid { get; set; }
        public double Cpu { get; set; }
        public long RamMB { get; set; }
        public string? Path { get; set; }
        public ImageSource? Icon { get; set; }
        public string CpuLabel => (Cpu <= 0.05 ? "<0.1" : Cpu.ToString("0.0")) + "%";
        public string RamLabel => RamMB >= 1024 ? (RamMB / 1024.0).ToString("0.0") + " GB" : RamMB + " MB";
    }

    public List<Proc> ByRam { get; private set; } = new();
    public List<Proc> ByCpu { get; private set; } = new();

    /// <summary>How many rows each table should show; the window sets this to fit.</summary>
    public int Limit { get; set; } = 12;

    /// <summary>
    /// Whether the pass pulls an icon per row. Off is a real saving on a slow drive: every
    /// icon is a file read plus a decode.
    /// </summary>
    public bool ShowIcons { get; set; } = true;

    private readonly Dictionary<int, (TimeSpan cpu, DateTime at)> _prev = new();
    private readonly int _cores = Math.Max(1, Environment.ProcessorCount);
    private readonly object _lock = new();

    public void SampleOnce()
    {
        var now = DateTime.UtcNow;
        var rows = new List<(string name, int pid, TimeSpan cpu, long wsMB)>();

        foreach (var p in Process.GetProcesses())
        {
            try { rows.Add((p.ProcessName, p.Id, p.TotalProcessorTime, p.WorkingSet64 / (1024 * 1024))); }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }

        lock (_lock)
        {
            var outRows = new List<Proc>(rows.Count);
            foreach (var (name, pid, cpu, ws) in rows)
            {
                double pct = 0;
                if (_prev.TryGetValue(pid, out var prev))
                {
                    double dt = (now - prev.at).TotalSeconds;
                    if (dt > 0.2)
                        pct = Math.Clamp((cpu - prev.cpu).TotalSeconds * 100.0 / dt / _cores, 0, 100);
                }
                _prev[pid] = (cpu, now);
                outRows.Add(new Proc { Name = name, Pid = pid, Cpu = pct, RamMB = ws });
            }
            var live = new HashSet<int>(rows.Select(r => r.pid));
            foreach (var dead in _prev.Keys.Where(k => !live.Contains(k)).ToList()) _prev.Remove(dead);

            int take = Math.Clamp(Limit, 5, 40);
            ByRam = outRows.OrderByDescending(r => r.RamMB).Take(take).ToList();
            ByCpu = outRows.OrderByDescending(r => r.Cpu).ThenByDescending(r => r.RamMB).Take(take).ToList();

            foreach (var row in ByRam.Concat(ByCpu))
            {
                if (row.Icon != null || row.Path != null) continue;
                row.Path = Win32.ProcessImagePath(row.Pid) ?? "";
                // Icons mean a disk read and a decode per row; the setting turns that off
                // without touching anything else the table shows.
                if (ShowIcons) row.Icon = ProcessIcons.For(row.Path);
            }
        }
    }
}

/// <summary>
/// GPU utilisation through one PDH query. Creating a PerformanceCounter per
/// "GPU Engine" instance re-enumerates the whole category each time (~100 ms
/// per instance), which is why this goes straight to PDH with a wildcard.
/// </summary>
internal sealed class GpuUsage : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;
    private const string CounterPath = @"\GPU Engine(*)\Utilization Percentage";
    private const string EngineFilter = "engtype_3D";

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Explicit)]
    private struct FmtValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Double;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FmtValueItem
    {
        public IntPtr Name;
        public FmtValue Value;
    }

    private IntPtr _query;
    private IntPtr _counter;
    private bool _tried;
    private bool _ok;

    public bool Sample(out double percent)
    {
        percent = 0;
        if (!_tried)
        {
            _tried = true;
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) return false;
                if (PdhAddEnglishCounterW(_query, CounterPath, IntPtr.Zero, out _counter) != 0) return false;
                PdhCollectQueryData(_query);
                _ok = true;
            }
            catch { _ok = false; }
        }
        if (!_ok) return false;

        try
        {
            if (PdhCollectQueryData(_query) != 0) return false;

            uint size = 0, count = 0;
            uint rc = PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
            if (rc != PDH_MORE_DATA || size == 0) return false;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out count, buffer);
                if (rc != 0) return false;

                int stride = Marshal.SizeOf<FmtValueItem>();
                double sum = 0;
                int used = 0;
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<FmtValueItem>(buffer + i * stride);
                    if (item.Name == IntPtr.Zero) continue;
                    var name = Marshal.PtrToStringUni(item.Name) ?? "";
                    if (!name.Contains(EngineFilter, StringComparison.OrdinalIgnoreCase)) continue;
                    if (item.Value.Status != 0) continue;
                    sum += item.Value.Double;
                    used++;
                }
                if (used == 0) return false;
                percent = Math.Clamp(sum, 0, 100);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) { try { PdhCloseQuery(_query); } catch { } }
        _query = IntPtr.Zero;
        _counter = IntPtr.Zero;
        _ok = false;
    }
}

/// <summary>
/// CPU / package temperature from the ACPI thermal-zone counter. Works without
/// admin on this machine ("High Precision Temperature" is tenths of a Kelvin).
/// Reports unavailable instead of guessing when no zone exposes a valid value.
/// </summary>
internal sealed class ThermalZoneTemp : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;
    private const string CounterPath = @"\Thermal Zone Information(*)\High Precision Temperature";

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Explicit)]
    private struct FmtValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Double;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FmtValueItem
    {
        public IntPtr Name;
        public FmtValue Value;
    }

    private IntPtr _query;
    private IntPtr _counter;
    private bool _tried;
    private bool _ok;

    public bool TryRead(out double tempC)
    {
        tempC = 0;
        if (!_tried)
        {
            _tried = true;
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) return false;
                if (PdhAddEnglishCounterW(_query, CounterPath, IntPtr.Zero, out _counter) != 0) return false;
                PdhCollectQueryData(_query);
                _ok = true;
            }
            catch { _ok = false; }
        }
        if (!_ok) return false;

        try
        {
            if (PdhCollectQueryData(_query) != 0) return false;
            uint size = 0, count = 0;
            uint rc = PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
            if (rc != PDH_MORE_DATA || size == 0) return false;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out count, buffer);
                if (rc != 0) return false;

                int stride = Marshal.SizeOf<FmtValueItem>();
                double best = double.MinValue;
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<FmtValueItem>(buffer + i * stride);
                    if (item.Value.Status != 0) continue;
                    double c = item.Value.Double / 10.0 - 273.15;
                    if (c is > 0 and < 125 && c > best) best = c;
                }
                if (best == double.MinValue) return false;
                tempC = best;
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) { try { PdhCloseQuery(_query); } catch { } }
        _query = IntPtr.Zero;
        _counter = IntPtr.Zero;
        _ok = false;
    }
}
