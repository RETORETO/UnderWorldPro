#!/usr/bin/env bash
# 用法：
#   bash .workbuddy/tools/affected-suites.sh JC082               # 找出引用了某张卡的套件
#   bash .workbuddy/tools/affected-suites.sh JC082 声望          # 多个关键字（任一命中即算）
#   bash .workbuddy/tools/affected-suites.sh --pack XQ           # 整个卡包（自动取包内全部卡号）
#   bash .workbuddy/tools/affected-suites.sh --diff              # 从工作区未提交改动自动提取
#   bash .workbuddy/tools/affected-suites.sh --diff origin/main  # 从与某分支的差异提取
#   bash .workbuddy/tools/affected-suites.sh --files Script/UI/CardHover.cs   # 【表现层】按改动文件反查
#   bash .workbuddy/tools/affected-suites.sh --layer ui          # 【表现层兜底】所有依赖 Script.UI 的套件
#   bash .workbuddy/tools/affected-suites.sh --fixbug RemoveTrauma   # 【修BUG】按引用数分档（叶子/中量/核心，§10.7.3）
#   bash .workbuddy/tools/affected-suites.sh --print-only ...    # 只输出 --only=...（给脚本拼接）
#
# 作用：回答"改了这张卡/这个包/这批改动，最少该跑哪些套件"。
#   - 关键词可以是卡号（JC082）、包内卡号集合（--pack）、原语名、用例名片段；
#   - 结果 = fast 层全库门禁（每次都跑，见 Script/Tests/TestTiers.cs） + 命中套件；
#   - --diff 会**同时**报告"改了引擎层但没有对应测试引用"的文件，这类改动 grep 找不全。
#   - **它不是"全量的替代"**：grep 只能找到"文字上提到了这张卡"的用例，
#     找不到"没提卡号但共享原语"的用例。跨原语改动（动 EffectEngine / 目标筛选 / 快照结构）
#     必须跑分片或全量，见 制作指南/测试规范.md §十。
set -euo pipefail
# 项目根自适应：真源在 工具/（上一级就是根），兼容 shim 在 .workbuddy/tools/（上两级）。
# 写死一个相对层级的话，复制到另一处就会"什么都找不到"——而且报的是"包里没卡"，很容易误判成包名错。
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
[ -f "$ROOT/project.godot" ] || ROOT="$(cd "$ROOT/.." && pwd)"
if [ ! -f "$ROOT/project.godot" ]; then
  echo "[affected] ❌ 找不到项目根（从 $(dirname "$0") 向上没找到 project.godot）" >&2
  exit 3
fi
cd "$ROOT"

PRINT_ONLY=0
MODE="keywords"          # keywords | pack | diff | files | layer | fixbug
PACK=""
DIFF_REF="HEAD"
LAYER=""
ARGS=()
while [ $# -gt 0 ]; do
  case "$1" in
    --print-only) PRINT_ONLY=1 ;;
    --pack=*)   MODE="pack"; PACK="${1#--pack=}" ;;
    --pack)     MODE="pack"; shift; PACK="${1:-}" ;;
    --diff=*)   MODE="diff"; DIFF_REF="${1#--diff=}" ;;
    --diff)     MODE="diff"
                # 可选：紧跟一个 ref（不是 -- 开头的参数）
                if [ $# -ge 2 ] && [ "${2#-}" = "$2" ]; then DIFF_REF="$2"; shift; fi ;;
    --files)    MODE="files" ;;
    --layer=*)  MODE="layer"; LAYER="${1#--layer=}" ;;
    --layer)    MODE="layer"; shift; LAYER="${1:-}" ;;
    --fixbug)   MODE="fixbug" ;;
    --fixbug=*) MODE="fixbug"; ARGS+=("${1#--fixbug=}") ;;
    -h|--help)  sed -n '2,21p' "$0"; exit 0 ;;
    *) ARGS+=("$1") ;;
  esac
  shift
done

