# Proves the panel behaves as the most background window on its monitor, that a click on it
# is both delivered and answered, and that it still lets you type:
#
#   powershell -File tools/e2e-behind.ps1
#
# Why it exists: the owner keeps another app (Smart Notch) deliberately in front of the
# panel. Clicking the panel used to activate it, which raised it over that app. The panel
# now carries WS_EX_NOACTIVATE, so a click is delivered but never activates it, and the
# one case that needs the keyboard - a click into a text box - takes the foreground on
# purpose and gives it back when the box is left.
#
# Two isolated runs, because the two things cannot be true at once:
#   phase 1  --safe-mode      the composer is live, so typing can be exercised
#   phase 2  --safe-mode --demo  sample notifications exist, so a click has a control to
#                                fire and a log line to prove it
#
# Both use --fresh-profile <temp>, so the owner's live panel and preferences are never
# touched (and the single-instance mutex is bypassed on purpose).
param(
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$repo = Split-Path $tools -Parent
if (-not $Exe) {
    $candidate = Join-Path $repo 'bin\Release\net10.0-windows10.0.19041.0\Amberpane.exe'
    if (Test-Path $candidate) {
        $Exe = $candidate
    } else {
        $found = Get-ChildItem (Join-Path $repo 'bin') -Recurse -Filter 'Amberpane.exe' -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($found) { $Exe = $found.FullName }
    }
}
if (-not $Exe -or -not (Test-Path $Exe)) { Write-Output 'Build first:  dotnet build -c Release'; exit 2 }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

# One DPI awareness for the whole run. The panel sits on a 96-DPI monitor next to a 150% one,
# and an unaware process gets virtualised coordinates from some APIs and physical ones from
# others - enough to aim a click at nothing. Per-monitor v2 keeps window rects, UIA rects and
# the cursor in the same space.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Dpi {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
}
'@
[void][Dpi]::SetProcessDpiAwarenessContext([IntPtr](-4))

$cs = @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class Behind {
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  /// <summary>The process's largest visible top-level window: the panel, not a tooltip.</summary>
  public static IntPtr Biggest(int pid) {
    IntPtr best = IntPtr.Zero; long bestArea = 0;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == (uint)pid && IsWindowVisible(h)) {
        RECT r;
        if (GetWindowRect(h, out r)) {
          long area = (long)(r.R - r.L) * (r.B - r.T);
          if (area > bestArea) { bestArea = area; best = h; }
        }
      }
      return true;
    }, IntPtr.Zero);
    return best;
  }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L; public int T; public int R; public int B; }
  public static int[] Rect(IntPtr h) { RECT r; if (!GetWindowRect(h, out r)) return new int[] {0,0,0,0}; return new int[] { r.L, r.T, r.R - r.L, r.B - r.T }; }
  public static bool NoActivate(IntPtr h) { return (GetWindowLongPtrW(h, -20).ToInt64() & 0x08000000L) != 0; }
  public static IntPtr Root(IntPtr h) { return h == IntPtr.Zero ? h : GetAncestor(h, 2); }
  public static IntPtr At(int x, int y) { var p = new POINT { X = x, Y = y }; return Root(WindowFromPoint(p)); }
  // CharSet.Unicode matters: without it the marshaller reads the wide title as ANSI and
  // every title comes back as its first letter, so a title match never succeeds.
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  /// <summary>A visible top-level window of this process with exactly this title.</summary>
  public static IntPtr Titled(int pid, string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == (uint)pid && IsWindowVisible(h)) {
        StringBuilder sb = new StringBuilder(256);
        GetWindowTextW(h, sb, 256);
        if (sb.ToString() == title) { found = h; return false; }
      }
      return true;
    }, IntPtr.Zero);
    return found;
  }
  public static IntPtr Fore() { return Root(GetForegroundWindow()); }
  public static void Click(int x, int y) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(150);
    mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(70);
    mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(300);
  }
}
'@
Add-Type -TypeDefinition $cs -Language CSharp
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$script:failures = 0
function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Output ("  PASS  " + $name + "  " + $detail) }
    else { Write-Output ("  FAIL  " + $name + "  " + $detail); $script:failures++ }
}
function New-Profile {
    $profile = Join-Path $env:TEMP ("amberpane-behind-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $profile | Out-Null
    # Skip the first-run checklist, which would otherwise open over the panel after three
    # seconds and take the clicks that this script needs to aim at the panel.
    Set-Content (Join-Path $profile 'prefs.json') '{"ConnectionChecklistSeen":true}' -Encoding UTF8
    return $profile
}
function Start-Panel([string]$profile, [string[]]$extra) {
    $args = @('--safe-mode', '--fresh-profile', $profile) + $extra
    $p = Start-Process $Exe -ArgumentList $args -PassThru
    for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh() }
    if ($p.MainWindowHandle -eq 0) { Write-Output 'the panel never showed a window'; exit 2 }
    # Let it finish creating, place itself and set its styles before anything is measured.
    Start-Sleep -Seconds 4
    $p.Refresh()
    return $p
}
function Stop-Panel($p) {
    if ($p) { try { $p.Refresh(); if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } } catch { } }
}
function Panel-Log([string]$profile) {
    $log = Join-Path $profile 'events.log'
    if (Test-Path $log) { return (Get-Content $log).Count }
    return 0
}
function Dump-Log([string]$profile) {
    Write-Output '--- the panel log, last lines ---'
    Get-Content (Join-Path $profile 'events.log') -ErrorAction SilentlyContinue | Select-Object -Last 10 |
        ForEach-Object { Write-Output ('  ' + $_) }
    Get-Content (Join-Path $profile 'widget.log') -ErrorAction SilentlyContinue | Select-Object -Last 6 |
        ForEach-Object { Write-Output ('  ' + $_) }
}

