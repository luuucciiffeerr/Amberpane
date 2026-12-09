# Proves the panel behaves as the most background window on its monitor, and that it still
# answers the mouse and still lets you type:
#
#   powershell -File tools/e2e-behind.ps1
#
# Why it exists: the owner keeps another app (Smart Notch) deliberately in front of the
# panel. Clicking the panel used to activate it, which raised it over that app. The panel
# now carries WS_EX_NOACTIVATE, so a click is delivered but never activates it, and the
# one case that needs the keyboard - a click into a text box - takes the foreground on
# purpose and gives it back when the box is left.
#
# The run is isolated: --safe-mode --fresh-profile <temp>, so the owner's live panel and
# preferences are never touched (and the single-instance mutex is bypassed on purpose).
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
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public static int[] Rect(IntPtr h) { RECT r; if (!GetWindowRect(h, out r)) return new int[] {0,0,0,0}; return new int[] { r.L, r.T, r.R - r.L, r.B - r.T }; }
  public static bool NoActivate(IntPtr h) { return (GetWindowLongPtrW(h, -20).ToInt64() & 0x08000000L) != 0; }
  public static IntPtr Root(IntPtr h) { return h == IntPtr.Zero ? h : GetAncestor(h, 2); }
  public static IntPtr At(int x, int y) { var p = new POINT { X = x, Y = y }; return Root(WindowFromPoint(p)); }
  public static IntPtr Fore() { return Root(GetForegroundWindow()); }
  public static void Click(int x, int y) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(150);
    mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(70);
    mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(300);
  }
}
'@
Add-Type -TypeDefinition $cs -Language CSharp

$failures = 0
function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Output ("  PASS  " + $name + "  " + $detail) }
    else { Write-Output ("  FAIL  " + $name + "  " + $detail); $script:failures++ }
}

$profile = Join-Path $env:TEMP ("amberpane-behind-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $profile | Out-Null
# A test profile: skip the first-run checklist, which would otherwise open over the panel
# after three seconds and take the clicks that this script needs to aim at the panel.
Set-Content (Join-Path $profile 'prefs.json') '{"ConnectionChecklistSeen":true}' -Encoding UTF8
$panel = $null
$form = $null
try {
    $panel = Start-Process $Exe -ArgumentList @('--safe-mode', '--fresh-profile', $profile) -PassThru
    for ($i = 0; $i -lt 40 -and $panel.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $panel.Refresh() }
    if ($panel.MainWindowHandle -eq 0) { Write-Output 'the panel never showed a window'; exit 2 }
    # Let it finish creating, place itself and set its styles before anything is measured.
    Start-Sleep -Seconds 4
    $panel.Refresh()
    $ph = [Behind]::Root([Behind]::Biggest($panel.Id))
    $pr = [Behind]::Rect($ph); $pl = [int]$pr[0]; $pt = [int]$pr[1]; $pw = [int]$pr[2]; $pht = [int]$pr[3]
    Write-Output ("panel " + $ph + " at " + $pl + "," + $pt + " " + $pw + "x" + $pht)

    Check 'non-activating style is set' ([Behind]::NoActivate($ph)) 'WS_EX_NOACTIVATE'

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
    if ($failures -gt 0) {
        Write-Output '--- the panel log, last lines ---'
        Get-Content (Join-Path $profile 'events.log') -ErrorAction SilentlyContinue | Select-Object -Last 8 |
            ForEach-Object { Write-Output ('  ' + $_) }
        Get-Content (Join-Path $profile 'widget.log') -ErrorAction SilentlyContinue | Select-Object -Last 6 |
            ForEach-Object { Write-Output ('  ' + $_) }
    }
    if ($form) { try { $form.Close(); $form.Dispose() } catch { } }
    if ($panel) { try { $panel.Refresh(); if (-not $panel.HasExited) { Stop-Process -Id $panel.Id -Force } } catch { } }
    Start-Sleep -Milliseconds 400
    Remove-Item $profile -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures -gt 0) { Write-Output ("FAILED: " + $failures + " check(s)"); exit 1 }
Write-Output 'PASS: the panel stays behind other windows, and still answers clicks and typing.'
exit 0
