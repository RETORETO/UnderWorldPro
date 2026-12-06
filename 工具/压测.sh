#!/usr/bin/env bash
# =============================================================================
# UWPro 服务端容量压测（Linux 侧）
#
# 逐级拉起 N 对 BOT（每对 = 1 房主 + 1 加入者，共 2N 个连接），造出 N 间并发房，
# 同时每 5 秒采样**服务端进程**的 RSS / CPU / 线程数，输出 CSV 与控制台汇总表。
#
# 判定"这一级可承载"：CPU（单核归一）< 70% 且 RSS < 物理内存 75% 且 零放弃重试。
#
# 重要前提：
#   · BOT 与服务端同机运行会互相抢 CPU。本脚本只统计服务端进程自身的 CPU（/proc/<pid>），
#     但调度争抢仍会抬高延迟；要严谨就把 BOT 放另一台机器。
#   · 服务端必须带 --max-fps（本脚本默认 30）。工程没有限帧配置，
#     Godot 默认 max_fps=0 即不限帧，headless 下空载就会吃满一个核。
#
# 用法：
#   ./工具/压测.sh                          # 默认 2,4,8 局，每级 90 秒
#   ./工具/压测.sh --pairs 2 --hold 40 --skip-build    # 快速冒烟
#   ./工具/压测.sh --godot /srv/uwpro/godot/Godot_v4.7.2-stable_mono_linux_x86_64
# =============================================================================

set -uo pipefail

# ---------- 默认参数 ----------
PAIRS="2,4,8"
HOLD=90
WARMUP=25
SAMPLE_MS=5000
INTERVAL_MS=500
SERVER_IP="127.0.0.1"
PORT=18950
MAX_ROOMS=16
MAX_CONNS=48
MAX_FPS=30
GODOT=""
OUT=""
SKIP_BUILD=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --pairs)       PAIRS="$2"; shift 2 ;;
    --hold)        HOLD="$2"; shift 2 ;;
    --warmup)      WARMUP="$2"; shift 2 ;;
    --sample-ms)   SAMPLE_MS="$2"; shift 2 ;;
    --interval)    INTERVAL_MS="$2"; shift 2 ;;
    --server)      SERVER_IP="$2"; shift 2 ;;
    --port)        PORT="$2"; shift 2 ;;
    --max-rooms)   MAX_ROOMS="$2"; shift 2 ;;
    --max-conns)   MAX_CONNS="$2"; shift 2 ;;
    --max-fps)     MAX_FPS="$2"; shift 2 ;;
    --godot)       GODOT="$2"; shift 2 ;;
    --out)         OUT="$2"; shift 2 ;;
    --skip-build)  SKIP_BUILD=1; shift ;;
    -h|--help)     sed -n '2,25p' "$0"; exit 0 ;;
    *) echo "未知参数：$1（用 --help 看用法）" >&2; exit 2 ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJ="$(dirname "$SCRIPT_DIR")"
cd "$PROJ" || { echo "无法进入工程目录 $PROJ" >&2; exit 1; }

if [[ ! -f "$PROJ/UWPro.csproj" ]]; then
  echo "找不到 UWPro.csproj。本脚本必须放在 <工程根>/工具/ 下。当前工程根：$PROJ" >&2
  exit 1
fi

# ---------- 解析 Godot ----------
if [[ -z "$GODOT" ]]; then
  if [[ -n "${GODOT_BIN:-}" && -x "${GODOT_BIN}" ]]; then
    GODOT="$GODOT_BIN"
  elif [[ -f "$PROJ/GodotPath.txt" ]]; then
    GODOT="$(grep -v '^\s*#' "$PROJ/GodotPath.txt" | grep -v '^\s*$' | head -1 | tr -d '"' | tr -d "'")"
  elif command -v godot >/dev/null 2>&1; then
    GODOT="$(command -v godot)"
  else
    GODOT="$(find "$PROJ/.." -maxdepth 4 -type f -name '*mono*' -perm -u+x 2>/dev/null | head -1)"
  fi
