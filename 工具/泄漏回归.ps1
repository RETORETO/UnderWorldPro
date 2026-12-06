<#
.SYNOPSIS
  UWPro 泄漏与断连回归检查（Windows 侧）

.DESCRIPTION
  跑 N 对 BOT（`--load N`）让客户端真的建立 N 个 `ClientMatchView`（每个会 new 9 个投影 Manager），
  然后检查客户端 stderr 里**没有**下列告警：

    · ObjectDB instances were leaked at exit      ← 修复前 --load 8 为 144（16 会话 × 9）
    · Leaked instance:                            ← --verbose 下的逐类明细
    · Condition "ready_state != STATE_OPEN"       ← 服务端往已关闭对端发包（缺陷 1）
    · Peer not found                              ← 同上
    · ObjectDisposedException                     ← 释放后仍被访问（use-after-free）

  同时检查服务端日志里没有 `ready_state != STATE_OPEN`。

  两条关键实现约束（都踩过坑）：
   1) **必须用 `_console.exe` 变体**。GUI 子系统的 `Godot_..._mono_win64.exe` 从 PowerShell 调用时
      拿不到 stdout/stderr、也不回填 `$LASTEXITCODE` —— 重定向出来的文件会是 0 字节，"0 泄漏"变成假通过。
   2) **必须收 stderr**。ObjectDB 的泄漏汇总在日志器关闭之后才输出，不会落进 `--log-file`。
      所以用 PowerShell 原生重定向 `1>` / `2>`（不要用 DataReceived 事件抽管道，会死锁；
      也不要用 Start-Process -RedirectStandardError，本机环境里可能因 HTTP_PROXY/http_proxy
      大小写重复而抛"字典中的关键字"异常）。

  另外，"0 泄漏"只有在**客户端真的连上并进了对局**时才有意义，因此额外用 `[LOAD-SUMMARY]` 里的
  `connected` 做硬校验（必须 >= 2 × N）。

.EXAMPLE
  .\泄漏回归.ps1                       # 默认 --load 1 与 --load 8
  .\泄漏回归.ps1 -Pairs 1,4,8 -Duration 30
#>
[CmdletBinding()]
param(
    [int[]] $Pairs       = @(1, 8),
    [int]   $Duration    = 40,
    [int]   $IntervalMs  = 500,
    [string]$ServerIp    = '127.0.0.1',
    [int]   $Port        = 19150,
    [int]   $MaxRooms    = 16,
    [int]   $MaxConns    = 64,
    [int]   $MaxFps      = 30,
    [string]$Godot,
    [string]$OutDir,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

function Write-Step([string]$m) { Write-Host ""; Write-Host "== $m" -ForegroundColor Cyan }
function Write-Ok([string]$m)   { Write-Host "   $m" -ForegroundColor Green }
function Write-Bad([string]$m)  { Write-Host "   $m" -ForegroundColor Red }
function Write-Warn2([string]$m){ Write-Host "   $m" -ForegroundColor Yellow }

# 只用于启动服务端（后台常驻、不重定向）；客户端走原生 1>/2> 重定向。
function Quote-Arg([string]$a) {
    if ([string]::IsNullOrEmpty($a)) { return '""' }
    if ($a -match '[\s"]') { return '"' + ($a.Replace('"', '\"')) + '"' }
    return $a
}

function Start-Godot([string[]]$GodotArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName               = $Godot
    $psi.UseShellExecute        = $false
    $psi.CreateNoWindow         = $true
    $psi.RedirectStandardOutput = $false
    $psi.RedirectStandardError  = $false
    $parts = @()
    foreach ($a in $GodotArgs) { $parts += (Quote-Arg $a) }
    $psi.Arguments = ($parts -join ' ')
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    [void]$p.Start()
    return $p
}

# GUI 版 Godot 的 stdout/stderr 在非交互宿主里拿不到 → 客户端必须换成 _console.exe。
function Get-ConsoleExe([string]$exe) {
    if ([string]::IsNullOrEmpty($exe)) { return $exe }
    if ($exe -match '_console\.exe$') { return $exe }
    $base = $exe -replace '(?i)\.exe$', ''
    $cand = $base + '_console.exe'
    if (Test-Path -LiteralPath $cand) { return $cand }
    return $exe
}

function Read-TextUtf8([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return '' }
    $fs = $null; $sr = $null
    try {
        # 共享读写打开：Godot 可能还持有句柄
        $fs = [System.IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
        return $sr.ReadToEnd()
    } catch { return '' }
    finally { if ($sr) { $sr.Dispose() }; if ($fs) { $fs.Dispose() } }
}

function Count-In([string]$path, [string]$pattern) {
    $t = Read-TextUtf8 $path
    if ([string]::IsNullOrEmpty($t)) { return 0 }
    return ([regex]::Matches($t, [regex]::Escape($pattern))).Count
}

$Proj = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $Proj 'UWPro.csproj'))) {
    throw "找不到 UWPro.csproj。本脚本必须放在 <工程根>\工具\ 下。当前工程根：$Proj"
}

