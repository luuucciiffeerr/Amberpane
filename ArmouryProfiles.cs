using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Amberpane;

/// <summary>The three ARMOURY CRATE operating profiles the panel can switch between.</summary>
public enum ArmouryProfile
{
    Silent,
    Performance,
    Turbo,
}

/// <summary>Everything one profile maps to on this machine.</summary>
public sealed record ArmouryProfileInfo(
    ArmouryProfile Profile,
    string Name,
    uint AtkThermalValue,
    Guid PowerScheme,
    string Hint);

/// <summary>
/// The G713QR / ASUS ROG mapping between a profile, the ATKACPI thermal policy and the
/// matching Windows power scheme. The ATK values are the ones G-Helper calls
/// PerformanceSilent=2, PerformanceBalanced=0 and PerformanceTurbo=1; they were verified
/// on this chassis with a CPU load test (Silent 2 = quieter, Performance 0 = balanced,
/// Turbo 1 = maximum).
///
/// DSTS(0x00120075) is write-only and reads back a constant, so the public state is the
/// active Windows power scheme: ARMOURY CRATE (and these buttons) switch that scheme
/// together with the thermal policy, and an outside switch updates the panel's highlight.
/// </summary>
public static class ArmouryProfiles
{
    public const uint ThermalDevice = 0x00120075;

    public const uint AtkSilent = 2;
    public const uint AtkPerformance = 0;
    public const uint AtkTurbo = 1;

    public static readonly Guid SilentScheme = new("64a64f24-65b9-4b56-befd-5ec1eaced9b3");
    public static readonly Guid PerformanceScheme = new("27fa6203-3987-4dcc-918d-748559d549ec");
    public static readonly Guid TurboScheme = new("6fecc5ae-f350-48a5-b669-b472cb895ccf");

    public static IReadOnlyList<ArmouryProfileInfo> All { get; } = new[]
    {
        new ArmouryProfileInfo(ArmouryProfile.Silent, "Silent", AtkSilent, SilentScheme,
            "Silent: quieter fans and lower CPU power"),
        new ArmouryProfileInfo(ArmouryProfile.Performance, "Performance", AtkPerformance, PerformanceScheme,
            "Performance: balanced fans and CPU power"),
        new ArmouryProfileInfo(ArmouryProfile.Turbo, "Turbo", AtkTurbo, TurboScheme,
            "Turbo: maximum fans and CPU power"),
    };

    public static ArmouryProfileInfo Of(ArmouryProfile profile)
    {
        foreach (var info in All)
            if (info.Profile == profile) return info;
        throw new ArgumentOutOfRangeException(nameof(profile), profile, "unknown ARMOURY CRATE profile");
    }

    /// <summary>The profile whose Windows power scheme is active, or null for any other plan.</summary>
    public static ArmouryProfile? FromScheme(Guid? scheme)
    {
        if (scheme is not Guid g) return null;
        foreach (var info in All)
            if (info.PowerScheme == g) return info.Profile;
        return null;
    }

    /// <summary>Reads a button's Tag (the profile name) without throwing on odd input.</summary>
    public static bool TryParseTag(string? tag, out ArmouryProfile profile)
    {
        profile = default;
        if (string.IsNullOrWhiteSpace(tag)) return false;
        return Enum.TryParse(tag.Trim(), ignoreCase: true, out profile) &&
               Enum.IsDefined(typeof(ArmouryProfile), profile);
    }
}

/// <summary>The hardware boundary behind the profile buttons, so tests stay off the real EC.</summary>
public interface IArmouryHardware
{
    bool TrySetThermalPolicy(uint value);
    Guid? ReadActiveScheme();
    bool TrySetActiveScheme(Guid scheme);
}

/// <summary>The real ATKACPI device and Windows power-scheme API.</summary>
public sealed class ArmouryHardware : IArmouryHardware
{
    private const string AtkDevicePath = @"\\.\ATKACPI";
    private const uint IoctlAcpiPrepare = 0x0022240C;
    private const uint MethodDevs = 0x53564544;        // "DEVS": device set
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareRead = 0x00000001;
    private const uint ShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint NormalAttributes = 0x00000080;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint ioControlCode,
        [In] byte[] inBuffer, uint inBufferSize,
        [Out] byte[] outBuffer, uint outBufferSize,
        out uint bytesReturned, IntPtr overlapped);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    /// <summary>
    /// Writes one DEVS(0x00120075, value) request. The buffer is the 8-byte ATK header
    /// (method id + argument length) followed by the 8-byte device/value pair; success is
    /// a result of 1. Missing ATKACPI (a non-ASUS PC) is a plain false, never a throw.
    /// </summary>
    public bool TrySetThermalPolicy(uint value)
    {
        try
        {
            using var device = CreateFileW(AtkDevicePath, GenericRead | GenericWrite,
                ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, NormalAttributes, IntPtr.Zero);
            if (device.IsInvalid) return false;

            var input = new byte[16];
            PutUInt32(input, 0, MethodDevs);
            PutUInt32(input, 4, 8);
            PutUInt32(input, 8, ArmouryProfiles.ThermalDevice);
            PutUInt32(input, 12, value);

            var output = new byte[16];
            if (!DeviceIoControl(device, IoctlAcpiPrepare, input, (uint)input.Length,
                                 output, (uint)output.Length, out _, IntPtr.Zero))
                return false;
            return BitConverter.ToUInt32(output, 0) == 1;
        }
        catch
        {
            return false;
        }
    }

    public Guid? ReadActiveScheme()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr pointer) != 0 || pointer == IntPtr.Zero)
                return null;
            try { return Marshal.PtrToStructure<Guid>(pointer); }
            finally { LocalFree(pointer); }
        }
        catch
        {
            return null;
        }
    }

    public bool TrySetActiveScheme(Guid scheme)
    {
        try
        {
            Guid value = scheme;
            return PowerSetActiveScheme(IntPtr.Zero, ref value) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void PutUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }
}

/// <summary>What one switch attempt managed to do, plus the power scheme read back afterwards.</summary>
public sealed record ArmourySwitchResult(
    ArmouryProfile Profile,
    bool ThermalSet,
    bool SchemeSet,
    ArmouryProfile? Active)
{
    public bool Complete => ThermalSet && SchemeSet;
}

/// <summary>One place that knows the order of a profile switch: thermal policy, then power plan.</summary>
public sealed class ArmouryProfileSwitcher
{
    private readonly IArmouryHardware _hardware;

    public ArmouryProfileSwitcher(IArmouryHardware hardware) => _hardware = hardware;

    public ArmouryProfile? ActiveProfile => ArmouryProfiles.FromScheme(_hardware.ReadActiveScheme());

    public ArmourySwitchResult Apply(ArmouryProfile profile)
    {
        var info = ArmouryProfiles.Of(profile);
        bool thermal = _hardware.TrySetThermalPolicy(info.AtkThermalValue);
        bool scheme = _hardware.TrySetActiveScheme(info.PowerScheme);
        return new ArmourySwitchResult(profile, thermal, scheme, ActiveProfile);
    }
}
