#!/usr/bin/env bash
# 编译 + 头less 运行 Godot 测试套件
# 背景：本机 dotnet/NuGet 组件在 agent 环境不可用（SDK 解析 & restore 均失败），
# 故这里用 SDK 自带 Roslyn 直编出 UWPro.dll，替换 .godot 下的旧产物后跑测试场景。
# 真源在 工具/（入库）；`.workbuddy/tools/build-and-test.sh` 只是 3 行转发 shim
# （`.workbuddy` 整个被 .gitignore 忽略 ⇒ 放那里换机器就没了，两台设备靠这条才一致）。
# 用法： bash 工具/build-and-test.sh [日志名] [测试参数…]
#   例： bash 工具/build-and-test.sh                 # 全量
#        bash 工具/build-and-test.sh jc021 --only=JC021
#        bash 工具/build-and-test.sh list --list
#        bash 工具/build-and-test.sh sweep --only=P3MarkerArea --seeds=7,101,2026
#        bash 工具/build-and-test.sh fast --tier=fast     # 全库静态门禁，约 7 秒（改完就敲这一档）
#        bash 工具/build-and-test.sh s1 --shard=1/4       # 只跑全量的第 1 片，约 3 分钟
#   分档口径见 制作指南/测试规范.md §十（什么时候必须跑全量）。
#   退出码：0 全绿 / 1 有失败（含引擎报错）/ 2 参数或套件数不符 / 3 报告写盘失败 /
#           5 未取得构建锁（另一进程正在编译或跑测试，见 BUILD_LOCK_WAIT）/ 124 超时
set -u

# 工程根＝本脚本的上一级（工具/ 在根下）。别再写死 /d/UWPro：换设备会指错。
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
BINDIR="$ROOT/.godot/mono/temp/bin/Debug"
BACKUP="$ROOT/.workbuddy/tmp/backup"
NAME="${1:-testrun}"
ORIG_ARGS="$*"          # 运行清单里记录"实际跑的是什么"（shift 之后就拿不到了）
LOG="$ROOT/logs/$NAME.txt"

# 唯一运行目录：**不再共用** .workbuddy/tmp/buildcheck。
# 【S10.1】旧做法把响应文件写死在同一路径，而 build-check.sh 会 rm -rf 该目录 ⇒ 两个进程并发时
# 后者的删除动作让前者的 csc 读不到 @rsp，报 CS2011（"源文件都无法打开"），看起来像代码坏了。
# 响应文件是**本次运行**的临时输入，天然该按 pid 隔离；共享的是 BINDIR（产物）与 BACKUP，靠下面的锁保护。
RUN_TMP="$ROOT/.workbuddy/tmp/run-$NAME-$$"
LOCKDIR="$ROOT/.workbuddy/tmp/build.lock"
LOCK_WAIT="${BUILD_LOCK_WAIT:-1800}"

mkdir -p "$BACKUP" "$RUN_TMP" "$ROOT/logs"

# ── 构建锁：编译 → 替换 BINDIR → 跑测试 全程独占 ─────────────────────────────
# 为什么持全程而不是只持编译：产物 UWPro.dll 被替换后到测试结束之间，任何第二个进程再替换就会
# 让正在跑的场景加载到"半换过"的程序集（而且日志/报告会互相覆盖同名 run-id 之外的临时件）。
# 分片本来就不可并行（EADDRINUSE），所以串行化不损失吞吐。
#
# 规矩：**永不删除活进程持有的锁**。只有同时满足「锁目录里的 pid 已不存在」且「锁存在 >60s」
# 才判定为残留并接管；否则一直等到 BUILD_LOCK_WAIT 秒，超时退出码 5（忙碌，未取得锁）。
cleanup() {
  if [ -d "$LOCKDIR" ] && [ "$(cat "$LOCKDIR/pid" 2>/dev/null)" = "$$" ]; then
    rm -rf "$LOCKDIR"
  fi
  rm -rf "$RUN_TMP"
}
trap cleanup EXIT
trap 'cleanup; exit 130' INT TERM

lock_holder_alive() {
  local pid="$1"
  [ -n "$pid" ] || return 1
  kill -0 "$pid" 2>/dev/null
}

