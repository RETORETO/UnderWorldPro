#!/usr/bin/env bash
# 运行证据跨机交换：全量报告 + 运行清单
#
# 为什么需要这个脚本
# ---------------------------------------------------------------------------
# 验收链（`export` → `verify-evidence` → `accept-work --phase evidence`）要求
# `logs/<run-id>.json`（套件/用例报告）与 `logs/<run-id>.run.json`（运行清单：输入快照、
# commit、complete 标记）**同时在盘**，`check` 还会比对报告内容的 sha256。
# 但 `/logs/` 被 `.gitignore` 整目录忽略（每次运行都重新生成，且 .txt 有 60MB 级），
# 两台机器之间没法直接通过 git 交换 ⇒ 跑全量的那台把这两份文件收进
# `文档/进度与核查/运行证据/<run-id>/`，另一台 restore 回 `logs/` 后继续验收。
#
# 用法
# ---------------------------------------------------------------------------
#   bash 工具/运行证据.sh collect <run-id> [--with-text]  # 跑完全量后：logs/ → 本目录
#   bash 工具/运行证据.sh restore <run-id>                # 拉下来后：本目录 → logs/
#   bash 工具/运行证据.sh list                            # 已收集的运行
#
# 只收 `.json`（套件报告典型 1–2MB）与 `.run.json`；`.txt`（54–61MB 控制台日志）默认不收，
# 需要时加 `--with-text`（`.gitignore` 里 `*_log.txt` 之类仍会挡一部分，注意体积）。
#
# 【重要】入库的文件在 `.gitattributes` 里被标成 `-text`：`check` 会比对报告 sha256，
# 行尾一旦被 Git 归一化就会判「报告内容不一致（被替换或重写）」。别再给这个目录加 text 规则。
set -u

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
EVDIR="$ROOT/文档/进度与核查/运行证据"
CMD="${1:-list}"
RUN="${2:-}"
WITH_TEXT=0
for a in "$@"; do [ "$a" = "--with-text" ] && WITH_TEXT=1; done

