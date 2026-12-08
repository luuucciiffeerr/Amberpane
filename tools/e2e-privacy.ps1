# Proves the two privacy features end to end, without a phone and without locking
# anyone's machine:
#
#   powershell -File tools/e2e-privacy.ps1 -Mode mask    # bullets in place of the note
#   powershell -File tools/e2e-privacy.ps1 -Mode blur    # same text, blurred pixels
#   powershell -File tools/e2e-privacy.ps1 -Mode off     # the note drawn as it arrives
#   powershell -File tools/e2e-privacy.ps1 -Mode lock    # WM_WTSSESSION_CHANGE hides it
#   powershell -File tools/e2e-privacy.ps1 -Mode lock-off
#
# The received strip comes from tools/fake-nectarlink.ps1 (see -NoChatRoute there), so the
# real NectarLink files are never read. The lock cases post the same message Windows
# posts, which exercises the registered path without ever locking the session.
param(
    [ValidateSet('mask', 'blur', 'off', 'lock', 'lock-off', 'lock-hidden')]
    [string]$Mode = 'mask',
    [int]$Port = 53405,
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$repo = Split-Path $tools -Parent
$mock = Join-Path $tools 'fake-nectarlink.ps1'
$note = 'A note the phone sent earlier.'
$bullet = [string][char]0x2022

if ($Port -eq 0) { $Port = 53405 }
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

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
try { Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);' -Name Dpi -Namespace E2e | Out-Null; [void][E2e.Dpi]::SetProcessDpiAwarenessContext([IntPtr](-4)) } catch { }
Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); public struct RECT { public int Left, Top, Right, Bottom; }' -Name Win -Namespace E2e | Out-Null

function Save-Shot($handle, $out) {
    $r = New-Object E2e.Win+RECT
    [void][E2e.Win]::GetWindowRect($handle, [ref]$r)
    $bmp = New-Object System.Drawing.Bitmap ([Math]::Max(1, $r.Right - $r.Left)), ([Math]::Max(1, $r.Bottom - $r.Top))
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [void][E2e.Win]::PrintWindow($handle, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose(); $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return $r
}

# Every Text element in the window, by name - that is what the person reads.
function Get-TextNames($win) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $names = @()
    foreach ($e in $all) { $names += $e.Current.Name }
    return ,$names
}

# The Text element carrying the note, with its screen rectangle - used to crop the same
# pixels in two runs so "is it blurred" can be answered from the file rather than a look.
function Find-NoteText($win) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    foreach ($e in $all) { if ($e.Current.Name -like ('*' + $note + '*')) { return $e } }
    return $null
}

function Start-Panel([string]$profile, [string]$nectarDir) {
    Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    $p = Start-Process $Exe -ArgumentList @('--fresh-profile', $profile, '--nectar-dir', $nectarDir) -PassThru
    $deadline = (Get-Date).AddSeconds(25)
    while ((Get-Date) -lt $deadline -and $p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 300; $p.Refresh() }
    Start-Sleep -Seconds 9
    $p.Refresh()
    return $p
}

$run = Join-Path $env:TEMP ('amberpane-e2e-privacy-' + $Mode)
if (Test-Path $run) { Remove-Item $run -Recurse -Force }
New-Item -ItemType Directory -Force -Path $run | Out-Null
$fake = $null
$ok = $false

