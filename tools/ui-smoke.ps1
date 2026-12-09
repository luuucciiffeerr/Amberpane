<#
UI smoke: drives every control on every surface and asserts an observable result.

    powershell -NoProfile -File tools/ui-smoke.ps1
    powershell -NoProfile -File tools/ui-smoke.ps1 -NoSweep      # skip the leftover sweep
    powershell -NoProfile -File tools/ui-smoke.ps1 -KeepOpen     # leave the panel for a look

It runs against a throwaway profile (--fresh-profile --demo --nectar-dir --todo-file),
so the owner's real preferences, real phone and real to-do file are never touched.
The plan it implements is docs/UI-TEST-PLAN.md.

Exit code 0 = every assertion passed. 1 = at least one FAIL. 2 = could not start.
#>
param(
    [string]$Exe = '',
    [string]$OutDir = '',
    [switch]$NoSweep,
    [switch]$KeepOpen
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$repo = Split-Path $tools -Parent

if (-not $Exe) {
    $candidate = Join-Path $repo 'bin\Release\net10.0-windows10.0.19041.0\Amberpane.exe'
    if (Test-Path $candidate) { $Exe = $candidate }
    else {
        $found = Get-ChildItem (Join-Path $repo 'bin') -Recurse -Filter 'Amberpane.exe' -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($found) { $Exe = $found.FullName }
    }
}
if (-not $Exe -or -not (Test-Path $Exe)) { Write-Output 'Build first:  dotnet build -c Release'; exit 2 }
$Exe = (Resolve-Path $Exe).Path

if (-not $OutDir) { $OutDir = Join-Path $env:TEMP ('amberpane-ui-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$profileDir = Join-Path $OutDir 'profile'
$nectarDir  = Join-Path $OutDir 'nectar'
$todoFile   = Join-Path $OutDir 'tasks.json'
New-Item -ItemType Directory -Force -Path $profileDir, $nectarDir | Out-Null
Set-Content -Path $todoFile -Value '{ "tasks": [] }' -Encoding UTF8
# Pre-seed the profile: skip the first-run checklist, and give the launcher two sites so
# the profile-menu flow has a real tile to click (a fresh profile ships with none).
$seed = @'
{
  "ConnectionChecklistSeen": true,
  "Sites": [
    { "Name": "Gmail",   "Url": "https://mail.google.com/", "Glyph": "G", "Ai": false },
    { "Name": "ChatGPT", "Url": "https://chatgpt.com/",     "Glyph": "C", "Ai": true  }
  ]
}
'@
Set-Content -Path (Join-Path $profileDir 'prefs.json') -Value $seed -Encoding UTF8
$logFile = Join-Path $profileDir 'events.log'

Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$cs = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class Ui {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint f, IntPtr extra);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

  public static void Awareness() { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }

  // The panel is a background window: a synthetic click lands on whatever is on top at that
  // point, so the foreground window is pushed out of the way first (never the panel itself).
  public static int MoveAway(int pid) {
    IntPtr fg = GetForegroundWindow();
    if (fg == IntPtr.Zero) return 0;
    uint p; GetWindowThreadProcessId(fg, out p);
    if (p == (uint)pid) return 0;
    SetWindowPos(fg, IntPtr.Zero, 40, 40, 1000, 560, 0x0040);   // SWP_NOACTIVATE
    return 1;
  }

  public static void Click(int x, int y, bool right) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(150);
    uint down = right ? 0x0008u : 0x0002u;
    uint up   = right ? 0x0010u : 0x0004u;
    mouse_event(down, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(90);
    mouse_event(up,   0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(180);
  }
  public static void Escape() {
    keybd_event(0x1B, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(40);
    keybd_event(0x1B, 0, 2, IntPtr.Zero); System.Threading.Thread.Sleep(120);
  }

  // Native dialogs (#32770) cancel on WM_CLOSE: a MessageBox closes as its default (No),
  // a file dialog as Cancel. Popup menus are #32768. Returns how many were closed.
  public static int CloseDialogs(int pid, bool menusToo) {
    int n = 0;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != (uint)pid || !IsWindowVisible(h)) return true;
      var sb = new StringBuilder(64); GetClassName(h, sb, sb.Capacity);
      string c = sb.ToString();
      // #32770 = Win32 dialog (MessageBox, file picker). #32768 = Win32 menu.
      // "Popup" = a WPF ContextMenu/ToolTip, which is its own HwndSource.
      if (c == "#32770" || (menusToo && (c == "#32768" || c == "Popup"))) {
        PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); n++;
      }
      return true;
    }, IntPtr.Zero);
    return n;
  }

  public static int[] Rect(IntPtr h) { RECT r; if (!GetWindowRect(h, out r)) return new int[] {0,0,0,0}; return new int[] { r.L, r.T, r.R-r.L, r.B-r.T }; }

  public static bool Grab(IntPtr h, string path) {
    RECT r; if (!GetWindowRect(h, out r)) return false;
    int w = r.R-r.L, ht = r.B-r.T;
    if (w <= 0 || ht <= 0) return false;
    using (var bmp = new System.Drawing.Bitmap(w, ht)) {
      using (var g = System.Drawing.Graphics.FromImage(bmp)) {
        IntPtr hdc = g.GetHdc();
        bool ok = PrintWindow(h, hdc, 2);
        g.ReleaseHdc(hdc);
        if (!ok) return false;
      }
      bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
    return true;
  }
}
'@
Add-Type -TypeDefinition $cs -Language CSharp -ReferencedAssemblies System.Drawing
[Ui]::Awareness()

# ------------------------------- reporting -------------------------------
$script:Pass = 0; $script:Fail = 0; $script:Skip = 0
$script:Lines = New-Object System.Collections.Generic.List[string]
$script:AppPid = 0
$script:PanelMid = 0

function Say([string]$t) { $script:Lines.Add($t); Write-Output $t }
function Assert([string]$name, $ok, [string]$detail = '') {
    if ($ok) { $script:Pass++; Say ('PASS  ' + $name + $(if ($detail) { '  [' + $detail + ']' } else { '' })) }
    else     { $script:Fail++; Say ('FAIL  ' + $name + $(if ($detail) { '  -- ' + $detail } else { '' })) }
}
function Skip([string]$name, [string]$why) { $script:Skip++; Say ('SKIP  ' + $name + '  (' + $why + ')') }
function Note([string]$t) { Say ('NOTE  ' + $t) }

# ------------------------------- UIA helpers -------------------------------
function TopWindows([int]$procId) {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $c)
}
function MainWindow([int]$procId, [string]$name) {
    foreach ($w in (TopWindows $procId)) {
        try { if ($w.Current.Name -eq $name) { return $w } } catch {}
    }
    return $null
}
function WaitWindow([int]$procId, [string]$name, [int]$ms = 8000) {
    $end = [DateTime]::Now.AddMilliseconds($ms)
    while ([DateTime]::Now -lt $end) {
        $w = MainWindow $procId $name
        if ($w) { return $w }
        Start-Sleep -Milliseconds 200
    }
    return $null
}
function Desc($win) {
    if (-not $win) { return @() }
    $a = $null
    for ($i = 0; $i -lt 8; $i++) {
        try { $a = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) } catch { $a = $null }
        if ($a -and $a.Count -gt 0) { return $a }
        Start-Sleep -Milliseconds 300
    }
    if ($a) { return $a }
    return @()
}
function FirstBy($win, [string]$name, [string]$type = '', [switch]$Contains) {
    foreach ($e in (Desc $win)) {
        try {
            $n = $e.Current.Name
            if (-not $n) { continue }
            $hit = if ($Contains) { $n.Contains($name) } else { $n -eq $name }
            if (-not $hit) { continue }
            if ($type) { if ($e.Current.ControlType.ProgrammaticName -ne ('ControlType.' + $type)) { continue } }
            return $e
        } catch {}
    }
    return $null
}
function ByName($win, [string]$name) { return FirstBy $win $name }
function ByNameLike($win, [string]$part) { return FirstBy $win $part '' -Contains }
function ById($win, [string]$id) {
    foreach ($e in (Desc $win)) {
        try { if ($e.Current.AutomationId -eq $id) { return $e } } catch {}
    }
    return $null
}
function InvokeEl($el) {
    if (-not $el) { return $false }
    $o = $null
    try {
        if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$o)) {
            ([System.Windows.Automation.InvokePattern]$o).Invoke(); return $true
        }
        # SelectionItem before Toggle: a RadioButton offers both, and Toggle would clear an
        # already-checked choice instead of selecting it.
        if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$o)) {
            ([System.Windows.Automation.SelectionItemPattern]$o).Select(); return $true
        }
        if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$o)) {
            ([System.Windows.Automation.TogglePattern]$o).Toggle(); return $true
        }
    } catch { return $false }
    return $false
}
function ClickEl($el, [switch]$Right) {
    if (-not $el) { return $false }
    $r = $el.Current.BoundingRectangle
    if ($r.Width -le 1 -or $r.Height -le 1) { return $false }
    [void][Ui]::MoveAway($script:AppPid)
    [Ui]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), [bool]$Right)
    return $true
}
function SetText($el, [string]$text) {
    if (-not $el) { return $false }
    $o = $null
    try {
        if ($el.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$o)) {
            ([System.Windows.Automation.ValuePattern]$o).SetValue($text); return $true
        }
    } catch {}
    return $false
}
function Signature($win) {
    $parts = @()
    foreach ($e in (Desc $win)) {
        try {
            $n = $e.Current.Name
            if ($n) { $n = ($n -replace '[0-9]', '') }
            $parts += ($e.Current.ControlType.ProgrammaticName + '|' + $n)
        } catch {}
    }
    return (($parts | Sort-Object) -join "`n")
}
function LogCount { if (Test-Path $logFile) { return (Get-Content $logFile).Count } return 0 }
function Panel {
    # UIA can drop a window for a moment while a card rebuilds, so a single miss is not
    # "the panel died". Retry for about two seconds before believing it.
    for ($i = 0; $i -lt 6; $i++) {
        $w = MainWindow $script:AppPid 'Amberpane'
        if ($w) { return $w }
        Start-Sleep -Milliseconds 350
    }
    return $null
}
function WinCount { try { return (TopWindows $script:AppPid).Count } catch { return 0 } }
function DismissDialogs([switch]$Menus) {
    $n = [Ui]::CloseDialogs($script:AppPid, [bool]$Menus)
    if ($n -gt 0) { Start-Sleep -Milliseconds 400 }
    return $n
}
function Shot([string]$tag) {
    try {
        if ($script:PanelHwnd -ne [IntPtr]::Zero) {
            [void][Ui]::Grab($script:PanelHwnd, (Join-Path $OutDir ($tag + '.png')))
        }
    } catch {}
}
function CloseAll($names) {
    foreach ($n in $names) {
        $guard = 0
        while ($guard -lt 6) {
            $b = FirstBy (Panel) $n 'Button'
            if (-not $b) { break }
            [void](InvokeEl $b)
            Start-Sleep -Milliseconds 300
            $guard++
        }
    }
}
function Flow([string]$name, [scriptblock]$body) {
    Say ''
    Say ('--- ' + $name + ' ---')
    try { & $body }
    catch {
        Assert ($name + ' did not throw') $false $_.Exception.Message
        Shot ('fail-' + ($name -replace '[^A-Za-z0-9]', '-'))
    }
    finally { [void](DismissDialogs) }
}

