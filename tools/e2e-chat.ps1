# Drives the composer end to end against tools/fake-nectarlink.ps1, so the chat
# path can be checked on any machine without NectarLink or a phone.
#
#   powershell -File tools/e2e-chat.ps1 -Mode chat       # POST /v1/chat -> a chat note
#   powershell -File tools/e2e-chat.ps1 -Mode fallback   # no /v1/chat -> a .txt file
#
# It starts the fake API, points the app at it with --nectar-dir (so the real
# NectarLink files are never read or changed), types a note into the composer,
# presses Send, and then checks what the app logged and what the fake API saw.
# A screenshot lands in the run folder.
param(
    [ValidateSet('chat', 'fallback')]
    [string]$Mode = 'chat',
    [int]$Port = 0,
    [string]$Exe = '',
    # Placement written into the fresh profile before the app starts, so the same
    # end-to-end run can prove that a form factor (floating, dock, island) does not
    # break the click path.
    [string]$PreSettings = ''
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$repo = Split-Path $tools -Parent
$mock = Join-Path $tools 'fake-nectarlink.ps1'

if ($Port -eq 0) { $Port = if ($Mode -eq 'chat') { 53399 } else { 53401 } }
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
if (-not $Exe -or -not (Test-Path $Exe)) {
    Write-Output 'Build first:  dotnet build -c Release'
    exit 2
}

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
try { Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);' -Name Dpi -Namespace E2e | Out-Null; [void][E2e.Dpi]::SetProcessDpiAwarenessContext([IntPtr](-4)) } catch { }
Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r); public struct RECT { public int Left, Top, Right, Bottom; }' -Name Win -Namespace E2e | Out-Null

function Save-Shot($handle, $out) {
    $r = New-Object E2e.Win+RECT
    [void][E2e.Win]::GetWindowRect($handle, [ref]$r)
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [void][E2e.Win]::PrintWindow($handle, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose(); $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

$run = Join-Path $env:TEMP ('amberpane-e2e-' + $Mode)
if (Test-Path $run) { Remove-Item $run -Recurse -Force }
$nectarDir = Join-Path $run 'nectar'
$profile = Join-Path $run 'profile'
New-Item -ItemType Directory -Force -Path $nectarDir, $profile | Out-Null
if ($PreSettings) {
    Set-Content -Path (Join-Path $profile 'settings.json') -Value $PreSettings -Encoding UTF8
    Write-Output "placement: $PreSettings"
}

$token = 'fake-nectarlink-token'
Set-Content (Join-Path $nectarDir 'api-token.json') $token -Encoding ASCII -NoNewline
Set-Content (Join-Path $nectarDir 'desktop-settings.json') ('{"localApiPort":' + $Port + '}') -Encoding ASCII

$mockLog = Join-Path $run 'fake.log'
$mockArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $mock, '-Port', "$Port", '-Token', $token, '-Log', $mockLog)
if ($Mode -eq 'fallback') { $mockArgs += '-NoChatRoute' }
$fake = Start-Process powershell -ArgumentList $mockArgs -WindowStyle Hidden -PassThru
Start-Sleep -Seconds 2

Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400
$app = Start-Process $Exe -ArgumentList @('--fresh-profile', $profile, '--nectar-dir', $nectarDir) -PassThru
Start-Sleep -Seconds 12

$win = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
$editCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'sendText')
$composer = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCond)
if (-not $composer) {
    $anyEdit = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $composer = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $anyEdit)
}
if (-not $composer) { Write-Output 'FAIL: no composer found'; Stop-Process -Id $app.Id, $fake.Id -Force -ErrorAction SilentlyContinue; exit 1 }

$message = 'e2e-' + $Mode + '-hello-from-the-widget'
$composer.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($message)
Start-Sleep -Milliseconds 300
$sendCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Send')
$send = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $sendCond)
$send.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 9

$shot = Join-Path $run 'window.png'
Save-Shot $app.MainWindowHandle $shot

# The composer's own status line is what the person sees; read it too.
$statusCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'sendStatus')
$statusEl = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $statusCond)
$statusText = if ($statusEl) { $statusEl.Current.Name } else { '' }

$events = Get-Content (Join-Path $profile 'events.log') -ErrorAction SilentlyContinue
$seen = Get-Content $mockLog -ErrorAction SilentlyContinue

Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
Stop-Process -Id $fake.Id -Force -ErrorAction SilentlyContinue

Write-Output ('run folder: ' + $run)
Write-Output ('screenshot: ' + $shot)
Write-Output '--- app events ---'
$events | Where-Object { $_.Contains('[chat]') -or $_.Contains('[phone]') -or $_.Contains('[link]') } | ForEach-Object { Write-Output ('  ' + $_) }
Write-Output '--- fake NectarLink saw ---'
$seen | Where-Object { $_.Contains('POST /v1/chat') -or $_.Contains('POST /v1/send') } | ForEach-Object { Write-Output ('  ' + $_) }

Write-Output ('composer status: [' + $statusText + ']')

$chatPosted = [bool]($seen | Where-Object { $_.Contains('POST /v1/chat') })
$sendPosted = [bool]($seen | Where-Object { $_.Contains('POST /v1/send') })
$logged = [bool]($events | Where-Object { $_.Contains('note sent') })
$ok = $false
if ($Mode -eq 'chat') {
    # A chat note reaches POST /v1/chat and nothing is written as a file.
    $ok = $chatPosted -and (-not $sendPosted) -and $logged -and ($statusText -match 'as a chat note')
} else {
    # No chat route: the note still arrives, as a .txt through POST /v1/send.
    $ok = $chatPosted -and $sendPosted -and $logged -and ($statusText -match 'no chat route')
}
Write-Output ($(if ($ok) { 'PASS' } else { 'FAIL' }) + ': mode=' + $Mode + '  (chatPosted=' + $chatPosted + ' sendPosted=' + $sendPosted + ' logged=' + $logged + ')')
if (-not $ok) { exit 1 }
