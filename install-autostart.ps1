<#
.SYNOPSIS
  Adds or removes a per-user Startup shortcut for Amberpane.

.DESCRIPTION
  No admin rights needed. Point it at the published exe in .\dist.
  Use -Task to also register a Scheduled Task that starts the widget at sign-in
  (best effort; may require an elevated shell on some systems).

.EXAMPLES
  .\install-autostart.ps1
  .\install-autostart.ps1 -Remove
  .\install-autostart.ps1 -Task
#>
param(
    [switch]$Remove,
    [switch]$Task
)

$ErrorActionPreference = 'Stop'

$exe = Join-Path $PSScriptRoot 'dist\Amberpane.exe'
$startup = [Environment]::GetFolderPath('Startup')
$shortcut = Join-Path $startup 'Amberpane.lnk'
$taskName = 'Amberpane'

if ($Remove) {
    if (Test-Path $shortcut) { Remove-Item $shortcut -Force; "Removed $shortcut" }
    else { "No shortcut at $shortcut" }
    & schtasks.exe /Delete /TN $taskName /F 2>$null | Out-Null
    "Scheduled task '$taskName' removed (if it existed)."
    exit 0
}

if (-not (Test-Path $exe)) {
    throw "Not built yet: $exe is missing. Run publish first (see README)."
}

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = Split-Path $exe
$link.IconLocation = ($exe + ',0')
$link.Description = 'Amberpane - phone and PC desktop monitor'
$link.Save()
"Added $shortcut"

if ($Task) {
    $action = [string]::Concat('"', $exe, '"')
    & schtasks.exe /Create /TN $taskName /SC ONLOGON /RL LIMITED /TR $action /F 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0) { "Registered scheduled task '$taskName'." }
    else { "Could not create the scheduled task (try an elevated shell). The Startup shortcut still works." }
}

"Done. The widget starts at the next sign-in. Start it now with: $exe"
