using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Amberpane;

/// <summary>
/// The three compact ARMOURY CRATE profile buttons under the battery indicator. They show the
/// profile whose Windows power plan is active and switch the thermal policy together with
/// that plan; the state is re-read on a slow heartbeat so an outside switch (Fn+F5 or
/// ARMOURY CRATE itself) moves the highlight too.
/// </summary>
public partial class MainWindow
{
    private readonly ArmouryProfileSwitcher Armoury = new(new ArmouryHardware());
    private DispatcherTimer? _profileTimer;
    private ArmouryProfile? _profileShown;
    private bool _profileShownSet;
    private bool _profileApplying;
    private bool _profileReady;

    /// <summary>Starts the highlight heartbeat; called once after the panels and palette exist.</summary>
    private void InitProfileSwitch()
    {
        _profileReady = true;
        RefreshProfileState(force: true);

        _profileTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _profileTimer.Tick += (_, _) => RefreshProfileState();
        _profileTimer.Start();
    }

    private void StopProfileSwitch()
    {
        _profileReady = false;
        _profileTimer?.Stop();
        _profileTimer = null;
    }

    /// <summary>
    /// Re-reads the active Windows power scheme. The timer is a heartbeat, not the
    /// schedule: a read that gives the same profile does not touch any brush.
    /// </summary>
    private void RefreshProfileState(bool force = false)
    {
        if (!_profileReady) return;
        if (_profileApplying && !force) return;

        var active = Armoury.ActiveProfile;
        bool first = !_profileShownSet;
        if (!force && _profileShownSet && active == _profileShown) return;

        _profileShown = active;
        _profileShownSet = true;
        ApplyProfileHighlight(active);
        if (!first && !force)
            Log.Event("profile", "active is now " + (active?.ToString() ?? "other"));
    }

    /// <summary>
    /// Repaints the lit button from the current palette. Called when the theme or phone
    /// accent changes, because TintPill's brushes are local copies rather than resources.
    /// </summary>
    internal void RepaintProfileSwitch()
    {
        if (_profileReady) ApplyProfileHighlight(_profileShown);
    }

    private void ApplyProfileHighlight(ArmouryProfile? active)
    {
        StyleProfileButton(btnProfileSilent, active == ArmouryProfile.Silent);
        StyleProfileButton(btnProfilePerformance, active == ArmouryProfile.Performance);
        StyleProfileButton(btnProfileTurbo, active == ArmouryProfile.Turbo);
    }

    private void StyleProfileButton(Button button, bool on)
    {
        // Same pill pattern as the quick toggles: the active one takes the readable accent
        // fill with the panel's dark ink; the idle ones sit on the chip surface.
        TintPill(button, FindColor(on ? "AccentFillBrush" : "ChipBrush"),
                         on ? Color.FromRgb(0x0B, 0x12, 0x0A) : FindColor("DimBrush"));
        AutomationProperties.SetItemStatus(button, on ? "Active" : "");
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !ArmouryProfiles.TryParseTag(button.Tag as string, out var profile))
            return;

        var info = ArmouryProfiles.Of(profile);

        // Demo and safe mode isolate the run from real systems. Reading the active plan is
        // harmless and stays truthful, but a click must not change the owner's fan curve or
        // power plan from a test or a screenshot run.
        if (App.NetworkOff)
        {
            string why = App.SafeMode && App.DemoMode ? "safe/demo mode" : App.SafeMode ? "safe mode" : "demo mode";
            Log.Event("profile", info.Name + " click ignored: " + why);
            Toast("Profile switching is off in " + why + ".");
            return;
        }

        if (_profileApplying) return;
        _profileApplying = true;
        _ = ApplyProfileAsync(profile);
    }

    private async Task ApplyProfileAsync(ArmouryProfile profile)
    {
        var info = ArmouryProfiles.Of(profile);
        ArmourySwitchResult result;
        try
        {
            // Both calls are quick, but ATKACPI can block behind a firmware query; keep it
            // off the dispatcher so the panel never stops painting while a mode changes.
            result = await Task.Run(() => Armoury.Apply(profile));
        }
        catch (Exception ex)
        {
            result = new ArmourySwitchResult(profile, false, false, null);
            Log.Event("profile", info.Name + " switch threw: " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            _profileApplying = false;
        }

        Log.Event("profile", info.Name +
            " thermal=" + (result.ThermalSet ? "ok" : "failed") +
            " scheme=" + (result.SchemeSet ? "ok" : "failed") +
            " active=" + (result.Active?.ToString() ?? "other"));

        if (!_profileReady) return;

        _profileShownSet = false;
        RefreshProfileState(force: true);

        if (result.Complete) return;

        if (!result.ThermalSet && !result.SchemeSet)
            Toast("Could not switch to " + info.Name + ": neither ARMOURY CRATE thermal control nor the power plan answered.");
        else if (!result.ThermalSet)
            Toast(info.Name + " power plan set; ARMOURY CRATE thermal control (ATKACPI) did not answer.");
        else
            Toast(info.Name + " thermal profile sent; the Windows power plan could not be switched.");
    }
}
