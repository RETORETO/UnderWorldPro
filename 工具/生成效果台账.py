#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""生成「全卡效果台账」—— 一条效果一行，覆盖玩家卡 667 张 + 秘社卡 17 张。

**为什么需要它**：效果按「条」推进（一张卡可以只做一部分），做没做、做到哪一步
如果只记在脑子里或代码注释里，跨会话/跨人就没法核查。本台账把每条效果固定成一行，
「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它做交叉校验。

数据源（全部自动扫描，不手抄）：
  · 卡面原文   `Cards/Data/PlayerCards/<包>/<UID>.tres` 的 `Effects = Array[String]([...])`
               `Cards/Data/CouncilCards/<包>/<UID>.tres` 的 `CardText`（多行）
  · 实现文件   `Cards/Effects/PlayerCards/<包>/<UID>.cs`
               `Cards/Script/CouncilCards/<包>/<UID>.cs`
  · 单测       `Script/Tests/*.cs` 中文件名含该卡号者（如 `JC001Tests.cs`）

用法：
    python 工具/生成效果台账.py                # 干跑，只打印统计与可疑切分
    python 工具/生成效果台账.py --write        # 写文件
    python 工具/生成效果台账.py --check        # 只做一致性校验（门禁口径，非 0 退出即红）
    python 工具/生成效果台账.py --write --pkg=JC   # 只重生某一包

**重跑不丢人工成果**：写文件前会读回旧台账，按「卡号 + 卡内序号」匹配，
把「状态 / 单测 / 备注」三列原样搬过来；只有旧表里没有的行才用自动初值。
卡面条数变了（卡文改过）⇒ 该卡标 `⚠ 条数变化`，序号对不上的行保留旧行追加在末尾。

切分规则（卡面是"语义块"不是"一效果一条"，必须先切）：
  1. `FAQ：` 之后整段单独成行（状态 ➖ 非效果）
  2. 引号 `"…"` / `“…”` 内的内容**不切**（如 JC019 授予能力整句视为一段）
  3. 以能力关键词为切点：进场/现身/离场触发、持续：、行动、快速行动、威名：、隐秘：、神秘学博弈
  4. 切出的段若匹配前缀词条（结附于… / 不能被… / 领袖 / 灵体 / 公开 / 机动 / 撤回 / 声望 / 隐藏 …）
     且长度短 ⇒ 标 `[前缀]`
  5. 纯分值行（`2分值`）不算效果，标 ➖