if (-not $Godot) {
    $resolver = Join-Path $Proj 'ResolveGodot.ps1'
    if (Test-Path -LiteralPath $resolver) { . $resolver; $Godot = Resolve-GodotExe -ProjDir $Proj }
}
if (-not $Godot -or -not (Test-Path -LiteralPath $Godot)) {
    throw "未找到 mono 版 Godot。请设置 GODOT_BIN / GodotPath.txt / -Godot。"
}
$ConsoleGodot = Get-ConsoleExe $Godot

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $OutDir) { $OutDir = Join-Path $Proj "logs\泄漏回归_$stamp" }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$serverLog = Join-Path $OutDir 'server.log'

Write-Step "环境"
Write-Host "   Godot    : $Godot"
Write-Host "   客户端   : $ConsoleGodot   （console 变体，才能拿到 stdout/stderr）"
Write-Host "   工程     : $Proj"
Write-Host "   档位     : $($Pairs -join ', ') 对 BOT（每档 $Duration 秒）"
Write-Host "   输出     : $OutDir"

if (-not $SkipBuild) {
    Write-Step "构建"
    & dotnet build (Join-Path $Proj 'UWPro.csproj') -c Debug | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet build 失败（可加 -SkipBuild）" }
}

$busy = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
if ($busy) { throw "端口 $Port 已被占用，换 -Port 或先结束该进程。" }

Write-Step "启动服务端"
if (Test-Path -LiteralPath $serverLog) { Remove-Item -LiteralPath $serverLog -Force -ErrorAction SilentlyContinue }
$serverProc = Start-Godot -GodotArgs @(
    '--headless', '--path', $Proj, '--max-fps', "$MaxFps", '--log-file', $serverLog,
    'res://Scenes/Net/NetServer.tscn', '--',
    '--port', "$Port", '--max-rooms', "$MaxRooms", '--max-conns', "$MaxConns"
)

$ready = $false
$deadline = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $deadline) {
    if ($serverProc.HasExited) { break }
    if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) { $ready = $true; break }
    Start-Sleep -Milliseconds 500
}
if (-not $ready) {
    if (-not $serverProc.HasExited) { Stop-Process -Id $serverProc.Id -Force -ErrorAction SilentlyContinue }
    throw "服务端未就绪，见 $serverLog"
}
Write-Ok "服务端就绪（PID $($serverProc.Id)）"

$rows = New-Object System.Collections.ArrayList
$allPass = $true