acquire_lock() {
  local waited=0 holder
  while ! mkdir "$LOCKDIR" 2>/dev/null; do
    holder="$(cat "$LOCKDIR/pid" 2>/dev/null || echo '')"
    if ! lock_holder_alive "$holder"; then
      # 残留锁：pid 不在了，且锁目录已存在 ≥60s 才接管
      # （pid 文件写之前有极短窗口，此时 holder 为空；`-mmin +0` 就是"满一分钟以上"）
      if [ -n "$(find "$LOCKDIR" -maxdepth 0 -mmin +0 2>/dev/null)" ]; then
        echo "[lock] 接管残留锁（pid=${holder:-未知} 已不存在）"
        rm -rf "$LOCKDIR"
        continue
      fi
    fi
    if [ "$waited" -ge "$LOCK_WAIT" ]; then
      echo "[lock] ❌ 等待构建锁超时（${LOCK_WAIT}s，持有者 pid=${holder:-未知}）；未删除他人锁，请稍后重试" >&2
      # 已超时：放弃本次运行（不要在这里 rm -rf 任何共享目录）
      trap - EXIT INT TERM
      rm -rf "$RUN_TMP"
      exit 5
    fi
    if [ $((waited % 10)) -eq 0 ]; then
      echo "[lock] 构建进行中（pid=${holder:-未知}），已等待 ${waited}s …"
    fi
    sleep 2
    waited=$((waited + 2))
  done
  echo "$$" > "$LOCKDIR/pid"
  echo "[lock] 取得构建锁（pid=$$，run-tmp=$RUN_TMP）"
}

acquire_lock

# 1) 首次运行时备份原始产物（只备份一次，避免把我们的产物当原始件）
if [ ! -f "$BACKUP/UWPro.dll.orig" ] && [ -f "$BINDIR/UWPro.dll" ]; then
  cp "$BINDIR/UWPro.dll" "$BACKUP/UWPro.dll.orig"
  [ -f "$BINDIR/UWPro.pdb" ] && cp "$BINDIR/UWPro.pdb" "$BACKUP/UWPro.pdb.orig"
  echo "[build] 已备份原始 UWPro.dll → $BACKUP/UWPro.dll.orig"
fi

# 1.5) 【H02】运行清单：编译**前**拍输入快照。跑完再拍一次并写 logs/<名>.run.json。
# 为什么在编译前：证据要能回答"这份报告是这份代码跑出来的吗"。旧做法由登记时的工作区现拍，
# 于是「旧代码跑绿 → 改代码 → 不跑测试 → 用旧报告登记」也能生成"当前代码通过"。
# 拍不了快照不算致命（编译照常），但本次运行就**不能**登记为证据——这一点由 record-evidence 把住。
SNAP="$RUN_TMP/inputs-before.json"
SNAP_OK=0
if command -v python >/dev/null 2>&1 && \
   python "$(cygpath -w "$ROOT/工具/规则契约.py")" snapshot --out "$(cygpath -w "$SNAP")" >/dev/null 2>&1; then
  SNAP_OK=1
  echo "[evidence] 已拍运行前输入快照（$(python -c "import json,sys;print(json.load(open(sys.argv[1],encoding='utf-8'))['count'])" "$SNAP") 个文件）"
else
  echo "[evidence] ⚠ 输入快照失败：本次运行不会写运行清单，因此**不能**被登记为证据"
fi