# ------------------------------- safety: real prefs -------------------------------
$realPrefs = Join-Path $env:LOCALAPPDATA 'Amberpane\prefs.json'
$realTodo  = Join-Path $env:APPDATA 'todo\tasks.json'
function HashOf([string]$p) { if (Test-Path $p) { return (Get-FileHash -Algorithm SHA256 $p).Hash } return 'absent' }
$realPrefsBefore = HashOf $realPrefs
$realTodoBefore  = HashOf $realTodo

Say 'Amberpane UI smoke'
Say ('exe:     ' + $Exe)
Say ('out:     ' + $OutDir)

# ------------------------------- launch -------------------------------
$proc = $null
try {
    $argLine = '--fresh-profile "{0}" --nectar-dir "{1}" --todo-file "{2}" --demo' -f $profileDir, $nectarDir, $todoFile
    $proc = Start-Process -FilePath $Exe -ArgumentList $argLine -PassThru
    $script:AppPid = $proc.Id
    for ($i = 0; $i -lt 80 -and $proc.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 300; $proc.Refresh() }
    if ($proc.MainWindowHandle -eq 0) { Say 'the panel never showed a window'; exit 2 }
    Start-Sleep -Seconds 4
    $panel = Panel
    if (-not $panel) { Say 'no UIA window for the panel'; exit 2 }
    $pr = $panel.Current.BoundingRectangle
    Say ('panel:   ' + [int]$pr.X + ',' + [int]$pr.Y + ' ' + [int]$pr.Width + 'x' + [int]$pr.Height)
    $script:PanelMid = [int]($pr.X + $pr.Width / 2)
    $script:PanelRect = $pr
    # Hold the panel's own handle: Process.MainWindowHandle can drift to a tooltip popup.
    $script:PanelHwnd = [IntPtr]$panel.Current.NativeWindowHandle
    [void][Ui]::MoveAway($script:AppPid)

    # ============================ PHASE A: coverage audit ============================
    Flow 'A. coverage audit' {
        $bad = @()
        $disabled = @()
        $count = 0
        foreach ($e in (Desc (Panel))) {
            try {
                $o = $null
                $actionable = $false
                if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$o)) { $actionable = $true }
                elseif ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$o)) { $actionable = $true }
                elseif ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$o)) { $actionable = $true }
                if (-not $actionable) { continue }
                $count++
                $c = $e.Current
                # Rows in a scrolled list are allowed to be offscreen: the scroll bar is how
                # a user reaches them. Everything else must be on screen and hit-testable.
                $inList = $c.ControlType.ProgrammaticName -eq 'ControlType.DataItem'
                if ($c.IsOffscreen -and -not $inList) { $bad += ('offscreen: ' + $c.Name); continue }
                if ($c.BoundingRectangle.Width -lt 2 -or $c.BoundingRectangle.Height -lt 2) { $bad += ('zero-size: ' + $c.Name); continue }
                if ([string]::IsNullOrWhiteSpace($c.Name) -and [string]::IsNullOrWhiteSpace($c.AutomationId)) { $bad += ('unnamed: ' + $c.ControlType.ProgrammaticName); continue }
                if (-not $c.IsEnabled) { $disabled += $c.Name }
            } catch {}
        }
        Assert 'every actionable control is reachable' ($bad.Count -eq 0) ('checked ' + $count + '; ' + ($bad -join '; '))
        Assert 'no control is disabled in demo' ($disabled.Count -eq 0) (($disabled | Select-Object -Unique) -join ', ')
    }

    # ============================ PHASE B: flows ============================
    Flow 'B1. header -> Settings (all pages)' {
        $btn = FirstBy (Panel) 'Open settings' 'Button'
        Assert 'Settings button present and enabled' ($btn -ne $null -and $btn.Current.IsEnabled)
        if (-not $btn) { return }
        [void](InvokeEl $btn)
        $sw = WaitWindow $script:AppPid 'Amberpane settings'
        Assert 'settings window opens' ($sw -ne $null)
        if (-not $sw) { return }
        $wr = $sw.Current.BoundingRectangle
        $bodyLeft = [int]$wr.X + 200
        $nav = @()
        foreach ($e in (Desc $sw)) {
            try { if ($e.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' -and $e.Current.Name) { $nav += $e.Current.Name } } catch {}
        }
        $nav = $nav | Select-Object -Unique
        Assert 'settings has its pages' ($nav.Count -ge 10) ($nav -join ', ')
        foreach ($pg in $nav) {
            $item = FirstBy $sw $pg 'ListItem'
            if (-not $item) { Assert ('page selectable: ' + $pg) $false 'nav item missing'; continue }
            [void](InvokeEl $item)
            Start-Sleep -Milliseconds 400
            $inBody = 0
            foreach ($e in (Desc $sw)) {
                try {
                    if (-not $e.Current.Name) { continue }
                    $r = $e.Current.BoundingRectangle
                    if ($r.Width -gt 2 -and $r.X -gt $bodyLeft) { $inBody++ }
                } catch {}
            }
            Assert ('page renders: ' + $pg) ($inBody -gt 0) ('body elements: ' + $inBody)
        }
        [void](InvokeEl (FirstBy $sw 'Done' 'Button'))
        Start-Sleep -Milliseconds 700
        Assert 'Done closes settings' ((MainWindow $script:AppPid 'Amberpane settings') -eq $null)
    }

    Flow 'B2. header -> To-do (add, complete, delete)' {
        $btn = FirstBy (Panel) 'Open the to-do list' 'Button'
        Assert 'To-do button present' ($btn -ne $null)
        if (-not $btn) { return }
        [void](InvokeEl $btn)
        $tw = WaitWindow $script:AppPid 'Amberpane to-do'
        Assert 'to-do window opens' ($tw -ne $null)
        if (-not $tw) { return }
        $box = ById $tw 'addBox'
        Assert 'to-do add box present' ($box -ne $null)
        if ($box) {
            [void](SetText $box 'UI smoke task')
            Start-Sleep -Milliseconds 200
            [void](InvokeEl (ById $tw 'btnAdd'))
            Start-Sleep -Milliseconds 900
            $file = Get-Content $todoFile -Raw
            Assert 'a new task reaches the to-do file' ($file -match 'UI smoke task')
            $tick = FirstBy $tw 'Mark done: UI smoke task' 'Button' -Contains
            Assert 'the new task appears in the list' ($tick -ne $null)
            if ($tick) {
                [void](InvokeEl $tick)
                Start-Sleep -Milliseconds 900
                $file = Get-Content $todoFile -Raw
                Assert 'completion reaches the file' ($file -match '"done"\s*:\s*true' -or $file -match '"Done"\s*:\s*true')
                # The "Open" filter hides a completed task, which is the point of the
                # filter - so switch to "All" to reach it again.
                $all = ById $tw 'segAll'
                if ($all) { [void](InvokeEl $all); Start-Sleep -Milliseconds 700 }
                Assert 'a completed task is still visible under All' ((FirstBy $tw 'Mark not done: UI smoke task' 'Button' -Contains) -ne $null)
                $del = FirstBy $tw 'Delete this task' 'Button'
                if ($del) { [void](InvokeEl $del); Start-Sleep -Milliseconds 900 }
                $file = Get-Content $todoFile -Raw
                Assert 'the task can be deleted' (-not ($file -match 'UI smoke task'))
                $open = ById $tw 'segOpen'
                if ($open) { [void](InvokeEl $open); Start-Sleep -Milliseconds 300 }
            }
        }
        [void](InvokeEl (ById $tw 'btnClose'))
        Start-Sleep -Milliseconds 700
        Assert 'Close closes to-do' ((MainWindow $script:AppPid 'Amberpane to-do') -eq $null)
    }

    Flow 'B3. header -> NectarLink (no crash, leaves a status)' {
        $before = LogCount
        $btn = FirstBy (Panel) 'Open NectarLink' 'Button'
        Assert 'NectarLink button present' ($btn -ne $null)
        if ($btn) { [void](InvokeEl $btn); Start-Sleep -Milliseconds 900 }
        Assert 'NectarLink click is logged' ((LogCount) -gt $before) ('log +' + ((LogCount) - $before))
        Assert 'panel still alive after NectarLink' ((Panel) -ne $null)
    }

    Flow 'B4. phone toggles (each is acted on)' {
        foreach ($t in @('Wi-Fi', 'Bluetooth', 'DND', 'Ringer: vibrate', 'Torch')) {
            $btn = FirstBy (Panel) $t 'Button'
            # The ringer button's label carries the current mode ("Ringer: vibrate"), which
            # is exactly the sort of thing a state change can rewrite, so match it loosely.
            if (-not $btn -and $t.StartsWith('Ringer')) { $btn = FirstBy (Panel) 'Ringer' 'Button' -Contains }
            if (-not $btn) { Assert ('toggle present: ' + $t) $false; continue }
            $before = LogCount
            [void](InvokeEl $btn)
            Start-Sleep -Milliseconds 900
            Assert ('toggle is acted on: ' + $t) ((LogCount) -gt $before) ('log +' + ((LogCount) - $before))
            [void](DismissDialogs)
        }
    }

    Flow 'B5. notifications (dismiss, clear all)' {
        Assert 'notifications card is present' ((FirstBy (Panel) 'Dismiss' 'Button') -ne $null)
        $before = LogCount
        $d = FirstBy (Panel) 'Dismiss' 'Button'
        if ($d) { [void](InvokeEl $d); Start-Sleep -Milliseconds 900 }
        Assert 'dismiss is acted on (logged)' ((LogCount) -gt $before) ('log +' + ((LogCount) - $before))
        $before = LogCount
        $clear = FirstBy (Panel) 'Clear all' 'Button'
        if ($clear) { [void](InvokeEl $clear); Start-Sleep -Milliseconds 1600 }
        Assert 'clear all is acted on (logged)' ((LogCount) -gt $before) ('log +' + ((LogCount) - $before))
        # Demo has no agent, so nothing can really be dismissed. The bug this pins: the
        # status line used to say "Cleared 2 notifications." anyway.
        $tail = Get-Content $logFile -Raw
        Assert 'clear all never claims a success it did not have' ($tail -notmatch 'clear all -> cleared')
        Assert 'panel survives the notification actions' ((Panel) -ne $null)
    }

    Flow 'B6. chat reply (open, cancel)' {
        $reply = FirstBy (Panel) 'Reply' 'Button'
        if ($reply) {
            [void](InvokeEl $reply)
            Start-Sleep -Milliseconds 600
            $cancel = FirstBy (Panel) 'Cancel' 'Button'
            Assert 'reply composer opens' ($cancel -ne $null)
            if ($cancel) { [void](InvokeEl $cancel); Start-Sleep -Milliseconds 500 }
            Assert 'cancel closes the composer' ((FirstBy (Panel) 'Cancel' 'Button') -eq $null)
        } else {
            Skip 'chat reply' 'no Reply control in demo'
        }
    }

    Flow 'B7. music transport' {
        $before = LogCount
        foreach ($id in @('btnMusicMode', 'btnMusicPlay')) {
            $b = ById (Panel) $id
            if ($b) { [void](InvokeEl $b); Start-Sleep -Milliseconds 500 }
        }
        Assert 'music controls present' ((ById (Panel) 'btnMusicPlay') -ne $null)
        Assert 'music controls do not crash the panel' ((Panel) -ne $null)
    }

    Flow 'B8. process list (select, right-click menu, cancel)' {
        $grid = ById (Panel) 'lvRam'
        Assert 'process list present' ($grid -ne $null)
        if (-not $grid) { return }
        $row = $null
        foreach ($e in (Desc $grid)) {
            if ($e.Current.ControlType.ProgrammaticName -eq 'ControlType.DataItem') { $row = $e; break }
        }
        Assert 'process rows are selectable' ($row -ne $null)
        if (-not $row) { return }
        $rowsBefore = 0
        foreach ($e in (Desc $grid)) {
            if ($e.Current.ControlType.ProgrammaticName -eq 'ControlType.DataItem') { $rowsBefore++ }
        }
        [void](InvokeEl $row)
        Start-Sleep -Milliseconds 300
        $menu = $null
        for ($attempt = 1; $attempt -le 3 -and -not $menu; $attempt++) {
            [void](ClickEl $row -Right)
            Start-Sleep -Milliseconds 900
            foreach ($w in (TopWindows $script:AppPid)) {
                $e = ByName $w 'End task'
                if ($e) { $menu = $e; break }
            }
            if (-not $menu) { [void](DismissDialogs -Menus) }
        }
        if (-not $menu) {
            $names = @()
            foreach ($w in (TopWindows $script:AppPid)) { $names += ("'" + $w.Current.Name + "'/" + $w.Current.ClassName) }
            Note ('no menu after 3 right-clicks; windows: ' + ($names -join ', '))
        }
        Assert 'the row context menu offers End task' ($menu -ne $null)
        # A WPF context menu is a popup with its own mouse capture; what closes it for a person
# is a click outside it, so the harness clicks the panel's empty bottom-left corner.
[void][Ui]::MoveAway($script:AppPid)
$pr = $script:PanelRect
[Ui]::Click([int]$pr.X + 6, [int]($pr.Y + $pr.Height) - 6, $false)
        Start-Sleep -Milliseconds 700
        $stillThere = $false
        foreach ($w in (TopWindows $script:AppPid)) { if (ByName $w 'End task') { $stillThere = $true } }
        if ($stillThere) { [void][Ui]::CloseDialogs($script:AppPid, $true); Start-Sleep -Milliseconds 400 }
        Assert 'the context menu dismisses' (-not $stillThere)
        $rowsAfter = 0
        foreach ($e in (Desc (ById (Panel) 'lvRam'))) {
            if ($e.Current.ControlType.ProgrammaticName -eq 'ControlType.DataItem') { $rowsAfter++ }
        }
        Assert 'no process was ended by the menu' ($rowsAfter -eq $rowsBefore) ($rowsAfter.ToString() + '/' + $rowsBefore.ToString())
        Assert 'panel survives the process menu' ((Panel) -ne $null)
    }

    Flow 'B9. launcher tile -> profile menu opens on the RIGHT' {
        $tile = ByName (Panel) 'Gmail'
        Assert 'a launcher tile is present' ($tile -ne $null)
        if (-not $tile) { return }
        [void](ClickEl $tile)
        Start-Sleep -Milliseconds 1200
        $title = ByNameLike (Panel) 'in a profile'
        Assert 'profile menu opens' ($title -ne $null)
        if ($title) {
            $tr = $title.Current.BoundingRectangle
            Assert 'profile menu is on the right half' ($tr.X -gt $script:PanelMid) ('left edge ' + [int]$tr.X + ' > mid ' + $script:PanelMid)
        }
        $close = FirstBy (Panel) 'Close the profile menu' 'Button'
        if ($close) { [void](InvokeEl $close); Start-Sleep -Milliseconds 600 }
        Assert 'profile menu closes' ((ByNameLike (Panel) 'in a profile') -eq $null)
    }

    Flow 'B10. add-site dialog opens on the RIGHT, cancels' {
        $adds = @()
        foreach ($e in (Desc (Panel))) {
            try { if ($e.Current.Name -eq '+ Add' -and $e.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') { $adds += $e } } catch {}
        }
        Assert 'add-site button present' ($adds.Count -gt 0)
        if ($adds.Count -eq 0) { return }
        [void](InvokeEl $adds[0])
        Start-Sleep -Milliseconds 800
        $title = ByName (Panel) 'Add a site'
        Assert 'add-site dialog opens' ($title -ne $null)
        if ($title) {
            $tr = $title.Current.BoundingRectangle
            Assert 'add-site dialog is on the right half' ($tr.X -gt $script:PanelMid) ('left edge ' + [int]$tr.X + ' > mid ' + $script:PanelMid)
        }
        $cancel = FirstBy (Panel) 'Cancel' 'Button'
        if ($cancel) { [void](InvokeEl $cancel); Start-Sleep -Milliseconds 500 }
        Assert 'add-site dialog closes' ((ByName (Panel) 'Add a site') -eq $null)
    }

    Flow 'B11. Claude panel opens on the RIGHT, cancels' {
        $gear = FirstBy (Panel) 'Claude server settings' 'Button'
        Assert 'claude gear present' ($gear -ne $null)
        if (-not $gear) { return }
        [void](InvokeEl $gear)
        Start-Sleep -Milliseconds 800
        $title = ByName (Panel) 'Claude monitor server'
        Assert 'claude panel opens' ($title -ne $null)
        if ($title) {
            $tr = $title.Current.BoundingRectangle
            Assert 'claude panel is on the right half' ($tr.X -gt $script:PanelMid) ('left edge ' + [int]$tr.X + ' > mid ' + $script:PanelMid)
        }
        $cancel = FirstBy (Panel) 'Cancel' 'Button'
        if ($cancel) { [void](InvokeEl $cancel); Start-Sleep -Milliseconds 500 }
        Assert 'claude panel closes' ((ByName (Panel) 'Claude monitor server') -eq $null)
    }

    Flow 'B12. earbuds controls' {
        $before = Signature (Panel)
        foreach ($n in @('Set noise cancelling', 'Set transparency', 'Set normal mode', 'Toggle gaming mode', 'Toggle 3D sound')) {
            $b = FirstBy (Panel) $n 'Button'
            if ($b) { [void](InvokeEl $b); Start-Sleep -Milliseconds 350 }
            else { Assert ('earbuds control present: ' + $n) $false }
        }
        Assert 'earbuds controls react' ($before -ne (Signature (Panel)))
    }

    Flow 'B13. Claude usage refresh' {
        $b = FirstBy (Panel) 'Refresh claude usage' 'Button'
        Assert 'claude refresh present' ($b -ne $null)
        if ($b) { [void](InvokeEl $b); Start-Sleep -Milliseconds 800 }
        Assert 'claude refresh does not crash' ((Panel) -ne $null)
    }

    Flow 'B14. settings deep pass (theme round-trips)' {
        [void](InvokeEl (FirstBy (Panel) 'Open settings' 'Button'))
        $sw = WaitWindow $script:AppPid 'Amberpane settings'
        if (-not $sw) { Assert 'settings reopens' $false; return }
        [void](InvokeEl (FirstBy $sw 'Appearance' 'ListItem'))
        Start-Sleep -Milliseconds 500
        $startTheme = (Get-Content (Join-Path $profileDir 'prefs.json') -Raw | ConvertFrom-Json).Theme
        $light = FirstBy $sw 'light' 'RadioButton'
        Assert 'theme control present' ($light -ne $null)
        if ($light) {
            [void](InvokeEl $light); Start-Sleep -Milliseconds 900
            $t = (Get-Content (Join-Path $profileDir 'prefs.json') -Raw | ConvertFrom-Json).Theme
            Assert 'theme switches to light' ($t -eq 'light') ('Theme=' + $t)
            $dark = FirstBy $sw 'dark' 'RadioButton'
            if ($dark) { [void](InvokeEl $dark); Start-Sleep -Milliseconds 900 }
            $t = (Get-Content (Join-Path $profileDir 'prefs.json') -Raw | ConvertFrom-Json).Theme
            Assert 'theme switches back to dark' ($t -eq 'dark') ('Theme=' + $t)
        }
        Assert 'settings survives the deep pass' ((MainWindow $script:AppPid 'Amberpane settings') -ne $null)
        # The background mode is a Choice, so its segments are reachable by name and the
        # round trip is checkable in the isolated prefs file.
        $deep = FirstBy $sw 'Deep' 'RadioButton'
        Assert 'background control present' ($deep -ne $null)
        if ($deep) {
            [void](InvokeEl $deep); Start-Sleep -Milliseconds 900
            $bg = (Get-Content (Join-Path $profileDir 'prefs.json') -Raw | ConvertFrom-Json).Appearance.Background
            Assert 'background switches to deep' ($bg -eq 'deep') ('Background=' + $bg)
            $wash = FirstBy $sw 'Wash' 'RadioButton'
            if ($wash) { [void](InvokeEl $wash); Start-Sleep -Milliseconds 900 }
            $bg = (Get-Content (Join-Path $profileDir 'prefs.json') -Raw | ConvertFrom-Json).Appearance.Background
            Assert 'background switches back to wash' ($bg -eq 'wash') ('Background=' + $bg)
        }
        Assert 'settings survives the background change' ((MainWindow $script:AppPid 'Amberpane settings') -ne $null)
        [void](InvokeEl (ById $sw 'btnDone'))
        Start-Sleep -Milliseconds 700
        Assert 'settings closes after the deep pass' ((MainWindow $script:AppPid 'Amberpane settings') -eq $null)
    }

    Flow 'B15. connection checklist (Settings -> Integrations -> Show)' {
        [void](InvokeEl (FirstBy (Panel) 'Open settings' 'Button'))
        $sw = WaitWindow $script:AppPid 'Amberpane settings'
        if (-not $sw) { Assert 'settings opens for the checklist' $false; return }
        [void](InvokeEl (FirstBy $sw 'Integrations' 'ListItem'))
        Start-Sleep -Milliseconds 500
        $show = FirstBy $sw 'Show' 'Button'
        Assert 'checklist action present' ($show -ne $null)
        if ($show) { [void](InvokeEl $show); Start-Sleep -Milliseconds 1200 }
        [void](InvokeEl (ById $sw 'btnDone'))
        Start-Sleep -Milliseconds 500
        # The checklist is an in-panel overlay: its lines and its own Close button appear.
        $lines = @()
        foreach ($e in (Desc (Panel))) {
            try { if ($e.Current.Name -match 'NectarLink|token|Phone paired|Local automation') { $lines += $e.Current.Name } } catch {}
        }
        Assert 'the checklist renders its lines' ($lines.Count -ge 2) ($lines -join ' | ')
        $first = FirstBy (Panel) 'NectarLink installed'
        if ($first) {
            $fr = $first.Current.BoundingRectangle
            Assert 'the checklist expands from the right rail' ($fr.X -gt $script:PanelMid) ('x ' + [int]$fr.X + ' > mid ' + $script:PanelMid)
        }
        $recheck = FirstBy (Panel) 'Re-check' 'Button'
        Assert 'the checklist has Re-check' ($recheck -ne $null)
        if ($recheck) { [void](InvokeEl $recheck); Start-Sleep -Milliseconds 1200 }
        Assert 'the checklist survives Re-check' ((Panel) -ne $null)
        CloseAll @('Close')
        Assert 'the checklist closes' ((FirstBy (Panel) 'Re-check' 'Button') -eq $null)
    }

    Flow 'B16. form factors (last: they change the window shape)' {
        [void](InvokeEl (FirstBy (Panel) 'Open settings' 'Button'))
        $sw = WaitWindow $script:AppPid 'Amberpane settings'
        if (-not $sw) { Assert 'settings opens for layout' $false; return }
        [void](InvokeEl (FirstBy $sw 'Layout' 'ListItem'))
        Start-Sleep -Milliseconds 500
        foreach ($mode in @('Island', 'Dock bar', 'Floating window', 'Wallpaper')) {
            $b = FirstBy $sw $mode 'RadioButton'
            if (-not $b) { Skip ('form factor ' + $mode) 'control not found'; continue }
            [void](InvokeEl $b)
            Start-Sleep -Milliseconds 1100
            Assert ('form factor applies: ' + $mode) ((Panel) -ne $null)
        }
        [void](InvokeEl (ById $sw 'btnDone'))
        Start-Sleep -Milliseconds 800
        Assert 'back to Wallpaper after the layout pass' ((Panel) -ne $null)
    }

    # ============================ PHASE C: leftover sweep ============================
    if (-not $NoSweep) {
        Flow 'C. leftover sweep (every remaining control is invokable)' {
            $block = @(
                'End task', 'Delete', 'Clear', 'Revert', 'Export', 'Import', 'Data folder',
                'Open data folder', 'Get it', 'Install', 'Uninstall', 'Update', 'Remove',
                'Send', 'Get', 'Open', 'Show', 'Close', 'Cancel', 'Done'
            )
            $seen = @{}
            $clicked = 0
            $silent = @()
            foreach ($e in (Desc (Panel))) {
                try {
                    $c = $e.Current
                    $n = $c.Name
                    if ([string]::IsNullOrWhiteSpace($n)) { continue }
                    $o = $null
                    $can = $false
                    if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$o)) { $can = $true }
                    elseif ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$o)) { $can = $true }
                    if (-not $can) { continue }
                    $blocked = $false
                    foreach ($b in $block) { if ($n -like ('*' + $b + '*')) { $blocked = $true; break } }
                    if ($blocked) { continue }
                    if ($seen.ContainsKey($n)) { continue }
                    $seen[$n] = $true
                    $beforeSig = Signature (Panel)
                    $beforeLog = LogCount
                    $beforeWin = WinCount
                    [void](InvokeEl $e)
                    Start-Sleep -Milliseconds 500
                    [void](DismissDialogs)
                    $clicked++
                    if ($beforeSig -eq (Signature (Panel)) -and (LogCount) -eq $beforeLog -and (WinCount) -eq $beforeWin) {
                        $silent += $n
                    }
                    if (-not (Panel)) { Assert 'panel survives the sweep' $false ('died after ' + $n); return }
                } catch {}
            }
            Assert 'the leftover sweep survives' ((Panel) -ne $null) ('invoked ' + $clicked)
            if ($silent.Count -gt 0) { Note ('controls that produced no visible change in demo: ' + ($silent -join ', ')) }
            CloseAll @('Close', 'Cancel')
        }
    }

    # ============================ teardown checks ============================
    Flow 'D. real data untouched' {
        Assert 'real prefs unchanged' ($realPrefsBefore -eq (HashOf $realPrefs)) $realPrefs
        Assert 'real to-do file unchanged' ($realTodoBefore -eq (HashOf $realTodo)) $realTodo
    }
}
finally {
    if ($proc -and -not $KeepOpen) {
        try { $proc.Refresh(); if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } } catch {}
    }
    try { [void][Ui]::CloseDialogs($script:AppPid, $true) } catch {}

    $summary = 'RESULT: ' + $script:Fail + ' failed, ' + $script:Skip + ' skipped, ' + $script:Pass + ' passed'
    Say ''
    Say $summary
    $report = Join-Path $OutDir 'ui-smoke-report.txt'
    Set-Content -Path $report -Value $script:Lines -Encoding UTF8
    Write-Output ('report:  ' + $report)

    if ($script:Fail -gt 0) { exit 1 }
    exit 0
}