# ============================ phase 1: stays behind, and typing ============================
$profile1 = New-Profile
$panel1 = $null
$form = $null
try {
    $panel1 = Start-Panel $profile1 @()
    $ph = [Behind]::Root([Behind]::Biggest($panel1.Id))
    $pr = [Behind]::Rect($ph); $pl = [int]$pr[0]; $pt = [int]$pr[1]; $pw = [int]$pr[2]; $pht = [int]$pr[3]
    Write-Output ("phase 1  panel " + $ph + " at " + $pl + "," + $pt + " " + $pw + "x" + $pht)

    Check 'non-activating style is set' ([Behind]::NoActivate($ph)) 'WS_EX_NOACTIVATE'

    # The header has to answer a real mouse click. ui-smoke drives controls through UIA's
    # Invoke pattern, which reaches a button even when something invisible is covering it -
    # so an unclickable header stayed green there. This is the click a person makes, aimed
    # at where the button actually sits, with the window under the cursor checked first.
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($ph)
    foreach ($pair in @(@('Open settings', 'Amberpane settings'), @('Open the to-do list', 'Amberpane to-do'))) {
        $label = $pair[0]; $title = $pair[1]
        $el = $null
        foreach ($x in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
            if ($x.Current.Name -eq $label) { $el = $x; break }
        }
        if (-not $el) { Check ("a real click opens " + $title) $false ($label + ' not found'); continue }
        $rc = $el.Current.BoundingRectangle
        $cx = [int]($rc.X + $rc.Width / 2); $cy = [int]($rc.Y + $rc.Height / 2)
        if ([Behind]::At($cx, $cy) -ne $ph) {
            Check ("a real click opens " + $title) $false ('the point ' + $cx + ',' + $cy + ' is not over the panel')
            continue
        }
        [Behind]::Click($cx, $cy)
        $opened = $false; $held = [IntPtr]::Zero
        for ($i = 0; $i -lt 24 -and -not $opened; $i++) {
            Start-Sleep -Milliseconds 250
            $held = [Behind]::Titled($panel1.Id, $title)
            $opened = ($held -ne [IntPtr]::Zero)
        }
        Check ("a real click opens " + $title) $opened ('clicked ' + $cx + ',' + $cy + ' on ' + $label)
        if ($opened) {
            # Close it the way the panel offers, so the next click is not aimed at a dialog.
            $w = [System.Windows.Automation.AutomationElement]::FromHandle($held)
            $done = $null
            foreach ($x in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
                if ($x.Current.Name -eq 'Done' -or $x.Current.Name -eq 'Close') { $done = $x; break }
            }
            if ($done) { try { $done.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } }
            Start-Sleep -Milliseconds 700
        }
    }

    # A stand-in for whatever the owner keeps in front of the panel: a plain window over
    # the right half, so part of the panel stays reachable for the checks below.
    $halfW = [int]($pw / 2)
    $notchX = $pl + $halfW + 100
    $notchY = $pt
    $notchW = $halfW - 100
    $notchH = [int]($pht / 2)
    $form = New-Object System.Windows.Forms.Form
    $form.Text = 'AmberpaneE2E-Notch'
    $form.FormBorderStyle = 'None'
    $form.StartPosition = 'Manual'
    $form.Bounds = New-Object System.Drawing.Rectangle($notchX, $notchY, $notchW, $notchH)
    $form.Show(); $form.Activate() | Out-Null
    Start-Sleep -Milliseconds 900
    $th = [Behind]::Root($form.Handle)
    $ox = $pl + $pw - 200; $oy = $pt + 150

    [Behind]::Click($ox, $oy)
    Start-Sleep -Milliseconds 300
    Check 'a click is not raised over the app in front' ([Behind]::At($ox, $oy) -eq $th) 'the stand-in is still on top'
    Check 'a click does not take the foreground' ([Behind]::Fore() -ne $ph) 'foreground unchanged'

    # A text box is the one thing that needs the keyboard: walk down the left column until
    # a click brings the panel forward, which is what typing into the composer does.
    $boxY = 0
    foreach ($y in 480, 500, 520, 540, 560, 580, 600, 620, 640, 660, 680, 700, 720, 740, 760) {
        [Behind]::Click(($pl + 150), ($pt + $y))
        Start-Sleep -Milliseconds 250
        if ([Behind]::At($ox, $oy) -eq $ph) { $boxY = $y; break }
    }
    Check 'a click into a text box does come forward' ($boxY -gt 0) ("composer at y=" + $boxY)

    if ($boxY -gt 0) {
        # ...and clicking anywhere else in the panel drops it back behind, at once.
        [Behind]::Click(($pl + 190), ($pt + 300))
        Start-Sleep -Seconds 3
        Check 'it parks again after leaving the box' ([Behind]::At($ox, $oy) -eq $th) 'the stand-in is back on top'
        Check 'and is non-activating again' ([Behind]::NoActivate($ph)) 'WS_EX_NOACTIVATE restored'
    }
}
finally {
    if ($script:failures -gt 0) { Dump-Log $profile1 }
    if ($form) { try { $form.Close(); $form.Dispose() } catch { } }
    Stop-Panel $panel1
    Start-Sleep -Milliseconds 400
    Remove-Item $profile1 -Recurse -Force -ErrorAction SilentlyContinue
}

