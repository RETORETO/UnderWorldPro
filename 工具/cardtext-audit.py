#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
全库卡文普查（L0 机械层）—— UWPro 效果原语清单的输入。

用途
    扫描 Cards/Data/PlayerCards/<包>/*.tres 的全部 Effects 卡文，把每一句映射到
    「动作原语 / 缺口族 / 目标种类 / 前缀时机」四类词表，反向聚合出
    「原语 × 卡集合 × 包分布」，并列出无法归类的句子。

用法
    python 工具/cardtext-audit.py
    python 工具/cardtext-audit.py --out 某目录
    python 工具/cardtext-audit.py --check        # 只校验，不写文件

    `--check`：把本次算出的「卡数 / 包数 / 包分布」与
    `文档/进度与核查/原语缺口台账.md` §二 总表逐行比对，不一致即退出码 1。
    目的：台账里的数字是**人工抄进去的一次性快照**，卡文或词表一改就会悄悄过期。

    三档判定：
      ❌ 数字不一致（两边都有该族）           → 计入 FAIL
      ⚠ 台账有行、但脚本算不出来（人工口径） → 只列清单，不算失败
        （这类是「句式级 / 缺陷修复 / 某张卡专属」的行，卡数由人工数，
          例如 #40 牌库顶、#45 AsDiscard、#48 名称:）
      ⚠ 脚本算到、但台账没有该行             → 只列清单，不算失败（建议补行）

产出（默认 文档/进度与核查/原语清单/）
    verb_matrix.csv       原语 | 类型 | 命中卡数 | 覆盖包数 | 包分布 | 代表卡
    family_candidates.csv 缺口族 | 卡数 | 包分布 | 代表卡 | 初判
    unmatched.csv         卡号 | 包 | 原句 | 近似原因

词表真相源（冲突时以此为准，改词表必须同步改这里）
    ActionVerb 53        Script/Data/Effects/EffectAction.cs:7-112
    Predicate 29         Script/Tests/JCEffectSelfAuditTests.cs:122-133
    ValueExpr 4+5        Script/Tests/JCEffectSelfAuditTests.cs:114-119
    PhaseTokens 3        Script/Tests/JCEffectSelfAuditTests.cs:109-111
    TargetKind 13        Script/Enums/Enums.cs:102-117
    TargetRestriction 21 Script/Data/Effects/TargetRule.cs:13-85
    EffectTiming 26      Script/Data/Effects/EffectData.cs:43-183
    CorePrefixes 20      Script/Tests/JCEffectSelfAuditTests.cs:220-227

防假绿（任一不过即退出码 1）
    A. 扫描总数必须等于 667
    B. 每个包张数必须与 EXPECTED 逐一相等
    C. JC 135 张（唯一已实现包）的句子归类率必须 ≥ 90%
    D. 每条 Effects 元素都必须被处理，不得静默丢弃
"""

import argparse
import csv
import os
import re
import sys
from collections import Counter, defaultdict

# ----------------------------------------------------------------------------
# 路径
# ----------------------------------------------------------------------------

HERE = os.path.dirname(os.path.abspath(__file__))
# 真源在 工具/（入库）⇒ 上一级就是工程根；.workbuddy/tools/ 下是转发 shim。
PROJECT = os.path.abspath(os.path.join(HERE, ".."))
CARD_ROOT = os.path.join(PROJECT, "Cards", "Data", "PlayerCards")
DEFAULT_OUT = os.path.join(PROJECT, "文档", "进度与核查", "原语清单")
LEDGER = os.path.join(PROJECT, "文档", "进度与核查", "原语缺口台账.md")

# 台账「族」列与 GAP_FAMILIES 名字不完全相同的，在此显式登记（不做模糊匹配：
# 模糊匹配会把 #18b「复制标志类别」错配到 #8「复制」上）。
LEDGER_ALIAS = {
    "手牌行动（窗口通用化）": "手牌行动",
}

# 已核对的包级张数基线（2026-10-31）。卡库变动时先改这里，再解释原因。
EXPECTED = {
    "BH": 59, "BQ": 117, "CQ": 39, "JC": 135, "JZ": 76,
    "LC": 30, "TK": 13, "WM": 98, "XG": 48, "XQ": 52,
}
TOTAL_EXPECTED = sum(EXPECTED.values())   # 667
JC_CLASSIFY_RATE_FLOOR = 0.90

# ----------------------------------------------------------------------------
# 词表 1：动作族（卡文短语 → ActionVerb，允许等价集）
#   来源：PhraseVerbMap（JCEffectSelfAuditTests.cs:1460-1478）+ ActionVerb 枚举注释
#   规则：只收「卡文出现这个短语，动作一定由某个动词实现」的高置信映射。
#         代价（额外费用/牺牲/支付）在同一句里出现时不区分，由 L1 人工复核。
# ----------------------------------------------------------------------------

VERB_FAMILIES = [
    # (族名, [卡文短语...], [ActionVerb...])
    ("横置",        ["横置"],                                   ["Tap"]),
    ("重置",        ["重置"],                                   ["Untap"]),
    ("翻面/潜伏",   ["翻面", "潜伏", "以暗藏者状态", "暗藏者状态"], ["Latent"]),
    ("现身",        ["现身", "翻为正面", "翻至正面", "揭示"],      ["Uncover"]),
    ("消灭",        ["消灭"],                                   ["Destroy", "DestroyOnTarget", "DestroyWithMinCounters"]),
    ("移回手牌",    ["移回", "返回手中", "回到手牌", "置回手牌", "置于其拥有者手上"], ["Bounce"]),
    ("移动到地区",  ["移动到", "移动至", "移至"],                 ["Move"]),
    ("牺牲",        ["牺牲"],                                   ["Sacrifice"]),
    ("属性增减",    ["获得+", "获得-", "获得+1", "失去"],         ["Gain", "Lose"]),
    ("结附",        ["结附"],                                   ["Attach"]),
    ("封印",        ["封印"],                                   ["Seal"]),
    ("遏制",        ["遏制"],                                   ["Curb"]),
    ("检索",        ["检索", "寻找"],                            ["Search"]),
    ("展示",        ["展示", "公开展示", "公开"],                 ["Reveal"]),
    ("洗牌",        ["洗牌", "洗回", "洗入"],                     ["Shuffle"]),
    ("抓牌",        ["抓一张", "抓两张", "抓三张", "抓牌", "抓X张", "抽一张", "抽两张"], ["Draw"]),
    ("取牌库底",    ["牌库底"],                                  ["DrawFromBottom", "MoveToZone", "PutCardOnDeckTop"]),
    ("预测",        ["预测"],                                   ["Predict"]),
    ("检视",        ["检视", "查看"],                            ["Inspect"]),
    ("支付",        ["支付"],                                   ["Pay", "PayOptional", "PayOrSacrificeSelf"]),
    ("弃牌",        ["弃一张", "弃两张", "弃掉", "弃牌", "弃"],    ["Discard"]),
    ("造成伤害",    ["造成", "伤害"],                            ["DealDamage"]),
    ("防止伤害",    ["防止", "防止伤害"],                        ["PreventDamage"]),
    ("放置标志",    ["放置", "放一个", "放1个"],                  ["PlaceToken", "PlaceCounter"]),
    ("移除标志",    ["移除", "去除"],                            ["RemoveToken"]),
    ("获得控制权",  ["获得控制权", "控制权"],                     ["GainControl"]),
    ("略过对抗",    ["略过", "跳过", "不进行"],                   ["SkipAreaCombat"]),
    ("替换图标",    ["替换", "换成"],                            ["ReplaceIcon"]),
    ("胜负",        ["赢得游戏", "输掉游戏", "获得胜利"],           ["Win"]),
    ("置入区域",    ["置于墓地", "放入墓地", "置于资产区", "使其成为资产", "置于牌库",
                    "置于你的手中", "置于其手中", "置于手中", "置于该玩家的墓地",
                    "置于其墓地", "置于本方墓地", "置于你的墓地", "置于牌库顶", "牌库顶的"],
                    ["MoveToZone", "MillTopToGraveyard", "PutCardOnDeckTop"]),
    ("洗混",        ["洗混"],                                   ["Shuffle"]),
    ("属性代用",    ["视作", "就如同", "如同其", "可视同", "如同其在"], ["Gain", "Lose"]),
    ("放进地区",    ["放进", "置入该地区", "置于该地区", "置于目标地区"], ["PutToArea", "PlaceHandCardToArea", "UnsealToArea"]),
]

# ----------------------------------------------------------------------------
# 词表 2：缺口族（现有原语表达不了、或全库零实现的机制）
#   来源：全库普查实测 + 代码检索（Script/ 内零命中或仅占位）
#   这里是 L2 裁决的主要输入，命中即进 family_candidates.csv
# ----------------------------------------------------------------------------

# 类别（决定 L2 裁决方向，不是缺口就绝不该进"需扩原语"）：
#   机制缺口   = 需要新规则层（新对抗类型 / 新区域 / 新状态机），单独立项
#   原语缺口   = 缺动词或参数，可在现有框架内补
#   数据字段缺口 = 卡数据模型缺字段（连带影响快照/投影/跨局复位四件套）
#   索引缺口   = 引擎已有能力，只是卡文措辞未进句式索引
#   已有机制   = 不是缺口，现有原语能表达，属措辞差异
GAP_FAMILIES = [
    ("隐秘对抗",      ["隐秘对抗"], "机制缺口", "Script/ 零命中；规则书 12_隐秘对抗.md 自标未实现"),
    ("隐秘能力值/标志", ["隐秘：", "【隐秘】"], "数据字段缺口", "PlayerCardData 无隐蔽能力字段（连带快照上行/投影/跨局复位）"),
    ("暴露",          ["暴露"], "机制缺口", "Script/ 仅注释"),
    ("核心角色/核心区", ["核心角色", "核心区", "核心"], "机制缺口", "PlayerCardData 仅 TODO 注释"),
    ("毁灭（地区）",   ["毁灭"], "机制缺口", "ActionVerb/StaticKind 均无（≠消灭，是地区持续状态）"),
    ("生成衍生物",     ["生成", "创造一个", "衍生物", "角色指示物"], "原语缺口", "GenerateToken 有枚举无执行体"),
    ("终止/反制",      ["终止", "不能被响应", "不能被终止", "无效"], "原语缺口", "ActionVerb 无对应动词（堆叠机制已在）"),
    ("闪烁",          ["闪烁"], "已有机制", "语义=翻面+现身，可直接组合"),
    ("复制",          ["复制"], "机制缺口", "两种语义：成为复制品 / 复制咒语进堆叠"),
    ("洗入牌库",       ["洗入"], "原语缺口", "Shuffle 不支持把某张牌洗入某牌库"),
    ("神秘学博弈",     ["博弈"], "机制缺口", "Script/ 零命中"),
    ("创伤",          ["创伤"], "索引缺口", "引擎已有（DamageRules），未进句式索引"),
    ("传闻",          ["传闻"], "索引缺口", "词条级"),
    ("非资产",        ["非资产"], "索引缺口", "KeywordEffects 有支持，卡文词未进索引"),
    ("调查对抗",      ["调查"], "原语缺口", "Investigate 仅 PrintErr 占位"),
    ("对抗发起",      ["战斗对抗", "势力对抗"], "原语缺口", "Strength/Power 仅 PrintErr 占位"),
    ("能力封锁",      ["不能发动", "不能使用其能力"], "原语缺口", "StaticKind 缺 CannotUseAbility"),
    ("免费打出",      ["免费打出", "免费使用", "无需支付其费用"], "已有机制", "JC119 已用 PlayCard(freePlay) 通道"),
    ("手牌行动",      ["手牌行动"], "原语缺口", "JC 仅 JC110 一例，窗口未通用化"),
    ("休整/毁灭标志",  ["休整标志", "毁灭标志"], "机制缺口", "新标志类型"),
    ("跨动作取值",     ["X为你所牺牲", "按实际", "每有一个"], "原语缺口", "EffectValueResolver 无 LastActionAmount（能力级）"),
    ("饮血N",         ["饮血"], "原语缺口", "Script/ 零命中（吸血鬼关键词，BH/BQ）"),
    ("秘社转变",       ["转变为", "转变"], "原语缺口", "PlayerCardData 仅字段注释，无执行器"),
    ("费用修正",       ["费用减少", "费用增加", "所需费用"], "索引缺口", "EffectData 有字段，卡文词未进索引"),
    ("不能被指定为目标", ["指定为目标", "不能被指定"], "原语缺口", "StaticKind.CannotBeTarget 仅注释无 case（声明即静默失效）"),
    ("发动前提",       ["只能在场上有", "你只能在场上有", "只有…才能", "只要…就可以"], "已有机制", "ActivateCondition 已支持 3 种写法"),
    ("X取值表达式",    ["X等于", "X为", "X是你", "X等于该"], "索引缺口", "ValueExpr 9 种写法覆盖不全（多来自卡面属性）"),
    ("模式/多选一",    ["选择两项", "选择三项", "你可以重复选择"], "已有机制", "Modes 机制已有"),
    ("替代式改写",     ["改为", "而不是", "而不能"], "已有机制", "BranchPredicate+ElseBranch 已支持（判据㉔-0）"),
]

# ----------------------------------------------------------------------------
# 词表 2b：词条 / 结构句（不是动作原语，但影响归类率与覆盖统计）
#   用途：把「该能力每回合只能发动一次」「能力图标：［黑星］」「你获得1【名誉点】」
#         这类结构句从 unmatched 里挪出去，让 unmatched 只剩真正的语义漏洞。
# ----------------------------------------------------------------------------

KEYWORD_FAMILIES = [
    ("次数限制",   ["每回合只能发动一次", "每回合至多只能发动", "每回合至多发动", "每回合各只能发动一次",
                    "每回合只能触发一次", "每回合只能使用一次", "整局一次"]),
    ("能力图标",   ["能力图标", "［黑刀］", "［白刀］", "［黑星］", "［白星］", "［黑眼］", "［白眼］"]),
    ("名誉点",     ["名誉点", "名譽點"]),
    ("袭击",       ["袭击"]),
    ("词条",       ["屏障", "灵体", "领袖", "护卫", "护盾", "撤回", "机动", "公开", "声望", "威名",
                    "唯一", "迟缓", "饮血", "不可正面打出", "不能移动进入", "不能被附属结附"]),
    ("FAQ",        ["FAQ", "◆"]),
    ("构筑限制",   ["构筑时", "牌组中的数量", "数量没有限制"]),
    ("模式/选项",  ["战斗模式", "选择一项", "选择两项", "以下之一", "模式："]),
    ("阶段限制",   ["只能在行动阶段", "只能在准备步骤", "只能在对抗阶段", "行动阶段打出", "行动阶段发动",
                    "只能从墓地中打出"]),
    ("能力归属",   ["双方玩家都可以发动", "双方玩家都能够发动", "由你选择其中一个", "由对手选择", "仍然生效"]),
    ("繁体卡文",   ["觸發", "當你", "獲得", "地區", "名譽"]),
]

# ----------------------------------------------------------------------------
# 词表 3：目标种类（卡文目标词 → TargetKind）
#   来源：TargetWordMap（JCEffectSelfAuditTests.cs:958-965）扩展
# ----------------------------------------------------------------------------

TARGET_WORDS = {
    "角色": "Character", "附属": "Attachment", "资产": "Asset", "秘社": "Council",
    "地区": "Area", "暗藏者": "Covert", "玩家": "Player", "封印": "Seal",
    "墓地": "Graveyard", "手牌": "Hand", "手中": "Hand", "牌库": "Deck",
    "牌组": "Deck", "堆叠": "StackCard", "指示物": "PlaceCounter", "标志": "PlaceToken",
}

# ----------------------------------------------------------------------------
# 词表 4：前缀时机（CorePrefixes 20 条，长词在前）
# ----------------------------------------------------------------------------

PREFIXES = [
    "准备步骤强制触发", "结束步骤强制触发", "准备步骤触发", "结束步骤触发",
    "潜伏强制触发", "现身强制触发", "进场强制触发", "死亡强制触发",
    "进场触发", "现身触发", "死亡触发",
    "快速暗藏者行动", "快速暗藏行动", "手牌行动", "墓地行动", "快速行动", "行动",
    "触发", "持续", "静止",
]

# 代价段识别（"额外费用：…" / "作为代价" / 首段主动付出），用于标注但不排除
COST_MARKERS = ["额外费用", "作为代价", "作为额外费用", "你可以支付", "否则"]


# ----------------------------------------------------------------------------
# 解析
# ----------------------------------------------------------------------------

EFFECTS_RE = re.compile(r"^Effects\s*=\s*Array\[String\]\(\[(.*?)\]\)\s*$", re.S | re.M)
STR_RE = re.compile(r'"((?:[^"\\]|\\.)*)"')

_UNESCAPE = {"\\n": "\n", "\\t": "\t", '\\"': '"', "\\\\": "\\"}


def _unescape(s):
    out, i = [], 0
    while i < len(s):
        if s[i] == "\\" and i + 1 < len(s) and s[i:i + 2] in _UNESCAPE:
            out.append(_UNESCAPE[s[i:i + 2]])
            i += 2
        else:
            out.append(s[i])
            i += 1
    return "".join(out)


def read_effects(path):
    """返回该卡 .tres 的 Effects 字符串列表；解析失败返回 None（由调用方计入错误）。"""
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        text = f.read()
    m = EFFECTS_RE.search(text)
    if not m:
        return []
    return [_unescape(x) for x in STR_RE.findall(m.group(1))]


def read_uid_name(path):
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        text = f.read()
    uid = re.search(r'^UID\s*=\s*"([^"]*)"', text, re.M)
    name = re.search(r'^CardName\s*=\s*"([^"]*)"', text, re.M)
    return (uid.group(1) if uid else ""), (name.group(1) if name else "")


def split_sentences(text):
    """切句：按句号/分号切，并把前缀后的冒号内容独立成句（保持前缀与正文同句）。"""
    text = re.sub(r"（[^）]*）", "", text)          # 剥离全角括号补充说明（同 JCEffectSelfAuditTests.StripParens）
    parts = re.split(r"[。；;]", text)
    return [p.strip() for p in parts if p.strip()]


# ----------------------------------------------------------------------------
# 匹配
# ----------------------------------------------------------------------------

def hit_prefix(sentence):
    for p in PREFIXES:                              # 长词在前，命中即返回
        if p in sentence:
            return p
    return None


def hit_verbs(sentence):
    """返回命中的**动作族名**列表。
    刻意按"族"而非"动词"统计：一个句式族常对应多个等价动词
    （'放置'→ PlaceToken/PlaceCounter），按动词展开会让每个动词都显示
    「140 张」的假象。族内候选动词由 FAMILY_VERBS 给出。"""
    return [fam for fam, phrases, _verbs in VERB_FAMILIES
            if any(p in sentence for p in phrases)]


FAMILY_VERBS = {fam: verbs for fam, _phrases, verbs in VERB_FAMILIES}


def hit_gaps(sentence):
    names = []
    for fam, phrases, _cat, _note in GAP_FAMILIES:
        if any(p in sentence for p in phrases):
            names.append(fam)
    return names


def hit_targets(sentence):
    return [kind for word, kind in TARGET_WORDS.items() if word in sentence]


def hit_keywords(sentence):
    return [fam for fam, phrases in KEYWORD_FAMILIES if any(p in sentence for p in phrases)]


# ----------------------------------------------------------------------------
# 台账校验（--check）
# ----------------------------------------------------------------------------

def pack_dist(cardset):
    """包分布字符串：按卡数降序、包名升序——与台账「包分布」列同一格式。"""
    c = Counter(p for p, _ in cardset)
    return " ".join("%s%d" % (k, v) for k, v in sorted(c.items(), key=lambda x: (-x[1], x[0])))


def parse_ledger_rows(path):
    """读《原语缺口台账》§二 总表，返回 [(行号, #, 族, 类别, 卡数, 包数, 包分布)]。

    只收「卡数 / 包数」都是整数的行。缺陷修复、句式级、某张卡专属的行写的是 `—`
    或根本不是数字，这类**跳过但会被列进「人工口径」清单**，不会静默消失。
    """
    if not os.path.isfile(path):
        return None
    rows, in_table = [], False
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for lineno, line in enumerate(f, 1):
            s = line.strip()
            if s.startswith("## 二"):
                in_table = True
                continue
            if in_table and s.startswith("## "):
                break
            if not in_table or not s.startswith("|"):
                continue
            cells = [c.strip() for c in s.strip("|").split("|")]
            if len(cells) < 6 or set(cells[0]) <= set("-: "):
                continue
            raw_n = cells[3].replace("*", "").replace(" ", "")
            raw_p = cells[4].replace("*", "").replace(" ", "")
            if not (raw_n.isdigit() and raw_p.isdigit()):
                continue
            rows.append((lineno, cells[0], cells[1].replace("*", "").strip(), cells[2], int(raw_n),
                         int(raw_p), " ".join(cells[5].split())))
    return rows


def check_ledger(gap_cards):
    """把脚本算出的缺口族数据与台账 §二 总表比对。

    返回 (problems, oks, manual, extra)：
      problems = 两边都有该族但数字不一致（调用方计入 FAIL）
      oks      = 一致
      manual   = 台账有行、脚本算不出（人工口径，只列清单）
      extra    = 脚本算到、台账没有该行（建议补行，只列清单）
    """
    rows = parse_ledger_rows(LEDGER)
    if rows is None:
        return (["台账文件不存在：%s" % LEDGER], [], [], [])

    known = {fam for fam, _p, _c, _n in GAP_FAMILIES}
    problems, oks, manual, used = [], [], [], set()
    for lineno, num, fam, cat, n_card, n_pack, dist in rows:
        key = LEDGER_ALIAS.get(fam, fam)
        if key not in known:
            manual.append("L%-4d #%-3s %s（%s）" % (lineno, num, fam, cat))
            continue
        used.add(key)
        cs = gap_cards.get(key, set())
        got_n, got_p, got_dist = len(cs), len({p for p, _ in cs}), pack_dist(cs)
        diffs = []
        if got_n != n_card:
            diffs.append("卡数 台账 %d / 脚本 %d" % (n_card, got_n))
        if got_p != n_pack:
            diffs.append("包数 台账 %d / 脚本 %d" % (n_pack, got_p))
        if got_dist != dist:
            diffs.append("包分布 台账「%s」/ 脚本「%s」" % (dist, got_dist))
        if diffs:
            problems.append("L%-4d #%-3s %s：%s" % (lineno, num, fam, "；".join(diffs)))
        else:
            oks.append(fam)

    extra = ["%s（%d 张 / %d 包）" % (g, len(cs), len({p for p, _ in cs}))
             for g, cs in sorted(gap_cards.items(), key=lambda x: -len(x[1]))
             if g not in used]
    return problems, oks, manual, extra


# ----------------------------------------------------------------------------
# 主流程
# ----------------------------------------------------------------------------

def main():
    ap = argparse.ArgumentParser(description="全库卡文普查")
    ap.add_argument("--out", default=DEFAULT_OUT, help="输出目录")
    ap.add_argument("--check", action="store_true",
                    help="只校验：把结果与《原语缺口台账》§二 总表比对，不写 CSV")
    args = ap.parse_args()

    if not os.path.isdir(CARD_ROOT):
        print("[FATAL] 卡库目录不存在：" + CARD_ROOT)
        return 1

    # 统计容器
    verb_cards = defaultdict(set)        # 原语 → {(包, 卡号)}
    gap_cards = defaultdict(set)         # 缺口族 → {(包, 卡号)}
    target_cards = defaultdict(set)
    prefix_cards = defaultdict(set)
    keyword_cards = defaultdict(set)
    unmatched = []
    per_pack_count = Counter()
    per_pack_sentences = Counter()
    per_pack_classified = Counter()
    parse_errors = []

    packs = sorted(d for d in os.listdir(CARD_ROOT)
                   if os.path.isdir(os.path.join(CARD_ROOT, d)))
    for pack in packs:
        pdir = os.path.join(CARD_ROOT, pack)
        # 与 CardIndexBuilder 一致：ZH 是同一张卡的转变面，不另计一张可构筑卡。
        files = sorted(f for f in os.listdir(pdir)
                       if f.endswith(".tres") and not f.startswith("ZH"))
        per_pack_count[pack] = len(files)
        for fn in files:
            path = os.path.join(pdir, fn)
            effects = read_effects(path)
            if effects is None:
                parse_errors.append(fn)
                continue
            uid, cname = read_uid_name(path)
            card_id = uid or os.path.splitext(fn)[0]
            for block in effects:
                for sent in split_sentences(block):
                    per_pack_sentences[pack] += 1
                    pre = hit_prefix(sent)
                    verbs = hit_verbs(sent)
                    gaps = hit_gaps(sent)
                    targets = hit_targets(sent)
                    keywords = hit_keywords(sent)

                    if pre:
                        prefix_cards[pre].add((pack, card_id))
                    for v in verbs:
                        verb_cards[v].add((pack, card_id))
                    for g in gaps:
                        gap_cards[g].add((pack, card_id))
                    for t in targets:
                        target_cards[t].add((pack, card_id))
                    for k in keywords:
                        keyword_cards[k].add((pack, card_id))

                    # 归类判定**故意不含 targets 与 prefix**：
                    #  · 目标词（玩家/角色/地区）几乎每句都出现；
                    #  · 前缀（行动/持续/触发）只说明"这是一条可发动能力"，不说明原语能表达。
                    # 计入任一项都会让归类率恒等于 ~100%，指标失去区分度（假绿）。
                    if verbs or gaps or keywords:
                        per_pack_classified[pack] += 1
                    else:
                        near = "无任何命中"
                        if any(m in sent for m in COST_MARKERS):
                            near = "疑似代价/前提句"
                        unmatched.append([card_id, pack, sent, near])

    # ---------------- 断言 ----------------
    problems = []
    if sum(per_pack_count.values()) != TOTAL_EXPECTED:
        problems.append("总数 %d ≠ 预期 %d" % (sum(per_pack_count.values()), TOTAL_EXPECTED))
    for pack, n in sorted(EXPECTED.items()):
        got = per_pack_count.get(pack, 0)
        if got != n:
            problems.append("包 %s 张数 %d ≠ 预期 %d" % (pack, got, n))
    if parse_errors:
        problems.append("有 %d 张卡解析失败：%s" % (len(parse_errors), ", ".join(parse_errors[:5])))

    jc_total = per_pack_sentences.get("JC", 0)
    jc_ok = per_pack_classified.get("JC", 0)
    jc_rate = (jc_ok / jc_total) if jc_total else 0.0
    if jc_rate < JC_CLASSIFY_RATE_FLOOR:
        problems.append("JC 归类率 %.1f%% < %.0f%%（词表有漏，先修词表）"
                        % (jc_rate * 100, JC_CLASSIFY_RATE_FLOOR * 100))

    # 静默丢弃检查：每张卡至少产出一条句子，否则计入问题
    empty_cards = []
    for pack in packs:
        pdir = os.path.join(CARD_ROOT, pack)
        for fn in sorted(f for f in os.listdir(pdir)
                         if f.endswith(".tres") and not f.startswith("ZH")):
            if not read_effects(os.path.join(pdir, fn)):
                empty_cards.append(fn)
    if empty_cards:
        problems.append("有 %d 张卡 Effects 为空：%s" % (len(empty_cards), ", ".join(empty_cards[:5])))

    # ---------------- 输出 ----------------
    if not args.check:
        os.makedirs(args.out, exist_ok=True)

    def reps(cardset, limit=3):
        # 代表卡：优先已实现的 JC（可抄样例），其余按卡号升序
        jc = sorted(c for p, c in cardset if p == "JC")
        others = sorted(c for p, c in cardset if p != "JC")
        return " / ".join((jc + others)[:limit])

    rows = []
    for v, cs in sorted(verb_cards.items(), key=lambda x: (-len(x[1]), x[0])):
        rows.append(["动作", v, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs),
                     " / ".join(FAMILY_VERBS.get(v, []))])
    for g, cs in sorted(gap_cards.items(), key=lambda x: (-len(x[1]), x[0])):
        rows.append(["缺口", g, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs)])
    for t, cs in sorted(target_cards.items(), key=lambda x: (-len(x[1]), x[0])):
        rows.append(["目标", t, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs), ""])
    for p, cs in sorted(prefix_cards.items(), key=lambda x: (-len(x[1]), x[0])):
        rows.append(["前缀", p, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs), ""])
    for k, cs in sorted(keyword_cards.items(), key=lambda x: (-len(x[1]), x[0])):
        rows.append(["词条", k, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs), ""])

    gap_rows = []
    for fam, phrases, cat, note in GAP_FAMILIES:
        cs = gap_cards.get(fam, set())
        if not cs:
            continue
        gap_rows.append([fam, cat, len(cs), len({p for p, _ in cs}), pack_dist(cs), reps(cs), note])
    # 排序：机制缺口 → 原语缺口 → 索引缺口 → 已有机制；组内按卡数降序
    order = {"机制缺口": 0, "原语缺口": 1, "数据字段缺口": 2, "索引缺口": 3, "已有机制": 4}

    if not args.check:
        with open(os.path.join(args.out, "verb_matrix.csv"), "w", encoding="utf-8-sig", newline="") as f:
            w = csv.writer(f)
            w.writerow(["类型", "原语", "命中卡数", "覆盖包数", "包分布", "代表卡", "候选动词"])
            w.writerows(rows)

        with open(os.path.join(args.out, "family_candidates.csv"), "w", encoding="utf-8-sig", newline="") as f:
            w = csv.writer(f)
            w.writerow(["缺口族", "类别", "卡数", "覆盖包数", "包分布", "代表卡", "备注"])
            w.writerows(sorted(gap_rows, key=lambda r: (order.get(r[1], 9), -r[2])))

        with open(os.path.join(args.out, "unmatched.csv"), "w", encoding="utf-8-sig", newline="") as f:
            w = csv.writer(f)
            w.writerow(["卡号", "包", "原句", "近似原因"])
            w.writerows(unmatched)

    # ---------------- 报表 ----------------
    out = sys.stdout
    out.write("\n===== 全库卡文普查 =====\n")
    out.write("卡库：%d 张 / %d 包\n" % (sum(per_pack_count.values()), len(packs)))
    for pack in sorted(per_pack_count):
        s = per_pack_sentences[pack]
        c = per_pack_classified[pack]
        out.write("  %-3s %4d 张  %5d 句  归类 %5.1f%%\n"
                  % (pack, per_pack_count[pack], s, (c / s * 100) if s else 0))
    out.write("动作原语命中 %d 个，缺口族命中 %d 个，未归类句 %d 条\n"
              % (len(verb_cards), len(gap_cards), len(unmatched)))
    out.write("JC 归类率 %.1f%%（下限 %.0f%%）\n" % (jc_rate * 100, JC_CLASSIFY_RATE_FLOOR * 100))
    out.write("输出目录：%s\n" % ("（--check 模式，未写文件）" if args.check else args.out))

    if args.check:
        cprobs, coks, cmanual, cextra = check_ledger(gap_cards)
        total = len(coks) + len(cprobs)
        out.write("\n===== 台账校验（原语缺口台账 §二 总表）=====\n")
        out.write("可自动比对 %d 行：一致 %d / 不一致 %d\n" % (total, len(coks), len(cprobs)))
        for p in cprobs:
            out.write("  [X] " + p + "\n")
        if cmanual:
            out.write("人工口径（脚本算不出，不计失败）%d 行：\n" % len(cmanual))
            for m in cmanual:
                out.write("  - " + m + "\n")
        if cextra:
            out.write("脚本算到、台账无行（建议补行，不计失败）%d 个：\n" % len(cextra))
            for e in cextra:
                out.write("  + " + e + "\n")
        problems.extend(cprobs)

    if problems:
        out.write("\n[FAIL] 断言未通过：\n")
        for p in problems:
            out.write("  - " + p + "\n")
        return 1
    out.write("\n[OK] 全部断言通过\n")
    return 0


if __name__ == "__main__":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    sys.exit(main())
