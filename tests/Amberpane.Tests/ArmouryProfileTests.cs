using System;
using System.Collections.Generic;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The ARMOURY CRATE profile mapping and switch order. No EC and no power plan is
/// touched here: the hardware boundary is a fake, so these run on any machine.
/// </summary>
public class ArmouryProfileTests
{
    private sealed class FakeHardware : IArmouryHardware
    {
        public Guid? Scheme { get; set; }
        public bool ThermalResult { get; set; } = true;
        public bool SchemeResult { get; set; } = true;
        public List<string> Calls { get; } = new();
        public List<uint> ThermalWrites { get; } = new();
        public List<Guid> SchemeWrites { get; } = new();

        public bool TrySetThermalPolicy(uint value)
        {
            Calls.Add("thermal:" + value);
            ThermalWrites.Add(value);
            return ThermalResult;
        }

        public Guid? ReadActiveScheme()
        {
            Calls.Add("read");
            return Scheme;
        }

        public bool TrySetActiveScheme(Guid scheme)
        {
            Calls.Add("scheme:" + scheme);
            SchemeWrites.Add(scheme);
            if (!SchemeResult) return false;
            Scheme = scheme;
            return true;
        }
    }

    // ---------------- the mapping ----------------

    [Fact]
    public void The_three_profiles_match_the_G713QR_ATK_values()
    {
        // Verified on the chassis with a load test: 2 = Silent, 0 = Performance, 1 = Turbo.
        Assert.Equal(2u, ArmouryProfiles.Of(ArmouryProfile.Silent).AtkThermalValue);
        Assert.Equal(0u, ArmouryProfiles.Of(ArmouryProfile.Performance).AtkThermalValue);
        Assert.Equal(1u, ArmouryProfiles.Of(ArmouryProfile.Turbo).AtkThermalValue);
    }

    [Fact]
    public void Each_profile_names_itself_and_carries_a_distinct_plan()
    {
        var names = new HashSet<string>();
        var schemes = new HashSet<Guid>();
        var values = new HashSet<uint>();
        foreach (var info in ArmouryProfiles.All)
        {
            Assert.True(names.Add(info.Name));
            Assert.True(schemes.Add(info.PowerScheme));
            Assert.True(values.Add(info.AtkThermalValue));
            Assert.NotEqual(Guid.Empty, info.PowerScheme);
            Assert.False(string.IsNullOrWhiteSpace(info.Hint));
        }
        Assert.Equal(3, ArmouryProfiles.All.Count);
        Assert.Equal("Silent", ArmouryProfiles.Of(ArmouryProfile.Silent).Name);
        Assert.Equal("Performance", ArmouryProfiles.Of(ArmouryProfile.Performance).Name);
        Assert.Equal("Turbo", ArmouryProfiles.Of(ArmouryProfile.Turbo).Name);
    }

    [Fact]
    public void The_power_scheme_guids_are_the_ones_Windows_registers()
    {
        Assert.Equal(new Guid("64a64f24-65b9-4b56-befd-5ec1eaced9b3"), ArmouryProfiles.Of(ArmouryProfile.Silent).PowerScheme);
        Assert.Equal(new Guid("27fa6203-3987-4dcc-918d-748559d549ec"), ArmouryProfiles.Of(ArmouryProfile.Performance).PowerScheme);
        Assert.Equal(new Guid("6fecc5ae-f350-48a5-b669-b472cb895ccf"), ArmouryProfiles.Of(ArmouryProfile.Turbo).PowerScheme);
    }

