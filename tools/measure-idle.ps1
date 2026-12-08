# Measures idle CPU of a process over a window of time.
#   powershell -File tools/measure-idle.ps1 [-ProcessName Amberpane] [-Seconds 60]
# Prints avg/max CPU percent of the whole machine (normalised by logical cores) and
# the working set, so a build can be compared to a baseline before shipping.
param(
    [string]$ProcessName = "Amberpane",
    [int]$Seconds = 60
)

$proc = Get-Process $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Output "process '$ProcessName' is not running"; exit 1 }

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
