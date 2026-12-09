using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Amberpane;

/// <summary>
/// Minimal NVIDIA Management Library reader. NVML ships with the display driver
/// (nvml.dll) and is far cheaper than spawning nvidia-smi every tick: it returns
/// GPU temperature, dedicated VRAM used/total and the adapter name in-process.
/// Everything is guarded; on a machine without NVML every call reports unavailable.
/// </summary>
internal sealed class Nvml : IDisposable
{
    private const int NvmlSuccess = 0;
    private const int TemperatureGpu = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
        public ulong Reserved;
    }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    private static extern int Init();
    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    private static extern int Shutdown();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
    private static extern int GetCount(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int GetHandle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    private static extern int GetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")]
    private static extern int GetMemoryInfo(IntPtr device, out MemoryInfo info);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")]
    private static extern int GetName(IntPtr device, StringBuilder name, uint length);

    private IntPtr _device;
    private bool _tried;
    private bool _ok;
    public string Name { get; private set; } = "";

    public bool Available
    {
        get { Ensure(); return _ok; }
    }

    private void Ensure()
    {
        if (_tried) return;
        _tried = true;
        try
        {
            if (Init() != NvmlSuccess) return;
            if (GetCount(out var count) != NvmlSuccess || count == 0) return;
            if (GetHandle(0, out _device) != NvmlSuccess) return;
            var sb = new StringBuilder(96);
            if (GetName(_device, sb, (uint)sb.Capacity) == NvmlSuccess) Name = sb.ToString();
            _ok = true;
        }
        catch { _ok = false; }
    }

    /// <summary>Reads GPU temperature (°C) and dedicated VRAM (MB). Any value may be null.</summary>
    public void Query(out double? tempC, out double? vramUsedMb, out double? vramTotalMb)
    {
        tempC = null; vramUsedMb = null; vramTotalMb = null;
        Ensure();
        if (!_ok) return;
        try
        {
            if (GetTemperature(_device, TemperatureGpu, out var t) == NvmlSuccess) tempC = t;
            if (GetMemoryInfo(_device, out var mem) == NvmlSuccess)
            {
                vramUsedMb = mem.Used / 1024.0 / 1024.0;
                vramTotalMb = mem.Total / 1024.0 / 1024.0;
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_ok) { try { Shutdown(); } catch { } }
        _ok = false;
        _device = IntPtr.Zero;
    }
}
