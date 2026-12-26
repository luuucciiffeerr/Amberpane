#if SOUNDCOREDESK
using System.Collections.Generic;
using SoundcoreDesk.Core.Bluetooth;
using SoundcoreDesk.Core.Protocol;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The words on the earbuds card. These are pure functions of a protocol snapshot, so they
/// are tested here rather than needing a pair of earbuds on the desk.
/// </summary>
public class EarbudsTests
{
    [Theory]
    [InlineData(AmbientSoundMode.NoiseCanceling, "Noise cancelling")]
    [InlineData(AmbientSoundMode.Transparency, "Transparency")]
    [InlineData(AmbientSoundMode.Normal, "Normal")]
    public void Ambient_mode_names_are_plain_english(AmbientSoundMode mode, string expected) =>
        Assert.Equal(expected, EarbudsPresentation.AmbientText(mode));

    [Fact]
    public void Noise_cancelling_says_which_flavour_is_active()
    {
        var manual = new SoundModes { Ambient = AmbientSoundMode.NoiseCanceling, NoiseCancelingMode = NoiseCancelingMode.Manual, ManualNoiseCanceling = 3 };
        Assert.Equal("Manual 3", EarbudsPresentation.ModeDetailText(manual));

        var adaptive = new SoundModes { Ambient = AmbientSoundMode.NoiseCanceling, NoiseCancelingMode = NoiseCancelingMode.Adaptive };
        Assert.Equal("Adaptive", EarbudsPresentation.ModeDetailText(adaptive));

        var transport = new SoundModes { Ambient = AmbientSoundMode.NoiseCanceling, NoiseCancelingMode = NoiseCancelingMode.Transportation, Transportation = TransportationMode.Plane };
        Assert.Equal("Transport: Plane", EarbudsPresentation.ModeDetailText(transport));
    }

    [Fact]
    public void Transparency_says_full_or_vocal_and_normal_says_nothing()
    {
        Assert.Equal("Full", EarbudsPresentation.ModeDetailText(
            new SoundModes { Ambient = AmbientSoundMode.Transparency, Transparency = TransparencyMode.FullyTransparent }));
        Assert.Equal("Vocal mode", EarbudsPresentation.ModeDetailText(
            new SoundModes { Ambient = AmbientSoundMode.Transparency, Transparency = TransparencyMode.VocalMode }));
        Assert.Equal("", EarbudsPresentation.ModeDetailText(new SoundModes { Ambient = AmbientSoundMode.Normal }));
    }

    [Fact]
    public void A_manual_level_is_clamped_to_what_the_earbuds_accept()
    {
        var loud = new SoundModes { Ambient = AmbientSoundMode.NoiseCanceling, NoiseCancelingMode = NoiseCancelingMode.Manual, ManualNoiseCanceling = 99 };
        Assert.Equal("Manual 5", EarbudsPresentation.ModeDetailText(loud));
    }

