# Measures idle CPU of a process over a window of time.
#   powershell -File tools/measure-idle.ps1 [-ProcessName Amberpane] [-Id 1234] [-Warmup 30] [-Seconds 60]
# Prints avg/max CPU percent of the whole machine (normalised by logical cores) and
# the working set, so a build can be compared to a baseline before shipping.
#
# Pass -Id when more than one process of that name can be running (for example the
# owner's own instance), so the sample is taken from the build under test.
param(
    [string]$ProcessName = "Amberpane",
    [int]$Id = 0,
    [int]$Warmup = 0,
    [int]$Seconds = 60
)

$proc = if ($Id -gt 0) { Get-Process -Id $Id -ErrorAction SilentlyContinue } else { Get-Process $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1 }
if (-not $proc) { Write-Output "process '$ProcessName' ($Id) is not running"; exit 1 }

# Every build is compared after the same settle time: without it, startup work
# (JIT, icon cache, first process table) drags the average up and the number is
# not comparable to the recorded baseline.
if ($Warmup -gt 0) { Start-Sleep -Seconds $Warmup }

$cores = [Environment]::ProcessorCount
$start = $proc.TotalProcessorTime
$startAt = Get-Date
$peak = 0.0

# Sample once a second so a burst is visible, not just the average.
for ($i = 0; $i -lt $Seconds; $i++) {
    Start-Sleep -Seconds 1
    $p = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
    if (-not $p) { Write-Output "process exited during measurement"; exit 1 }
    $elapsed = ((Get-Date) - $startAt).TotalSeconds
    $cpu = (($p.TotalProcessorTime - $start).TotalSeconds / ($elapsed * $cores)) * 100
    if ($cpu -gt $peak) { $peak = $cpu }
}

$end = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
$elapsedTotal = ((Get-Date) - $startAt).TotalSeconds
$avg = ((($end.TotalProcessorTime - $start).TotalSeconds) / ($elapsedTotal * $cores)) * 100

Write-Output ("process      : " + $ProcessName + " (pid " + $proc.Id + ")")
Write-Output ("cores        : " + $cores)
Write-Output ("window       : " + [math]::Round($elapsedTotal,1) + " s")
Write-Output ("cpu average  : " + [math]::Round($avg, 2) + " % of the machine")
Write-Output ("cpu peak 1 s : " + [math]::Round($peak, 2) + " %")
Write-Output ("working set  : " + [int]($end.WorkingSet64 / 1MB) + " MB")
Write-Output ("handles      : " + $end.HandleCount + "   gdi/threads: " + $end.Threads.Count)
