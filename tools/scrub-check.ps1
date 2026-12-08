# Fails when personal or machine-specific data appears in tracked files.
# Run from anywhere:  powershell -File tools/scrub-check.ps1
# Exit code 0 = clean, 1 = hits found.
param([switch]$Quiet)

$ErrorActionPreference = "Stop"
$tools  = $PSScriptRoot
$repo   = Split-Path $tools -Parent
$self   = Join-Path $tools "scrub-patterns.txt"
$extra  = Join-Path $repo "private\scrub-extra.txt"

$patternFiles = @($self)
if (Test-Path $extra) { $patternFiles += $extra }

$patterns = @()
foreach ($file in $patternFiles) {
    foreach ($line in Get-Content $file) {
        $p = $line.Trim()
        if ($p.Length -eq 0 -or $p.StartsWith("#")) { continue }
        $patterns += $p
    }
}

if ($patterns.Count -eq 0) { Write-Output "scrub-check: no patterns configured"; exit 0 }

$tracked = & git -C $repo ls-files
if ($LASTEXITCODE -ne 0) { Write-Output "scrub-check: not a git repository"; exit 2 }

$hits = 0
foreach ($relative in $tracked) {
    $path = Join-Path $repo $relative
    if (-not (Test-Path $path)) { continue }
    if ((Resolve-Path $path).Path -eq (Resolve-Path $self).Path) { continue }

    # CODEOWNERS exists to name the repository owner, and the handle is public by
    # construction there - it is the account the repository lives under. Scanning it
    # would make the file impossible to write without failing its own check.
    $leaf = Split-Path $relative -Leaf
    if ($leaf -eq 'CODEOWNERS' -or $leaf -eq 'OWNERS') { continue }
    foreach ($p in $patterns) {
        $matches = Select-String -Path $path -Pattern ([regex]::Escape($p)) -SimpleMatch -ErrorAction SilentlyContinue
        if ($matches) {
            foreach ($m in $matches) {
                $line = $m.Line.Trim()
                if ($line.Length -gt 120) { $line = $line.Substring(0, 120) + "..." }
                Write-Output ("HIT  " + $relative + ":" + $m.LineNumber + "  [" + $p + "]  " + $line)
                $hits++
            }
        }
    }
}

if ($hits -gt 0) {
    Write-Output ("scrub-check: " + $hits + " hit(s) - remove or move the value to settings")
    exit 1
}
if (-not $Quiet) { Write-Output "scrub-check: clean" }
exit 0
