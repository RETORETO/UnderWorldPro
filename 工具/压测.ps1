<#
.SYNOPSIS
  UWPro 服务端容量压测（Windows 侧）

.DESCRIPTION
  逐级拉起 N 对 BOT（每对 = 1 房主 + 1 加入者，共 2N 个连接），造出 N 间并发房，
  同时每 5 秒采样**服务端进程**的 RSS / CPU / 线程数，输出 CSV 与控制台汇总表。

  判定"这一级可承载"：CPU（单核归一）< 70% 且 RSS < 物理内存 75% 且 零放弃重试。

  重要前提：
    · BOT 与服务端同机运行会互相抢 CPU。本脚本只统计服务端进程自身的 CPU，
      但调度争抢仍会抬高延迟；要严谨就把 BOT 放另一台机器（改 -ServerIp）。
    · 服务端必须带 --max-fps（本脚本默认 30）。工程没有限帧配置，
      Godot 默认 max_fps=0 即不限帧，headless 下空载就会吃满一个核。

.EXAMPLE
  .\压测.ps1 -Pairs 2,4,8 -HoldSeconds 90

.EXAMPLE
  # 快速冒烟（每级只跑 45 秒）
  .\压测.ps1 -Pairs 2 -HoldSeconds 45 -WarmupSeconds 12 -SkipBuild
#>
[CmdletBinding()]
param(
    [int[]] $Pairs          = @(2, 4, 8),
    [int]   $HoldSeconds    = 90,
    [int]   $WarmupSeconds  = 25,
    [int]   $SampleMs       = 5000,
    [int]   $IntervalMs     = 500,
    [string]$ServerIp       = '127.0.0.1',
    [int]   $Port           = 18950,
    [int]   $MaxRooms       = 16,
    [int]   $MaxConns       = 48,
    [int]   $MaxFps         = 30,
    [string]$Godot,
    [string]$OutDir,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

function Write-Step([string]$msg) { Write-Host ""; Write-Host "== $msg" -ForegroundColor Cyan }
function Write-Ok([string]$msg)   { Write-Host "   $msg" -ForegroundColor Green }
function Write-Warn2([string]$msg){ Write-Host "   $msg" -ForegroundColor Yellow }

# ---------------------------------------------------------------------------
# 启动 Godot 进程
# 为什么不用 Start-Process：
#   1) PS 5.1 的 Start-Process 在环境里同时存在 `HTTP_PROXY` 与 `http_proxy` 时会抛
#      "字典中的关键字 HTTP_PROXY 所添加的关键字 http_proxy"（Windows 环境变量大小写不敏感导致）。
#   2) 它也没有 .NET Core 才有的数组式 ArgumentList 语义。
# 这里直接用 .NET 的 Process，并用 Godot 自带的 `--log-file` 落盘（无需重定向管道）。
# ---------------------------------------------------------------------------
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
    # 【不要重定向 stdout/stderr】
    #   重定向但不抽干 → 管道缓冲（64KB）写满后子进程直接卡死；
    #   用 PowerShell 脚本块做 DataReceived 委托去抽干 → 会抢占默认 runspace，脚本当场死锁。
    # 因此这里不重定向：输出进控制台，同时靠 Godot 的 `--quiet --log-file` 落到文件里。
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

$Proj = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $Proj 'UWPro.csproj'))) {
    throw "找不到 UWPro.csproj。本脚本必须放在 <工程根>\工具\ 下。当前解析到的工程根：$Proj"
}

# ---------- Godot 路径 ----------
if (-not $Godot) {
    $resolver = Join-Path $Proj 'ResolveGodot.ps1'
    if (Test-Path -LiteralPath $resolver) {
        . $resolver
        $Godot = Resolve-GodotExe -ProjDir $Proj
    }
}
if (-not $Godot -or -not (Test-Path -LiteralPath $Godot)) {
    throw "未找到 mono 版 Godot。请在工程根 GodotPath.txt 写一行完整路径，或设置环境变量 GODOT_BIN，或用 -Godot 指定。"
}

