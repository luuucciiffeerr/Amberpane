# Sends a chat note through NectarLink's local API and prints what came back.
# Useful to prove POST /v1/chat works before the panel depends on it.
#   powershell -File tools/chat-probe.ps1 -Text "hello" [-Device "Pixel"]
param(
    [Parameter(Mandatory = $true)][string]$Text,
    [string]$Device = ""
)

$ErrorActionPreference = "Stop"
$cfgPath = Join-Path $env:LOCALAPPDATA "Nectarlink\api-token.json"
if (-not (Test-Path $cfgPath)) { Write-Output "no api-token.json: enable the local automation API in NectarLink"; exit 1 }
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
$headers = @{ Authorization = "Bearer $($cfg.token)" }
$body = @{ text = $Text }
if ($Device) { $body["device"] = $Device }

try {
    $r = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $cfg.port + "/v1/chat") -Method Post `
        -Headers $headers -Body ($body | ConvertTo-Json) -ContentType "application/json" -TimeoutSec 30
    Write-Output ("ok: " + $r.Content)
} catch {
    $resp = $_.Exception.Response
    if ($resp -eq $null) { Write-Output ("request failed: " + $_.Exception.Message); exit 2 }
    $code = [int]$resp.StatusCode
    $reader = New-Object System.IO.StreamReader($resp.GetResponseStream())
    $content = $reader.ReadToEnd()
    Write-Output ("HTTP " + $code + " " + $content)
    if ($code -eq 404) { Write-Output "this NectarLink build has no /v1/chat yet (older than API level 3)" }
    exit 1
}