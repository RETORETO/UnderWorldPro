# UWPro Web static file server (ASCII only on purpose: no encoding traps).
# Why a local HTTP server is required:
#   1) A file:// page cannot fetch index.pck / index.wasm (same-origin policy).
#   2) The threaded Web export needs SharedArrayBuffer, which the browser only
#      grants to a cross-origin isolated page; isolation comes from response
#      headers (COOP + COEP), which only the HTTP origin can send.
# This script exists so the package runs on a machine WITHOUT Python.

param(
    [int]$Port = 8080,
    [switch]$Open
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$mime = @{
    '.html' = 'text/html; charset=utf-8'
    '.htm'  = 'text/html; charset=utf-8'
    '.js'   = 'text/javascript; charset=utf-8'
    '.css'  = 'text/css; charset=utf-8'
    '.json' = 'application/json; charset=utf-8'
    '.wasm' = 'application/wasm'
    '.pck'  = 'application/octet-stream'
    '.png'  = 'image/png'
    '.jpg'  = 'image/jpeg'
    '.jpeg' = 'image/jpeg'
    '.svg'  = 'image/svg+xml'
    '.ico'  = 'image/x-icon'
    '.txt'  = 'text/plain; charset=utf-8'
    '.mem'  = 'application/octet-stream'
    '.data' = 'application/octet-stream'
}

if (-not (Test-Path (Join-Path $root 'index.html'))) {
    Write-Host ''
    Write-Host '  [ERROR] index.html not found next to this script.'
    Write-Host '          Make sure the zip was fully extracted.'
    Write-Host ''
    exit 1
}

$listener = $null
$startPort = $Port
for ($p = $startPort; $p -lt $startPort + 20; $p++) {
    try {
        $l = New-Object System.Net.HttpListener
        $l.Prefixes.Add("http://127.0.0.1:$p/")
        $l.Start()
        $listener = $l
        $Port = $p
        break
    } catch {
        if ($l) { try { $l.Close() } catch { } }
    }
}
if (-not $listener) {
    Write-Host ''
    Write-Host "  [ERROR] Could not bind any port in $startPort..$($startPort + 19)."
    Write-Host ''
    exit 1
}

$url = "http://127.0.0.1:$Port/index.html"
Write-Host ''
Write-Host '  UWPro Web - local static server (PowerShell mode)'
Write-Host "  root : $root"
Write-Host "  open : $url"
Write-Host '  stop : Ctrl+C, or just close this window'
Write-Host ''

if ($Open) { Start-Process $url | Out-Null }

while ($listener.IsListening) {
    $ctx = $null
    try { $ctx = $listener.GetContext() } catch { break }
    $req = $ctx.Request
    $res = $ctx.Response
    try {
        $rel = [System.Uri]::UnescapeDataString($req.Url.AbsolutePath).TrimStart('/')
        if ([string]::IsNullOrEmpty($rel)) { $rel = 'index.html' }
        $full = [System.IO.Path]::GetFullPath((Join-Path $root $rel))
        $rootFull = [System.IO.Path]::GetFullPath($root)
        if (-not $full.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
            $res.StatusCode = 403
            $res.Close()
            continue
        }
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            $body = [System.Text.Encoding]::UTF8.GetBytes("404 $rel")
            $res.StatusCode = 404
            $res.ContentType = 'text/plain; charset=utf-8'
            $res.ContentLength64 = $body.Length
            $res.OutputStream.Write($body, 0, $body.Length)
            $res.Close()
            continue
        }

        $ext = [System.IO.Path]::GetExtension($full).ToLowerInvariant()
        $type = $mime[$ext]
        if (-not $type) { $type = 'application/octet-stream' }

        $bytes = [System.IO.File]::ReadAllBytes($full)

        $res.Headers['Cross-Origin-Opener-Policy'] = 'same-origin'
        $res.Headers['Cross-Origin-Embedder-Policy'] = 'require-corp'
        $res.Headers['Cross-Origin-Resource-Policy'] = 'same-origin'
        $res.Headers['Cache-Control'] = 'no-cache'
        $res.ContentType = $type
        $res.ContentLength64 = $bytes.Length
        if ($req.HttpMethod -ne 'HEAD') {
            $res.OutputStream.Write($bytes, 0, $bytes.Length)
        }
        $res.Close()
        Write-Host ("  200 " + $rel + "  (" + $bytes.Length + " B, " + $type + ")")
    } catch {
        try { $res.StatusCode = 500; $res.Close() } catch { }
    }
}

$listener.Close()