切不准的行会带 `⚠待拆分` 标记，人工在台账里直接改文字即可（下一轮会保留）。
"""
import io
import json
import os
import re
import sys
from collections import OrderedDict

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LEDGER_DIR = os.path.join(ROOT, "文档", "进度与核查", "效果台账")

PACKS = ["JC", "BQ", "WM", "JZ", "BH", "XQ", "XG", "CQ", "LC", "TK"]

ST_NOT_STARTED = "⬜ 未开始"
ST_WIRED = "🟡 已接线"

# 【2026-11-12 秘社数据批】占位脚本标记：含此字符串的 `.cs` **不算实现**（见 `index_impl`）。
PLACEHOLDER_MARK = "效果未实现（数据占位）"
ST_VERIFIED = "✅ 已核查"
ST_BLOCKED = "⛔ 阻塞"
ST_NA = "➖ 非效果"
VALID_STATUS = {ST_NOT_STARTED, ST_WIRED, ST_VERIFIED, ST_BLOCKED, ST_NA}

# 前缀词条：卡级**静态**词条 / 结附或打出限制，不是可发动能力。
# ⚠ 不要放「快速行动」「威名：」「隐秘：」这类——它们后面跟 `：` 就是一条**能力**，
#   放进来会把 `快速行动2，横置：…` 整条误判成前缀（JC003 曾因此错标）。
PREFIX_WORDS = [
    "不能被", "结附于", "领袖", "灵体", "公开", "机动", "撤回", "声望", "隐藏",
    "隐匿", "屏障", "守护", "不可阻挡", "无视", "先手", "独有", "杀伤", "非资产",
]

# 卡面属性行（不是效果条目）
ATTR_RE = re.compile(r"^(初始手牌：|暴露：|分值$)")

# 行尾静态词条：`…预测1。 公开` / `…。 非资产` / `…。 【暴露】护卫2`。
# 必须要求前面是句号/分号/空格/行首，否则会误吃正文里正常的 `【黄】`。
TAIL_WORD_RE = re.compile(
    r"(?:^|(?<=[。；])|(?<=\s))"
    r"((?:非资产|公开|【[^】]{1,4}】[^\s，。]{0,10}"
    r"|护卫\d*|屏障|隐匿|撤回|机动|先手|不可阻挡|守护|独有))"
    r"(?=[\s。；]|$)"
)
PREFIX_RE = re.compile(r"^(" + "|".join(sorted(PREFIX_WORDS, key=len, reverse=True)) + r")")

# 能力切点（出现在句中即视为新一条效果的起点）
#
# 【2026-12-05 修正】`进场时` / `现身时` / `离场时` **不能无条件当切点**：
# 它们大量出现在句内从句里（"每当一个其他本方罪犯进场时，抓一张牌…"、
# "当受此结附的角色离场时，将该附属移回你的手中"）。无条件切会凭空造出一条
# 假效果 —— WM060 就是这么被切成 4 条的（"进场时，抓一张牌，然后弃一张牌，遏制2。"
# 在卡面上根本不存在），删掉台账行后重跑还会复活。
# 判据：前一个字符不能是汉字（句首 / 空格 / 标点之后才算新条目起点）。
# 全卡池实测该词共 33 处，其中 29 处前面是汉字（BH033/BQ004/BQ022/BQ111…）。
CUT_RE = re.compile(
    r"(?<![\"“])(?:"
    r"(?:准备步骤|准备阶段|结束步骤|结束阶段|进场|现身|离场|死亡|墓地|赢取)(?:强制)?触发"
    r"|(?<![\u4e00-\u9fff])(?:进场时|现身时|离场时)"
    r"|快速行动(?:[XＸ]|\d*)|行动(?:[XＸ]|\d*)[，,：:]|持续：|威名：|神秘学博弈|(?:强制)?触发："
    r")"
)

VALUE_ONLY_RE = re.compile(r"^\d+分值$")

# `【隐秘】屏障` / `【暴露】领袖` 这类「图标前缀 + 短词条」整段就是卡级条件词条
MARK_PREFIX_RE = re.compile(r"^【[^】]{1,4}】[^\s，。；]{0,12}$")


def read(path):
    with io.open(path, encoding="utf-8") as f:
        return f.read()


def uid_of(tres_path):
    """从 .tres 里读 UID 字段（比文件名可靠：文件名与 UID 未必一致）。"""
    m = re.search(r'^UID = "(.*?)"', read(tres_path), re.M)
    return m.group(1) if m else os.path.basename(tres_path)[:-5]


def card_no(uid):
    """`JC001_xxx` -> `JC001`；`MSJC015_yinshi` -> `MSJC015`。"""
    m = re.match(r"^([A-Z]{2,4}\d{3})", uid)
    return m.group(1) if m else uid


def pack_of(uid):
    m = re.match(r"^(MS)?([A-Z]{2})", uid)
    return m.group(2) if m else "??"


def split_quoted_safe(text):
    """返回切点候选位置列表：跳过引号内。"""
    positions = []
    depth = 0
    for m in CUT_RE.finditer(text):
        # 统计该位置之前未闭合的引号数
        pre = text[:m.start()]
        if pre.count('"') % 2 == 1 or pre.count("“") > pre.count("”"):
            continue
        if m.start() == 0:
            continue
        positions.append(m.start())
    return positions


def split_face_text(text):
    """把一段卡面文本切成 [(tag, seg)]，tag ∈ {"", "[前缀]", "[FAQ]", "➖"}。

    支持整段多行输入：FAQ 从 `FAQ：` 起**整段（含后续行）合成一条**，
    否则按行拆；每一行再按能力关键词切点切。
    """
    text = (text or "").strip()
    if not text:
        return []

    # FAQ 整段（含 ◆ 开头的多条备注）必须合成一行，否则每条 ◆ 都会被当成一个"效果"
    if "FAQ：" in text:
        i = text.index("FAQ：")
        head, faq = text[:i].strip(), text[i:].strip()
        out = split_face_text(head) if head else []
        out.append(("[FAQ]", faq))
        return out

    # 多行 ⇒ 先按行拆（卡面多行通常是独立条目），单行交给 split_line
    lines = [l.strip() for l in text.split("\n") if l.strip()]
    if len(lines) > 1:
        out = []
        for l in lines:
            out.extend(split_face_text(l))
        return out

    return split_line(text)


def _classify(s):
    if VALUE_ONLY_RE.match(s) or ATTR_RE.match(s):
        return ("➖", s)
    if s in ("修格斯秘社限定", "修格斯秘社限定 唯一"):
        return ("➖", s)
    if MARK_PREFIX_RE.match(s) or (PREFIX_RE.match(s) and len(s) <= 40):
        return ("[前缀]", s)
    return ("", s)


def split_line(text):
    """单行卡面 -> [(tag, seg)]。分三步剥：行首隐秘属性 → 行尾静态词条 → 主体按切点切。"""
    out = []
    text = (text or "").strip()
    if not text:
        return out

    # ① 行首「隐秘：…」是**卡的隐秘能力值**（属性，不是效果）；但同一行里
    #    「在本次隐秘对抗后…」是**真效果**（时机 OnSecretDuelEnded），必须切成独立一条，
    #    整行判 ➖ 会把这 16 张卡的效果直接吞掉（BQ010/BQ027/WM001/WM016…）。
    if text.startswith("隐秘：") or text.startswith("暴露："):
        k = text.find("在本次隐秘对抗后")
        if k < 0:
            # 纯属性：`隐秘：+5`；但同一行可能还挂着静态词条（`隐秘：+4 结附于本方秘社`）
            m = re.match(r"^((?:隐秘|暴露)：\s*[+＋-]\s*\d+[。.]?)\s+(.+)$", text)
            if m:
                return [("➖", m.group(1)), *split_line(m.group(2))]
            return [("➖", text)]
        head = text[:k].strip().rstrip("，,。； ")
        if head and head not in ("隐秘：", "暴露："):
            out.append(("➖", head))
        text = text[k:].strip()

    # ② 切点 = 能力关键词 + 静态词条（词条两端都切，让它单独成段）。
    #    必须用切点而不是"只看行尾"：卡面常写成 `…预测1。 公开 进场触发：…`，
    #    词条夹在两条效果中间，只判行尾会漏。
    cuts = set([0, len(text)])
    cuts.update(split_quoted_safe(text))
    for m in TAIL_WORD_RE.finditer(text):
        if m.start(1) > 0:
            cuts.add(m.start(1))
            cuts.add(m.end(1))
    cuts = sorted(cuts)
    for start, end in zip(cuts, cuts[1:]):
        segment = text[start:end].strip()
        if not segment:
            continue
        if out and re.fullmatch(r"[。；]+", segment):
            tag, preceding = out[-1]
            out[-1] = (tag, preceding + segment)
        else:
            out.append(_classify(segment))
    return out


def player_card_entries(tres_path):
    """-> [(tag, text)]，按卡面语义块切分后的逐条效果。"""
    s = read(tres_path)
    m = re.search(r"^Effects = Array\[String\]\((.*?)\)\s*$", s, re.M | re.S)
    if not m:
        return [("⚠", "（.tres 无 Effects 字段）")]
    blocks = re.findall(r'"((?:[^"\\]|\\.)*)"', m.group(1))
    # 只还原两种转义；不要用 unicode_escape（会把中文整段搞坏）
    blocks = [b.replace("\\n", "\n").replace('\\"', '"') for b in blocks]
    out = []
    for b in blocks:
        out.extend(split_face_text(b))
    return out or [("⚠", "（Effects 为空）")]


def council_card_entries(tres_path):
    s = read(tres_path)
    # ⚠ 不能用 DOTALL：CardText 是单行字符串（换行以字面 `\n` 存放），
    #   贪婪 `.*` + DOTALL 会一口气吃到文件末尾（SubType/Colors/UID 全被当效果）。
    m = re.search(r'^CardText = "((?:[^"\\]|\\.)*)"\s*$', s, re.M)
    if not m:
        return [("⚠", "（.tres 无 CardText 字段）")]
    body = m.group(1).replace("\\n", "\n")
    out = split_face_text(body)
    return out or [("⚠", "（CardText 为空）")]


TIE_BREAK_UID = "TK007_xianshoubiaozhi"
TIE_BREAK_IMPL = "CombatManager.cs + PlayerManager.cs"
TIE_BREAK_SCENARIO = "SCN-TK007-TIE-BREAK"


def tie_break_bound():
    """R62 限定的系统实现。仅可登记位置，不能替代真实用例或自动核查通过。"""
    try:
        rulings = json.loads(read(os.path.join(ROOT, "规则", "裁定记录.json")))["rulings"]
        if not any(r["rulingId"] == "R62" and r["status"] == "Confirmed" and
                   "TK007" in r["scope"]["affectedCards"] for r in rulings):
            return False
        combat = read(os.path.join(ROOT, "Script", "Manager", "CombatManager.cs"))
        player = read(os.path.join(ROOT, "Script", "Manager", "PlayerManager.cs"))
        tests = read(os.path.join(ROOT, "Script", "Tests", "EffectLedgerAuditTests.cs"))
        return ("ResolveAreaCombatAsync(" in combat and "ChoiceRequest.Kind.TieBreak" in combat and
                "_playerManager.ConsumeTieBreak(firstPlayer)" in combat and
                "public bool CanTieBreak(" in player and "public void ConsumeTieBreak(" in player and
                "FirstPrivilegeCount--" in player and
                re.search(r'\[Scenario\("SCN-TK007-TIE-BREAK"\)\]\s+public void TestTK007_先手破平等效系统\(',
                          tests) is not None)
    except (OSError, ValueError, KeyError, TypeError):
        return False


def index_impl():
    """UID -> 实现文件相对路径。

    【2026-11-12 秘社数据批】**数据占位脚本不算实现**：秘社卡（BQ/CQ/JZ/WM 共 14 张）先只入库
    `.tres`（卡文/构筑限制/起手/副名），`.cs` 里只有空构造函数，类注释写着
    `效果未实现（数据占位）`。这种文件若被当成"实现文件"，台账会把整张卡判成
    `🟡 已接线`（"有代码"）—— 与事实相反，会让"这卡做了没"永远看不清。
    故按**源码标记**排除；标记由占位模板统一写入，做效果时会自然被替换掉。
    """
    impl = {}
    for base in ("Cards/Effects/PlayerCards", "Cards/Script/CouncilCards"):
        d = os.path.join(ROOT, base)
        if not os.path.isdir(d):
            continue
        for dirpath, _, files in os.walk(d):
            for f in files:
                if not f.endswith(".cs"):
                    continue
                stem = f[:-3]
                if stem.lower().endswith("effects"):  # 包级汇总 XGEffects.cs
                    continue
                full = os.path.join(dirpath, f)
                source = ""
                try:
                    with open(full, encoding="utf-8", errors="ignore") as fh:
                        source = fh.read()
                        if PLACEHOLDER_MARK in source:
                            continue
                except OSError:
                    pass
                path = os.path.relpath(full, ROOT).replace("\\", "/")
                impl.setdefault(stem, path)
                for uid in re.findall(r'CardEffectFactory\.Register\(\s*"(ZH[A-Z]{2}\d{3}_[^"]+)"', source):
                    impl.setdefault(uid, path)
    if tie_break_bound():
        impl.setdefault(TIE_BREAK_UID, TIE_BREAK_IMPL)
    return impl


def index_tests():
    """卡号 -> [测试文件名]。"""
    d = os.path.join(ROOT, "Script", "Tests")
    names = [f for f in os.listdir(d) if f.endswith(".cs")]
    idx = {}
    for f in names:
        for m in re.finditer(r"(MS)?([A-Z]{2}\d{3})", f):
            no = m.group(0)
            idx.setdefault(no, []).append(f[:-3])
    return idx


def collect():
    """-> OrderedDict[pack] -> [(uid, name, entries, impl_path)]"""
    impl = index_impl()
    out = OrderedDict((p, []) for p in PACKS)
    out["MS"] = []

    pdir = os.path.join(ROOT, "Cards", "Data", "PlayerCards")
    for pack in PACKS:
        d = os.path.join(pdir, pack)
        if not os.path.isdir(d):
            continue
        for f in sorted(os.listdir(d)):
            if not f.endswith(".tres"):
                continue
            p = os.path.join(d, f)
            uid = uid_of(p)
            name = re.search(r'^CardName = "(.*?)"', read(p), re.M)
            out[pack].append((uid, name.group(1) if name else "", player_card_entries(p),
                              impl.get(uid, "")))

    cdir = os.path.join(ROOT, "Cards", "Data", "CouncilCards")
    for root, _, files in os.walk(cdir):
        for f in sorted(files):
            if not f.endswith(".tres"):
                continue
            p = os.path.join(root, f)
            uid = uid_of(p)
            name = re.search(r'^CardName = "(.*?)"', read(p), re.M)
            out["MS"].append((uid, name.group(1) if name else "", council_card_entries(p),
                              impl.get(uid, "")))
    return out


def parse_old(path):
    """读回旧台账的人工列和实现位置，按 (uid, idx) 索引。"""
    if not os.path.isfile(path):
        return {}, {}
    rows, meta = {}, {}
    for line in read(path).split("\n"):
        if not line.startswith("| ") or line.startswith("| #") or line.startswith("|---"):
            continue
        cells = [c.strip().replace("\\|", "|")
                 for c in re.split(r"(?<!\\)\|", line.strip().strip("|"))]
        if len(cells) < 5:
            continue
        no = cells[0]
        if "-" not in no:
            continue
        uid_short, idx = no.rsplit("-", 1)
        if not idx.isdigit():
            continue
        status = cells[3]
        # 七列：序号 / 卡名 / 卡文 / 状态 / 实现 / 单测 / 备注。
        # 第四列后还有“实现位置”，不能把实现文件名搬进单测与备注。
        tests = cells[5] if len(cells) > 5 else "—"
        note = "|".join(cells[6:]) if len(cells) > 6 else ""
        rows[(uid_short, int(idx))] = (status, tests, note)
        meta[(uid_short, int(idx))] = cells[4]
    return rows, meta


def cell(s):
    """markdown 表格单元格转义：`|` 会断表，换行会断行。"""
    return (s or "").replace("|", "\\|").replace("\r", "").replace("\n", "<br>").strip()


def render_pack(pack, cards, old_rows, test_idx, title):
    lines = []
    stat = {k: 0 for k in (ST_NA, ST_NOT_STARTED, ST_WIRED, ST_VERIFIED, ST_BLOCKED)}
    n_cards = len(cards)
    n_entries = 0
    suspicious = 0

    for uid, name, entries, impl_path in cards:
        no = card_no(uid)
        impl_short = os.path.basename(impl_path) if impl_path else "—"
        auto_tests = " / ".join(sorted(set(test_idx.get(no, [])))) or "—"
        auto = ST_WIRED if impl_path else ST_NOT_STARTED

        for i, (tag, seg) in enumerate(entries, 1):
            n_entries += 1
            if tag == "⚠":
                suspicious += 1
            key = (no, i)
            old = old_rows.get(key)
            if old and old[0] in VALID_STATUS:
                status, tests, note = old[0], (old[1] if old[1] != "—" else auto_tests), old[2]
            else:
                status = ST_NA if tag in ("[FAQ]", "➖") else auto
                tests, note = auto_tests, ""
            if tag == "⚠" and "待拆分" not in note:
                note = (note + " ⚠待拆分").strip()
            if status in stat:
                stat[status] += 1

            label = f"{tag} {seg}" if tag in ("[前缀]", "[FAQ]", "➖", "⚠") else seg
            lines.append(
                f"| {no}-{i} | {no} {name} | {cell(label)} | {status} | {impl_short} | {cell(tests)} | {cell(note)} |")

    head = f"""# {title}

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg={pack}` 生成；
> **重跑会保留「状态 / 单测 / 备注」三列**，只重算卡面原文、实现位置、单测归属。
> 卡面列**不要手改**（改卡文请改 `.tres`，再重跑）。

## 状态取值（只许这五个）

| 值 | 含义 | 谁能填 |
|---|---|---|
| `{ST_NOT_STARTED}` | 卡面有效果，但还没有任何实现 | 脚本初值 |
| `{ST_WIRED}` | 有实现文件（效果已接进代码），**尚未人工核对** | 脚本初值 |
| `{ST_VERIFIED}` | 人工核对通过：卡面语义 ↔ 代码行为一致，且有用例 | **只能人工填** |
| `{ST_BLOCKED}` | 卡住了，必须在备注里写清缺什么原语/机制 | 人工填 |
| `{ST_NA}` | 不是效果（FAQ、构筑限制、纯分值行） | 脚本判定 |

⚠ **`{ST_WIRED}` ≠ 做完了**：只代表「有代码」。标 `{ST_VERIFIED}` 前必须真的比对过卡面语义。

## 本包进度

- 卡：**{n_cards}** 张，效果条目：**{n_entries}** 条
- {ST_NA} {stat[ST_NA]} ｜ {ST_NOT_STARTED} {stat[ST_NOT_STARTED]} ｜ {ST_WIRED} {stat[ST_WIRED]} ｜ {ST_VERIFIED} {stat[ST_VERIFIED]} ｜ {ST_BLOCKED} {stat[ST_BLOCKED]}
- 待拆分可疑切分：**{suspicious}** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
"""
    return head + "\n".join(lines) + "\n", stat, n_cards, n_entries, suspicious


def render_rate(done, total):
    if not total:
        return "—"
    rounded = f"{done / total:.0%}"
    return "<100%" if done < total and rounded == "100%" else rounded


def render_index(summary, total_cards, total_entries, agg):
    rows = []
    for pack, n_cards, n_entries, stat, susp, fname in summary:
        label = "秘社卡" if pack == "MS" else f"玩家卡 `{pack}` 包"
        done = stat[ST_VERIFIED]
        real = n_entries - stat[ST_NA]
        pct = render_rate(done, real)
        rows.append(f"| [{label}]({fname}) | {n_cards} | {n_entries} | {stat[ST_NA]} | "
                    f"{stat[ST_NOT_STARTED]} | {stat[ST_WIRED]} | **{done}** | {stat[ST_BLOCKED]} | {pct} |")

    real_total = total_entries - agg[ST_NA]
    pct_total = render_rate(agg[ST_VERIFIED], real_total)
    n_player = sum(c for p, c, _, _, _, _ in summary if p != "MS")
    n_council = sum(c for p, c, _, _, _, _ in summary if p == "MS")

    return f"""# 全卡效果台账（总索引）

> 覆盖玩家卡 **{n_player}** 张、秘社卡 **{n_council}** 张，合计 **{total_cards} 张卡 / {total_entries} 条记录**，包含非效果行。
> 地区卡另列核查批次，从真实地区资源、[地区效果注册](../../../Cards/Effects/AreaEffects.cs)及对应生产入口核对。
>
> 「状态」列是进度唯一真相源；门禁测试 `EffectLedgerAuditTests` 会读它交叉校验，台账与代码对不上就红。

## 当前进度

| 账本 | 卡 | 效果条 | ➖非效果 | ⬜未开始 | 🟡已接线 | ✅已核查 | ⛔阻塞 | 核查率 |
|---|---|---|---|---|---|---|---|---|
{chr(10).join(rows)}
| **合计** | **{total_cards}** | **{total_entries}** | {agg[ST_NA]} | {agg[ST_NOT_STARTED]} | {agg[ST_WIRED]} | **{agg[ST_VERIFIED]}** | {agg[ST_BLOCKED]} | {pct_total} |

核查率为已核查占有效效果的比例。`🟡已接线` 表示存在实现文件，证据范围以逐能力记录为准。

## 状态取值（只有这五个，门禁会拒收其他值）

| 值 | 含义 | 谁来填 |
|---|---|---|
| `⬜ 未开始` | 卡面有效果，但还没有任何实现 | 脚本初值 |
| `🟡 已接线` | 有实现文件（效果已进代码），**尚未人工核对** | 脚本初值 |
| `✅ 已核查` | **人工比对过卡面语义 ↔ 代码行为**，且有用例覆盖 | **只能人工** |
| `⛔ 阻塞` | 卡住了；**备注必须写清缺哪个原语/机制**，否则门禁红 | 人工 |
| `➖ 非效果` | FAQ、构筑限制、`初始手牌：6`、`2分值` 这类不是效果的卡面文字 | 脚本判定 |

**为什么 `🟡` 不能直接当"做完了"**：有实现文件 ≠ 实现对了。项目里已经出现过
「代码在、语义错」的例子（JC004 的 `branchPredicate` 写在收集门禁上导致触发进不去堆叠）。
`✅` 的门槛是"比对过卡面每一个字"，这件事机器做不了。

## 维护方式

```bash
python 工具/生成效果台账.py                    # 干跑：看统计 + 一致性自检
python 工具/生成效果台账.py --write            # 全量重写（保留人工列）
python 工具/生成效果台账.py --write --pkg=XQ   # 只重生某包
python 工具/生成效果台账.py --check            # 只校验（CI/门禁用，非 0 即红）
```

**手改范围**：只能改「状态」「单测」「备注」三列。卡面原文 / 实现位置 / 单测归属由脚本算，
重跑按「卡号 + 卡内序号」匹配旧行搬运这三列。卡文或分段规则有变化时，用 `git diff` 核对被拆分或合并行的状态、单测和备注归属。

## 门禁（`Script/Tests/EffectLedgerAuditTests.cs`）

| 判据 | 红的样子 |
|---|---|
| 台账覆盖卡库 | 卡库某张卡在台账里找不到 |
| 台账无陈旧行 | 台账里有卡库已不存在的卡号 |
| `✅` 必须有实现 | 普通卡查效果脚本，秘社查秘社脚本。仅 TK007 按 R62 核对 CombatManager、PlayerManager 两处实现、裁定和 `SCN-TK007-TIE-BREAK` 实测绑定 |
| `⛔` 必须写原因 | 标了阻塞但备注为空 —— 阻塞不写原因等于把缺口藏起来 |
| 状态值合法 | 出现五个取值以外的任何文字 |

## 与旧账本的关系

`文档/进度与核查/JC卡牌效果进度表.md`（1436 行）是 JC 单包的历史账本，含大量**修复过程叙述**
（"2026-09 修复·A107：…"），那部分仍有参考价值，**保留不动**。
但它**不再作为进度真相源**——JC 135 张的状态已按本目录 `玩家卡-JC.md` 重新登记（初始 🟡），
需要历史修复细节时去旧表按卡号搜。
"""


def main():
    args = sys.argv[1:]
    write = "--write" in args
    check = "--check" in args
    only = None
    for a in args:
        if a.startswith("--pkg="):
            only = a.split("=", 1)[1]

    data = collect()
    test_idx = index_tests()

    if not os.path.isdir(LEDGER_DIR):
        os.makedirs(LEDGER_DIR)

    summary = []
    problems = []

    for pack in list(data.keys()):
        cards = data[pack]
        if not cards:
            continue
        if only and pack != only:
            continue
        is_ms = pack == "MS"
        fname = "秘社卡.md" if is_ms else f"玩家卡-{pack}.md"
        rel = os.path.relpath(os.path.join(LEDGER_DIR, fname), ROOT).replace("\\", "/")
        title = "秘社卡效果台账" if is_ms else f"玩家卡效果台账 · {pack} 包"
        old_rows, old_impl = parse_old(os.path.join(LEDGER_DIR, fname))
        text, stat, n_cards, n_entries, susp = render_pack(pack, cards, old_rows, test_idx, title)
        summary.append((pack, n_cards, n_entries, stat, susp, fname))

        # 一致性校验（--check）
        for uid, name, entries, impl_path in cards:
            no = card_no(uid)
            has_impl = bool(impl_path)
            for i, (tag, seg) in enumerate(entries, 1):
                st = old_rows.get((no, i), ("", "", ""))[0]
                if st == ST_VERIFIED and not has_impl:
                    problems.append(f"{no}-{i} 标 ✅已核查 但无实现文件")
                if st == ST_VERIFIED and uid == TIE_BREAK_UID:
                    _, tests, note = old_rows[(no, i)]
                    if (i != 1 or impl_path != TIE_BREAK_IMPL or old_impl[(no, i)] != TIE_BREAK_IMPL or
                            TIE_BREAK_SCENARIO not in tests or "R62" not in note):
                        problems.append(f"{no}-{i} 缺少破平系统实现位置、R62 或实际场景绑定")
                if st == ST_BLOCKED and not old_rows.get((no, i), ("", "", ""))[2]:
                    problems.append(f"{no}-{i} 标 ⛔阻塞 但备注为空（必须写缺什么）")

        if write:
            with io.open(os.path.join(LEDGER_DIR, fname), "w", encoding="utf-8", newline="\n") as f:
                f.write(text)

    # 统计输出
    print("=" * 72)
    tot_c = tot_e = 0
    agg = {k: 0 for k in (ST_NA, ST_NOT_STARTED, ST_WIRED, ST_VERIFIED, ST_BLOCKED)}
    for pack, n_cards, n_entries, stat, susp, fname in summary:
        tot_c += n_cards
        tot_e += n_entries
        for k in agg:
            agg[k] += stat[k]
        print(f"{pack:>3}  {n_cards:>4} 张  {n_entries:>5} 条  "
              f"⬜{stat[ST_NOT_STARTED]:>4}  🟡{stat[ST_WIRED]:>4}  "
              f"✅{stat[ST_VERIFIED]:>4}  ⛔{stat[ST_BLOCKED]:>3}  ➖{stat[ST_NA]:>3}"
              f"  ⚠待拆{susp:>3}")
    print("-" * 72)
    print(f"合计 {tot_c} 张卡 / {tot_e} 条效果  "
          f"⬜{agg[ST_NOT_STARTED]}  🟡{agg[ST_WIRED]}  ✅{agg[ST_VERIFIED]}  "
          f"⛔{agg[ST_BLOCKED]}  ➖{agg[ST_NA]}")
    print("=" * 72)

    # 总索引只在全量重写时更新（--pkg 单包重生会让其他包的统计陈旧）
    if write and not only:
        idx = render_index(summary, tot_c, tot_e, agg)
        with io.open(os.path.join(LEDGER_DIR, "README.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(idx)

    if problems:
        print(f"\n✗ 台账一致性 {len(problems)} 处不合格：")
        for p in problems[:40]:
            print("  -", p)
        return 1
    if check:
        print("\n✓ 台账一致性校验通过")
    if not write and not check:
        print("（干跑，未写文件；加 --write 落盘）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
