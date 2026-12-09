# Every dependency this repository restores must be named in the notices file, so a
# reviewer can answer "what does this ship?" without reading the build files.
#
#   powershell -File tools/check-notices.ps1
#
# Checks NuGet PackageReferences (in .csproj and Directory.Build.props) and the project
# references the build can pull in, against docs/THIRD-PARTY-NOTICES.md. Exits 1 and names
# what is missing; prints nothing else on success, like the other checks.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$noticesPath = Join-Path $repo 'docs\THIRD-PARTY-NOTICES.md'
if (-not (Test-Path $noticesPath)) { Write-Output 'check-notices: docs/THIRD-PARTY-NOTICES.md is missing'; exit 1 }
$notices = Get-Content $noticesPath -Raw

$buildFiles = @()
$buildFiles += Get-ChildItem $repo -Recurse -Filter *.csproj |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$props = Join-Path $repo 'Directory.Build.props'
if (Test-Path $props) { $buildFiles += Get-Item $props }

$missing = New-Object System.Collections.Generic.List[string]
$count = 0

foreach ($file in $buildFiles) {
    $text = Get-Content $file.FullName -Raw

    foreach ($m in [regex]::Matches($text, '<PackageReference\s+Include="([^"]+)"')) {
        $name = $m.Groups[1].Value
        $count++
        if ($notices -notmatch ('(?i)\b' + [regex]::Escape($name) + '\b')) { $missing.Add($name + '  (in ' + $file.Name + ')') }
    }

    # The earbuds widget is built against the owner's SoundcoreDesk library when it is
    # present next to this checkout; the notices file covers it as well.
    foreach ($m in [regex]::Matches($text, '<ProjectReference\s+Include="([^"]+)"')) {
        $path = $m.Groups[1].Value
        $leaf = [System.IO.Path]::GetFileNameWithoutExtension($path)
        if ($leaf -match '^\$\(') { continue }        # resolved from a property: skip
        if ($leaf -eq 'Amberpane') { continue }        # the app itself is not a dependency
        $count++
        if ($notices -notmatch ('(?i)\b' + [regex]::Escape($leaf) + '\b')) { $missing.Add($leaf + '  (project reference)') }
    }
}

if ($missing.Count -gt 0) {
    Write-Output ('check-notices: ' + $missing.Count + ' dependency(ies) are not in docs/THIRD-PARTY-NOTICES.md:')
    foreach ($m in $missing) { Write-Output ('  ' + $m) }
    exit 1
}
Write-Output ('check-notices: ' + $count + ' dependency(ies), all documented')
