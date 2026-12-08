# Plan 11.4's soak: with animations firing every five seconds for a minute, do handles,
# GDI objects and memory come back down, or does something leak a clock every time?
#
#   powershell -File tools/soak-motion.ps1 [-Warmup 15] [-Seconds 60]
#
# It starts the panel with --soak-animations, samples the process once before and once
# after, and prints the growth. GDI and user objects come from GetGuiResources, which is
# the only honest way to count them - HandleCount does not include them.
param(
    [int]$Warmup = 15,
    [int]$Seconds = 60,
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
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

Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr h, uint type);' -Name Gui -Namespace Soak | Out-Null

function Sample([int]$id) {
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    if (-not $p) { return $null }
    [pscustomobject]@{
        Handles = $p.HandleCount
        Gdi     = [Soak.Gui]::GetGuiResources($p.Handle, 0)
        User    = [Soak.Gui]::GetGuiResources($p.Handle, 1)
        Mb      = [int]($p.WorkingSet64 / 1MB)
        Threads = $p.Threads.Count
    }
}

$run = Join-Path $env:TEMP 'amberpane-soak'
if (Test-Path $run) { Remove-Item $run -Recurse -Force }
New-Item -ItemType Directory -Force -Path $run | Out-Null
Set-Content (Join-Path $run 'prefs.json') '{"ConnectionChecklistSeen":true}' -Encoding UTF8

Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
$p = Start-Process $Exe -ArgumentList @('--fresh-profile', $run, '--soak-animations') -PassThru
Start-Sleep -Seconds $Warmup

$before = Sample $p.Id
if (-not $before) { Write-Output 'process gone before the first sample'; exit 1 }

Start-Sleep -Seconds $Seconds

$after = Sample $p.Id
$p.Refresh()
$alive = -not $p.HasExited
if ($alive) { Stop-Process -Id $p.Id -Force }

$events = @(Get-Content (Join-Path $run 'events.log') -ErrorAction SilentlyContinue)
$done = @($events | Where-Object { $_ -like '*animation bursts fired*' })
$bursts = 0
if ($done.Count -gt 0 -and $done[0] -match '(\d+) animation bursts fired') { $bursts = [int]$Matches[1] }

Write-Output ("before: handles={0} gdi={1} user={2} mb={3} threads={4}" -f $before.Handles, $before.Gdi, $before.User, $before.Mb, $before.Threads)
Write-Output ("after : handles={0} gdi={1} user={2} mb={3} threads={4}" -f $after.Handles, $after.Gdi, $after.User, $after.Mb, $after.Threads)
Write-Output ("growth: handles={0} gdi={1} user={2} mb={3} threads={4}" -f ($after.Handles - $before.Handles), ($after.Gdi - $before.Gdi), ($after.User - $before.User), ($after.Mb - $before.Mb), ($after.Threads - $before.Threads))
Write-Output ("bursts fired: " + $bursts + "   panel alive: " + $alive)

# The thresholds are the plan's: nothing grows without bound. A handful of objects from
# one-time lazy initialisation is not a leak; a climb of dozens per burst would be.
$dGdi = $after.Gdi - $before.Gdi
$dUser = $after.User - $before.User
$dHandles = $after.Handles - $before.Handles
$dMb = $after.Mb - $before.Mb
$ok = $alive -and $bursts -ge 10 -and $dGdi -le 5 -and $dUser -le 5 -and $dHandles -le 40 -and $dMb -le 30
Write-Output ('run folder: ' + $run)
Write-Output $(if ($ok) { 'PASS' } else { 'FAIL' })
exit $(if ($ok) { 0 } else { 1 })
