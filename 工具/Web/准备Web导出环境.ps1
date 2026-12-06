<#
.SYNOPSIS
    UWPro Web 导出环境准备

.DESCRIPTION
    为 ComplexRobot/godot-dotnet-web-export（魔改版 Godot，支持 C# Web 导出）准备环境。

    本脚本只做「环境准备」，不执行实际导出。
    导出 654MB 资源耗时很长，建议先确认本脚本全部成功后再单独跑导出。

    【必须】以管理员身份运行，原因：
      workload 通过 MSI 安装到 C:\Program Files\dotnet，需要管理员权限。
      非管理员会导致安装在回滚阶段失败。

.EXAMPLE
    在「管理员 PowerShell」中执行：
    powershell -ExecutionPolicy Bypass -File .\工具\Web\准备Web导出环境.ps1
#>

$ErrorActionPreference = 'Stop'
# 本脚本位于 工具\Web\：上两级才是工程根（工具\Web\ -> 工具\ -> UWPro\）
$ProjectDir = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not (Test-Path (Join-Path $ProjectDir 'project.godot'))) {
    Write-Host "[X] 没找到工程根（$ProjectDir 下没有 project.godot）——请把本脚本留在 工具\Web\ 下运行" -ForegroundColor Red
    exit 1
}

Write-Host "==============================================" -ForegroundColor Cyan
Write-Host " UWPro Web 导出环境准备" -ForegroundColor Cyan
Write-Host "==============================================" -ForegroundColor Cyan
Write-Host ""

# ---------------------------------------------------------------- 1. 管理员权限
$isAdmin = ([Security.Principal.WindowsPrincipal]`
    [Security.Principal.WindowsIdentity]::GetCurrent()`
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Write-Host "[X] 当前不是管理员权限" -ForegroundColor Red
    Write-Host "    workload 通过 MSI 安装，必须管理员权限。" -ForegroundColor Red
    Write-Host "    请右键「Windows PowerShell」选择「以管理员身份运行」，然后重新执行本脚本。" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "    切换命令（在管理员窗口中粘贴）：" -ForegroundColor DarkGray
    Write-Host "    cd <工程根>; powershell -ExecutionPolicy Bypass -File .\工具\Web\准备Web导出环境.ps1" -ForegroundColor DarkGray
    exit 1
}
Write-Host "[1/6] 管理员权限检查通过" -ForegroundColor Green

# ---------------------------------------------------------------- 2. 补环境变量
# 某些精简/自动化环境会丢失 PROCESSOR_ARCHITECTURE，
# 导致 dotnet workload 命令抛出 InstallerBase 类型初始化异常。
if (-not $env:PROCESSOR_ARCHITECTURE) {
    $arch = [Environment]::GetEnvironmentVariable('PROCESSOR_ARCHITECTURE', 'Machine')
    if (-not $arch) {
        switch ([System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()) {
            'X64'   { $arch = 'AMD64' }
            'X86'   { $arch = 'x86' }
            'Arm64' { $arch = 'ARM64' }
            'Arm'   { $arch = 'ARM' }
        }
    }
    if ($arch) {
        $env:PROCESSOR_ARCHITECTURE = $arch
        Write-Host "[2/6] 已补设 PROCESSOR_ARCHITECTURE=$arch" -ForegroundColor Yellow
    } else {
        Write-Host "[2/6] 无法确定处理器架构（可能影响 workload 安装）" -ForegroundColor Red
    }
} else {
    Write-Host "[2/6] PROCESSOR_ARCHITECTURE 已就绪（$($env:PROCESSOR_ARCHITECTURE)）" -ForegroundColor Green
}

# ---------------------------------------------------------------- 3. 检查 SDK
Write-Host "[3/6] 检查已安装的 .NET SDK ..." -ForegroundColor Cyan
$sdkList = & dotnet --list-sdks
$sdkList | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkGray }

$hasNet10 = $sdkList -match '^10\.'
$hasNet9  = $sdkList -match '^9\.'
if (-not $hasNet10 -and -not $hasNet9) {
    Write-Host "[X] 需要 .NET 9 或 .NET 10 SDK，当前未检测到。" -ForegroundColor Red
    Write-Host "    下载：https://dotnet.microsoft.com/download/dotnet/9.0" -ForegroundColor Yellow
    exit 1
}
Write-Host "      检测到可用 SDK（net9/net10 均可编译 net9.0 目标）" -ForegroundColor Green

# ---------------------------------------------------------------- 4. 确认 workload 可用
Write-Host "[4/6] 检查 wasm-tools-net9 是否可用 ..." -ForegroundColor Cyan
$already = (& dotnet workload list) -match 'wasm-tools'
if ($already) {
    Write-Host "      wasm-tools 已安装，跳过安装步骤" -ForegroundColor Green
} else {
    Write-Host "      未安装，准备安装" -ForegroundColor Yellow
}