# ---------------------------------------------------------------- 关键词收集
KEYWORDS=()
DIFF_TOUCHED_SUITES=()      # --diff 里直接改到的测试文件（自己必须跑）
DIFF_ENGINE_FILES=()        # --diff 里改到的引擎/管理/UI 文件（grep 找不全，要提示）
EXTRA_SUITES=()             # --files / --layer 按"层"直接指定的套件（不经关键词 grep）

add_kw() {
  local k="$1"
  [ -z "$k" ] && return 0
  for e in "${KEYWORDS[@]:-}"; do [ "$e" = "$k" ] && return 0; done
  KEYWORDS+=("$k")
}

if [ "$MODE" = "pack" ]; then
  if [ -z "$PACK" ]; then
    echo "用法：bash .workbuddy/tools/affected-suites.sh --pack <包名，如 XQ>" >&2
    exit 2
  fi
  # 卡号真相在两处数据目录（数据可能已有、效果代码可能还没写），取并集。
  # 末尾 `|| true` 必须加：`set -o pipefail` 下 grep 无匹配会返回 1，
  # 整个赋值就失败，set -e 直接退出 1 —— 用户看到的是"什么都没输出、退出 1"，
  # 而真正原因（包名写错）被吞掉了。
  PACK_UIDS="$(
    { ls "Cards/Data/PlayerCards/$PACK"/*.tres 2>/dev/null || true
      ls "Cards/Data/CouncilCards/$PACK"/*.tres 2>/dev/null || true
      ls "Cards/Effects/PlayerCards/$PACK"/*.cs 2>/dev/null || true
      ls "Cards/Effects/CouncilCards/$PACK"/*.cs 2>/dev/null || true
    } | sed 's/.*\///' | grep -oE '^[A-Z]{2}[0-9]{3}' | sort -u || true
  )"
  if [ -z "$PACK_UIDS" ]; then
    echo "[affected] ❌ 包「$PACK」下一张卡都没找到（查过 Cards/Data 与 Cards/Effects 的 PlayerCards/$PACK、CouncilCards/$PACK）" >&2
    exit 3
  fi
  while IFS= read -r uid; do add_kw "$uid"; done <<< "$PACK_UIDS"
  echo "[affected] 包 $PACK：$(printf '%s\n' "$PACK_UIDS" | grep -c .) 张卡" >&2
fi

if [ "$MODE" = "diff" ]; then
  # 末尾 `|| true` 同理：无改动时 grep -v 无输出返回 1，pipefail 会让整个赋值失败
  CHANGED="$( { git diff --name-only "$DIFF_REF" 2>/dev/null || true
                git ls-files --others --exclude-standard 2>/dev/null || true
                git diff --cached --name-only 2>/dev/null || true
              } | grep -v '^$' | sort -u || true )"
  if [ -z "$CHANGED" ]; then
    echo "[affected] 工作区相对 $DIFF_REF 没有改动。" >&2
    exit 0
  fi
  while IFS= read -r p; do
    case "$p" in
      # 卡牌/秘社卡的数据与效果代码 ⇒ 提取卡号
      Cards/Data/PlayerCards/*/*.tres|Cards/Data/CouncilCards/*/*.tres|\
      Cards/Effects/PlayerCards/*/*.cs|Cards/Effects/CouncilCards/*/*.cs)
        uid="$(basename "$p" | grep -oE '^[A-Z]{2}[0-9]{3}' || true)"
        [ -n "$uid" ] && add_kw "$uid"
        ;;
      # 卡包级的 RegisterAll / 目录级文件 ⇒ 整个包的卡号都算相关
      Cards/Effects/PlayerCards/*/*.cs|Cards/Effects/CouncilCards/*/*.cs)
        : ;;
      Script/Tests/*Tests.cs)
        DIFF_TOUCHED_SUITES+=("$(basename "$p" .cs)")
        ;;
      Script/Tests/*|Cards/Data/*|*.md|*.json|*.tres|*.tscn|*.uid)
        : ;;                       # 测试辅助/文档/资源：不产生关键词
      # 【表现层·2026-11-11】UI 文件按"基名 → 引用它的测试"反查，不再一律当"找不全"。
      # 判据与兜底见 制作指南/测试规范.md §十一：命中少＝叶子（跑命中共），命中多＝枢纽（跑 --layer=ui）。
      Script/UI/*)
        base="$(basename "$p")"; base="${base%.cs}"
        case "$base" in
          *Tests) DIFF_TOUCHED_SUITES+=("$base") ;;
          *) add_kw "$base"; LAYER_HINT_UI=1 ;;
        esac
        ;;
      Script/*|Manager/*)
        DIFF_ENGINE_FILES+=("$p")
        ;;
      *) : ;;
    esac
  done <<< "$CHANGED"
  echo "[affected] 相对 $DIFF_REF 改动：$(printf '%s\n' "$CHANGED" | grep -c .) 个文件 → $(printf '%s\n' "${KEYWORDS[@]:-}" | grep -c '[A-Z]' || true) 个卡号" >&2
fi

# ---------------------------------------------------------------- 按"层"取清单
# 【2026-11-11·表现层档位】`--files`：把改动文件的**基名**当关键词（CardHover.cs → CardHover）。
# 复用下面的 grep 反查：测试里出现这个类名 ⇒ 这个套件受它影响。
# ⚠ 本机 Git Bash 的 `grep "\bFoo\b"` / `grep -E "\<Foo\>"` **词边界不生效**（返回 0 条、且不报错），
#   所以全网一律用无边界子串，宁可比实际宽一点，也不要静默漏掉。
if [ "$MODE" = "files" ]; then
  if [ ${#ARGS[@]} -eq 0 ]; then
    echo "[affected] 用法：bash 工具/affected-suites.sh --files <改动文件> [更多文件…]" >&2
    exit 2
  fi
  for p in "${ARGS[@]}"; do
    [ -n "$p" ] || continue
    if [ ! -f "$p" ]; then
      echo "[affected] ❌ 文件不存在：$p（--files 要的是路径，不是卡号）" >&2
      exit 3
    fi
    base="${p##*/}"; base="${base%.cs}"; base="${base%.tscn}"
    case "$base" in
      *Tests) EXTRA_SUITES+=("$base") ;;     # 直接改的就是测试本身
      *) add_kw "$base" ;;
    esac
  done
  ARGS=()   # 路径已经转成基名，别让后面的通用循环再把整条路径当关键词收进去
