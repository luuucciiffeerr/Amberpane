# A stand-in for NectarLink's local API, for testing the widget without a phone.
#
# It implements the handful of routes the widget uses (devices, timeline, chat,
# send, clipboard) over loopback HTTP with the same bearer-token shape, so the
# whole composer path - a chat note, the .txt fallback, and the received strip -
# can be exercised end to end. It is a test double: it stores nothing and never
# contacts a phone.
#
#   powershell -File tools/fake-nectarlink.ps1 -Port 53399 -Token demo-token
#
# -NoChatRoute answers 404 on POST /v1/chat, to prove the fallback for NectarLink
# builds older than the chat route.
param(
    [int]$Port = 53399,
    [string]$Token = 'fake-nectarlink-token',
    [string]$Log = "$env:TEMP\fake-nectarlink.log",
    [switch]$NoChatRoute,
    [switch]$NoDevices
)

$ErrorActionPreference = 'Stop'
$script:timeline = New-Object System.Collections.ArrayList
$script:seq = 1000

function Note([string]$m) {
    Add-Content -Path $Log -Value ((Get-Date).ToString('HH:mm:ss.fff') + '  ' + $m)
}

function Reply($ctx, [int]$code, [string]$body) {
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($body)
        $ctx.Response.StatusCode = $code
        $ctx.Response.ContentType = 'application/json'
        $ctx.Response.ContentLength64 = $bytes.Length
        $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
    } catch { }
    try { $ctx.Response.Close() } catch { }
}

function AddItem([string]$kind, [string]$detail, [string]$title, [int]$size, [string]$target) {
    $script:seq++
    $it = [ordered]@{
        id        = $script:seq
        kind      = $kind
        direction = 'incoming'
        deviceId  = 'fake-phone'
        title     = $title
        detail    = $detail
        target    = $target
        sizeBytes = $size
        timestamp = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    }
    [void]$script:timeline.Insert(0, $it)
    return $it
}

# One note that arrived before the widget starts, so the strip is never empty.
[void](AddItem 'message' 'A note the phone sent earlier.' 'Fake Phone' 0 '')

$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add("http://127.0.0.1:$Port/")
$listener.Start()
Note ("listening on 127.0.0.1:" + $Port + " noChat=" + $NoChatRoute.IsPresent)

while ($listener.IsListening) {
    $ctx = $null
    try { $ctx = $listener.GetContext() } catch { break }
    $path = $ctx.Request.Url.AbsolutePath
    $query = $ctx.Request.Url.Query
    $method = $ctx.Request.HttpMethod
    $auth = [string]$ctx.Request.Headers['Authorization']

    $body = ''
    try {
        if ($ctx.Request.HasEntityBody) {
            $reader = New-Object System.IO.StreamReader($ctx.Request.InputStream, [System.Text.Encoding]::UTF8)
            $body = $reader.ReadToEnd()
            $reader.Close()
        }
    } catch { }

    Note ($method + ' ' + $path + $query + '  auth=' + $(if ($auth -like 'Bearer *') { 'yes' } else { 'no' }) + '  body=' + $body)

    if ($auth -ne ('Bearer ' + $Token)) {
        Reply $ctx 401 '{"ok":false,"error":{"code":"unauthenticated","message":"bad token"}}'
        continue
    }

    if ($method -eq 'GET' -and $path -eq '/v1/devices') {
        if ($NoDevices) { Reply $ctx 200 '{"ok":true,"devices":[]}'; continue }
        Reply $ctx 200 '{"ok":true,"devices":[{"id":"fake-phone","name":"Fake Phone","platform":"android","online":true,"battery":80,"charging":false,"link":"usb"}]}'
        continue
    }

    if ($method -eq 'GET' -and $path -eq '/v1/timeline') {
        $items = @($script:timeline)
        Reply $ctx 200 ('{"items":' + (ConvertTo-Json $items -Depth 6 -Compress) + '}')
        continue
    }

    if ($method -eq 'POST' -and $path -eq '/v1/chat') {
        if ($NoChatRoute) { Reply $ctx 404 '{"ok":false,"error":{"code":"not_found","message":"no such route"}}'; continue }
        $payload = $body | ConvertFrom-Json
        $text = [string]$payload.text
        if ([string]::IsNullOrWhiteSpace($text)) { Reply $ctx 400 '{"ok":false,"error":{"code":"invalid_text"}}'; continue }
        $it = AddItem 'message' $text 'You' 0 ''
        Reply $ctx 200 ('{"ok":true,"id":' + $it.id + '}')
        continue
    }

    if ($method -eq 'POST' -and $path -eq '/v1/send') {
        $payload = $body | ConvertFrom-Json
        $names = ''
        $first = ''
        if ($payload.paths) {
            $first = @($payload.paths)[0]
            $names = (@($payload.paths) | ForEach-Object { Split-Path $_ -Leaf }) -join ', '
        }
        $it = AddItem 'file' $names $names 12 $first
        Reply $ctx 200 ('{"ok":true,"id":' + $it.id + '}')
        continue
    }

    if ($method -eq 'POST' -and $path -eq '/v1/clipboard') {
        Reply $ctx 200 '{"ok":true}'
        continue
    }

    Reply $ctx 404 '{"ok":false,"error":{"code":"not_found","message":"no such route"}}'
}