# ---------- 输出目录 ----------
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $OutDir) { $OutDir = Join-Path $Proj "logs\压测_$stamp" }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$serverLog = Join-Path $OutDir 'server.log'

Write-Step "环境"
Write-Host "   Godot      : $Godot"
Write-Host "   工程       : $Proj"
Write-Host "   服务端     : $ServerIp`:$Port  (max-rooms=$MaxRooms max-conns=$MaxConns max-fps=$MaxFps)"
Write-Host "   加压级别   : $($Pairs -join ', ') 局（每级 $HoldSeconds 秒，前 $WarmupSeconds 秒丢弃）"
Write-Host "   输出       : $OutDir"

# ---------- 构建 ----------
if (-not $SkipBuild) {
    Write-Step "构建"
    $csproj = Join-Path $Proj 'UWPro.csproj'
    & dotnet build $csproj -c Debug | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet build 失败（可加 -SkipBuild 跳过，但必须确保 .godot\mono\temp\bin\Debug 里是最新的 DLL）" }
    Write-Ok "构建完成"
} else {
    Write-Warn2 "已跳过构建（-SkipBuild）"
}

# ---------- 端口预检 ----------
$busy = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
if ($busy) {
    throw "端口 $Port 已被占用（可能是上次残留的服务端）。请先结束该进程，或换 -Port。"
}

# ---------- 起服务端 ----------
Write-Step "启动服务端"
if (Test-Path -LiteralPath $serverLog) { Remove-Item -LiteralPath $serverLog -Force -ErrorAction SilentlyContinue }
$serverArgs = @(
    '--headless', '--path', $Proj, '--max-fps', "$MaxFps", '--log-file', $serverLog,
    'res://Scenes/Net/NetServer.tscn', '--',
    '--port', "$Port", '--max-rooms', "$MaxRooms", '--max-conns', "$MaxConns"
)
$serverProc = Start-Godot -GodotArgs $serverArgs

function Wait-ServerReady([int]$timeoutSec) {
    # 就绪判定用「端口真的在监听」而不是抓日志中文：
    # PS 5.1 读 Godot 写出的 UTF-8（无 BOM）日志时可能按 GBK 解码，中文匹配会失效。
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ($serverProc.HasExited) { return $false }
        $listening = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
        if ($listening) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

if (-not (Wait-ServerReady -timeoutSec 90)) {
    if (-not $serverProc.HasExited) { Stop-Process -Id $serverProc.Id -Force -ErrorAction SilentlyContinue }
    throw "服务端未在 90 秒内就绪，见日志：$serverLog"
}
Write-Ok "服务端已就绪（PID $($serverProc.Id)）"

# ---------- 采样 ----------
$physMemMB = 0
try {
    $physMemMB = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB, 0)
} catch { }

$allSamples = New-Object System.Collections.ArrayList
$rows       = New-Object System.Collections.ArrayList
$loadProc   = $null