    [Theory]
    [InlineData(-1, "--")]
    [InlineData(0, "0%")]
    [InlineData(76, "76%")]
    [InlineData(100, "100%")]
    public void Battery_levels_render_honestly(int value, string expected) =>
        Assert.Equal(expected, EarbudsPresentation.BatteryText(value));

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, 0)]
    [InlineData(1, 20)]
    [InlineData(3, 60)]
    [InlineData(5, 100)]
    [InlineData(9, 100)]
    public void Protocol_battery_steps_become_percent(int step, int expected) =>
        Assert.Equal(expected, EarbudsPresentation.BatteryPercent(step));

    [Fact]
    public void Raw_protocol_steps_map_to_percent_on_the_card_not_to_single_digits()
    {
        var state = new DeviceState { TwsConnected = true, LeftBattery = 5, RightBattery = 5, CaseBattery = 4 };
        var snapshot = EarbudsPresentation.From(state, "Liberty 4 NC");

        Assert.Equal(100, snapshot.Left);
        Assert.Equal(100, snapshot.Right);
        Assert.Equal(80, snapshot.Case);
        Assert.Equal("L 100%  R 100%  case 80%", EarbudsPresentation.BatteryStatus(snapshot));

        // A side the earbuds did not report stays missing instead of turning into a figure.
        var unreported = EarbudsPresentation.From(new DeviceState { TwsConnected = true, LeftBattery = 5, RightBattery = -1 }, "Buds");
        Assert.Equal(100, unreported.Left);
        Assert.Equal(-1, unreported.Right);
    }

    [Fact]
    public void A_missing_side_is_shown_as_missing_not_as_zero()
    {
        var snapshot = new EarbudsSnapshot { Left = 85, Right = -1, Case = -1 };
        Assert.Equal("Left 85%, right --", EarbudsPresentation.BatterySummary(snapshot));
        // An unreported side must never read as an empty battery.
        Assert.DoesNotContain("right 0%", EarbudsPresentation.BatterySummary(snapshot));
    }

    [Fact]
    public void A_state_snapshot_maps_onto_the_card()
    {
        var state = new DeviceState
        {
            TwsConnected = true,
            LeftBattery = 5,
            RightBattery = 4,
            CaseBattery = 3,
            RightCharging = true,
            FirmwareLeft = "1.2.3",
            GamingMode = true,
            SurroundSound = false,
            SoundModes = new SoundModes
            {
                Ambient = AmbientSoundMode.NoiseCanceling,
                NoiseCancelingMode = NoiseCancelingMode.Adaptive,
                WindNoiseSuppression = true,
            },
        };

        var snapshot = EarbudsPresentation.From(state, "Liberty 4 NC");

        Assert.Equal(EarbudsState.Connected, snapshot.State);
        Assert.True(snapshot.IsLive);
        Assert.Equal("Liberty 4 NC", snapshot.DeviceName);
        Assert.Equal(100, snapshot.Left);
        Assert.Equal(80, snapshot.Right);
        Assert.Equal(60, snapshot.Case);
        Assert.True(snapshot.RightCharging);
        Assert.Equal("Noise cancelling", snapshot.Ambient);
        Assert.Equal("Adaptive", snapshot.ModeDetail);
        Assert.True(snapshot.WindNoise);
        Assert.Equal("1.2.3", snapshot.Firmware);

        // The two switches the card shows are read from the device, not remembered from
        // whatever was last clicked.
        Assert.True(snapshot.GamingMode);
        Assert.False(snapshot.SurroundSound);
    }

    [Fact]
    public void Battery_status_says_charging_and_which_side()
    {
        var live = new EarbudsSnapshot
        {
            State = EarbudsState.Connected,
            Left = 92,
            Right = 88,
            Case = 76,
            LeftCharging = true,
        };

        Assert.Equal("L 92%  R 88%  case 76%  -  left charging",
            EarbudsPresentation.BatteryStatus(live));
    }

    [Fact]
    public void Battery_status_says_nothing_without_a_live_reading()
    {
        // No reading means no line at all - never a stale or invented figure.
        var stale = new EarbudsSnapshot { Left = 92, Right = 88, RightCharging = true };
        Assert.Equal("", EarbudsPresentation.BatteryStatus(stale));
    }

    [Fact]
    public void Battery_status_omits_a_case_that_was_not_reported()
    {
        var live = new EarbudsSnapshot
        {
            State = EarbudsState.Connected,
            Left = 50,
            Right = 49,
            Case = -1,
            LeftCharging = true,
            RightCharging = true,
        };

        Assert.Equal("L 50%  R 49%  -  both charging", EarbudsPresentation.BatteryStatus(live));
    }

    [Fact]
    public void One_earbud_in_the_case_is_reported_as_one()
    {
        var snapshot = EarbudsPresentation.From(new DeviceState { TwsConnected = false, LeftBattery = 5, RightBattery = -1 }, "Buds");
        Assert.Equal("One earbud connected", snapshot.Detail);
    }

    [Fact]
    public void A_connected_soundcore_device_wins_over_a_paired_one()
    {
        var phone = new BluetoothDeviceInfo("Some phone", 1, "id-1", Connected: true);
        var budsIdle = new BluetoothDeviceInfo("Liberty 4 NC", 2, "id-2", Connected: false);
        var budsLive = new BluetoothDeviceInfo("Liberty 4 NC", 3, "id-3", Connected: true);

        var chosen = EarbudsPresentation.Choose(new List<BluetoothDeviceInfo> { phone, budsIdle, budsLive }, "");
        Assert.Same(budsLive, chosen);
    }

    [Fact]
    public void An_explicit_device_name_is_honoured()
    {
        var first = new BluetoothDeviceInfo("Liberty 4 NC", 2, "id-2", Connected: false);
        var second = new BluetoothDeviceInfo("Liberty 4 NC", 3, "id-3", Connected: true);

        var chosen = EarbudsPresentation.Choose(new List<BluetoothDeviceInfo> { first, second }, "id-3");
        Assert.Same(second, chosen);
    }

    [Fact]
    public void Nothing_paired_means_no_device_rather_than_a_guess()
    {
        Assert.Null(EarbudsPresentation.Choose(new List<BluetoothDeviceInfo>(), ""));
    }

    [Fact]
    public void A_pair_that_is_not_soundcore_is_not_chosen()
    {
        // The packet protocol is Soundcore's; trying it on other hardware would be a guess.
        // The card says "no paired Soundcore earbuds" instead of talking to the wrong device.
        var generic = new BluetoothDeviceInfo("My headphones", 9, "id-9", Connected: true);
        Assert.Null(EarbudsPresentation.Choose(new List<BluetoothDeviceInfo> { generic }, ""));
    }

    [Fact]
    public void A_preferred_name_that_matches_nothing_falls_back_to_the_default_choice()
    {
        var buds = new BluetoothDeviceInfo("Liberty 4 NC", 3, "id-3", Connected: true);
        Assert.Same(buds, EarbudsPresentation.Choose(new List<BluetoothDeviceInfo> { buds }, "some old pair"));
    }
}
#endif
