#!/usr/bin/env bash
# 编译校验（build check）
# 背景：本机的 dotnet NuGet 组件在 agent 环境里无法解析 SpecialFolder，
# 导致 `dotnet build` 在 SDK 解析 / restore 阶段必失败（Value cannot be null. Parameter 'path1'）。
# 本脚本绕过 NuGet，直接用 SDK 自带的 Roslyn 对 Script/**.cs 做一次完整类型检查。
# 用法： bash 工具/build-check.sh        # 真源在 工具/（入库），.workbuddy/tools/ 下是转发 shim
set -u

# 工程根＝本脚本的上一级。别写死 /d/UWPro：换设备会指错。
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SDKROOT="/c/Program Files/dotnet/sdk/10.0.401"
REFDIR="$ROOT/packages/microsoft.netcore.app.ref/9.0.20/ref/net9.0"
GODOTSHARP="$ROOT/packages/godotsharp/4.7.2/lib/net8.0/GodotSharp.dll"
# 【S10.1】按 pid 唯一：原先写死 buildcheck 且开头 rm -rf 整个目录，
# 与 build-and-test.sh 共用同一响应文件路径 ⇒ 并发时后者读不到 @rsp 报 CS2011。
# 本脚本只编译到自己的目录、不碰 BINDIR，所以不需要构建锁；但绝不能删别人正在用的目录。
OUT="$ROOT/.workbuddy/tmp/buildcheck-$$"

rm -rf "$OUT"; mkdir -p "$OUT"
trap 'rm -rf "$OUT"' EXIT INT TERM
RSP="$OUT/csc.rsp"

{
  echo "-target:library"
  echo "-langversion:latest"
  echo "-nullable:disable"
  echo "-nologo"
  echo "-nostdlib+"
  echo "-define:GODOT;GODOT_WINDOWS;GODOT_PC;GODOT_64;DEBUG"
  echo "-out:$(cygpath -w "$OUT/UWPro.dll")"
  echo "-r:$(cygpath -w "$REFDIR/System.Runtime.dll")"
  for f in "$REFDIR"/*.dll; do echo "-r:$(cygpath -w "$f")"; done
  echo "-r:$(cygpath -w "$GODOTSHARP")"
  for extra in "$ROOT"/packages/ater.deepseek.core/1.4.2/lib/net9.0/*.dll \
               "$ROOT"/packages/microsoft.extensions.ai.abstractions/*/lib/net9.0/*.dll \
               "$ROOT"/packages/system.io.pipelines/*/lib/net9.0/*.dll \
               "$ROOT"/packages/system.text.encodings.web/*/lib/net9.0/*.dll; do
    [ -f "$extra" ] && echo "-r:$(cygpath -w "$extra")"
  done
  echo "-preferreduilang:en-US"
  echo "-analyzer:$(cygpath -w "$ROOT/packages/godot.sourcegenerators/4.7.2/analyzers/dotnet/cs/Godot.SourceGenerators.dll")"
  echo "-analyzerconfig:$(cygpath -w "$ROOT/.workbuddy/tmp/godot.analyzerconfig")"
  while IFS= read -r f; do echo "$(cygpath -w "$f")"; done < <(
    find "$ROOT" -name '*.cs' \
      ! -path '*/.workbuddy/*' ! -path '*/.godot/*' ! -path '*/obj/*' ! -path '*/bin/*' ! -path '*/packages/*' \
      ! -path '*/logs/*' ! -path '*/文档/*' \
      ! -name 'Program.cs' ! -name 'CardTest.cs' | sort)
} > "$RSP"

CSC="$(cygpath -w "$SDKROOT/Roslyn/bincore/csc.dll")"
echo "[build-check] 源文件条目: $(grep -c -- '-r:' "$RSP") 个引用"
dotnet "$CSC" "@$(cygpath -w "$RSP")"
echo "[build-check] 完成"