# ---------------------------------------------------------------- 5. 安装 workload
if (-not $already) {
    Write-Host "[5/6] 安装 wasm-tools-net9（需要数分钟）..." -ForegroundColor Cyan
    Push-Location $ProjectDir
    try {
        & dotnet workload install wasm-tools-net9
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }

    if ($code -ne 0) {
        Write-Host ""
        Write-Host "[X] workload 安装失败（退出码 $code）" -ForegroundColor Red
        Write-Host ""
        Write-Host "  请按顺序排查：" -ForegroundColor Yellow
        Write-Host "  1) 确认是管理员权限运行（最常见原因）"
        Write-Host "  2) 确认能访问 nuget.org 与 dotnet CDN（公司网络/代理可能拦截）"
        Write-Host "  3) 若报 'Could not find file ...\workloads\X64\...\history'，"
        Write-Host "     请先执行下面两行再重试本脚本：" -ForegroundColor DarkGray
        Write-Host "       New-Item -ItemType Directory -Force -Path `"$env:USERPROFILE\dotnet\workloads`"" -ForegroundColor DarkGray
        Write-Host ""
        Write-Host "  4) 若仍然失败，可改用「独立 SDK 方案」（无需管理员权限）：" -ForegroundColor Yellow
        Write-Host "     · 下载官方安装脚本：https://dot.net/v1/dotnet-install.ps1" -ForegroundColor DarkGray
        Write-Host "     · .\dotnet-install.ps1 -Channel 9.0 -InstallDir <SDK目录>" -ForegroundColor DarkGray
        Write-Host "     · 然后：<SDK目录>\dotnet.exe workload install wasm-tools" -ForegroundColor DarkGray
        exit 1
    }
    Write-Host "[5/6] wasm-tools-net9 安装成功" -ForegroundColor Green
} else {
    Write-Host "[5/6] 已就绪，跳过" -ForegroundColor Green
}

# ---------------------------------------------------------------- 6. 切换 TargetFramework
Write-Host "[6/6] 检查 TargetFramework ..." -ForegroundColor Cyan
$csprojPath = Join-Path $ProjectDir "UWPro.csproj"
if (-not (Test-Path $csprojPath)) {
    Write-Host "[X] 未找到 $csprojPath" -ForegroundColor Red
    exit 1
}

# ⚠️ 编码要点：Get-Content -Raw 在 PS 5.1 下按系统ANSI(GBK) 读取，
#    会把 UTF-8 的中文注释读成乱码，再写回就把文件搞坏了。
#    必须显式指定 UTF-8 读写。
$utf8NoBom = New-Object System.Text.UTF8Encoding $false
$csproj = [System.IO.File]::ReadAllText($csprojPath, $utf8NoBom)
if ($csproj -match '<TargetFramework>net9\.0</TargetFramework>') {
    Write-Host "      已是 net9.0，无需修改" -ForegroundColor Green
} else {
    $backup = "$csprojPath.bak-net8"
    if (-not (Test-Path $backup)) {
        Copy-Item $csprojPath $backup
        Write-Host "      已备份 → UWPro.csproj.bak-net8" -ForegroundColor DarkGray
    }
    $csproj = $csproj.Replace(
        '<TargetFramework>net8.0</TargetFramework>',
        "<TargetFramework>net9.0</TargetFramework>"
    )
    [System.IO.File]::WriteAllText($csprojPath, $csproj, $utf8NoBom)

    # 写回后自检：确认中文没被破坏
    $verify = [System.IO.File]::ReadAllText($csprojPath, $utf8NoBom)
    if ($verify -match '[\u4e00-\u9fff]' -and $verify -notmatch '\uFFFD') {
        Write-Host "      TargetFramework 已切换为 net9.0（中文编码自检通过）" -ForegroundColor Green
    } else {
        Write-Host "      TargetFramework 已切换，但检测到编码异常，请用备份恢复：" -ForegroundColor Red
        Write-Host "      Copy-Item .\UWPro.csproj.bak-net8 .\UWPro.csproj -Force" -ForegroundColor DarkGray
        exit 1
    }
}

# ---------------------------------------------------------------- 完成
Write-Host ""
Write-Host "==============================================" -ForegroundColor Cyan
Write-Host " 环境准备完成" -ForegroundColor Cyan
Write-Host "==============================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "已完成：" -ForegroundColor Green
Write-Host "  - wasm-tools-net9 workload 就绪"
Write-Host "  - TargetFramework = net9.0"
Write-Host ""
Write-Host "接下来需要手动操作：" -ForegroundColor Yellow
Write-Host "  1. 下载魔改版引擎（Windows 预编译版）："
Write-Host "     https://github.com/ComplexRobot/godot-dotnet-web-export/releases"
Write-Host "  2. 解压后，把 GodotPath.txt 里的路径改为解压出来的 exe"
Write-Host "  3. 运行该分支附带的 install.bat，安装 Web 导出模板"
Write-Host "  4. 在 Godot 中新建 Web 导出预设并试导出"
Write-Host ""
Write-Host "回退 TargetFramework：" -ForegroundColor DarkGray
Write-Host "  Copy-Item .\UWPro.csproj.bak-net8 .\UWPro.csproj -Force" -ForegroundColor DarkGray