try {
        $levels = @($Pairs | Where-Object { $_ -ge 0 } | Sort-Object -Unique)
    foreach ($n in $levels) {
        $loadLog = $null
        if ($n -eq 0) {
            # 0 = 空载基线：不启动 BOT，只采服务端自身。
            # 有了基线才能把"每局增量"从"引擎基线"里减出来（RSS(2局)-RSS(0局) ≈ 2 × 单局内存）。
            Write-Step "空载基线（不启动 BOT，采样 $HoldSeconds 秒）"
            $loadProc = $null
        } else {
            Write-Step "加压：$n 局 / $($n * 2) 人"

            $loadLog = Join-Path $OutDir ("load_{0}.log" -f $n)
            if (Test-Path -LiteralPath $loadLog) { Remove-Item -LiteralPath $loadLog -Force -ErrorAction SilentlyContinue }

            $loadArgs = @(
                '--headless', '--path', $Proj, '--log-file', $loadLog,
                'res://Scenes/Net/NetEntry.tscn', '--',
                '--load', "$n", $ServerIp, "$Port",
                '--load-interval', "$IntervalMs", '--load-duration', "$HoldSeconds"
            )
            $loadProc = Start-Godot -GodotArgs $loadArgs
            Write-Host "   BOT 进程 PID $($loadProc.Id) 已启动，采样中…"
        }

        $t0 = Get-Date
        $prevTime = $null
        $prevCpu  = 0.0

        while ($true) {
            Start-Sleep -Milliseconds $SampleMs
            if ($n -eq 0) {
                if (((Get-Date) - $t0).TotalSeconds -ge $HoldSeconds) { break }
            } elseif ($loadProc.HasExited) { break }
            if ($serverProc.HasExited) { throw "服务端在压测中退出了，见日志：$serverLog" }

            $serverProc.Refresh()
            $now = Get-Date
            $cpuSec = $serverProc.TotalProcessorTime.TotalSeconds

            $cpuPct = 0.0
            if ($null -ne $prevTime) {
                $wall = ($now - $prevTime).TotalSeconds
                if ($wall -gt 0) { $cpuPct = ($cpuSec - $prevCpu) / $wall * 100.0 }
            }
            $prevTime = $now
            $prevCpu  = $cpuSec

            $s = [pscustomobject]@{
                Level   = $n
                T       = [math]::Round(($now - $t0).TotalSeconds, 1)
                RssMB   = [math]::Round($serverProc.WorkingSet64 / 1MB, 1)
                CpuPct  = [math]::Round($cpuPct, 2)
                Threads = $serverProc.Threads.Count
            }
            [void]$allSamples.Add($s)
            Write-Host ("   t={0,6:0.0}s  RSS={1,8:0.0} MB  CPU={2,7:0.00}%  线程={3}" -f $s.T, $s.RssMB, $s.CpuPct, $s.Threads)
        }

        if ($loadProc) { $loadProc.WaitForExit() }

        # 稳态窗口（丢弃开头预热段）
        $steady = @($allSamples | Where-Object { $_.Level -eq $n -and $_.T -ge $WarmupSeconds })
        if ($steady.Count -eq 0) { $steady = @($allSamples | Where-Object { $_.Level -eq $n }) }

        $avgRss = 0.0; $maxRss = 0.0; $avgCpu = 0.0; $maxCpu = 0.0
        if ($steady.Count -gt 0) {
            $avgRss = [math]::Round((($steady | Measure-Object -Property RssMB  -Average).Average), 1)
            $maxRss = [math]::Round((($steady | Measure-Object -Property RssMB  -Maximum).Maximum), 1)
            $avgCpu = [math]::Round((($steady | Measure-Object -Property CpuPct -Average).Average), 2)
            $maxCpu = [math]::Round((($steady | Measure-Object -Property CpuPct -Maximum).Maximum), 2)
        }

        # 解析 BOT 终态摘要（机器可读那行）
        $rooms = 0; $botsInMatch = 0; $connected = 0; $gaveUp = 0; $passes = 0; $snaps = 0
        if ($loadLog -and (Test-Path -LiteralPath $loadLog)) {
            $sumLine = $null
            foreach ($l in @(Get-Content -LiteralPath $loadLog -Encoding UTF8 -ErrorAction SilentlyContinue)) {
                if ($l -and $l.Contains('[LOAD-SUMMARY]')) { $sumLine = $l }
            }
            if ($sumLine) {
                $kv = @{}
                foreach ($m in [regex]::Matches($sumLine, '([A-Za-z_]+)=([A-Za-z0-9\-\.]+)')) {
                    $kv[$m.Groups[1].Value] = $m.Groups[2].Value
                }
                if ($kv.ContainsKey('rooms'))         { $rooms       = [int]$kv['rooms'] }
                if ($kv.ContainsKey('bots_in_match')) { $botsInMatch = [int]$kv['bots_in_match'] }
                if ($kv.ContainsKey('connected'))     { $connected   = [int]$kv['connected'] }
                if ($kv.ContainsKey('gaveup'))        { $gaveUp      = [int]$kv['gaveup'] }
                if ($kv.ContainsKey('passes'))        { $passes      = [int]$kv['passes'] }
                if ($kv.ContainsKey('snapshots'))     { $snaps       = [int]$kv['snapshots'] }
            }
        }

        $builtRooms = 0
        if (Test-Path -LiteralPath $serverLog) {
            # 显式按 UTF-8 读 + 共享读写打开：
            #   · UTF-8 —— 避免 PS 5.1 按 GBK 解码把中文匹配搞坏
            #   · FileShare.ReadWrite —— 服务端进程还开着这个日志文件，用默认共享方式会抛 IOException
            $fs = $null; $sr = $null
            try {
                $fs = [System.IO.File]::Open($serverLog, 'Open', 'Read', 'ReadWrite')
                $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
                $text = $sr.ReadToEnd()
                $builtRooms = ([regex]::Matches($text, [regex]::Escape('建局完成'))).Count
            } catch { $builtRooms = 0 }
            finally {
                if ($sr) { $sr.Dispose() }
                if ($fs) { $fs.Dispose() }
            }
        }

        $verdict = 'OK'
        if ($n -eq 0)          { $verdict = '基线' }
        elseif ($rooms -lt $n) { $verdict = '未凑满房' }
        elseif ($gaveUp -gt 0) { $verdict = '有BOT放弃' }
        elseif ($avgCpu -ge 70.0) { $verdict = 'CPU偏高' }
        elseif (($physMemMB -gt 0) -and ($maxRss -ge ($physMemMB * 0.75))) { $verdict = '内存偏高' }

        [void]$rows.Add([pscustomobject]@{
            Pairs        = $n
            People       = $n * 2
            RoomsInMatch = $rooms
            BotsInMatch  = $botsInMatch
            Connected    = $connected
            BuiltRooms   = $builtRooms
            AvgRssMB     = $avgRss
            MaxRssMB     = $maxRss
            AvgCpuPct    = $avgCpu
            MaxCpuPct    = $maxCpu
            Passes       = $passes
            Snapshots    = $snaps
            GaveUp       = $gaveUp
            Verdict      = $verdict
        })

        $color = 'Green'
        if ($verdict -ne 'OK') { $color = 'Yellow' }
        Write-Host ("   → 并行房 {0}/{1}  平均 RSS {2} MB（峰值 {3}）  平均 CPU {4}%（峰值 {5}%）  判定：{6}" -f `
                    $rooms, $n, $avgRss, $maxRss, $avgCpu, $maxCpu, $verdict) -ForegroundColor $color
    }
}
finally {
    Write-Step "收尾"
    if ($loadProc -and -not $loadProc.HasExited) {
        Stop-Process -Id $loadProc.Id -Force -ErrorAction SilentlyContinue
        Write-Ok "已停止 BOT 进程（PID $($loadProc.Id)）"
    }
    if ($serverProc -and -not $serverProc.HasExited) {
        Stop-Process -Id $serverProc.Id -Force -ErrorAction SilentlyContinue
        Write-Ok "已停止服务端（PID $($serverProc.Id)）"
    }
    # 说明：只停本脚本自己起的进程；用户自己开着的 Godot 客户端不动。
}

# ---------- 输出 ----------
$samplesCsv = Join-Path $OutDir 'samples.csv'
$summaryCsv = Join-Path $OutDir 'summary.csv'
if ($allSamples.Count -gt 0) { $allSamples | Export-Csv -LiteralPath $samplesCsv -NoTypeInformation -Encoding UTF8 }
if ($rows.Count -gt 0)       { $rows       | Export-Csv -LiteralPath $summaryCsv -NoTypeInformation -Encoding UTF8 }

Write-Step "汇总"
if ($rows.Count -gt 0) {
    $rows | Format-Table -AutoSize | Out-String -Width 220 | ForEach-Object { Write-Host $_ }
}
Write-Host ""
Write-Host "物理内存：$physMemMB MB"
Write-Host "采样明细：$samplesCsv"
Write-Host "分级汇总：$summaryCsv"
Write-Host "服务端日志：$serverLog"
Write-Host ""
Write-Host "读法提醒：BOT 只会「让过」，不出牌、不触发复杂效果链 → 测出的是乐观上界。" -ForegroundColor Yellow
Write-Host "          对外承诺的容量应按实测拐点打 5~6 折。" -ForegroundColor Yellow