sha() {
    if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1
    else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

size_of() { wc -c < "$1" | tr -d ' '; }

need_run() {
    if [ -z "$RUN" ]; then
        echo "缺少 run-id。用法：bash 工具/运行证据.sh $CMD <run-id>" >&2
        exit 2
    fi
}

case "$CMD" in
  collect)
    need_run
    DST="$EVDIR/$RUN"
    mkdir -p "$DST"
    REPORT="$ROOT/logs/$RUN.json"
    MANIFEST_RUN="$ROOT/logs/$RUN.run.json"
    for f in "$REPORT" "$MANIFEST_RUN"; do
        if [ ! -f "$f" ]; then
            echo "❌ 缺文件：$f" >&2
            echo "   collect 必须在**跑完这轮测试的那台机器**上执行（logs/ 不进版本库）。" >&2
            exit 1
        fi
    done
    cp -f "$REPORT" "$DST/$RUN.json"
    cp -f "$MANIFEST_RUN" "$DST/$RUN.run.json"
    if [ "$WITH_TEXT" = "1" ] && [ -f "$ROOT/logs/$RUN.txt" ]; then
        cp -f "$ROOT/logs/$RUN.txt" "$DST/$RUN.txt"
    fi

    # 证据目录（该机若已跑过 export/verify 就有）：带上可省掉另一台重跑 export
    if [ -d "$ROOT/logs/rule-contracts/$RUN" ]; then
        mkdir -p "$DST/rule-contracts"
        cp -rf "$ROOT/logs/rule-contracts/$RUN/." "$DST/rule-contracts/"
    fi

    {
        echo "# 运行证据清单：$RUN"
        echo
        echo "- 收集时间：$(date '+%Y-%m-%d %H:%M:%S %z')"
        echo "- 收集主机：$(hostname 2>/dev/null || echo unknown)"
        echo "- 仓库提交：$(git -C "$ROOT" rev-parse HEAD 2>/dev/null || echo unknown)"
        echo "- 工作区：$(git -C "$ROOT" status --porcelain 2>/dev/null | wc -l | tr -d ' ') 处未提交改动"
        echo
        echo "| 文件 | 字节 | sha256 |"
        echo "| --- | --- | --- |"
        for f in "$DST"/*.json "$DST"/*.txt; do
            [ -f "$f" ] || continue
            echo "| $(basename "$f") | $(size_of "$f") | $(sha "$f") |"
        done
    } > "$DST/MANIFEST.md"

    echo "✅ 已收集到 $DST"
    grep -E '^\|' "$DST/MANIFEST.md" | tail -n +3
    echo
    echo "下一步（在跑全量的那台机器上）："
    echo "  git add \"文档/进度与核查/运行证据/$RUN\" && git commit -m \"evidence: 运行证据 $RUN\" && git push"
    ;;

  restore)
    need_run
    SRC="$EVDIR/$RUN"
    if [ ! -d "$SRC" ]; then
        echo "❌ 没有这份证据：$SRC" >&2
        echo "   先 git pull，确认那台机器已经 collect 并推送。" >&2
        exit 1
    fi
    mkdir -p "$ROOT/logs"
    for f in "$RUN.json" "$RUN.run.json" "$RUN.txt"; do
        if [ -f "$SRC/$f" ]; then cp -f "$SRC/$f" "$ROOT/logs/$f"; fi
    done
    if [ -d "$SRC/rule-contracts" ]; then
        mkdir -p "$ROOT/logs/rule-contracts/$RUN"
        cp -rf "$SRC/rule-contracts/." "$ROOT/logs/rule-contracts/$RUN/"
    fi

    # 字节校验：sha256 与清单不一致 ⇒ 中途被行尾转换／截断，先别急着 verify
    BAD=0
    if [ -f "$SRC/MANIFEST.md" ]; then
        while read -r line; do
            name="$(echo "$line" | awk -F'|' '{gsub(/^ +| +$/,"",$2); print $2}')"
            want="$(echo "$line" | awk -F'|' '{gsub(/^ +| +$/,"",$4); print $4}')"
            # 表头与分隔行跳过（数据行必然是「名字.扩展名」）
            case "$name" in
                "" | "文件" | ---*) continue ;;
                *.*) ;;
                *) continue ;;
            esac
            got="$(sha "$ROOT/logs/$name" 2>/dev/null || echo missing)"
            if [ "$got" != "$want" ]; then
                echo "❌ $name 字节不一致（清单 $want / 现盘 $got）" >&2
                BAD=1
            fi
        done < <(grep -E '^\|' "$SRC/MANIFEST.md")
    fi
    if [ "$BAD" != "0" ]; then
        echo "   多半是文件被当文本做了行尾转换；检查 .gitattributes 里该目录是否 -text。" >&2
        exit 1
    fi
    echo "✅ 已还原到 $ROOT/logs（sha256 与清单一致）"
    echo "下一步："
    echo "  python 工具/规则契约.py export --run-id $RUN"
    echo "  python 工具/规则契约.py verify-evidence --run $RUN"
    echo "  python 工具/规则契约.py check"
    ;;

  list)
    if [ ! -d "$EVDIR" ]; then echo "（还没有收集过运行证据）"; exit 0; fi
    echo "已收集的运行证据："
    for d in "$EVDIR"/*/; do
        [ -d "$d" ] || continue
        name="$(basename "$d")"
        commit="$(grep -m1 '仓库提交' "$d/MANIFEST.md" 2>/dev/null | sed 's/.*：//' || true)"
        printf '  %-32s %s\n' "$name" "${commit:-<无清单>}"
    done
    ;;

  *)
    echo "未知子命令：$CMD（可用：collect / restore / list）" >&2
    exit 2
    ;;
esac
