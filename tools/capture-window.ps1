# Captures the main window of a process with PrintWindow (works when it is behind
# other windows, unlike a screen grab).
#   powershell -File tools/capture-window.ps1 -ProcessName Amberpane -Out C:\path\shot.png
param(
    [string]$ProcessName = "Amberpane",
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$MinWidth = 800,
    [string]$TitleContains = "",
    [string]$ExcludeTitle = ""
)

Add-Type -AssemblyName System.Drawing

# The capturing process must be per-monitor DPI aware, or GetWindowRect speaks DIP and
# PrintWindow clips the window when the display is scaled above 100%.
try {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public class DpiGuard {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
"@
    [void][DpiGuard]::SetProcessDpiAwarenessContext([IntPtr](-4))
} catch { }

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class AmberCapture {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int n);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

$proc = Get-Process $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Output "process '$ProcessName' is not running"; exit 1 }

$target = [IntPtr]::Zero
$pidWanted = $proc.Id
$cb = [AmberCapture+EnumProc]{
    param($h, $l)
    $pid2 = 0
    [void][AmberCapture]::GetWindowThreadProcessId($h, [ref]$pid2)
    if ($pid2 -eq $pidWanted -and [AmberCapture]::IsWindowVisible($h)) {
        $r = New-Object AmberCapture+RECT
        [void][AmberCapture]::GetWindowRect($h, [ref]$r)
        $sb = New-Object System.Text.StringBuilder 512
        [void][AmberCapture]::GetWindowTextW($h, $sb, 512)
        $title = $sb.ToString()
        $titleOk = ($TitleContains -eq "" -or $title.Contains($TitleContains))
        $excludeOk = ($ExcludeTitle -eq "" -or -not $title.Contains($ExcludeTitle))
        if (($r.Right - $r.Left) -gt $MinWidth -and $titleOk -and $excludeOk) { $script:target = $h; return $false }
    }
    return $true
}
[void][AmberCapture]::EnumWindows($cb, [IntPtr]::Zero)

if ($target -eq [IntPtr]::Zero) { Write-Output "no visible window for $ProcessName"; exit 1 }

$r = New-Object AmberCapture+RECT
[void][AmberCapture]::GetWindowRect($target, [ref]$r)
$w = $r.Right - $r.Left
$h = $r.Bottom - $r.Top

$folder = Split-Path $Out -Parent
if ($folder -and -not (Test-Path $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }

$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [AmberCapture]::PrintWindow($target, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

Write-Output ("window " + $w + "x" + $h + " at " + $r.Left + "," + $r.Top + " -> " + $Out + " (printwindow=" + $ok + ")")