fi
if [[ -z "$GODOT" || ! -x "$GODOT" ]]; then
  echo "未找到可执行的 mono 版 Godot。请设置 GODOT_BIN，或写工程根 GodotPath.txt，或用 --godot 指定。" >&2
  exit 1
fi

# ---------- 输出目录 ----------
STAMP="$(date +%Y%m%d-%H%M%S)"
[[ -z "$OUT" ]] && OUT="$PROJ/logs/压测_$STAMP"
mkdir -p "$OUT"
SERVER_LOG="$OUT/server.log"
SERVER_ERR="$OUT/server.err.log"

echo "== 环境"
echo "   Godot    : $GODOT"
echo "   工程     : $PROJ"
echo "   服务端   : $SERVER_IP:$PORT  (max-rooms=$MAX_ROOMS max-conns=$MAX_CONNS max-fps=$MAX_FPS)"
echo "   加压级别 : $PAIRS 局（每级 ${HOLD}s，前 ${WARMUP}s 丢弃）"
echo "   输出     : $OUT"

# ---------- 构建 ----------
if [[ "$SKIP_BUILD" -eq 0 ]]; then
  echo "== 构建"
  if ! dotnet build "$PROJ/UWPro.csproj" -c Debug; then
    echo "dotnet build 失败（可加 --skip-build 跳过，但必须确保 .godot/mono/temp/bin/Debug 里是最新的 DLL）" >&2
    exit 1
  fi
else
  echo "== 构建（已跳过）"
fi

# ---------- 端口预检 ----------
if command -v ss >/dev/null 2>&1; then
  if ss -ltn "sport = :$PORT" 2>/dev/null | grep -q LISTEN; then
    echo "端口 $PORT 已被占用（可能是上次残留的服务端），请先结束该进程或换 --port。" >&2
    exit 1
  fi
fi

# ---------- 起服务端 ----------
echo "== 启动服务端"
"$GODOT" --headless --path "$PROJ" --max-fps "$MAX_FPS" \
  res://Scenes/Net/NetServer.tscn -- \
  --port "$PORT" --max-rooms "$MAX_ROOMS" --max-conns "$MAX_CONNS" \
  >"$SERVER_LOG" 2>"$SERVER_ERR" &
SERVER_PID=$!

cleanup() {
  if [[ -n "${LOAD_PID:-}" ]] && kill -0 "$LOAD_PID" 2>/dev/null; then
    kill -9 "$LOAD_PID" 2>/dev/null || true
  fi
  if [[ -n "${SERVER_PID:-}" ]] && kill -0 "$SERVER_PID" 2>/dev/null; then
    kill -9 "$SERVER_PID" 2>/dev/null || true
  fi
}
trap cleanup EXIT

# 等就绪（最多 90 秒）
ready=0
for _ in $(seq 1 180); do
  if grep -qa '大厅服务端就绪' "$SERVER_LOG" 2>/dev/null; then ready=1; break; fi
  if ! kill -0 "$SERVER_PID" 2>/dev/null; then break; fi
  sleep 0.5
done
if [[ "$ready" -ne 1 ]]; then
  echo "服务端未在 90 秒内就绪，见日志：$SERVER_LOG" >&2
  tail -20 "$SERVER_LOG" >&2 || true
  exit 1
fi
echo "   服务端已就绪（PID $SERVER_PID）"

# ---------- 采样工具 ----------
HZ="$(getconf CLK_TCK 2>/dev/null || echo 100)"
[[ -z "$HZ" || "$HZ" -le 0 ]] && HZ=100

rss_kb()      { awk '/^VmRSS:/{print $2}' "/proc/$1/status" 2>/dev/null; }
threads_cnt() { awk '/^Threads:/{print $2}' "/proc/$1/status" 2>/dev/null; }
cpu_ticks()   { awk '{print $14+$15}' "/proc/$1/stat" 2>/dev/null; }
now_sec()     { date +%s.%N; }

