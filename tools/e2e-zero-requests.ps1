# DoD "disabling a widget stops its provider and network calls", proved from the
# outside: turn every widget in the catalog off and show that the panel makes *no*
# request at all to NectarLink, then turn them back on and show the harness would have
# seen the traffic - so zero really means zero, not a broken probe.
#
#   powershell -File tools/e2e-zero-requests.ps1
#
# The widget list is read out of Widgets.cs, so a widget added later is covered by this
# test without anyone remembering to update it.
param(
    [int]$Port = 53407,
    [int]$SettleSeconds = 16,
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$repo = Split-Path $tools -Parent
$mock = Join-Path $tools 'fake-nectarlink.ps1'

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

# Every widget id the catalog registers.
$ids = @()
Select-String -Path (Join-Path $repo 'Widgets.cs') -Pattern 'Xaml\("([a-z0-9-]+)"' -AllMatches | ForEach-Object {
    foreach ($m in $_.Matches) { $ids += $m.Groups[1].Value }
}
$ids = $ids | Sort-Object -Unique
if ($ids.Count -lt 5) { Write-Output ('FAIL: only found ' + $ids.Count + ' widget ids in Widgets.cs'); exit 1 }
Write-Output ('widgets: ' + ($ids -join ', '))

function Start-Fake([string]$dir, [int]$port, [string]$log) {
    $token = 'fake-nectarlink-token'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Set-Content (Join-Path $dir 'api-token.json') $token -Encoding ASCII -NoNewline
    Set-Content (Join-Path $dir 'desktop-settings.json') ('{"localApiPort":' + $port + '}') -Encoding ASCII
    $p = Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $mock,
        '-Port', "$port", '-Token', $token, '-Log', $log) -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 2
    return $p
}

function Run-Panel([string]$profile, [string]$nectarDir) {
    Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    $p = Start-Process $Exe -ArgumentList @('--fresh-profile', $profile, '--nectar-dir', $nectarDir) -PassThru
    Start-Sleep -Seconds $SettleSeconds
    $p.Refresh()
    return $p
}

$run = Join-Path $env:TEMP 'amberpane-e2e-zero'
if (Test-Path $run) { Remove-Item $run -Recurse -Force }
New-Item -ItemType Directory -Force -Path $run | Out-Null

$fake = $null
try {
    # --- run 1: every widget off, the panel must say nothing at all ---
    $nectarAll = Join-Path $run 'nectar-off'
    $logOff = Join-Path $run 'fake-off.log'
    $fake = Start-Fake $nectarAll $Port $logOff

    $profileOff = Join-Path $run 'profile-off'
    New-Item -ItemType Directory -Force -Path $profileOff | Out-Null
    $edits = @{}
    foreach ($id in $ids) { $edits[$id] = @{ X = 0; Y = 0; W = 10; H = 10; Enabled = $false; Z = 0 } }
    $prefs = @{ Layout = @{ Preset = 'classic'; Edits = @{ classic = $edits } } } | ConvertTo-Json -Depth 6
    Set-Content (Join-Path $profileOff 'prefs.json') $prefs -Encoding UTF8

    $appOff = Run-Panel $profileOff $nectarAll
    $offLog = @(Get-Content $logOff -ErrorAction SilentlyContinue)
    # The fake prefixes every line with a timestamp, so match the verb anywhere.
    $offRequests = @($offLog | Where-Object { $_ -match '\b(GET|POST|PUT|DELETE) /' })
    $offAlive = -not $appOff.HasExited
    $appOff.Refresh(); if (-not $appOff.HasExited) { Stop-Process -Id $appOff.Id -Force }
    Write-Output ('all widgets off: ' + $offRequests.Count + ' requests, panel alive = ' + $offAlive)
    foreach ($line in $offRequests | Select-Object -First 5) { Write-Output ('   unexpected: ' + $line) }

    # --- run 2: defaults, the same probe must see the traffic ---
    Stop-Process -Id $fake.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1

    $nectarOn = Join-Path $run 'nectar-on'
    $logOn = Join-Path $run 'fake-on.log'
    $fake = Start-Fake $nectarOn $Port $logOn
    $profileOn = Join-Path $run 'profile-on'
    New-Item -ItemType Directory -Force -Path $profileOn | Out-Null

    $appOn = Run-Panel $profileOn $nectarOn
    $onLog = @(Get-Content $logOn -ErrorAction SilentlyContinue)
    $onRequests = @($onLog | Where-Object { $_ -match '\b(GET|POST|PUT|DELETE) /' })
    $appOn.Refresh(); if (-not $appOn.HasExited) { Stop-Process -Id $appOn.Id -Force }
    Write-Output ('defaults:        ' + $onRequests.Count + ' requests')
    foreach ($line in $onRequests | Select-Object -First 3) { Write-Output ('   saw: ' + $line) }

    $ok = $offAlive -and ($offRequests.Count -eq 0) -and ($onRequests.Count -ge 1)
    Write-Output ('run folder: ' + $run)
    Write-Output $(if ($ok) { 'PASS' } else { 'FAIL' })
    exit $(if ($ok) { 0 } else { 1 })
}
finally {
    if ($fake) { Stop-Process -Id $fake.Id -Force -ErrorAction SilentlyContinue }
    Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
}