try {
    foreach ($n in @($Pairs | Where-Object { $_ -gt 0 } | Sort-Object -Unique)) {
        Write-Step "检查 --load $n（$Duration 秒）"

        $outFile = Join-Path $OutDir ("load{0}.out" -f $n)
        $errFile = Join-Path $OutDir ("load{0}.err.log" -f $n)
        Remove-Item -LiteralPath $outFile, $errFile -Force -ErrorAction SilentlyContinue

        # 原生重定向：console 版 Godot 的 stdout/stderr 由 OS 直接写文件，不走 PowerShell 管道。
        # PS 5.1 会把原生命令写 stderr 的每一行包装成 NativeCommandError；在 Stop 下会直接中断脚本。
        # 这里临时降为 Continue（BOT 的 RoomFull 等预期告警不应中止回归）。
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        & $ConsoleGodot --headless --verbose --path $Proj --max-fps $MaxFps `
            res://Scenes/Net/NetEntry.tscn -- `
            --load $n $ServerIp $Port --load-interval $IntervalMs --load-duration $Duration `
            1> $outFile 2> $errFile
        $code = $LASTEXITCODE
        $ErrorActionPreference = $prevEap

        # 从 [LOAD-SUMMARY] 里取"真的连上了几个会话"，防止客户端没跑起来时"0 泄漏"变成假通过。
        $sumLine = $null
        foreach ($l in ((Read-TextUtf8 $outFile) -split "`r?`n")) {
            if ($l -and $l.Contains('[LOAD-SUMMARY]')) { $sumLine = $l }
        }
        $connected = -1; $rooms = -1
        if ($sumLine) {
            $m = [regex]::Match($sumLine, 'connected=(\d+)'); if ($m.Success) { $connected = [int]$m.Groups[1].Value }
            $m = [regex]::Match($sumLine, 'rooms=(\d+)');     if ($m.Success) { $rooms     = [int]$m.Groups[1].Value }
        }
        $expectConn = 2 * $n

        $leakWarn   = Count-In $errFile 'ObjectDB instances were leaked'
        $leakDetail = Count-In $errFile 'Leaked instance'
        $readyState = Count-In $errFile 'ready_state != STATE_OPEN'
        $peerGone   = Count-In $errFile 'Peer not found'
        $disposed   = Count-In $errFile 'ObjectDisposedException'
        $serverReadyState = Count-In $serverLog 'ready_state != STATE_OPEN'

        $pass = ($code -eq 0) -and ($connected -ge $expectConn) `
                -and ($leakWarn -eq 0) -and ($leakDetail -eq 0) `
                -and ($readyState -eq 0) -and ($peerGone -eq 0) -and ($disposed -eq 0) `
                -and ($serverReadyState -eq 0)
        if (-not $pass) { $allPass = $false }

        [void]$rows.Add([pscustomobject]@{
            Pairs            = $n
            ExitCode         = $code
            Connected        = $connected
            Rooms            = $rooms
            LeakWarn         = $leakWarn
            LeakDetail       = $leakDetail
            ReadyState       = $readyState
            PeerNotFound     = $peerGone
            ObjectDisposed   = $disposed
            ServerReadyState = $serverReadyState
            Result           = $(if ($pass) { 'PASS' } else { 'FAIL' })
        })

        if ($pass) {
            Write-Ok ("PASS：连接 {0}/{1}、房间 {2}、泄漏 {3}、ready_state {4}、Peer-not-found {5}、disposed {6}（退出码 {7}）" -f `
                      $connected, $expectConn, $rooms, $leakWarn, $readyState, $peerGone, $disposed, $code)
        } else {
            Write-Bad ("FAIL：连接 {0}/{1}、房间 {2}、泄漏 {3}（明细 {4}）、ready_state {5}、Peer-not-found {6}、disposed {7}（退出码 {8}）" -f `
                       $connected, $expectConn, $rooms, $leakWarn, $leakDetail, $readyState, $peerGone, $disposed, $code)
            $t = Read-TextUtf8 $errFile
            if ($t) {
                $hits = [regex]::Matches($t, '(?m)^.*(Leaked instance|ObjectDB instances were leaked|ready_state != STATE_OPEN|Peer not found|ObjectDisposedException).*$')
                $i = 0
                foreach ($h in $hits) { if ($i -ge 8) { break }; Write-Host ("      " + $h.Value.Trim()) -ForegroundColor DarkYellow; $i++ }
            }
        }
    }
}
finally {
    Write-Step "收尾"
    if ($serverProc -and -not $serverProc.HasExited) {
        Stop-Process -Id $serverProc.Id -Force -ErrorAction SilentlyContinue
        Write-Ok "已停止服务端"
    }
}

Write-Step "汇总"
$rows | Format-Table -AutoSize | Out-String -Width 220 | ForEach-Object { Write-Host $_ }
Write-Host "输出目录：$OutDir"
Write-Host ""

if ($allPass) {
    Write-Host "全部通过：无对象泄漏、无向已关闭对端发包、无 use-after-free。" -ForegroundColor Green
} else {
    Write-Host "存在失败项，见上面明细与 $OutDir 下的 load*.err.log。" -ForegroundColor Red
}
