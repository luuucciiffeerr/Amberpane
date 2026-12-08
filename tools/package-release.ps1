# Builds a release package from the current tree. Nothing is uploaded or tagged.
#
#   powershell -File tools/package-release.ps1
#   powershell -File tools/package-release.ps1 -Version 0.2.0
#
# Produces, under dist\release:
#   Amberpane-<version>-win-x64.zip   the app plus LICENSE, README, install notes
#   SHA256SUMS.txt                    hashes for the zip
#
# The earbuds widget is built on LibertyDesk.Core, which has no licence file yet
# (docs/DECISIONS.md D13). A package that contains it must not be distributed, so this
# script refuses to make one unless you say so:
#
#   powershell -File tools/package-release.ps1 -AllowEarbuds    # private package only
#   powershell -File tools/package-release.ps1                  # refuses while the
#                                                                # dependency is present
param(
    [string]$Version = '',
    [switch]$AllowEarbuds
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Set-Location $repo

if (-not $Version) {
    $match = Select-String -Path 'Amberpane.csproj' -Pattern '<Version>([^<]+)</Version>'
    if (-not $match) { throw 'No <Version> in Amberpane.csproj; pass -Version.' }
    $Version = $match.Matches[0].Groups[1].Value.Trim()
}

$dirty = git status --porcelain
if ($dirty) { Write-Warning 'The working tree has uncommitted changes; the package is not reproducible from a commit.' }

# The build includes LibertyDesk.Core whenever that sibling project exists, which it does
# on the machine this runs on. Publishing it is a licence question, not a build question.
$libertyDesk = Join-Path (Split-Path $repo -Parent) 'anker\LibertyDesk\src\LibertyDesk.Core\LibertyDesk.Core.csproj'
if ((Test-Path $libertyDesk) -and -not $AllowEarbuds) {
    throw ('This package would contain LibertyDesk.Core, whose licence is unknown ' +
           '(docs/DECISIONS.md D13), so it must not be distributed. Build a private ' +
           'package with -AllowEarbuds, or build without the dependency with ' +
           'dotnet publish -p:AmberpaneNoEarbuds=true.')
}

$out = Join-Path $repo 'dist'
$release = Join-Path $out 'release'
if (Test-Path $release) { Remove-Item $release -Recurse -Force }
New-Item -ItemType Directory -Force -Path $release | Out-Null

Write-Output "Publishing Amberpane $Version ..."
dotnet publish Amberpane.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:Version=$Version -o $out 2>&1 | Select-Object -Last 3

$stage = Join-Path $release ("Amberpane-" + $Version + "-win-x64")
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item (Join-Path $out 'Amberpane.exe') $stage
Copy-Item 'LICENSE' $stage
Copy-Item 'README.md' $stage
Copy-Item 'CHANGELOG.md' $stage
Copy-Item 'install-autostart.ps1' $stage
Copy-Item 'docs\INSTALL.md' $stage
Copy-Item 'docs\THIRD-PARTY-NOTICES.md' $stage

$zip = Join-Path $release ("Amberpane-" + $Version + "-win-x64.zip")
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal

$exe = Get-Item (Join-Path $stage 'Amberpane.exe')
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
$sums = Join-Path $release 'SHA256SUMS.txt'
"$hash  $(Split-Path $zip -Leaf)" | Set-Content $sums -Encoding ASCII

Write-Output ''
Write-Output ("package : " + $zip + "  (" + [math]::Round((Get-Item $zip).Length / 1MB, 1) + " MB)")
Write-Output ("exe     : " + [math]::Round($exe.Length / 1MB, 1) + " MB, self-contained win-x64")
Write-Output ("sha256  : " + $hash)
Write-Output 'Nothing was uploaded, tagged or published.'