    [Fact]
    public void A_scheme_maps_back_to_its_profile_and_any_other_plan_is_no_highlight()
    {
        Assert.Equal(ArmouryProfile.Silent, ArmouryProfiles.FromScheme(ArmouryProfiles.SilentScheme));
        Assert.Equal(ArmouryProfile.Performance, ArmouryProfiles.FromScheme(ArmouryProfiles.PerformanceScheme));
        Assert.Equal(ArmouryProfile.Turbo, ArmouryProfiles.FromScheme(ArmouryProfiles.TurboScheme));
        // Balanced and High performance are different plans; the buttons must not light up.
        Assert.Null(ArmouryProfiles.FromScheme(new Guid("381b4222-f694-41f0-9685-ff5bb260df2e")));
        Assert.Null(ArmouryProfiles.FromScheme(new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c")));
        Assert.Null(ArmouryProfiles.FromScheme(null));
    }

    [Fact]
    public void A_button_tag_parses_by_name_and_junk_is_ignored()
    {
        Assert.True(ArmouryProfiles.TryParseTag("Silent", out var silent));
        Assert.Equal(ArmouryProfile.Silent, silent);
        Assert.True(ArmouryProfiles.TryParseTag(" turbo ", out var turbo));
        Assert.Equal(ArmouryProfile.Turbo, turbo);
        Assert.True(ArmouryProfiles.TryParseTag("performance", out var performance));
        Assert.Equal(ArmouryProfile.Performance, performance);

        Assert.False(ArmouryProfiles.TryParseTag(null, out _));
        Assert.False(ArmouryProfiles.TryParseTag("", out _));
        Assert.False(ArmouryProfiles.TryParseTag("Balanced", out _));
        Assert.False(ArmouryProfiles.TryParseTag("99", out _));
    }

    // ---------------- switching ----------------

    [Fact]
    public void Apply_writes_the_thermal_value_then_the_matching_power_plan()
    {
        var hardware = new FakeHardware();
        var switcher = new ArmouryProfileSwitcher(hardware);

        var result = switcher.Apply(ArmouryProfile.Silent);

        Assert.True(result.Complete);
        Assert.True(result.ThermalSet);
        Assert.True(result.SchemeSet);
        Assert.Equal(ArmouryProfile.Silent, result.Active);
        Assert.Equal(new[] { 2u }, hardware.ThermalWrites);
        Assert.Equal(new[] { ArmouryProfiles.SilentScheme }, hardware.SchemeWrites);
        // Thermal first, then the plan: the lit button follows the plan only after the EC
        // has already been told which curve belongs to it.
        Assert.Equal(new[] { "thermal:2", "scheme:" + ArmouryProfiles.SilentScheme, "read" }, hardware.Calls);
    }

    [Fact]
    public void Apply_uses_the_right_value_and_plan_for_every_profile()
    {
        foreach (var info in ArmouryProfiles.All)
        {
            var hardware = new FakeHardware();
            var switcher = new ArmouryProfileSwitcher(hardware);
            var result = switcher.Apply(info.Profile);

            Assert.True(result.Complete);
            Assert.Equal(new[] { info.AtkThermalValue }, hardware.ThermalWrites);
            Assert.Equal(new[] { info.PowerScheme }, hardware.SchemeWrites);
            Assert.Equal(info.Profile, switcher.ActiveProfile);
        }
    }

    [Fact]
    public void A_failed_thermal_write_still_switches_the_plan_and_says_so()
    {
        var hardware = new FakeHardware { ThermalResult = false };
        var switcher = new ArmouryProfileSwitcher(hardware);

        var result = switcher.Apply(ArmouryProfile.Turbo);

        Assert.False(result.Complete);
        Assert.False(result.ThermalSet);
        Assert.True(result.SchemeSet);
        Assert.Equal(ArmouryProfile.Turbo, result.Active);
        Assert.Single(hardware.ThermalWrites);
        Assert.Single(hardware.SchemeWrites);
    }

    [Fact]
    public void A_failed_plan_switch_leaves_the_highlight_on_the_real_plan()
    {
        var hardware = new FakeHardware { Scheme = ArmouryProfiles.SilentScheme, SchemeResult = false };
        var switcher = new ArmouryProfileSwitcher(hardware);

        var result = switcher.Apply(ArmouryProfile.Performance);

        Assert.False(result.Complete);
        Assert.True(result.ThermalSet);
        Assert.False(result.SchemeSet);
        Assert.Equal(ArmouryProfile.Silent, result.Active);
        Assert.Equal(ArmouryProfile.Silent, switcher.ActiveProfile);
    }

    [Fact]
    public void An_unknown_or_missing_plan_highlights_nothing()
    {
        var hardware = new FakeHardware { Scheme = null };
        var switcher = new ArmouryProfileSwitcher(hardware);
        Assert.Null(switcher.ActiveProfile);

        hardware.Scheme = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        Assert.Null(switcher.ActiveProfile);
    }
}
