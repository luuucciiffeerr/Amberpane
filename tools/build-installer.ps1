<#
Builds the one-click installer.

    powershell -NoProfile -File tools/build-installer.ps1
    powershell -NoProfile -File tools/build-installer.ps1 -Verify

It publishes the single-file build and then asks Advanced Installer (23.7 or later) to
build `installer/Amberpane.aip` into `installer/Amberpane-SetupFiles/Amberpane.msi`.

`-Verify` also performs an *administrative* install into a temp folder - which extracts the
payload without installing anything - and checks that the extracted Amberpane.exe is
byte-identical to the published one. That is the only way to prove the package carries what
was just built without touching the machine.

Advanced Installer is commercial; the path can be overridden with ADVINST or -AdvancedInstaller.
#>
param(
    [string]$AdvancedInstaller = '',
    [switch]$Verify
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'installer\Amberpane.aip'
$publish = Join-Path $repo 'bin\Release\net10.0-windows10.0.19041.0\win-x64\publish'
$output = Join-Path $repo 'installer\Amberpane-SetupFiles'

if (-not (Test-Path $project)) { Write-Output ("missing project: " + $project); exit 2 }

if (-not $AdvancedInstaller) {
    $AdvancedInstaller = $env:ADVINST
    if (-not $AdvancedInstaller) {
        $candidate = Join-Path ${env:ProgramFiles(x86)} 'Caphyon\Advanced Installer 23.7\bin\x86\AdvancedInstaller.com'
        if (Test-Path $candidate) {
            $AdvancedInstaller = $candidate
        } else {
            $found = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Caphyon') -Directory -ErrorAction SilentlyContinue |
                     Sort-Object Name -Descending | Select-Object -First 1
            if ($found) {
                $try = Join-Path $found.FullName 'bin\x86\AdvancedInstaller.com'
                if (Test-Path $try) { $AdvancedInstaller = $try }
            }
        }
    }
}
if (-not $AdvancedInstaller -or -not (Test-Path $AdvancedInstaller)) {
    Write-Output 'Advanced Installer was not found. Install it, or pass -AdvancedInstaller <path>.'
    exit 2
}

Write-Output '==== publish (single file, self-contained, x64) ===='
Get-Process Amberpane -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
& dotnet publish (Join-Path $repo 'Amberpane.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:Version=0.1.0 -o $publish
if ($LASTEXITCODE -ne 0) { Write-Output 'publish failed'; exit 1 }

Write-Output '==== build the package ===='
if (Test-Path $output) { Remove-Item $output -Recurse -Force }
& $AdvancedInstaller /rebuild $project
if ($LASTEXITCODE -ne 0) { Write-Output 'Advanced Installer failed'; exit 1 }

$msi = Join-Path $output 'Amberpane.msi'
if (-not (Test-Path $msi)) {
    $found = Get-ChildItem $output -Filter *.msi -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { $msi = $found.FullName }
}
if (-not (Test-Path $msi)) { Write-Output 'no .msi was produced'; exit 1 }

$size = [math]::Round((Get-Item $msi).Length / 1MB, 1)
Write-Output ("package: " + $msi + "  (" + $size + " MB)")
Write-Output ("hash:    " + (Get-FileHash $msi -Algorithm SHA256).Hash)

if ($Verify) {
    Write-Output '==== verify: administrative install, then compare the payload ===='
    $extract = Join-Path $env:TEMP ('amberpane-msi-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $extract | Out-Null
    try {
        $p = Start-Process msiexec.exe -ArgumentList @('/a', ('"' + $msi + '"'), '/qn', ('TARGETDIR="' + $extract + '"')) -PassThru -Wait
        if ($p.ExitCode -ne 0) { Write-Output ("administrative install failed: " + $p.ExitCode); exit 1 }
        $shipped = Join-Path $extract 'Amberpane.exe'
        if (-not (Test-Path $shipped)) {
            $found = Get-ChildItem $extract -Recurse -Filter Amberpane.exe -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($found) { $shipped = $found.FullName }
        }
        if (-not (Test-Path $shipped)) { Write-Output 'the package does not contain Amberpane.exe'; exit 1 }
        $a = (Get-FileHash (Join-Path $publish 'Amberpane.exe') -Algorithm SHA256).Hash
        $b = (Get-FileHash $shipped -Algorithm SHA256).Hash
        Write-Output ("  published " + $a)
        Write-Output ("  packaged  " + $b)
        if ($a -ne $b) { Write-Output 'the packaged binary is not the one that was built'; exit 1 }
        Write-Output '  identical: the package carries the build it was made from'
    }
    finally {
        Remove-Item $extract -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Output 'done'
exit 0