fi

# `--layer ui|net`：不提具体文件，直接跑"整个层"的依赖集。
# 这是**枢纽改动的兜底**：ArenaOl 这种被 62 个测试引用的类，逐个命中跑没有意义，不如整层跑。
if [ "$MODE" = "layer" ]; then
  case "$LAYER" in
    ui)  NS="Script.UI" ;;
    net) NS="Script.Net" ;;
    *) echo "[affected] ❌ --layer 只支持 ui / net（收到「$LAYER」）" >&2; exit 2 ;;
  esac
  while IFS= read -r f; do
    [ -n "$f" ] || continue
    s="${f##*/}"; s="${s%.cs}"
    case "$s" in *Tests) EXTRA_SUITES+=("$s") ;; esac
  done < <(grep -rl "using $NS\|$NS\." Script/Tests --include=*.cs 2>/dev/null | grep -v 'TestsRunner\.cs' || true)
  if [ ${#EXTRA_SUITES[@]} -eq 0 ]; then
    echo "[affected] ❌ --layer=$LAYER 一个依赖套件都没找到（命名空间改了？）" >&2
    exit 3
  fi
  echo "[affected] 层 $NS：${#EXTRA_SUITES[@]} 个依赖套件" >&2
fi

# 位置参数当关键词：必须在 --files 之后（那是文件路径，已经转成基名并清掉 ARGS）
for a in "${ARGS[@]:-}"; do [ -n "$a" ] && add_kw "$a"; done

if [ ${#KEYWORDS[@]} -eq 0 ] && [ ${#DIFF_TOUCHED_SUITES[@]} -eq 0 ] && [ ${#EXTRA_SUITES[@]} -eq 0 ]; then
  echo "用法：bash .workbuddy/tools/affected-suites.sh <卡号|原语|关键字> [更多…]" >&2
  echo "      bash .workbuddy/tools/affected-suites.sh --pack XQ | --diff [ref]" >&2
  echo "      bash .workbuddy/tools/affected-suites.sh --files <改动文件…> | --layer ui" >&2
  echo "      bash .workbuddy/tools/affected-suites.sh --fixbug <原语名>   # 修 BUG 档按引用数分档" >&2
  exit 2
fi

# fast 层（全库静态门禁）从 TestTiers.cs 里读，避免这份清单两头维护
FAST_BLOCK="$(awk '/public static readonly string\[\] Fast =/{f=1} f{print} f&&/};/{exit}' Script/Tests/TestTiers.cs)"
FAST="$(printf '%s\n' "$FAST_BLOCK" | grep -o '"[A-Za-z0-9_]*"' | tr -d '"')"
if [ -z "$FAST" ]; then
  echo "[affected] ❌ 没能从 Script/Tests/TestTiers.cs 解析出 fast 层清单（格式变了？）" >&2
  exit 3
fi

# ---------------------------------------------------------------- 批量反查
# 关键词多时（做卡包一次上百个卡号）逐个 grep 会退化成 O(N×全目录)，
# 这里改成一次 `grep -rlF -f 关键词文件`，再对命中文件统计命中了哪些关键词。
HITS=""          # 一套件一行
DETAIL=""
# 临时文件放项目内：/tmp 在某些沙箱/Windows 组合下会被 safe-delete 钩子拦（盘符前缀报错），
# 用相对路径最稳，且 logs/ 本来就是产物目录。
mkdir -p logs
TMPKW="logs/.affected-kw.$$"; : > "$TMPKW"; trap 'rm -f "$TMPKW"' EXIT

# 【性能】关键词多时（做卡包一次上百个卡号）**只用一次 grep**：
#   `grep -rcF -f 关键词文件` 一次就能拿到「命中文件 + 每个文件命中行数」。
# 早先版本对每个命中文件再跑 2 次 grep（取明细、取计数），在 Windows 上 178 个文件
# ≈ 500 个子进程 ⇒ 实测 65 秒；改成一次调用后 <1 秒。整包尺度上"哪几个卡号"本也没用
# （每个文件都命中几十个），所以明细只在关键词 ≤12 时才算。
SHOW_KW=0
[ ${#KEYWORDS[@]} -le 12 ] && SHOW_KW=1
declare -A SEEN=()

if [ ${#KEYWORDS[@]} -gt 0 ]; then
  printf '%s\n' "${KEYWORDS[@]}" > "$TMPKW"
  # -r 递归、-c 每文件计数；`:0$` 过滤掉了未命中的文件（否则 200+ 行噪音）
  mapfile -t HITLINES < <(grep -rcF -f "$TMPKW" --include='*.cs' Script/Tests/ 2>/dev/null | grep -v ':0$' || true)
else
  HITLINES=()
fi

for line in "${HITLINES[@]:-}"; do
  [ -z "$line" ] && continue
  f="${line%:*}"; total="${line##*:}"
  # 【性能】用 bash 内建拆路径，别调 basename —— 它是外部进程，
  # 178 个文件 × 1 次 ≈ 14 秒（实测 `--pack JC` 慢在这里，不是 grep）。
  suite="${f##*/}"; suite="${suite%.cs}"
  # 套件文件名 == 类名是该目录的约定；文件名不是 *Tests 的（如 GuiInputDriver）跳过
  case "$suite" in *Tests) ;; *) continue ;; esac
  [ -n "${SEEN[$suite]:-}" ] && continue
  SEEN[$suite]=1
  HITS="${HITS}${suite}"$'\n'
  if [ "$SHOW_KW" = "1" ]; then
    matched="$(grep -oF -f "$TMPKW" "$f" 2>/dev/null | awk '!s[$0]++' | head -8 | paste -sd' ' - || true)"
    # 【性能】`printf -v` 是内建；写成 `DETAIL="${DETAIL}$(printf …)"` 每行都会 fork
    # 一个子 shell（178 行 ≈ 5 秒，`--pack JC` 的第二大开销，就在 basename 之后）。
    printf -v _row '  %-38s %s 处：%s\n' "$suite" "$total" "$matched"
  else
    printf -v _row '  %-38s %s 处\n' "$suite" "$total"
  fi
  DETAIL+="$_row"
done

for s in "${DIFF_TOUCHED_SUITES[@]:-}"; do
  [ -z "$s" ] && continue
  [ -n "${SEEN[$s]:-}" ] && continue
  SEEN[$s]=1
  HITS="${HITS}${s}"$'\n'
  printf -v _row '  %-38s %s\n' "$s" "本次直接改动"
  DETAIL+="$_row"
done

for s in "${EXTRA_SUITES[@]:-}"; do
  [ -z "$s" ] && continue
  [ -n "${SEEN[$s]:-}" ] && continue
  SEEN[$s]=1
  HITS="${HITS}${s}"$'\n'
  printf -v _row '  %-38s %s\n' "$s" "按层取（--layer）"
  DETAIL+="$_row"
done

# ---------------------------------------------------------------- 档位建议
# 命中数是"影响面"的自证：小的跑命中集就够（叶子），大的说明是枢纽。
# 阈值 12 的依据见 制作指南/测试规范.md §11.4：UI 层依赖集实测 55 个套件，
# 命中一旦接近这个量级，"逐个命中跑"和"整层跑"没区别，但整层跑更不容易漏。
HIT_COUNT="$(printf '%s' "$HITS" | grep -c . || true)"
[ -z "$HIT_COUNT" ] && HIT_COUNT=0
if [ "$MODE" = "fixbug" ]; then
  # 修 BUG 档（§10.7.3）：改的是错误行为，按引用数三档，别按"表现层"那套两档。
  if [ "$HIT_COUNT" -le 11 ]; then
    echo "[fixbug] 命中 $HIT_COUNT 个套件（叶子原语）⇒ 负例 + fast + 命中面，分钟级" >&2
  elif [ "$HIT_COUNT" -le 26 ]; then
    echo "[fixbug] 命中 $HIT_COUNT 个套件（中量原语）⇒ 分片轮转 --shard=i/4" >&2
  else
    echo "[fixbug] 命中 $HIT_COUNT 个套件（≥27，接近半量）⇒ 全量" >&2
  fi
elif [ "$MODE" = "layer" ]; then
  :   # 已经是"整层兜底"，再建议"改跑整层"就是自言自语
elif [ "$HIT_COUNT" -eq 0 ]; then
  echo "[affected] ⚠ 关键词没有命中任何套件 —— 本次只会跑 fast 层。" >&2
  echo "[affected]   若改的是纯样式/纯文案/新增文件，这通常够；否则用 --layer=ui 兜底或者跑分片。" >&2
elif [ "$HIT_COUNT" -ge 12 ]; then
  echo "[affected] ⚠ 命中 $HIT_COUNT 个套件（≥12）：这已经是枢纽级影响面。" >&2
  echo "[affected]   建议改跑 --layer=ui（UI 层依赖集）或 --shard=i/4，别把命中集当「精确集合」。" >&2
else
  echo "[affected] 命中 $HIT_COUNT 个套件（叶子级，跑命中共即可）" >&2
fi

ALL="$(printf '%s\n%s\n' "$FAST" "$HITS" | grep -v '^$' | sort -u)"
LIST="$(printf '%s' "$ALL" | paste -sd, -)"

if [ "$PRINT_ONLY" = "1" ]; then
  if [ "$MODE" = "fixbug" ] && [ "$HIT_COUNT" -gt 11 ]; then
    # 中量/核心档不拼 --only（要分片/全量），输出 fast 层防"空 --only= 误启动全量"
    printf '%s\n' "$(printf '%s' "$FAST" | paste -sd, -)"
  else
    printf '%s\n' "$LIST"
  fi
  exit 0
fi

echo "[affected] 关键字（${#KEYWORDS[@]} 个）：$(printf '%s\n' "${KEYWORDS[@]:-}" | grep -v '^$' | head -12 | paste -sd' ' -)$([ ${#KEYWORDS[@]} -gt 12 ] && echo ' …')"
echo "[affected] fast 层（每次必跑）：$(printf '%s\n' "$FAST" | grep -c . ) 个套件"
NHIT="$(printf '%s' "$HITS" | grep -c . || true)"
if [ "$NHIT" = "0" ]; then
  echo "[affected] ⚠ 没有任何套件提到这些关键字 —— 说明它们没有被测试引用，"
  echo "           此时「只跑相关套件」等于什么都没跑。纯样式/纯文案跑 fast 即可；"
  echo "           逻辑代码请改用 --layer=ui 或 --shard=i/4，别把这当绿。"
else
  echo "[affected] 命中的套件：$NHIT 个"
  printf '%s' "$DETAIL"
  # 命中太多就不叫"只跑相关"了：阈值不是审美，是防止把"跑了 40 个套件"
  # 当成"我已经做完影响面分析"。真到这个量级，分片/全量更省心也更可靠。
  if [ "$NHIT" -ge 25 ]; then
    echo
    echo "[affected] ⚠ 命中 $NHIT 个套件 —— 这个量级已经接近半量，说明改动横跨多处；"
    echo "           直接 --shard=i/4 轮转覆盖四片更省心，别把这张清单当成'影响面分析'。"
  fi
fi

# --diff 专有：改了引擎层却没人提到 ⇒ grep 方法失效，必须升级档位
if [ ${#DIFF_ENGINE_FILES[@]} -gt 0 ]; then
  echo
  echo "[affected] ⚠ 本次改到引擎/管理/UI 层（grep 找不全受影响面）："
  printf '  %s\n' "${DIFF_ENGINE_FILES[@]}" | head -12
  echo "           ⇒ 先按《测试规范》§10.7.1 把改动分类，两类跑法不同："
  echo "             · 增量类（加枚举值/字段/Args 位，缺省＝旧行为）⇒ fast + 本命中面 + 负例，"
  echo "               然后进攒批池，攒 4~6 条再跑全量"
  echo "             · 行为类（改默认值/判定条件/落点/共享读取点/引擎口径）⇒ 立即 --shard=i/4 + 负例"
  echo "             不确定就归行为类（判错的代价不对称）。"
  echo "             攒批池：文档/进度与核查/原语待复验.md（卡包收口全量前必须清空）"
fi

if [ "$MODE" = "fixbug" ]; then
  echo
  echo "[fixbug] 负例先行（修 BUG 的验收核心）："
  echo "  先写/找一条复现 bug 的测试（修复前红），修复后变绿——这才证「修对了」。"
  echo "  一片/命中面只证「没弄坏别的」，不证「修好了」；台账里的【B-…】锚点就是现成负例。"
  if [ "$HIT_COUNT" -le 11 ]; then
    echo
    echo "[fixbug] 建议命令（fast + 命中面，一次跑完）："
    echo "  bash .workbuddy/tools/build-and-test.sh rel --only=$LIST"
  elif [ "$HIT_COUNT" -le 26 ]; then
    echo
    echo "[fixbug] 建议命令（分片轮转，四片都要跑）："
    echo "  bash .workbuddy/tools/build-and-test.sh rel --shard=i/4   # i=1..4 各跑一次"
  else
    echo
    echo "[fixbug] 建议命令（全量）："
    echo "  bash .workbuddy/tools/build-and-test.sh rel"
  fi
  echo
  echo "[fixbug] ⚠ 共享读取点例外：若修复点在 EffectEngine 核心 / CardManager / RebuildAttributeFields，"
  echo "         即便引用数不高也要全量——全量在这里是「一次暴露所有被 bug 影响的卡」，不是保护旧行为。"
else
  echo
  echo "[affected] 建议命令（fast + 相关，一次跑完）："
  echo "  bash .workbuddy/tools/build-and-test.sh rel --only=$LIST"
  echo
  echo "[affected] 提醒：命中面只是下限。落在 Script/ 共享路径的改动按 §10.7.1 分类，别只看这张清单。"
fi