PHYS_MB=0
if [[ -r /proc/meminfo ]]; then
  PHYS_MB="$(awk '/^MemTotal:/{printf "%d", $2/1024}' /proc/meminfo)"
fi

SAMPLES_CSV="$OUT/samples.csv"
SUMMARY_CSV="$OUT/summary.csv"
echo "level,t_sec,rss_mb,cpu_pct,threads" > "$SAMPLES_CSV"
printf 'pairs,people,rooms_in_match,bots_in_match,connected,built_rooms,avg_rss_mb,max_rss_mb,avg_cpu_pct,max_cpu_pct,passes,snapshots,gaveup,verdict\n' > "$SUMMARY_CSV"

TMP_SAMPLES="$(mktemp)"
trap 'cleanup; rm -f "$TMP_SAMPLES"' EXIT

# ---------- 逐级加压 ----------
IFS=',' read -r -a LEVELS <<< "$PAIRS"

for N in "${LEVELS[@]}"; do
  [[ -z "$N" ]] && continue
  if ! [[ "$N" =~ ^[0-9]+$ ]] || [[ "$N" -le 0 ]]; then continue; fi

  echo ""
  echo "== 加压：$N 局 / $((N * 2)) 人"

  LOAD_LOG="$OUT/load_$N.log"
  LOAD_ERR="$OUT/load_$N.err.log"
  "$GODOT" --headless --path "$PROJ" res://Scenes/Net/NetEntry.tscn -- \
    --load "$N" "$SERVER_IP" "$PORT" \
    --load-interval "$INTERVAL_MS" --load-duration "$HOLD" \
    >"$LOAD_LOG" 2>"$LOAD_ERR" &
  LOAD_PID=$!
  echo "   BOT 进程 PID $LOAD_PID 已启动，采样中…"

  T0="$(now_sec)"
  PREV_T=""; PREV_C=""

  while kill -0 "$LOAD_PID" 2>/dev/null; do
    sleep "$(awk -v ms="$SAMPLE_MS" 'BEGIN{printf "%.3f", ms/1000}')"
    kill -0 "$LOAD_PID" 2>/dev/null || break
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
      echo "服务端在压测中退出了，见日志：$SERVER_LOG" >&2
      exit 1
    fi

    NOW="$(now_sec)"
    RSS_KB="$(rss_kb "$SERVER_PID")"; [[ -z "$RSS_KB" ]] && RSS_KB=0
    THR="$(threads_cnt "$SERVER_PID")"; [[ -z "$THR" ]] && THR=0
    C="$(cpu_ticks "$SERVER_PID")";    [[ -z "$C" ]] && C=0

    CPU_PCT="0.00"
    if [[ -n "$PREV_T" ]]; then
      CPU_PCT="$(awk -v c1="$PREV_C" -v c2="$C" -v t1="$PREV_T" -v t2="$NOW" -v hz="$HZ" \
        'BEGIN{d=t2-t1; if(d>0) printf "%.2f", (c2-c1)/hz/d*100; else printf "0.00"}')"
    fi
    PREV_T="$NOW"; PREV_C="$C"

    T_SEC="$(awk -v a="$T0" -v b="$NOW" 'BEGIN{printf "%.1f", b-a}')"
    RSS_MB="$(awk -v kb="$RSS_KB" 'BEGIN{printf "%.1f", kb/1024}')"

    printf '   t=%6ss  RSS=%8s MB  CPU=%7s%%  线程=%s\n' "$T_SEC" "$RSS_MB" "$CPU_PCT" "$THR"
    printf '%s,%s,%s,%s,%s\n' "$N" "$T_SEC" "$RSS_MB" "$CPU_PCT" "$THR" >> "$SAMPLES_CSV"
  done

  wait "$LOAD_PID" 2>/dev/null
  LOAD_PID=""

  # 稳态窗口统计（丢弃开头预热段）
  STATS="$(awk -F, -v lvl="$N" -v warm="$WARMUP" '
    { if ($1==lvl && $2+0>=warm+0) { n++; r+=$3; if($3+0>mr) mr=$3+0; c+=$4; if($4+0>mc) mc=$4+0 }
      else if ($1==lvl) { any++ } }
    END {
      if (n>0) printf "%.1f %.1f %.2f %.2f", r/n, mr, c/n, mc;
      else     printf "0.0 0.0 0.00 0.00";
    }' "$SAMPLES_CSV" 2>/dev/null)"
  [[ -z "$STATS" ]] && STATS="0.0 0.0 0.00 0.00"
  read -r AVG_RSS MAX_RSS AVG_CPU MAX_CPU <<< "$STATS"

  # 解析 BOT 终态摘要
  SUM_LINE="$(grep -a '\[LOAD-SUMMARY\]' "$LOAD_LOG" 2>/dev/null | tail -1)"
  getkv() { echo "$SUM_LINE" | sed -n "s/.*[[:space:]]$1=\([0-9]*\).*/\1/p"; }
  ROOMS="$(getkv rooms)";        [[ -z "$ROOMS" ]] && ROOMS=0
  BIM="$(getkv bots_in_match)";  [[ -z "$BIM" ]] && BIM=0
  CONN="$(getkv connected)";     [[ -z "$CONN" ]] && CONN=0
  GAVE="$(getkv gaveup)";        [[ -z "$GAVE" ]] && GAVE=0
  PASSES="$(getkv passes)";      [[ -z "$PASSES" ]] && PASSES=0
  SNAPS="$(getkv snapshots)";    [[ -z "$SNAPS" ]] && SNAPS=0

  BUILT="$(grep -ac '建局完成' "$SERVER_LOG" 2>/dev/null || true)"
  [[ -z "$BUILT" ]] && BUILT=0

  VERDICT="OK"
  if [[ "$ROOMS" -lt "$N" ]]; then VERDICT="未凑满房"
  elif [[ "$GAVE" -gt 0 ]]; then VERDICT="有BOT放弃"
  elif awk -v v="$AVG_CPU" 'BEGIN{exit !(v>=70)}'; then VERDICT="CPU偏高"
  elif [[ "$PHYS_MB" -gt 0 ]] && awk -v v="$MAX_RSS" -v p="$PHYS_MB" 'BEGIN{exit !(v>=p*0.75)}'; then VERDICT="内存偏高"
  fi

  echo "   → 并行房 $ROOMS/$N  平均 RSS ${AVG_RSS} MB（峰值 ${MAX_RSS}）  平均 CPU ${AVG_CPU}%（峰值 ${MAX_CPU}%）  判定：$VERDICT"
  printf '%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s\n' \
    "$N" "$((N * 2))" "$ROOMS" "$BIM" "$CONN" "$BUILT" \
    "$AVG_RSS" "$MAX_RSS" "$AVG_CPU" "$MAX_CPU" "$PASSES" "$SNAPS" "$GAVE" "$VERDICT" >> "$SUMMARY_CSV"
done

# ---------- 汇总 ----------
echo ""
echo "== 汇总"
column -s, -t "$SUMMARY_CSV" 2>/dev/null || cat "$SUMMARY_CSV"
echo ""
echo "物理内存：${PHYS_MB} MB"
echo "采样明细：$SAMPLES_CSV"
echo "分级汇总：$SUMMARY_CSV"
echo "服务端日志：$SERVER_LOG"
echo ""
echo "读法提醒：BOT 只会「让过」，不出牌、不触发复杂效果链 → 测出的是乐观上界。"
echo "          对外承诺的容量应按实测拐点打 5~6 折。"