# ============ phase 2: a click delivered to a background panel actually fires ============
# Delivered is not the same as answered. "Dismiss" sits in the left half, so it is reachable
# exactly as it would be for the owner; a dismissal in demo mode reaches no phone and writes
# one line to events.log - that line is the proof the handler ran.
$profile2 = New-Profile
$panel2 = $null
try {
    $panel2 = Start-Panel $profile2 @('--demo')
    $ph2 = [Behind]::Root([Behind]::Biggest($panel2.Id))
    $pr2 = [Behind]::Rect($ph2)
    Write-Output ("phase 2  panel " + $ph2 + " at " + [int]$pr2[0] + "," + [int]$pr2[1] + " " + [int]$pr2[2] + "x" + [int]$pr2[3])

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $panel2.Id)
    $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
    $dismiss = $null
    for ($try = 0; $try -lt 8 -and -not $dismiss; $try++) {
        $all = @()
        try { $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) } catch { }
        foreach ($e in $all) {
            if ($e.Current.Name -eq 'Dismiss' -and $e.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $e.Current.IsEnabled) { $dismiss = $e; break }
        }
        if (-not $dismiss) { Start-Sleep -Milliseconds 600 }
    }
    Check 'a control is reachable in the uncovered half' ($dismiss -ne $null) 'Dismiss button found'
    if ($dismiss) {
        $dr = $dismiss.Current.BoundingRectangle
        $midX = [int]$pr2[0] + [int]([int]$pr2[2] / 2)
        Check 'that control is clear of the stand-in half' ($dr.X -lt $midX) ("dismiss x=" + [int]$dr.X + " < " + $midX)
        $before = Panel-Log $profile2
        [Behind]::Click([int]($dr.X + $dr.Width / 2), [int]($dr.Y + $dr.Height / 2))
        Start-Sleep -Milliseconds 1200
        $after = Panel-Log $profile2
        $fired = $false
        if ($after -gt $before) {
            $fired = (Get-Content (Join-Path $profile2 'events.log') | Select-Object -Last 3 |
                      Where-Object { $_ -match 'notification\.dismiss' }).Count -gt 0
        }
        Check 'the click actually fires the control' ($after -gt $before -and $fired) ('log ' + $before + ' -> ' + $after)
        Check 'and the panel is still non-activating' ([Behind]::NoActivate($ph2)) 'WS_EX_NOACTIVATE'
    }
}
finally {
    if ($script:failures -gt 0) { Dump-Log $profile2 }
    Stop-Panel $panel2
    Start-Sleep -Milliseconds 400
    Remove-Item $profile2 -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures -gt 0) { Write-Output ("FAILED: " + $failures + " check(s)"); exit 1 }
Write-Output 'PASS: the panel stays behind other windows, still answers clicks, and still lets you type.'
exit 0
