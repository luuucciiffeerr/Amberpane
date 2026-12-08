# Fails when a markdown file links to something that is not there.
# Local links only: http(s) and mailto are the reader's business, not ours.
#   powershell -File tools/check-links.ps1
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
Set-Location $repo

$files = Get-ChildItem -Path . -Recurse -File -Filter *.md |
  Where-Object { $_.FullName -notlike "*\bin\*" -and $_.FullName -notlike "*\obj\*" -and $_.FullName -notlike "*\dist\*" }

$missing = @()
$checked = 0
foreach ($f in $files) {
  $text = [System.IO.File]::ReadAllText($f.FullName)
  foreach ($m in [regex]::Matches($text, '\]\(([^)#]+)\)')) {
    $target = $m.Groups[1].Value.Trim()
    if ($target -like "http*" -or $target -like "mailto:*" -or $target -like "#*") { continue }
    $checked++
    $resolved = Join-Path $f.DirectoryName ($target.Replace("/", "\"))
    if (-not (Test-Path -LiteralPath $resolved)) { $missing += ("{0} -> {1}" -f $f.FullName.Substring($repo.Length + 1), $target) }
  }
}

if ($missing.Count -gt 0) {
  $missing | ForEach-Object { Write-Output ("BROKEN  " + $_) }
  Write-Output ("check-links: {0} broken of {1} local links" -f $missing.Count, $checked)
  exit 1
}
Write-Output ("check-links: {0} local links, all resolve" -f $checked)
exit 0