try {
    if ($Mode -in @('mask', 'blur', 'off')) {
        $nectarDir = Join-Path $run 'nectar'
        New-Item -ItemType Directory -Force -Path $nectarDir | Out-Null
        $token = 'fake-nectarlink-token'
        Set-Content (Join-Path $nectarDir 'api-token.json') $token -Encoding ASCII -NoNewline
        Set-Content (Join-Path $nectarDir 'desktop-settings.json') ('{"localApiPort":' + $Port + '}') -Encoding ASCII

        $mockLog = Join-Path $run 'fake.log'
        $fake = Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $mock,
            '-Port', "$Port", '-Token', $token, '-Log', $mockLog) -WindowStyle Hidden -PassThru
        Start-Sleep -Seconds 2

        # The privacy mode lives in prefs.json; the note comes from the fake timeline.
        $profile = Join-Path $run 'profile'
        New-Item -ItemType Directory -Force -Path $profile | Out-Null
        $modeValue = if ($Mode -eq 'mask') { 'mask' } elseif ($Mode -eq 'blur') { 'blur' } else { 'off' }
        # ConnectionChecklistSeen keeps the first-run overlay out of a run that is
        # measuring something else; it has its own screenshots elsewhere.
        Set-Content (Join-Path $profile 'prefs.json') ('{"PrivacyMode":"' + $modeValue + '","ConnectionChecklistSeen":true}') -Encoding UTF8

        $app = Start-Panel $profile $nectarDir
        $win = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $names = Get-TextNames $win
        $shot = Join-Path $run 'window.png'
        $rect = Save-Shot $app.MainWindowHandle $shot

        $showsRaw = [bool]($names | Where-Object { $_ -like ('*' + $note + '*') })
        $showsBullets = [bool]($names | Where-Object { $_ -like ('*' + $bullet + '*') })

        if ($Mode -eq 'off') {
            $ok = $showsRaw
            Write-Output ("off: raw note drawn = " + $showsRaw)
        } elseif ($Mode -eq 'mask') {
            $ok = (-not $showsRaw) -and $showsBullets
            Write-Output ("mask: raw note drawn = " + $showsRaw + ", bullets drawn = " + $showsBullets)
        } else {
            # Blur must not rewrite the string: the Text element still carries the note.
            $noteEl = Find-NoteText $win
            $ok = $showsRaw -and ($null -ne $noteEl)
            Write-Output ("blur: raw note drawn = " + $showsRaw + ", element found = " + ($null -ne $noteEl))
        }

        # Crop the note's own pixels in every mode: comparing the blur run against the
        # off run is what answers "are the pixels actually blurred" from the files.
        if ($Mode -in @('blur', 'off')) {
            $noteEl = Find-NoteText $win
            if ($noteEl) {
                $b = $noteEl.Current.BoundingRectangle
                $cropPath = Join-Path $run ('note-' + $Mode + '.png')
                $bmp = New-Object System.Drawing.Bitmap($shot)
                $x = [int]($b.X - $rect.Left); $y = [int]($b.Y - $rect.Top)
                $w = [int]$b.Width; $h = [int]$b.Height
                if ($x -ge 0 -and $y -ge 0 -and ($x + $w) -lt $bmp.Width -and ($y + $h) -lt $bmp.Height -and $w -gt 4 -and $h -gt 4) {
                    $crop = $bmp.Clone((New-Object System.Drawing.Rectangle($x, $y, $w, $h)), $bmp.PixelFormat)
                    $crop.Save($cropPath, [System.Drawing.Imaging.ImageFormat]::Png)
                    $crop.Dispose()
                    Write-Output ("crop: " + $cropPath)

                    # The unblurred crop is the reference every later blur run compares
                    # against: it lives outside the per-mode folder so it survives.
                    if ($Mode -eq 'off') {
                        $shared = Join-Path $env:TEMP 'amberpane-e2e-privacy-shared'
                        New-Item -ItemType Directory -Force -Path $shared | Out-Null
                        Copy-Item $cropPath (Join-Path $shared 'note-off.png') -Force
                        Write-Output ("reference crop: " + (Join-Path $shared 'note-off.png'))
                    }
                }
                $bmp.Dispose()
            }
        }

        # Blur is a pixel effect, so the answer has to come from pixels: the same element,
        # in the same place, with and without the effect. Blurred text has far fewer hard
        # edges than sharp text - here roughly an eighth of them.
        if ($Mode -eq 'blur' -and (Test-Path (Join-Path $env:TEMP 'amberpane-e2e-privacy-shared\note-off.png'))) {
            function Edge-Energy([string]$path) {
                $b = New-Object System.Drawing.Bitmap($path)
                $sum = 0.0; $n = 0
                for ($y = 0; $y -lt $b.Height - 1; $y++) {
                    for ($x = 0; $x -lt $b.Width - 1; $x++) {
                        $p = $b.GetPixel($x, $y); $q = $b.GetPixel($x + 1, $y)
                        $sum += [Math]::Abs($p.R - $q.R) + [Math]::Abs($p.G - $q.G) + [Math]::Abs($p.B - $q.B)
                        $n++
                    }
                }
                $b.Dispose()
                return $sum / [Math]::Max(1, $n)
            }
            $sharp = Edge-Energy (Join-Path $env:TEMP 'amberpane-e2e-privacy-shared\note-off.png')
            $soft = Edge-Energy $cropPath
            $softer = $soft -lt ($sharp * 0.7)
            Write-Output ("blur: edge energy " + [Math]::Round($sharp, 3) + " -> " + [Math]::Round($soft, 3) + ", softer = " + $softer)
            $ok = $ok -and $softer
        } elseif ($Mode -eq 'blur') {
            Write-Output 'blur: no reference crop - run -Mode off first to produce one'
            $ok = $false
        }
        $app.Refresh(); if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
    }
    else {
        # Lock cases need no API at all: the panel works, then Windows (here, us) says
        # the session locked.
        $profile = Join-Path $run 'profile'
        $nectarDir = Join-Path $run 'nectar'
        New-Item -ItemType Directory -Force -Path $profile, $nectarDir | Out-Null
        if ($Mode -eq 'lock-off') {
            Set-Content (Join-Path $profile 'prefs.json') '{"HideOnLock":false}' -Encoding UTF8
        }

        $app = Start-Panel $profile $nectarDir
        $hwnd = $app.MainWindowHandle

        if ($Mode -eq 'lock-hidden') {
            # The user hid the panel with the show/hide hotkey first: the lock must not
            # change that, and the unlock must not bring it back. The message is posted
            # with the panel's own hotkey id, which is the path the real hotkey takes.
            [void][E2e.Win]::PostMessage($hwnd, 0x0312, [IntPtr]0x4111, [IntPtr]::Zero)
            Start-Sleep -Seconds 2
            $userHidden = -not [E2e.Win]::IsWindowVisible($hwnd)
            [void][E2e.Win]::PostMessage($hwnd, 0x02B1, [IntPtr]7, [IntPtr]::Zero)
            Start-Sleep -Seconds 2
            $stillHidden = -not [E2e.Win]::IsWindowVisible($hwnd)
            [void][E2e.Win]::PostMessage($hwnd, 0x02B1, [IntPtr]8, [IntPtr]::Zero)
            Start-Sleep -Seconds 2
            $stayedHidden = -not [E2e.Win]::IsWindowVisible($hwnd)
            [void][E2e.Win]::PostMessage($hwnd, 0x0312, [IntPtr]0x4111, [IntPtr]::Zero)
            Start-Sleep -Seconds 2
            $backOnToggle = [E2e.Win]::IsWindowVisible($hwnd)

            $events = @(Get-Content (Join-Path $profile 'events.log') -ErrorAction SilentlyContinue)
            $noLockLine = -not ($events | Where-Object { $_ -like '*hidden for the lock screen*' })
            $ok = $userHidden -and $stillHidden -and $stayedHidden -and $backOnToggle -and $noLockLine
            Write-Output ("lock-hidden: user hid it = " + $userHidden + ", still hidden on lock = " + $stillHidden + ", stayed hidden on unlock = " + $stayedHidden)
            Write-Output ("lock-hidden: visible again after the hotkey = " + $backOnToggle + ", lock never claimed it = " + $noLockLine)
            $app.Refresh(); if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
            Write-Output ('run folder: ' + $run)
            Write-Output $(if ($ok) { 'PASS' } else { 'FAIL' })
            exit $(if ($ok) { 0 } else { 1 })
        }

        $before = [E2e.Win]::IsWindowVisible($hwnd)
        [void][E2e.Win]::PostMessage($hwnd, 0x02B1, [IntPtr]7, [IntPtr]::Zero)
        Start-Sleep -Seconds 3
        $hidden = -not [E2e.Win]::IsWindowVisible($hwnd)
        [void][E2e.Win]::PostMessage($hwnd, 0x02B1, [IntPtr]8, [IntPtr]::Zero)
        Start-Sleep -Seconds 3
        $back = [E2e.Win]::IsWindowVisible($hwnd)

        $events = @(Get-Content (Join-Path $profile 'events.log') -ErrorAction SilentlyContinue)
        $hidLine = [bool]($events | Where-Object { $_ -like '*hidden for the lock screen*' })
        $backLine = [bool]($events | Where-Object { $_ -like '*restored after unlock*' })
        $shot = Join-Path $run 'window.png'
        [void](Save-Shot $hwnd $shot)

        if ($Mode -eq 'lock') {
            $ok = $before -and $hidden -and $back -and $hidLine -and $backLine
            Write-Output ("lock: visible before = " + $before + ", hidden on lock = " + $hidden + ", visible after unlock = " + $back)
            Write-Output ("lock: logged hidden = " + $hidLine + ", logged restored = " + $backLine)
        } else {
            $ok = $before -and (-not $hidden) -and (-not $hidLine)
            Write-Output ("lock-off: still visible on lock = " + (-not $hidden) + ", nothing logged = " + (-not $hidLine))
        }

        $app.Refresh(); if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
    }
}
finally {
    if ($fake) { Stop-Process -Id $fake.Id -Force -ErrorAction SilentlyContinue }
}

Write-Output ('run folder: ' + $run)
Write-Output $(if ($ok) { 'PASS' } else { 'FAIL' })
exit $(if ($ok) { 0 } else { 1 })