finish_manifest() {
  local rc="$1" rep="logs/$NAME.json" a
  [ "$SNAP_OK" = "1" ] || return 0
  # 显式 --report= 时以它为准；否则就是默认的 logs/<名>.json
  for a in "${EXTRA[@]+"${EXTRA[@]}"}"; do
    case "$a" in --report=*) rep="$(cygpath -u "${a#--report=}")" ;; esac
  done
  case "$rep" in
    "$ROOT"/*) rep="${rep#$ROOT/}" ;;
  esac
  if python "$(cygpath -w "$ROOT/工具/规则契约.py")" finish-run \
      --name "$NAME" --report "$rep" \
      --inputs-before "$(cygpath -w "$SNAP")" --exit "$rc" \
      --command "$ORIG_ARGS" --binary "$(cygpath -w "$BINDIR/UWPro.dll")"; then
    echo "[evidence] 运行清单: $ROOT/logs/$NAME.run.json"
  else
    echo "[evidence] ⚠ 运行清单写入失败（本次运行不能登记为证据）"
  fi
}

# 2) 编译：走官方 `dotnet build`（2026-11-16 改）
# 旧做法是用 SDK 自带的 csc.dll 手拼响应文件，理由写的是"本机 dotnet/NuGet 组件在 agent 环境不可用"。
# 该前提**已不成立**（实测 `dotnet build UWPro.csproj` 26~32s 通过、0 错误），而手拼路径挂在一个
# **没入库**的文件上：`-analyzerconfig: .workbuddy/tmp/godot.analyzerconfig`。
# 该文件被 .gitignore 整个忽略、且本机全盘都不存在 ⇒ 本脚本自 2026-11-10 迁入 工具/ 起其实一直死在这：
#     error CS2001: 未能找到源文件 "…\.workbuddy\tmp\godot.analyzerconfig"
# 换设备更是必死（.workbuddy 整个不入库）。故改回官方构建：
#   产物同样落在 $BINDIR/UWPro.dll（Godot.NET.Sdk 的默认输出路径），
#   Godot.SourceGenerators 由 SDK 自带，不再手列引用/定义。
DOTNET="$(command -v dotnet || true)"
if [ -z "$DOTNET" ]; then
  # 【公开仓库脱敏】SDK 目录属于本机配置，不写死：先读未入库的 DotNetPath.txt
  # （与 GodotPath.txt 同款：一行有效值，'#' 开头为注释），再退回系统常见位置。
  SDK_ROOT="$(grep -v '^#' "$ROOT/DotNetPath.txt" 2>/dev/null | head -1 | tr -d '\r')"
  for c in "${SDK_ROOT:+$(cygpath -u "$SDK_ROOT")/dotnet.exe}" "/c/Program Files/dotnet/dotnet.exe"; do
    [ -n "$c" ] && [ -x "$c" ] && DOTNET="$c" && break
  done
fi
if [ -z "$DOTNET" ]; then
  echo "[build] ❌ 找不到 dotnet（.NET SDK 9/10）。装好后重试" >&2
  exit 1
fi
BUILD_LOG="$RUN_TMP/build.log"
if ! "$DOTNET" build "$(cygpath -w "$ROOT/UWPro.csproj")" -v q --nologo > "$BUILD_LOG" 2>&1; then
  echo "[build] ❌ 编译失败，终止（未替换产物）；错误摘录："
  grep -a -E ": error [A-Z]+[0-9]+" "$BUILD_LOG" | head -20
  exit 1
fi
echo "[build] ✅ 编译通过 → $BINDIR/UWPro.dll"

# 只要编译不要测试： SKIP_TESTS=1 bash .workbuddy/tools/build-and-test.sh
if [ "${SKIP_TESTS:-0}" = "1" ]; then echo "[build] SKIP_TESTS=1 → 不运行测试"; exit 0; fi

# 3) 头less 运行测试场景
# GodotPath.txt 不入库（每台机器路径不同），缺失时直接报错，别让脚本跑到一半才空转。
GODOT="$(grep -v '^#' "$ROOT/GodotPath.txt" 2>/dev/null | head -1 | tr -d '\r')"
if [ -z "$GODOT" ] || [ ! -f "$GODOT" ]; then
  echo "[test] ❌ GodotPath.txt 缺失或指向的 exe 不存在：${GODOT:-<空>}" >&2
  echo "       换设备第一件事：把 Godot 4.7.2-stable mono 的 *_console.exe 绝对路径写进 $ROOT/GodotPath.txt" >&2
  exit 1
fi
# Windows 上必须用 *_console.exe：非 console 的 exe 在 --headless 下**不写 stdout**，
# 日志会是空文件 ⇒ 下面的引擎错误兜底与汇总全部静默跳过（"白跑一轮"，判据只剩退出码）。
CONSOLE_EXE="${GODOT%.exe}_console.exe"
[ -f "$CONSOLE_EXE" ] && GODOT="$CONSOLE_EXE"
USERDIR="$ROOT/.workbuddy/tmp/godotuser"
mkdir -p "$USERDIR"

# 2.5) 资源导入缓存自愈（2026-11-20 迁移图加载失败的根因修复）
# `.godot/imported/*.ctex` 在 .gitignore 里（可 100% 重建、不入库）。远程提交若动了
# 资源路径/文件名（如 Loyalty→Color 改名、界面贴图剥离到 Assets/），拉取方的 ctex 缓存
# 还是旧的 ⇒ ResourceLoader.Load 读 .import 找到新 hash 的 ctex，文件却不存在 ⇒
# 每张图报 "Unable to open file: res://.godot/imported/xxx.ctex" 且静默退化（背景变纯色）。
# 实测：2026-11-20 shard14 一轮就刷了 1934 条该错误；--import 后立即降到 0。
# --import 幂等（数秒、不写源码、git status 保持干净），每次跑测试前重建一次即可。
# 魔改引擎退出阶段偶发崩溃，故退出码仅作参考，以日志是否含加载错误为准。
if [ "${SKIP_IMPORT:-0}" = "1" ]; then
  echo "[import] SKIP_IMPORT=1 → 跳过资源重导入（反向验证/诊断用）"
else
  IMPORT_LOG="$RUN_TMP/import.log"
  APPDATA="$(cygpath -w "$USERDIR")" timeout 180 \
    "$GODOT" --headless --path "$(cygpath -w "$ROOT")" --import > "$IMPORT_LOG" 2>&1 || true
  IMPORT_ERR=$(grep -a -c "Unable to open file: res://.godot/imported" "$IMPORT_LOG" 2>/dev/null || true)
  if [ "${IMPORT_ERR:-0}" != "0" ]; then
    echo "[import] ❌ --import 后仍有 $IMPORT_ERR 条 ctex 打不开，摘录："
    grep -a "Unable to open file: res://.godot/imported" "$IMPORT_LOG" | head -5
    exit 1
  fi
  echo "[import] ✅ 资源导入缓存已重建（.godot/imported/*.ctex，ctex 打不开 0 条）"
fi

# 第一个位置参数是日志名（见上方 NAME），其余全部作为测试宿主参数透传到 Godot 的 `--` 之后
if [ "$#" -gt 0 ]; then shift; fi
EXTRA=("$@")

# 未显式指定 --report 时，默认落到 logs/<名>.json（路径可预测，便于 AI/CI 直接读取）
HAS_REPORT=0
if [ "${#EXTRA[@]}" -gt 0 ]; then
  for a in "${EXTRA[@]}"; do
    case "$a" in --report=*) HAS_REPORT=1 ;; esac
  done
fi
if [ "$HAS_REPORT" = "0" ]; then
  EXTRA+=("--report=$(cygpath -w "$ROOT/logs/$NAME.json")")
fi

echo "[test] 运行 $GODOT --headless res://Scenes/TestsRunner.tscn -- ${EXTRA[*]}"
# APPDATA 重定向：Godot 在 Windows 用 %APPDATA% 作为 user:// 根；指向工作区内可避免沙箱拦截。
# 退出码由测试宿主自己给出（0 全绿）；timeout 只作安全网。
# 【2026-12-08 更新】默认 3600s 也已不够：本次全量实测 4712s（502 套件/5015 用例），
#   跑 full 请显式 TEST_TIMEOUT=7200（≥2h），否则 3600s 默认门禁会杀掉（exit 124）。
#   历史：2026-11-16 实测 1861s（392 套件/3544 用例）⇒ 当时 900s 默认已被杀；
#   旧口径"全量约 12 分钟"是 242 套件时代的数，早已失效。
# 超时被杀时，报告里的 currentSuite 字段会指出卡在哪个套件。
set +e
run_headless_tests() {
  APPDATA="$(cygpath -w "$USERDIR")" timeout "${TEST_TIMEOUT:-3600}" \
    "$GODOT" --headless --path "$(cygpath -w "$ROOT")" res://Scenes/TestsRunner.tscn -- "${EXTRA[@]}"
}
# Windows 大套件可开启 TEST_BUFFER_LOG=1，避免 Godot 逐行同步写盘。
# 不过滤任何输出。管道任一侧失败都必须保留失败状态，超时仍返回 124。
if [ "${TEST_BUFFER_LOG:-0}" = 1 ]; then
  run_headless_tests 2>&1 | python -c 'import shutil, sys; shutil.copyfileobj(sys.stdin.buffer, sys.stdout.buffer, 65536)' > "$LOG"
  TEST_STATUS=("${PIPESTATUS[@]}")
  RC=${TEST_STATUS[0]}
  if [ "$RC" = 0 ] && [ "${TEST_STATUS[1]}" != 0 ]; then RC=3; fi
else
  run_headless_tests > "$LOG" 2>&1
  RC=$?
fi
set -e

echo "[test] 日志: $LOG"
echo "[test] 报告: $ROOT/logs/$NAME.json"

# 空日志＝这一轮什么都没跑出来（非 console exe / 启动即崩 / 路径错）。
# 此时下面的引擎错误兜底会"零命中"而假通过，故在这里直接判失败。
if [ ! -s "$LOG" ]; then
  echo "[test] ❌ 日志为空：Godot 没往 stdout 写任何东西（检查 GodotPath.txt 是否指向 *_console.exe）"
  finish_manifest 1
  exit 1
fi

# ---- 引擎错误兜底层（Layer B）----
# 测试宿主里的 EngineErrorGate 只能看到"测试运行期间"的引擎错误：它是在 TestsRunner._Ready 里注册、
# 在 Quit 之前注销的。因此**引擎启动前**（资源/场景加载）与**退出时**（ObjectDB 泄漏报告）
# 的错误它看不到。这一层直接扫整份日志，两层合起来才是闭环。
#
# 分工：宿主用 `>>> ENGINE-GATE-BEGIN` / `>>> ENGINE-GATE-END` 标出它自己的覆盖窗口，
# **窗口内的错误只由宿主判定**（宿主有白名单、且能归因到用例）；窗口外的才归这里。
# 这样白名单只有一份，不会两边漂移。
#
# 注意 Godot 4 的实际前缀是 `ERROR:`（不是 Godot 3 的 `USER ERROR:`），脚本错误是 `SCRIPT ERROR:`。
ENGINE_ERR="$(awk '
  /^>>> ENGINE-GATE-BEGIN/ { inwin = 1; next }
  /^>>> ENGINE-GATE-END/   { inwin = 0; next }
  inwin { next }
  /^(ERROR|SCRIPT ERROR|SHADER ERROR):/ { print }
' "$LOG")"
if [ -n "$ENGINE_ERR" ]; then
  echo "---- 引擎错误（日志层兜底·宿主窗口之外）----"
  printf '%s\n' "$ENGINE_ERR" | head -20
  N_ENGINE=$(printf '%s\n' "$ENGINE_ERR" | grep -c '')
  echo "[test] ❌ 引擎报错 ${N_ENGINE} 条发生在宿主覆盖窗口之外（启动/关闭阶段）"
  if [ "$RC" = "0" ]; then RC=1; fi
else
  echo "[test] ✅ 宿主窗口之外无引擎错误（日志层兜底通过）"
fi

echo "---- 失败明细 ----"
grep -a -E "\[FAIL\]|\[ERR \]|\[CRASH\]|\[失败\]|Unhandled|Fatal error" "$LOG" | head -40
echo "---- 结果（摘自日志）----"
# --list 模式：清单每行是「套件名<TAB>用例数」，会被下面的汇总截断（tail -8）⇒ 单独全量打出
IS_LIST=0
for a in "${EXTRA[@]}"; do case "$a" in --list) IS_LIST=1 ;; esac; done
if [ "$IS_LIST" = "1" ]; then
  echo "---- 套件清单（名称<TAB>用例数）----"
  grep -aP "^\w+\t\d+$" "$LOG"
fi
grep -a -E -e "---- 汇总 ----|^套件 |^用例 |^引擎错误 |>>> " "$LOG" | tail -10

if [ "$RC" = "124" ]; then
  finish_manifest 124
  echo "[test] ❌ 超时（${TEST_TIMEOUT:-3600}s）被强制结束；卡住的套件见报告 currentSuite 字段"
  exit 124
fi
if [ "$RC" = "0" ]; then
  echo "[test] ✅ 测试通过（exit 0）"
else
  echo "[test] ❌ 测试未通过（exit $RC）"
fi
finish_manifest "$RC"
exit "$RC"
