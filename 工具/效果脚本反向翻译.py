#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
效果脚本 → 中文反向翻译（脚本口径，不读 .tres 卡文）

用途
----
把 `Cards/Effects/PlayerCards/<包>/*.cs` 里 `new EffectData { ... }` 的**实际字段**反推成中文，
用来核对"卡文到底落地成了什么"。与 `制作指南/卡文落地十问.md` 配套：
反向翻译只看代码，脚本内嵌的 `CardText` 仅作为**对照列**输出，不参与释义。

用法
----
    python 工具/效果脚本反向翻译.py --pack JZ
    python 工具/效果脚本反向翻译.py --pack JZ --out 文档/进度与核查/JZ卡包脚本反向翻译.md
    python 工具/效果脚本反向翻译.py --pack JZ --json .workbuddy/tmp/jz_effects.json

设计要点
--------
1. 不做完整的 C# 解析：只做"去注释 → 括号配对 → 顶层按逗号切 → 顶层 `Key = Value`"，
   嵌套 `new X { ... }` / `new Array<T> { ... }` 递归处理；认不出的表达式原样保留（raw），
   这样**永远不会因为语法没覆盖而静默丢字段**。
2. 枚举中文名从引擎源码自动提取（`EffectAction.cs` / `EffectData.cs` / `Enums.cs` / `TargetRule.cs`），
   避免脚本里再维护一份会过期的词典。
3. 输出三层：字段事实（保真）→ 中文释义（可读）→ 启发式核对提示（可疑点）。
   中文释义是**模板拼装**的，不是自由发挥；看不懂就去看同一段的字段事实。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# ============================================================ 源码位置
ENUM_FILES = {
    "ActionVerb": "Script/Data/Effects/EffectAction.cs",
    "EffectTiming": "Script/Data/Effects/EffectData.cs",
    "ZoneScope": "Script/Data/Effects/EffectData.cs",
    "StaticKind": "Script/Data/Effects/EffectData.cs",
    "MassMode": "Script/Data/Effects/EffectData.cs",
    "TargetKind": "Script/Enums/Enums.cs",
    "TargetRestriction": "Script/Data/Effects/TargetRule.cs",
    "TargetRequirement": "Script/Enums/Enums.cs",
}

# 枚举名 → 中文补充（源码注释缺失或太啰嗦时用一句短的）
ENUM_OVERRIDE = {
    "EffectTiming": {
        "Continuous": "持续",
        "Static": "静止/常驻规则",
        "EnterTrigger": "进场触发（自身进场）",
        "EnterTriggerOther": "进场触发（旁观他人进场）",
        "UncoverTrigger": "现身触发（自身翻正面）",
        "UncoverTriggerOther": "现身触发（旁观他人翻正面）",
        "CharacterActivated": "角色激活能力",
        "AttachmentActivated": "附属激活能力",
        "ManeuverTrigger": "机动触发",
        "OnSorceryCast": "事务卡打出结算",
        "OnCardPlayed": "当任意卡被打出时",
        "OnTurnEnded": "回合结束时",
        "OnTurnStarted": "回合开始（准备步骤）",
        "OnCardDied": "当任意卡死亡时",
        "OnAreaWon": "当某地区被赢取时",
        "OnDraw": "当任意玩家抓牌时",
        "OnDiscard": "当任意卡被弃置时",
        "OnMarkerPlaced": "当指示物被放置时",
        "OnMove": "当任意卡移动时",
        "OnLeaveGraveyard": "当任意卡离开墓地时",
        "OnEnterGraveyard": "当任意卡进入墓地时",
        "OnDestroyed": "当任意卡被消灭时",
        "OnTapped": "当任意卡被横置时",
        "OnInspected": "当任意卡被检视时",
        "OnDamaged": "当任意卡受到伤害时",
        "OnSealedOther": "当其他卡被封印时",
        "OnInvestigationWon": "赢得调查对抗时",
        "StateCondition": "状态条件（持续判定）",
    },
    "ActionVerb": {
        "Tap": "横置",
        "Untap": "重置",
        "Destroy": "消灭",
        "Bounce": "移回拥有者手牌/牌库",
        "Move": "移动到另一地区",
        "Gain": "获得属性/图标",
        "Lose": "失去属性/图标",
        "Attach": "结附",
        "Seal": "封印",
        "Curb": "遏制",
        "Search": "从牌库检索",
        "Reveal": "展示",
        "Shuffle": "洗牌",
        "Pay": "支付",
        "Discard": "弃牌",
        "DealDamage": "造成伤害",
        "GenerateToken": "生成 Token",
        "Draw": "抓牌",
        "DrawFromBottom": "从牌库底取牌",
        "Predict": "预测 X",
        "Inspect": "检视",
        "GainControl": "获得控制权",
        "DestroyAll": "消灭所有（群体）",
        "MillTopToGraveyard": "牌库顶进墓地",
        "MoveToZone": "移到指定区域",
        "DestroyArea": "毁灭地区",
        "Flicker": "闪烁（潜伏→立刻现身）",
        "Latent": "潜伏（翻成暗藏者）",
        "Uncover": "现身（翻正面）",
        "SacrificeChoice": "由指定玩家自选牺牲",
        "PlaceCounter": "在卡上放置标志/计数器",
        "PlaceToken": "放置地区标志",
        "DestroyArea": "毁灭地区",
        "EachPlayerPick": "每位玩家各选一张",
        "RandomHandDisposition": "随机处置手牌",
        "BounceAreaAndClearMarkers": "地区牌回手并清标志",
        "DenyKeywordUntilTurnEnd": "回合内失去关键词",
        "ReplaceCouncil": "替换秘社",
        "RememberSubCategory": "记住子类别",
        "PlaceHandCardToArea": "手牌置入地区",
        "SacrificeAndReturnGroup": "牺牲并把整组送回",
        "TransformCard": "转化/翻面成另一面",
        "MillTopToGraveyard": "牌库顶进墓地",
        "RandomDestroyLowestCost": "随机消灭费用最低者",
    },
    "ZoneScope": {
        "AreaZone": "争夺区",
        "HandZone": "手牌区",
        "AttachTarget": "结附宿主",
        "AssetZone": "资产区",
        "Graveyard": "墓地",
        "DeckZone": "牌库",
        "SealedZone": "封印区",
        "CouncilZone": "秘社区",
        "Specified": "由卡文指定",
        "HandOrArea": "手牌或争夺区",
    },
    "TargetKind": {
        "None": "无目标",
        "Character": "角色",
        "Attachment": "附属",
        "Asset": "资产",
        "Council": "秘社",
        "Area": "地区",
        "StackCard": "堆叠中的卡",
        "Covert": "暗藏者",
        "Player": "玩家",
        "Seal": "封印",
        "Deck": "牌库",
        "Graveyard": "墓地内的卡",
        "Hand": "手牌内的卡",
    },
    "TargetRestriction": {
        "None": "无附加条件",
        "Friendly": "本方",
        "Enemy": "敌方",
        "StaticSubCategory": "印刷子类别含Param",
        "CurrentSubCategory": "当前子类别含Param",
        "CardName": "卡名等于Param",
        "SubCardName": "子卡名等于Param",
        "LocalZone": "须在本地区",
        "NotStaticSubCategory": "印刷子类别不含Param",
        "CostAtLeast": "印刷费用≥Param",
        "CostAtMost": "印刷费用≤Param",
        "HasCounter": "其上有Param标志",
        "NotHasKeyword": "不具有Param关键词",
        "IsAttached": "处于结附状态",
        "CanBeSacrificed": "可作为牺牲对象",
    },
    "MassMode": {"Single": "单目标", "AllInArea": "地区内群体（不选单目标）"},
    "CovertTriggerMode": {"FaceUp": "本卡须正面", "CovertOnly": "本卡须暗藏者", "Either": "正面/暗藏者皆可"},
    "StaticKind": {
        "BlockDrawOutsideDrawStep": "只在抓牌步骤能抓牌（不影响『不计抓牌』的取牌）",
        "BlockOwnDeckSearch": "不能从自己的牌库寻找牌",
        "CannotMoveWhileUnattached": "未结附于角色时不能移动",
        "DefenseSetByDynamic": "防御力＝动态表达式（替换基准）",
        "SkipAreaCombat": "本地区略过指定对抗步骤",
        "SkipSealingAreaCombat": "直接封印于地区时该地区略过指定对抗",
    },
    "ExtraCostKind": {"DynamicDiscount": "动态减费", "SacrificeMany": "牺牲多张作为额外费用"},
    "PrereqKind": {
        "AreaHasOtherFriendlySubCategory": "本地区有其他本方某子类别角色",
        "ControlsNamedCharacter": "操控指定卡名的角色",
        "CouncilOrganization": "秘社组织满足指定名称",
        "FirstPlayerMark": "先手玩家标志数量满足条件",
        "GraveyardAtLeast": "墓地至少 N 张",
        "LocalAreaHasAttachmentSubCategory": "本地区有指定子类别的附属",
        "SelfAreaDestroyed": "自身所在地区已毁灭",
        "SelfUntapped": "自身未横置",
    },
    "PlayTiming": {"Response": "响应（快速时机）"},
    "MagicDomain": {"Mind": "心灵", "Divine": "神圣", "Star": "星空", "Death": "死亡", "Blood": "鲜血"},
}

# 关键词调用 → 中文
KEYWORD_ZH = {
    "Leader": "领袖",
    "Confusion": "混乱",
    "Barrier": "屏障",
    "Guard": "护卫",
    "Public": "公开",
    "Stealth": "隐匿",
    "Maneuver": "机动",
    "Slow": "迟缓",
    "Strike": "袭击",
    "TraumaStrike": "创伤袭击",
    "Marker": "标志",
    "NonAsset": "非资产",
    "CannotBeAttached": "不能被结附",
    "Kill": "击杀",
    "Renown": "声望",
    "Loyalty": "忠诚",
}

# 关键词 → 一句话作用（口径见 KeywordEffects.cs 与卡牌关键字规范）
KEYWORD_NOTE = {
    "Leader": "争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）",
    "Confusion": "每次进入地区都重掷落点（随机池＝当前全部地区、含原地区，排除戒严）；暗藏派遣不判",
    "Barrier": "屏障：对手须先处理该角色才能指定其背后的目标",
    "Guard": "护卫 N：对手分配战斗伤害必须先给它分满 N 点",
    "Public": "公开：手牌区持续，不能用于秘密派遣（只能正面打出）",
    "Stealth": "隐匿：封住『从手牌付费正面打出到争夺区』，仍可秘密派遣",
    "Maneuver": "机动：可自行移动到相邻地区",
    "Slow": "迟缓：进场时横置进场",
    "Strike": "袭击 N：进场时对目标造成 N 点伤害",
    "TraumaStrike": "创伤袭击 N：进场时对目标造成 N 点创伤",
    "Marker": "标志：进场时在自身放置 N 个指定标志",
    "NonAsset": "非资产：不占资产区、不提供资产",
    "CannotBeAttached": "不能被装备/附属结附",
    "Kill": "击杀：造成伤害时按击杀结算",
    "Renown": "声望：赢得地区势力对抗后触发",
    "Loyalty": "忠诚：付费现身/打出的额外前提",
}

# 常用字段中文名
FIELD_ZH = {
    "EffectId": "效果 ID",
    "CardText": "脚本内嵌卡文（仅对照）",
    "Timing": "时机",
    "Forced": "强制",
    "Condition": "前提条件",
    "Target": "目标",
    "Actions": "动作链",
    "Duration": "时长",
    "Scope": "生效区",
    "ContinuousPrereq": "持续前提",
    "ContinuousEffect": "持续内容（原文）",
    "ContinuousGrants": "持续授予",
    "ContinuousCostMod": "费用修正",
    "GrantToHost": "授予宿主",
    "Restrictions": "限制",
    "StaticEffects": "静止效果",
    "PrereqSpec": "持续前提规格",
    "EventCardFilter": "事件卡筛选",
    "EventCardRelation": "事件卡阵营",
    "EventCardSameAreaAsSelf": "事件卡须与本卡同地区",
    "EventCardMustBeSelf": "事件卡须为本卡",
    "EventCardExcludeSelf": "事件卡不得为本卡",
    "EventCardIsAttachHost": "事件卡须为结附宿主",
    "EventFaceDownOnly": "事件卡须处于暗藏状态",
    "EventCausedByEnemy": "须由敌方造成",
    "EventCardHasCounter": "事件卡其上带标志",
    "EventCardHasCounter": "事件卡其上带标志",
    "ObserveCrossAreaMove": "观察跨地区移动",
    "TriggerCovertMode": "触发时目标朝向要求",
    "OptionalPayCost": "可选支付",
    "SacrificeCost": "牺牲代价",
    "Cost": "代价（原文）",
    "CardCost": "费用",
    "ExtraCost": "额外费用",
    "ActivateWindow": "激活窗口",
    "ActivateCondition": "激活条件",
    "NeedsSelection": "需玩家选择",
    "CanTargetSelf": "可指定自身",
    "IncludeCovert": "含暗藏者",
    "EventCardUid": "事件卡",
    "Modes": "模式分支",
    "ModePickCount": "选几项",
    "FaqNote": "脚本内 FAQ（仅对照）",
    "PlayAreaSubCategory": "只能打在什么地区",
    "PlayTiming": "打出时机",
    "IsLocalZone": "限本地区",
    "ExcludeSource": "排除来源自身",
    "AllowCovert": "允许暗藏者",
    "SubCategories": "子类别",
    "VariableManaCost": "费用可变",
    "ScaleExpr": "缩放表达式",
    "ValueExpr": "取值表达式",
    "DeniedKeyword": "被否定的关键词",
    "RequirePredicate": "动作前置谓词",
    "RequireParam": "谓词参数",
    "RequireSourceVersionUnchanged": "要求来源版本未变",
    "Optional": "整步可选",
    "ThenDependent": "依赖前一步成功（『然后』）",
    "TargetIsEventCard": "以事件卡为目标",
    "LockAttachHostBeforeCost": "代价前锁定结附宿主",
    "EnterGraveyardByHostFlickerOnly": "仅宿主闪烁时进墓地",
    "FromZone": "来源区",
    "PerTurn": "每回合",
    "Amount": "数量",
    "Label": "模式名",
    "ElseBranch": "否则分支",
    "BranchPredicate": "分支条件",
}


# ============================================================ 源码工具
def read(path: str) -> str:
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        return f.read()


def strip_comments(src: str) -> str:
    """去掉 // 与 /* */ 注释，保留字符串字面量（含逐字字符串 @"...")。"""
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        if c == '"':
            # 逐字字符串 @"..."
            if i > 0 and src[i - 1] == "@":
                out.append(c)
                i += 1
                while i < n:
                    if src[i] == '"':
                        if i + 1 < n and src[i + 1] == '"':
                            out.append('""')
                            i += 2
                            continue
                        out.append('"')
                        i += 1
                        break
                    out.append(src[i])
                    i += 1
                continue
            out.append(c)
            i += 1
            while i < n:
                if src[i] == "\\":
                    out.append(src[i:i + 2])
                    i += 2
                    continue
                out.append(src[i])
                if src[i] == '"':
                    i += 1
                    break
                i += 1
            continue
        if c == "'":
            out.append(c)
            i += 1
            while i < n:
                if src[i] == "\\":
                    out.append(src[i:i + 2])
                    i += 2
                    continue
                out.append(src[i])
                if src[i] == "'":
                    i += 1
                    break
                i += 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "/":
            while i < n and src[i] != "\n":
                i += 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "*":
            j = src.find("*/", i + 2)
            i = n if j < 0 else j + 2
            continue
        out.append(c)
        i += 1
    return "".join(out)


def match_pair(src: str, i: int) -> int:
    """src[i] 是开括号，返回配对闭括号下标（找不到返回 -1）。字符串内的括号不计数。"""
    open_c = src[i]
    close_c = {"{": "}", "(": ")", "[": "]"}[open_c]
    depth = 0
    n = len(src)
    while i < n:
        c = src[i]
        if c == '"':
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == '"':
                    break
                i += 1
            i += 1
            continue
        if c == open_c:
            depth += 1
        elif c == close_c:
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def split_top(s: str, sep: str = ",") -> list[str]:
    """按顶层分隔符切分（忽略 () {} [] 与泛型 <> 内的分隔符、字符串内的分隔符）。"""
    parts, buf = [], []
    dep = {"(": 0, "{": 0, "[": 0, "<": 0}
    pairs = {")": "(", "}": "{", "]": "[", ">": "<"}
    i, n = 0, len(s)
    while i < n:
        c = s[i]
        if c == '"':
            j = i + 1
            while j < n:
                if s[j] == "\\":
                    j += 2
                    continue
                if s[j] == '"':
                    break
                j += 1
            buf.append(s[i:j + 1])
            i = j + 1
            continue
        if c in "({[":
            dep[c] += 1
            buf.append(c)
            i += 1
            continue
        if c in ")}]":
            k = pairs[c]
            dep[k] = max(0, dep[k] - 1)
            buf.append(c)
            i += 1
            continue
        if c == "<":
            # 泛型：前面紧邻标识符/']' 且后面紧跟类型名（不是 <= 或 <<）
            prev = s[i - 1] if i > 0 else ""
            nxt = s[i + 1] if i + 1 < n else ""
            if (prev.isalnum() or prev in "_]>") and (nxt.isalnum() or nxt in "_"):
                dep["<"] += 1
                buf.append(c)
                i += 1
                continue
        if c == ">" and dep["<"] > 0:
            dep["<"] -= 1
            buf.append(c)
            i += 1
            continue
        if c == sep and all(v == 0 for v in dep.values()):
            parts.append("".join(buf))
            buf = []
            i += 1
            continue
        buf.append(c)
        i += 1
    tail = "".join(buf)
    if tail.strip():
        parts.append(tail)
    return [p.strip() for p in parts if p.strip()]


def find_top_eq(s: str) -> int:
    """返回顶层 '=' 的下标（跳过 == != <= >= => ?= 之类）。"""
    dep = 0
    i, n = 0, len(s)
    while i < n:
        c = s[i]
        if c == '"':
            i += 1
            while i < n:
                if s[i] == "\\":
                    i += 2
                    continue
                if s[i] == '"':
                    break
                i += 1
            i += 1
            continue
        if c in "({[<":
            dep += 1
        elif c in ")}]>":
            dep = max(0, dep - 1)
        elif c == "=" and dep == 0:
            prev = s[i - 1] if i > 0 else ""
            nxt = s[i + 1] if i + 1 < n else ""
            if nxt not in "=>" and prev not in "=!<>+-*/%&|^":
                return i
        i += 1
    return -1


def norm(s: str) -> str:
    return re.sub(r"\s+", " ", s).strip()


# ============================================================ 枚举词典
def match_pair_code(src: str, i: int) -> int:
    """同 match_pair，但会跳过 // 与 /* */ 注释（枚举体内带注释时用）。"""
    open_c = src[i]
    close_c = {"{": "}", "(": ")", "[": "]"}[open_c]
    depth, n = 0, len(src)
    while i < n:
        c = src[i]
        if c == '"':
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == '"':
                    break
                i += 1
            i += 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "/":
            while i < n and src[i] != "\n":
                i += 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "*":
            j = src.find("*/", i + 2)
            i = n if j < 0 else j + 2
            continue
        if c == open_c:
            depth += 1
        elif c == close_c:
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def parse_enum_body(body: str) -> dict[str, str]:
    """解析枚举体：既支持多行（成员后跟 // 或前面 ///），也支持单行 `{ A, B, C }`。"""
    doc: dict[str, str] = {}
    pending_doc = ""
    for raw_line in body.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        if line.startswith("///"):
            txt = line.lstrip("/ ").strip()
            txt = re.sub(r"</?summary>", "", txt).strip()
            txt = re.sub(r"^【[^】]*】", "", txt).strip()
            if txt and not pending_doc:
                pending_doc = txt
            continue
        if line.startswith("//"):
            continue
        code, _, inline = line.partition("//")
        inline = inline.strip()
        for piece in split_top(code):
            mm = re.match(r"([A-Za-z_][A-Za-z0-9_]*)\s*(?:=[^,]+)?$", piece.strip())
            if mm:
                doc[mm.group(1)] = inline or pending_doc or ""
                pending_doc = ""
    if not doc:
        for piece in split_top(body):
            mm = re.match(r"([A-Za-z_][A-Za-z0-9_]*)", piece.strip())
            if mm:
                doc[mm.group(1)] = ""
    return doc


def load_enum(rel_path: str, enum_name: str) -> dict[str, str]:
    path = os.path.join(ROOT, rel_path)
    if not os.path.exists(path):
        return {}
    src = read(path)
    m = re.search(r"\benum\s+" + re.escape(enum_name) + r"\b", src)
    if not m:
        return {}
    brace = src.find("{", m.end())
    if brace < 0:
        return {}
    end = match_pair_code(src, brace)
    if end < 0:
        return {}
    return parse_enum_body(src[brace + 1:end])


def scan_all_enums() -> dict[str, dict[str, str]]:
    """扫描 Script 下全部枚举（用于 CovertTriggerMode / ExtraCostKind 这类零散枚举）。"""
    out: dict[str, dict[str, str]] = {}
    base = os.path.join(ROOT, "Script")
    for root, _dirs, files in os.walk(base):
        for f in files:
            if not f.endswith(".cs"):
                continue
            src = read(os.path.join(root, f))
            for m in re.finditer(r"\benum\s+([A-Za-z_][A-Za-z0-9_]*)\b", src):
                name = m.group(1)
                brace = src.find("{", m.end())
                if brace < 0:
                    continue
                end = match_pair_code(src, brace)
                if end < 0:
                    continue
                body = src[brace + 1:end]
                if name in out and out[name]:
                    continue
                out[name] = parse_enum_body(body)
    return out


def first_sentence(s: str, limit: int = 42) -> str:
    """枚举注释截短：只留第一句，避免把整段设计笔记塞进句子。"""
    s = norm(s).replace("**", "")
    s = re.sub(r"^【[^】]*】", "", s).strip()
    for sep in ("。", "；", "（", "(", "：", ":"):
        i = s.find(sep)
        if 0 < i <= limit:
            return s[:i].strip()
    if len(s) > limit:
        return s[:limit].rstrip() + "…"
    return s


def build_enums() -> dict[str, dict[str, str]]:
    out = scan_all_enums()
    for name, rel in ENUM_FILES.items():
        d = load_enum(rel, name)
        if d:
            out[name] = d
    for name, d in out.items():
        over = ENUM_OVERRIDE.get(name, {})
        for k, v in list(d.items()):
            d[k] = over.get(k) or first_sentence(v)
        for k, v in over.items():
            d[k] = v
    return out


def zh_any(enums: dict, raw: str) -> str:
    """`Enum.Member` → 中文（查不到就原样）。"""
    raw = raw.strip()
    if "." not in raw:
        return raw
    enum_name, member = raw.rsplit(".", 1)
    member = member.split("(")[0].strip()
    d = enums.get(enum_name.lstrip("."))
    if d and member in d:
        return first_sentence(d[member]) or member
    return raw


# ============================================================ 表达式解析
def unquote(s: str) -> str:
    s = s.strip()
    if len(s) >= 2 and s[0] == '"' and s[-1] == '"':
        body = s[1:-1]
        return body.replace('\\"', '"').replace("\\n", "\n")
    return s


def parse_expr(expr: str):
    e = norm(expr)
    if not e:
        return {"k": "raw", "v": ""}
    if e in ("true", "false"):
        return {"k": "bool", "v": e == "true"}
    # 字面量三元：`false ? A : B` / `true ? A : B`（JZ071 这类变体工厂展开后会出现）
    trig = split_top(e, "?")
    if len(trig) == 2 and trig[0].strip() in ("true", "false"):
        alt = split_top(trig[1], ":")
        if len(alt) == 2:
            return parse_expr(alt[0] if trig[0].strip() == "true" else alt[1])
    if e.startswith('"'):
        # "a" + "b" + ... → 合并（脚本里长卡文都是这么拼的）
        parts = split_top(e, "+") if "+" in e else [e]
        if len(parts) > 1 and all(x.strip().startswith('"') and x.strip().endswith('"') for x in parts):
            return {"k": "str", "v": "".join(unquote(x) for x in parts)}
        return {"k": "str", "v": unquote(e)}
    if re.fullmatch(r"-?\d+(\.\d+)?[fFmMdD]?", e):
        return {"k": "num", "v": e}
    # 关键词工厂：KeywordEffects.Xxx(...)
    m = re.match(r"KeywordEffects\.([A-Za-z_][A-Za-z0-9_]*)\((.*)\)$", e, re.S)
    if m:
        args = [parse_expr(x) for x in split_top(m.group(2))] if m.group(2).strip() else []
        return {"k": "keyword", "name": m.group(1), "args": args}
    # new Array<T> { ... } / new Array<T> \n { ... }
    m = re.match(r"new\s+Array<([^>]*)>\s*\{", e)
    if m:
        b = e.find("{")
        end = match_pair(e, b)
        inner = e[b + 1:end]
        items = [parse_expr(x) for x in split_top(inner)]
        return {"k": "list", "type": norm(m.group(1)), "items": items}
    # new [] { ... }
    m = re.match(r"new\s*\[\s*\]\s*\{", e)
    if m:
        b = e.find("{")
        end = match_pair(e, b)
        return {"k": "list", "type": "[]", "items": [parse_expr(x) for x in split_top(e[b + 1:end])]}
    # new Xxx { ... }
    m = re.match(r"new\s+([A-Za-z_][A-Za-z0-9_.<>]*)\s*(\([^)]*\))?\s*\{", e)
    if m:
        typ = m.group(1)
        b = e.find("{", m.end() - 1)
        end = match_pair(e, b)
        fields = parse_fields(e[b + 1:end])
        return {"k": "obj", "type": typ, "fields": fields}
    # 静态调用 / 标识符
    return {"k": "raw", "v": e}


def parse_fields(body: str) -> dict:
    fields = {}
    for item in split_top(body):
        eq = find_top_eq(item)
        if eq < 0:
            continue
        key = item[:eq].strip()
        val = item[eq + 1:].strip()
        if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", key):
            continue
        fields[key] = parse_expr(val)
    return fields


def raw_of(node) -> str:
    if node is None:
        return ""
    k = node.get("k")
    if k == "raw":
        return node["v"]
    if k == "str":
        return node["v"]
    if k == "bool":
        return "true" if node["v"] else "false"
    if k == "num":
        return node["v"]
    if k == "list":
        return "[" + ", ".join(raw_of(x) for x in node["items"]) + "]"
    if k == "obj":
        return node["type"] + "{" + ", ".join(f"{a}={raw_of(b)}" for a, b in node["fields"].items()) + "}"
    return ""


# ============================================================ 卡文件解析
RE_EFFECT_ADD = re.compile(r"data\s*\.\s*EffectDataList\s*\.\s*Add\s*\(")
RE_ADD_RANGE = re.compile(r"data\s*\.\s*EffectDataList\s*\.\s*AddRange\s*\(")


def replace_ident(text: str, ident: str, repl: str) -> str:
    """只替换字符串字面量之外的独立标识符。"""
    out, i, n = [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '"':
            j = i + 1
            while j < n:
                if text[j] == "\\":
                    j += 2
                    continue
                if text[j] == '"':
                    break
                j += 1
            out.append(text[i:j + 1])
            i = j + 1
            continue
        if c.isalpha() or c == "_":
            j = i
            while j < n and (text[j].isalnum() or text[j] == "_"):
                j += 1
            out.append(repl if text[i:j] == ident else text[i:j])
            i = j
            continue
        out.append(c)
        i += 1
    return "".join(out)


def collect_local_factories(src: str) -> dict:
    """`static EffectData Name(形参) => new EffectData {...};` 与 `{ return new EffectData {...}; }`。

    JZ068 `DamageAfterEnemyAction(...)` / JZ072 `PredictAndSeal(bool)` 都是这种局部工厂，
    不展开就只能输出一行表达式，等于丢掉整条效果。
    """
    out = {}
    for m in re.finditer(r"static\s+EffectData\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(([^)]*)\)\s*(?:=>|\{)", src):
        name, params = m.group(1), m.group(2)
        ni = src.find("new EffectData", m.end())
        if ni < 0:
            continue
        b = src.find("{", ni)
        end = match_pair(src, b)
        if end < 0:
            continue
        pnames = []
        for p in split_top(params):
            p = p.split("=")[0].strip()
            if p:
                pnames.append(p.split()[-1])
        out[name] = (pnames, src[ni:end + 1])
    return out


def expand_call(expr: str, factories: dict) -> str:
    """把 `Name(实参)` 展开成工厂方法体（形参替换为实参）。其余表达式原样返回。"""
    e = norm(expr)
    m = re.fullmatch(r"([A-Za-z_][A-Za-z0-9_]*)\((.*)\)", e, re.S)
    if not m or m.group(1) not in factories:
        return expr
    pnames, body = factories[m.group(1)]
    args = split_top(m.group(2)) if m.group(2).strip() else []
    for pname, actual in zip(pnames, args):
        body = replace_ident(body, pname, actual.strip())
    return body


def parse_card_file(path: str) -> dict:
    raw = read(path)
    src = strip_comments(raw)
    factories = collect_local_factories(src)
    # 类内字符串常量（如 JZ060 的 NightmareAfterimageName）——不展开会只剩标识符
    consts = {}
    for cm in re.finditer(r"(?:const|static\s+readonly)\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=", src):
        start = cm.end()
        end = src.find(";", start)
        if end > 0:
            consts[cm.group(1)] = src[start:end].strip()

    def resolve(text: str) -> str:
        for cname, cval in consts.items():
            text = replace_ident(text, cname, cval)
        return text

    name = os.path.splitext(os.path.basename(path))[0]
    info = {
        "file": os.path.basename(path),
        "id": name,
        "effects": [],
        "card_level": {},
        "summary_doc": "",
    }
    # 文件头 /// <summary> 注释（作者意图，仅参考）
    m = re.search(r"<summary>(.*?)</summary>", raw, re.S)
    if m:
        info["summary_doc"] = re.sub(r"[ \t]+", " ", m.group(1)).strip()

    # 变量 → 表达式（支持 var kw = KeywordEffects.X(); ... kw.EffectId = "..."）
    var_defs = {}
    for vm in re.finditer(r"(?:var|EffectData)\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*", src):
        var = vm.group(1)
        start = vm.end()
        end = src.find(";", start)
        if end < 0:
            continue
        var_defs[var] = src[start:end]

    var_props = {}
    for vm in re.finditer(r"\b([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*", src):
        var, prop = vm.group(1), vm.group(2)
        if var == "data" or var not in var_defs:
            continue
        start = vm.end()
        end = src.find(";", start)
        if end < 0:
            continue
        var_props.setdefault(var, {})[prop] = parse_expr(resolve(src[start:end]))

    # 卡级属性：data.TargetRules / data.ExtraCost / data.PlayChoice / data.Keywords ...
    for vm in re.finditer(r"data\s*\.\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*", src):
        prop = vm.group(1)
        start = vm.end()
        end = src.find(";", start)
        if end < 0:
            continue
        info["card_level"][prop] = parse_expr(resolve(src[start:end]))

    # 效果注册顺序
    order = []
    for m in RE_EFFECT_ADD.finditer(src):
        pstart = m.end()
        pend = match_pair(src, pstart - 1) if src[pstart - 1] == "(" else -1
        if pend < 0:
            continue
        expr = resolve(expand_call(src[pstart:pend], factories))
        node = parse_expr(expr)
        order.append((m.start(), expr.strip(), node))
    for m in RE_ADD_RANGE.finditer(src):
        pstart = m.end()
        pend = match_pair(src, pstart - 1)
        if pend < 0:
            continue
        expr = src[pstart:pend]
        # AddRange(new Array<EffectData>{...}) 形式
        node = parse_expr(expr)
        if node.get("k") == "list":
            for item in node["items"]:
                order.append((m.start(), raw_of(item), item))

    for _, expr, node in sorted(order, key=lambda x: x[0]):
        if node.get("k") == "obj" and node.get("type", "").endswith("EffectData"):
            eff = dict(node["fields"])
            eff["__form"] = "EffectData"
            info["effects"].append(eff)
        elif node.get("k") == "raw" and re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", node["v"]):
            var = node["v"]
            base = resolve(var_defs.get(var, ""))
            base_node = parse_expr(base) if base else {"k": "raw", "v": ""}
            if base_node.get("k") == "obj" and base_node.get("type", "").endswith("EffectData"):
                eff = dict(base_node["fields"])
                eff["__form"] = "EffectData(变量)"
            elif base_node.get("k") == "keyword":
                eff = {
                    "__form": "Keyword",
                    "__name": base_node["name"],
                    "__args": [raw_of(x) for x in base_node["args"]],
                }
            else:
                eff = {
                    "__form": "Keyword或工厂方法",
                    "__expr": norm(base or var),
                }
            for prop, val in var_props.get(var, {}).items():
                eff.setdefault(prop, val)
            info["effects"].append(eff)
        elif node.get("k") == "keyword":
            info["effects"].append({
                "__form": "Keyword",
                "__name": node["name"],
                "__args": [raw_of(x) for x in node["args"]],
            })
        else:
            info["effects"].append({"__form": "表达式", "__expr": raw_of(node)})

    return info


# ============================================================ 中文渲染
def enum_zh(enums: dict, enum_name: str, raw: str) -> str:
    raw = raw.strip()
    if raw.startswith(enum_name + "."):
        member = raw[len(enum_name) + 1:]
        member = member.split("(")[0].strip()
        d = enums.get(enum_name, {})
        if member in d and d[member]:
            return d[member]
        return member
    return raw


def node_raw(node, field=None):
    return raw_of(node) if node is not None else ""


def describe_value(field: str, node, enums: dict, card: dict) -> str:
    """字段级中文释义（尽量短，保真优先）。"""
    if node is None:
        return ""
    k = node["k"]
    if k == "bool":
        return "是" if node["v"] else "否"
    if k == "str":
        return node["v"]
    if k == "num":
        return node["v"]
    if k == "keyword":
        zh = KEYWORD_ZH.get(node["name"], node["name"])
        args = [raw_of(x) for x in node["args"]]
        return f"关键词「{zh}」" + (f"（{'，'.join(args)}）" if args else "")
    if k == "raw":
        v = node["v"]
        # 枚举
        for en in enums:
            if v.startswith(en + "."):
                return enum_zh(enums, en, v)
        # 关键词工厂
        mm = re.match(r"KeywordEffects\.([A-Za-z_]+)\((.*)\)$", v)
        if mm:
            kw = mm.group(1)
            arg = mm.group(2).strip()
            zh = KEYWORD_ZH.get(kw, kw)
            return f"关键词「{zh}」" + (f"（{arg}）" if arg else "")
        mm = re.match(r"TargetRule\.Make\((.*)\)$", v)
        if mm:
            args = [x.strip() for x in split_top(mm.group(1))]
            return "目标规则：选取 " + " / ".join(enum_zh(enums, "TargetKind", a) if a.startswith("TargetKind.")
                                             else enum_zh(enums, "TargetRestriction", a) if a.startswith("TargetRestriction.")
                                             else unquote(a) for a in args)
        return v
    if k == "list":
        items = [describe_value(field, x, enums, card) for x in node["items"]]
        return "；".join(i for i in items if i) or "（空）"
    if k == "obj":
        typ = node["type"]
        f = node["fields"]
        if typ == "TargetSpec":
            return describe_target(f, enums)
        if typ == "EffectAction":
            return describe_action(f, enums, card)
        if typ == "EffectGrant":
            return describe_grant(f)
        if typ in ("ContinuousPrereqSpec", "PrereqSpec"):
            kind = zh_any(enums, raw_of(f.get("Kind")))
            param = raw_of(f.get("Param"))
            return f"前提：{kind}" + (f"（{param}）" if param else "")
        if typ == "ExtraCostSpec":
            kind = zh_any(enums, raw_of(f.get("Kind")))
            extra = []
            for k2 in ("DiscountExpr", "Amount", "PerTurn", "ScaleExpr"):
                if k2 in f:
                    extra.append(f"{k2}={raw_of(f[k2])}")
            return f"额外费用：{kind}" + (f"（{'，'.join(extra)}）" if extra else "")
        if typ == "CardCostSpec":
            bits = [f"从「{raw_of(f.get('FromZone')) or '封印区'}」取 {raw_of(f.get('Count')) or '1'} 张"]
            if raw_of(f.get("Filter")):
                bits.append(f"筛选「{raw_of(f.get('Filter'))}」")
            if "Mandatory" in f and f["Mandatory"].get("v") is False:
                bits.append("能取多少取多少")
            if f.get("UntappedOnly", {}).get("v") if "UntappedOnly" in f else False:
                bits.append("只能取未横置的")
            if f.get("ExcludeTargetCard", {}).get("v") if "ExcludeTargetCard" in f else False:
                bits.append("排除本效果的目标卡")
            act = f.get("CostAction")
            if act and act.get("k") == "obj":
                bits.append("对每张：" + describe_action(act["fields"], enums, card))
            return "卡牌代价：" + "，".join(bits)
        if typ == "EffectCondition":
            pred = node_raw(f.get("Predicate"))
            param = node_raw(f.get("Param"))
            if pred in ("Always", "True", "true"):
                return "恒真（Always，无前提）"
            return (f"谓词 {pred}" + (f"（{param}）" if param else "")) if pred else "无"
        if typ == "StaticEffect":
            kind = enum_zh(enums, "StaticKind", node_raw(f.get("Kind")))
            param = node_raw(f.get("Param"))
            return f"{kind}" + (f"（{param}）" if param else "")
        if typ == "EffectMode":
            return f"模式「{raw_of(f.get('Label'))}」"
        if typ == "SacrificeCostSpec":
            subs_node = f.get("SubCategories")
            if subs_node and subs_node.get("k") == "list":
                subs = "、".join(raw_of(x) for x in subs_node["items"])
            else:
                subs = node_raw(subs_node)
            bits = []
            if subs:
                bits.append(f"子类别为「{subs}」")
            if "ExcludeSource" in f:
                bits.append("不可选自身" if f["ExcludeSource"].get("v") else "可选自身")
            if "AllowCovert" in f:
                bits.append("可含暗藏者" if f["AllowCovert"].get("v") else "只能正面角色")
            return "牺牲一个" + ("、".join(bits) if bits else "任意角色")
        # 通用对象
        return f"{typ}(" + "，".join(f"{a}={raw_of(b)}" for a, b in f.items()) + ")"
    return ""


def describe_target(f: dict, enums: dict) -> str:
    kind = enum_zh(enums, "TargetKind", node_raw(f.get("Kind")))
    alt = node_raw(f.get("KindAlt"))
    if alt:
        kind += " 或 " + enum_zh(enums, "TargetKind", alt)
    bits = [kind]
    mass = node_raw(f.get("MassMode"))
    if mass and not mass.endswith(".Single"):
        bits.append(enum_zh(enums, "MassMode", mass))
    rest = f.get("Restrictions")
    param = raw_of(f.get("Param")) if "Param" in f else ""
    if rest:
        names = []
        for item in rest.get("items", []) if rest.get("k") == "list" else []:
            nm = enum_zh(enums, "TargetRestriction", raw_of(item))
            if param:
                nm = nm.replace("Param", f"「{param}」")
            names.append(nm)
        if names:
            bits.append("限制：" + "、".join(names))
    if "Filter" in f:
        bits.append("筛选：" + raw_of(f["Filter"]))
    if "Param" in f:
        bits.append("参数：" + raw_of(f["Param"]))
    if f.get("IncludeCovert", {}).get("v") if "IncludeCovert" in f else False:
        bits.append("含暗藏者")
    if f.get("CanTargetSelf", {}).get("v") if "CanTargetSelf" in f else False:
        bits.append("可含自身")
    sel = f.get("NeedsSelection")
    if sel is not None:
        bits.append("需选择" if sel.get("v") else "无需选择")
    if f.get("AllAreas", {}).get("v") if "AllAreas" in f else False:
        bits.append("全部地区")
    if f.get("AreaMustBeDestroyed", {}).get("v") if "AreaMustBeDestroyed" in f else False:
        bits.append("限已毁灭地区")
    return "｜".join(b for b in bits if b)


# 动词 → 中文短句。参数语义按各动词的 Args 约定（见 EffectAction.cs 注释）。
def describe_action(f: dict, enums: dict, card: dict) -> str:
    verb_raw = node_raw(f.get("Verb"))
    verb = verb_raw.split(".")[-1] if "." in verb_raw else verb_raw
    enums_verb = enums.get("ActionVerb", {})
    zh = enums_verb.get(verb, verb)
    zh = zh.split("｜")[0]
    args = [raw_of(x) for x in f.get("Args", {}).get("items", [])] if f.get("Args", {}).get("k") == "list" else []
    a = lambda i, d="": (args[i] if len(args) > i else d)

    phrase = ""
    if verb == "Draw":
        phrase = f"抓 {a(0,'1')} 张牌"
    elif verb == "DrawFromBottom":
        phrase = f"从牌库底取 {a(0,'1')} 张入手" + ("（不计抓牌）" if "不计抓牌" in args else "")
    elif verb == "DealDamage":
        kind = "创伤" if a(1) == "创伤" else "伤害"
        phrase = f"对目标造成 {a(0,'1')} 点{kind}"
    elif verb == "PlaceToken":
        loc = a(3) or a(2)
        phrase = f"放置 {a(1,'1')} 个「{a(0,'势力标志')}」" + (f"（落点：{loc}）" if loc else "")
    elif verb == "PlaceCounter":
        phrase = f"在「{a(2,'目标')}」上放置 {a(1,'1')} 个「{a(0,'标志')}」"
    elif verb == "Search":
        phrase = f"从牌库检索「{a(0)}」→ {a(1,'手牌')}"
        if a(2):
            phrase += f"（附加：{a(2)}）"
        if a(3):
            phrase += f"，检索范围 {a(3)}"
    elif verb == "Predict":
        x = a(0, '1')
        if x.startswith("卡上标志:"):
            phrase = f"预测 X（X＝本卡上的「{x.split(':',1)[1]}」数量）"
        elif x.startswith("图标:"):
            phrase = f"预测 X（X＝该玩家正面角色的 {x.split(':',1)[1]} 图标之和）"
        else:
            phrase = f"预测 {x}"
    elif verb == "Flicker":
        phrase = "闪烁目标（潜伏→立刻现身，净结果正面）"
    elif verb == "Latent":
        phrase = "潜伏目标（翻成暗藏者）"
    elif verb == "Uncover":
        phrase = "令目标现身（翻正面）"
    elif verb == "Seal":
        phrase = f"把「{a(0,'目标')}」封印到「{a(1,'宿主')}」" + (f"（附加 {a(2)}）" if a(2) else "")
    elif verb == "Tap":
        phrase = "横置目标"
    elif verb == "Untap":
        phrase = "重置目标"
    elif verb == "Gain":
        phrase = f"获得「{a(0)}」" + (f" ×{a(1)}" if a(1) and a(1) != "1" else "")
    elif verb == "Lose":
        phrase = f"失去「{a(0)}」" + (f" ×{a(1)}" if a(1) else "")
    elif verb == "Move":
        phrase = f"移动 {a(0,'目标')} 到 {a(1,'本次结算的目标地区')}"
    elif verb == "MoveToZone":
        phrase = f"{a(0,'目标')} → {a(1,'区')}" + (f"（{a(2)}）" if len(args) > 2 and a(2) else "")
    elif verb == "Curb":
        phrase = f"遏制 {a(0,'1')}（对象 {a(1,'对手')}）"
    elif verb == "Discard":
        phrase = f"由{a(1,'自己')}弃 {a(0,'1')} 张（{a(2,'自选')}）"
    elif verb == "Shuffle":
        phrase = f"洗牌（{a(0,'自己')}）"
    elif verb == "Destroy":
        phrase = "消灭目标"
    elif verb == "DestroyAll":
        phrase = f"消灭所有{a(0,'角色和附属')}（归属 {a(1,'任意')}）"
    elif verb == "DestroyArea":
        phrase = "毁灭地区" + (f"（{a(0)}）" if a(0) else "")
    elif verb == "Sacrifice":
        phrase = "牺牲目标"
    elif verb == "SacrificeChoice":
        spec = a(0, '角色')
        excl = spec.startswith("另一个")
        nm = spec.replace("另一个", "") or "角色"
        phrase = (f"由{a(1,'指定玩家')}自选牺牲 1 个「{nm}」"
                  + ("（排除自身）" if excl else "") + f"，范围 {a(2,'任意')}")
    elif verb == "SacrificeAndReturnGroup":
        phrase = f"牺牲一张「{a(0,'子类别:宿主')}」并把整组送回"
    elif verb == "MillTopToGraveyard":
        phrase = f"牌库顶 {a(0,'1')} 张进墓地"
    elif verb == "RandomHandDisposition":
        phrase = f"随机处置{a(0,'目标玩家')}的手牌 → {a(1,'展示置顶')}"
    elif verb == "RandomDestroyLowestCost":
        phrase = "随机消灭费用最低者" + (f"（{a(0)}）" if a(0) else "")
    elif verb == "EachPlayerPick":
        phrase = (f"每位玩家各选一张（来源区 {a(0,'争夺区')}；筛选 {a(1,'不限')}；{a(2,'必须')}；"
                  f"处置 {a(3,'回手')}" + (f"；地区范围 {a(4)}" if a(4) else "")
                  + (f"；决策者 {a(6)}" if len(args) > 6 and a(6) else "") + "）")
    elif verb == "Inspect":
        phrase = f"检视{a(0,'目标')}"
    elif verb == "GainControl":
        phrase = f"获得{a(0,'目标')}的控制权（{a(1,'直到回合结束')}）"
    elif verb == "Attach":
        phrase = f"结附于 {a(0,'目标')}"
    elif verb == "Bounce":
        phrase = f"移回拥有者{a(0,'手牌')}"
    elif verb == "GenerateToken":
        phrase = f"生成 Token「{a(0)}」" + (f" ×{a(1,'1')}" if a(1) else "") + (f"（落点 {a(2)}）" if a(2) else "")
    elif verb == "TransformCard":
        phrase = f"{a(0,'目标')} 转化为另一面"
    elif verb == "ReplaceCouncil":
        tgt = a(0)
        phrase = f"替换秘社为 {tgt.split('/')[-1]}" if "/" in tgt else f"替换秘社为 {tgt}"
    elif verb == "RememberSubCategory":
        phrase = f"记住子类别「{a(0)}」"
    elif verb == "PlaceHandCardToArea":
        phrase = f"把手牌「{a(0)}」置入 {a(1,'目标地区')}"
    elif verb == "DenyKeywordUntilTurnEnd":
        phrase = f"令{a(1,'本地区')}失去关键词「{a(0)}」直到回合结束"
    elif verb == "BounceAreaAndClearMarkers":
        phrase = "地区牌回手并清除标志"
    elif verb == "Pay":
        phrase = f"支付 {a(0)}"
    elif verb == "Win":
        phrase = "赢得本地区"
    elif verb == "Reveal":
        phrase = f"展示{a(0,'目标')}"
    else:
        phrase = f"{zh}" + (f"（参数 {' / '.join(args)}）" if args else "")

    # 动作级修饰
    mods = []
    if f.get("Optional", {}).get("v") if "Optional" in f else False:
        mods.append("可选")
    if f.get("ThenDependent", {}).get("v") if "ThenDependent" in f else False:
        mods.append("『然后』（依赖前一步成功）")
    if "RequirePredicate" in f:
        mods.append(f"仅当 {raw_of(f['RequirePredicate'])}" + (f"={raw_of(f['RequireParam'])}" if "RequireParam" in f else ""))
    if f.get("RequireSourceVersionUnchanged", {}).get("v") if "RequireSourceVersionUnchanged" in f else False:
        mods.append("要求来源版本未变")
    if mods:
        phrase += "〔" + "；".join(mods) + "〕"
    return phrase


def describe_grant(f: dict) -> str:
    kind = raw_of(f.get("Kind"))
    val = raw_of(f.get("Value"))
    amt = raw_of(f.get("Amount"))
    kind_zh = {
        "Attribute": "属性",
        "SubCategory": "子类别",
        "Keyword": "关键词",
        "Icon": "图标",
        "Ability": "能力",
    }.get(kind, kind)
    s = f"{kind_zh}「{val}」"
    if kind == "Attribute" and amt:
        s += f" {amt}" if amt.startswith(("+", "-")) else f" +{amt}"
    elif amt and amt not in ("1", "0"):
        s += f" ×{amt}"
    return s


def timing_phrase(eff: dict, enums: dict) -> str:
    t = node_raw(eff.get("Timing"))
    if not t:
        return "（未声明时机）"
    return enum_zh(enums, "EffectTiming", t)


def is_trigger(eff: dict) -> bool:
    t = node_raw(eff.get("Timing"))
    return t.split(".")[-1] in {
        "EnterTrigger", "EnterTriggerOther", "UncoverTrigger", "UncoverTriggerOther",
        "CharacterActivated", "AttachmentActivated", "ManeuverTrigger", "OnSorceryCast",
        "OnCardPlayed", "OnTurnEnded", "OnTurnStarted", "OnCardDied", "OnAreaWon",
        "OnDraw", "OnDiscard", "OnMarkerPlaced", "OnMove", "OnLeaveGraveyard",
        "OnEnterGraveyard", "OnDestroyed", "OnTapped", "OnInspected", "OnDamaged",
        "OnSealedOther", "OnInvestigationWon", "StateCondition",
    }


def describe_declarations(eff: dict, enums: dict) -> list[str]:
    """EffectData 上那些"不是动作、但是语义"的声明字段（光环/自检/限制/费用）。"""
    d = []
    if eff.get("IsAura", {}).get("v") if "IsAura" in eff else False:
        scope = "本地区内" if (eff.get("AuraLocalZoneOnly", {}).get("v") if "AuraLocalZoneOnly" in eff else False) else "场上"
        rel = raw_of(eff.get("AuraRelation")) if "AuraRelation" in eff else "本方"
        rel_text = "敌我双方的角色" if rel == "双方" else f"{rel}角色"
        bits = [f"光环：{scope}所有{rel_text}"]
        bits.append("含源卡自身" if (eff.get("AuraIncludesSelf", {}).get("v") if "AuraIncludesSelf" in eff else False)
                    else "不含源卡自身")
        if "AuraFilterSubCategory" in eff:
            bits.append("子类别 " + raw_of(eff["AuraFilterSubCategory"]))
        if "AuraFilterDomain" in eff:
            bits.append("领域 " + zh_any(enums, raw_of(eff["AuraFilterDomain"])))
        d.append("，".join(bits))
    if "SacrificeUnlessCouncilName" in eff:
        d.append(f"自检：控制者的秘社不是「{raw_of(eff['SacrificeUnlessCouncilName'])}」时牺牲本卡")
    if "ContinuousCostMod" in eff:
        f = eff["ContinuousCostMod"]
        if f.get("k") == "obj":
            ff = f["fields"]
            bits = []
            if "Amount" in ff:
                bits.append(f"减 {raw_of(ff['Amount'])}")
            if "Filter" in ff:
                bits.append(f"筛选「{raw_of(ff['Filter'])}」")
            if "CostScope" in ff:
                bits.append(f"作用于「{raw_of(ff['CostScope'])}」")
            if ff.get("PerTurn", {}).get("v") if "PerTurn" in ff else False:
                bits.append("每回合一次")
            d.append("费用修正：" + "，".join(bits))
    if "VariableManaCost" in eff:
        d.append(f"费用可变：{raw_of(eff['VariableManaCost'])}")
    if "PlayPermissionZone" in eff:
        d.append(f"允许从「{raw_of(eff['PlayPermissionZone'])}」打出")
    if eff.get("PlayPermissionSelfOnly", {}).get("v") if "PlayPermissionSelfOnly" in eff else False:
        d.append("本效果只许可自身打出")
    if "PlayPermissionFilter" in eff:
        d.append(f"打出许可筛选「{raw_of(eff['PlayPermissionFilter'])}」")
    if eff.get("BlockOwnHandCharacterPlay", {}).get("v") if "BlockOwnHandCharacterPlay" in eff else False:
        d.append("不能从自己手牌打出角色")
    if eff.get("SealedCardMustBeSpirit", {}).get("v") if "SealedCardMustBeSpirit" in eff else False:
        d.append("被封印的牌必须是灵体")
    if "MaxUsesPerTurn" in eff:
        d.append(f"每回合至多 {raw_of(eff['MaxUsesPerTurn'])} 次")
    if eff.get("CannotBeRespondedTo", {}).get("v") if "CannotBeRespondedTo" in eff else False:
        d.append("不可响应")
    if "ModePickCount" in eff:
        d.append(f"模式选 {raw_of(eff['ModePickCount'])} 项")
    if "NeedsAreaTarget" in eff and eff["NeedsAreaTarget"].get("k") == "bool" and eff["NeedsAreaTarget"]["v"]:
        d.append("需选地区目标")
    if "AreaTargetSubCategory" in eff:
        d.append(f"地区目标须为「{raw_of(eff['AreaTargetSubCategory'])}」")
    if eff.get("AreaTargetDestroyedOnly", {}).get("v") if "AreaTargetDestroyedOnly" in eff else False:
        d.append("地区目标须已毁灭")
    if eff.get("AreaTargetExcludesCardArea", {}).get("v") if "AreaTargetExcludesCardArea" in eff else False:
        d.append("地区目标排除本卡所在地区")
    if eff.get("EnterGraveyardByHostFlickerOnly", {}).get("v") if "EnterGraveyardByHostFlickerOnly" in eff else False:
        d.append("只有宿主闪烁时才进墓地")
    if eff.get("OwnLethalStrikeOnly", {}).get("v") if "OwnLethalStrikeOnly" in eff else False:
        d.append("仅自身袭击造成致命时")
    if "ExtraDeathTriggerFilter" in eff:
        d.append(f"额外死亡触发筛选「{raw_of(eff['ExtraDeathTriggerFilter'])}」")
    return d


def effect_sentence(eff: dict, enums: dict, card: dict) -> str:
    """一句话脚本口径中文（模板拼装）。"""
    t_raw = node_raw(eff.get("Timing"))
    t = t_raw.split(".")[-1] if "." in t_raw else t_raw
    form = eff.get("__form")

    if form == "Keyword或工厂方法":
        return "关键词/工厂方法：" + eff.get("__expr", "")

    if t in ("Continuous", "Static") and "Actions" not in eff:
        parts = []
        prereq = raw_of(eff.get("ContinuousPrereq")) if "ContinuousPrereq" in eff else ""
        if prereq:
            parts.append(f"前提「{prereq}」")
        scope = node_raw(eff.get("Scope"))
        if scope:
            parts.append("生效区：" + enum_zh(enums, "ZoneScope", scope))
        grants = eff.get("ContinuousGrants")
        if grants and grants.get("k") == "list":
            g = [describe_value("ContinuousGrants", x, enums, card) for x in grants["items"]]
            parts.append("授予 " + "、".join(x for x in g if x))
        eff_txt = raw_of(eff.get("ContinuousEffect")) if "ContinuousEffect" in eff else ""
        if eff_txt:
            parts.append(f"持续内容原文「{eff_txt}」")
        st = eff.get("StaticEffects")
        if st and st.get("k") == "list":
            s = [describe_value("StaticEffects", x, enums, card) for x in st["items"]]
            parts.append("静止约束 " + "、".join(x for x in s if x))
        decls = describe_declarations(eff, enums)
        if decls:
            parts.append("声明：" + "；".join(decls))
        head = "持续" if t == "Continuous" else "静止/常驻"
        return head + "：" + ("；".join(parts) if parts else "（无授予、无内容，只有声明）") + "。"

    # 触发 / 激活
    head = timing_phrase(eff, enums)
    activated = t in ("CharacterActivated", "AttachmentActivated", "ManeuverTrigger")
    if activated:
        win = raw_of(eff.get("ActivateWindow")) if "ActivateWindow" in eff else ""
        cond = raw_of(eff.get("ActivateCondition")) if "ActivateCondition" in eff else ""
        head = f"{win}：{timing_phrase(eff, enums)}" if win else f"激活：{timing_phrase(eff, enums)}"
        if cond:
            head += f"［激活条件：{cond}］"
    forced = eff.get("Forced", {}).get("v") if "Forced" in eff else None
    if forced is True and not activated:
        head += "（强制）"
    elif forced is False and not activated:
        head += "（可选：可不发动）"
    elif is_trigger(eff) and not activated and forced is None and t != "OnSorceryCast":
        head += "（未写 Forced ⇒ 非强制，排序窗可整体放弃）"

    # 事件卡门禁
    gates = []
    if "EventCardFilter" in eff and raw_of(eff["EventCardFilter"]):
        gates.append("事件卡筛选「" + raw_of(eff["EventCardFilter"]) + "」")
    if "EventCardRelation" in eff and raw_of(eff["EventCardRelation"]):
        gates.append("事件卡阵营：" + raw_of(eff["EventCardRelation"]))
    if eff.get("EventCardSameAreaAsSelf", {}).get("v") if "EventCardSameAreaAsSelf" in eff else False:
        gates.append("事件卡须与本卡同地区")
    if eff.get("EventCardMustBeSelf", {}).get("v") if "EventCardMustBeSelf" in eff else False:
        gates.append("事件卡须为本卡自身")
    if eff.get("EventCardExcludeSelf", {}).get("v") if "EventCardExcludeSelf" in eff else False:
        gates.append("事件卡不得为本卡")
    if "TriggerCovertMode" in eff:
        cv = raw_of(eff["TriggerCovertMode"])
        zh = {"FaceUp": "本卡须为正面", "CovertOnly": "本卡须为暗藏者（背面）", "Either": "正面/暗藏者皆可"}.get(
            cv.split(".")[-1], zh_any(enums, cv))
        gates.append("触发时本卡朝向：" + zh)
    if eff.get("ObserveCrossAreaMove", {}).get("v") if "ObserveCrossAreaMove" in eff else False:
        gates.append("只认跨地区移动")

    # 代价
    costs = []
    if "OptionalPayCost" in eff:
        costs.append(f"可选支付 {raw_of(eff['OptionalPayCost'])}")
    if "SacrificeCost" in eff:
        costs.append(describe_value("SacrificeCost", eff["SacrificeCost"], enums, card))
    if "Cost" in eff:
        costs.append(f"另付 {raw_of(eff['Cost'])}（`Cost` 字段）")

    # 目标
    tgt = ""
    target_node = eff.get("Target")
    if target_node and target_node.get("k") == "obj":
        tgt = describe_target(target_node["fields"], enums)

    # 动作链
    acts = []
    modes = eff.get("Modes")
    if modes and modes.get("k") == "list":
        for i, mo in enumerate(modes["items"], 1):
            if mo.get("k") != "obj":
                continue
            f = mo["fields"]
            label = raw_of(f.get("Label")) or f"模式{i}"
            mt = f.get("Target")
            mtxt = describe_target(mt["fields"], enums) if mt and mt.get("k") == "obj" else "无目标"
            ma = f.get("Actions")
            mtxt2 = []
            if ma and ma.get("k") == "list":
                mtxt2 = [describe_action(x["fields"], enums, card) for x in ma["items"] if x.get("k") == "obj"]
            acts.append(f"【模式{i}·{label}】目标 {mtxt} ⇒ " + "，然后 ".join(mtxt2))
    actions = eff.get("Actions")
    if actions and actions.get("k") == "list":
        top = [describe_action(x["fields"], enums, card)
               for x in actions["items"] if x.get("k") == "obj"]
        mass = False
        if target_node and target_node.get("k") == "obj" and "MassMode" in target_node["fields"]:
            mm = raw_of(target_node["fields"]["MassMode"])
            mass = bool(mm) and not mm.endswith(".Single")
        if mass:
            top = [x.replace("对目标", "对每张符合条件的卡")
                    .replace("消灭目标", "消灭每张符合条件的卡")
                    .replace("横置目标", "横置每张符合条件的卡")
                    .replace("闪烁目标", "令每张符合条件的卡闪烁")
                   for x in top]
        acts.extend(top)

    decls = describe_declarations(eff, enums)
    tail = "；".join(x for x in [
        ("声明：" + "；".join(decls)) if decls else "",
        ("门禁：" + "，".join(gates)) if gates else "",
        ("代价：" + "，".join(costs)) if costs else "",
        (f"目标：{tgt}") if tgt and not tgt.startswith("无目标") else "",
        ("动作：" + "；然后 ".join(acts)) if acts else "",
    ] if x)
    sep = "，" if t in ("Continuous", "Static") else " ⇒ "
    s = head + sep + (tail if tail else "（无动作）") + "。"
    return s


# ============================================================ 核对提示
def cross_check(eff: dict, enums: dict, card_text: str) -> list[str]:
    hints = []
    if not card_text:
        return hints
    t_raw = node_raw(eff.get("Timing"))
    t = t_raw.split(".")[-1] if "." in t_raw else t_raw
    forced = eff.get("Forced", {}).get("v") if "Forced" in eff else None
    text = card_text.replace(" ", "")

    trigger_kw = {
        "EnterTrigger": ["进场", "进入", "放置"],
        "EnterTriggerOther": ["进入", "进场"],
        "UncoverTrigger": ["现身"],
        "UncoverTriggerOther": ["现身"],
        "OnCardDied": ["死亡"],
        "OnTurnStarted": ["准备步骤", "开始步骤"],
        "OnTurnEnded": ["结束步骤", "回合结束"],
        "OnAreaWon": ["赢取"],
        "OnTapped": ["横置"],
        "OnDamaged": ["受到伤害", "受伤"],
        "OnDestroyed": ["消灭"],
        "OnSorceryCast": [],
        "CharacterActivated": ["行动", "激活"],
        "AttachmentActivated": ["行动", "激活"],
    }.get(t, [])
    if trigger_kw and not any(k in text for k in trigger_kw):
        hints.append(f"卡文没出现与时机『{timing_phrase(eff, enums)}』对应的字样（{ '/'.join(trigger_kw) }），确认时机是否写错")
    if forced is True and ("你可以" in text or "可选" in text):
        hints.append("`Forced=true` 但卡文写『你可以/可选』——强制与可选冲突")
    if forced is not True and "强制" in text and t not in ("Continuous", "Static"):
        hints.append("卡文写『强制』但 `Forced` 不是 true —— 会被排序窗整体放弃")

    target_node = eff.get("Target")
    tkind = ""
    if target_node and target_node.get("k") == "obj":
        tkind = node_raw(target_node["fields"].get("Kind"))
    if tkind.endswith(".None"):
        for an in eff.get("Actions", {}).get("items", []) if eff.get("Actions", {}).get("k") == "list" else []:
            args = [raw_of(x) for x in an["fields"].get("Args", {}).get("items", [])] if an.get("k") == "obj" and an["fields"].get("Args", {}).get("k") == "list" else []
            if "目标" in args:
                hints.append("`Target.Kind=None` 但动作参数里引用了『目标』——结算时目标必为空，该动作会失效")
                break
    if "敌方" in text and "事件卡阵营" not in text:
        has_enemy = "EventCardRelation" in eff
        if target_node and target_node.get("k") == "obj":
            has_enemy = has_enemy or any(raw_of(x).endswith(".Enemy")
                                         for x in (target_node["fields"].get("Restrictions", {}).get("items", [])
                                                   if target_node["fields"].get("Restrictions", {}).get("k") == "list" else []))
        _acts = eff.get("Actions")
        if _acts and _acts.get("k") == "list":
            for _a in _acts["items"]:
                if _a.get("k") != "obj":
                    continue
                _args = [raw_of(x) for x in _a["fields"].get("Args", {}).get("items", [])] \
                    if _a["fields"].get("Args", {}).get("k") == "list" else []
                if any(a in ("对手", "敌方", "目标玩家") for a in _args):
                    has_enemy = True   # 「敌方」由动作参数（对手/目标玩家）承载
        if not has_enemy:
            hints.append("卡文写『敌方』但脚本既没有 `EventCardRelation=\"敌方\"` 也没有敌方目标限制（启发式，可能误报）")
    if "本地区" in text:
        has_local = ("IsLocalZone" in eff
                     or (eff.get("AuraLocalZoneOnly", {}).get("v") if "AuraLocalZoneOnly" in eff else False)
                     or (eff.get("EventCardSameAreaAsSelf", {}).get("v") if "EventCardSameAreaAsSelf" in eff else False)
                     or (eff.get("EventCardIsAttachHost", {}).get("v") if "EventCardIsAttachHost" in eff else False)
                     or ("本地区" in raw_of(eff.get("ContinuousPrereq")) if "ContinuousPrereq" in eff else False)
                     or (raw_of(eff.get("PrereqSpec", {})).find("LocalArea") >= 0 if "PrereqSpec" in eff else False))
        targets = [target_node["fields"]] if target_node and target_node.get("k") == "obj" else []
        action_lists = [eff["Actions"]] if eff.get("Actions", {}).get("k") == "list" else []
        modes_node = eff.get("Modes")
        if modes_node and modes_node.get("k") == "list":
            for mo in modes_node["items"]:
                if mo.get("k") != "obj":
                    continue
                t2 = mo["fields"].get("Target")
                if t2 and t2.get("k") == "obj":
                    targets.append(t2["fields"])
                a2 = mo["fields"].get("Actions")
                if a2 and a2.get("k") == "list":
                    action_lists.append(a2)
        for tf in targets:
            if any(raw_of(x).endswith(".LocalZone")
                   for x in (tf.get("Restrictions", {}).get("items", []) if tf.get("Restrictions", {}).get("k") == "list" else [])):
                has_local = True
            mm = raw_of(tf.get("MassMode")) if "MassMode" in tf else ""
            if mm.endswith(".AllInArea") and not (tf.get("AllAreas", {}).get("v") if "AllAreas" in tf else False):
                has_local = True   # 群体缺省作用于"本次结算的目标地区"（多为来源所在地区）
        for alist in action_lists:
            for an in alist["items"]:
                if an.get("k") != "obj":
                    continue
                args = [raw_of(x) for x in an["fields"].get("Args", {}).get("items", [])] \
                    if an["fields"].get("Args", {}).get("k") == "list" else []
                if any("本地区" in a for a in args):
                    has_local = True
                verb = raw_of(an["fields"].get("Verb")).split(".")[-1]
                if verb == "Search" and len(args) > 1 and args[1] in ("进场", "暗藏进场"):
                    has_local = True   # 检索去向"进场"= 本次结算的目标地区
                if verb in ("PlaceToken", "PlaceCounter") and len(args) < 4:
                    has_local = True   # 缺省落点＝事件/来源所在地区
        if not has_local:
            hints.append("卡文写『本地区』但脚本里没找到本地区约束"
                         "（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）")

    acts = eff.get("Actions")
    act_items = [x["fields"] for x in acts.get("items", []) if x.get("k") == "obj"] if acts and acts.get("k") == "list" else []
    modes = eff.get("Modes")
    if modes and modes.get("k") == "list":
        for mo in modes["items"]:
            if mo.get("k") == "obj":
                ma = mo["fields"].get("Actions")
                if ma and ma.get("k") == "list":
                    act_items += [x["fields"] for x in ma["items"] if x.get("k") == "obj"]
    if "然后" in text and len(act_items) >= 2:
        if not any(a.get("ThenDependent", {}).get("v") if "ThenDependent" in a else False for a in act_items):
            hints.append("卡文有『然后』但动作链里没有一个 `ThenDependent=true`"
                         "（纯顺序的『然后』也会命中；只有『前一步没做成则后面不该做』才算缺口）")
    if "若" in text and "若你如此做" not in text:
        gate_fields = ("Condition", "ContinuousPrereq", "PrereqSpec", "EventCardFilter",
                       "EventCardMustBeSelf", "EventFaceDownOnly", "EventCausedByEnemy",
                       "EventCardHasCounter", "OwnLethalStrikeOnly")
        has_cond = any(k in eff for k in gate_fields)
        has_pred = any("RequirePredicate" in a for a in act_items)
        if not has_cond and not has_pred:
            hints.append("卡文有『若…』但脚本既无 `Condition` 也无 `RequirePredicate` —— 前提可能没落地")
    return hints


# ============================================================ 输出 MD
FIELD_ORDER = [
    "EffectId", "Timing", "Forced", "Condition", "ActivateWindow", "ActivateCondition",
    "Scope", "Duration", "ContinuousPrereq", "ContinuousEffect", "ContinuousGrants",
    "StaticEffects", "PrereqSpec", "Restrictions", "EventCardFilter", "EventCardRelation",
    "EventCardSameAreaAsSelf", "EventCardMustBeSelf", "EventCardExcludeSelf",
    "EventFaceDownOnly", "EventCausedByEnemy", "EventCardHasCounter",
    "TriggerCovertMode", "ObserveCrossMove", "ObserveCrossAreaMove", "OptionalPayCost",
    "SacrificeCost", "Cost", "CardCost", "ExtraCost", "Target", "Modes", "Actions",
    "PlayAreaSubCategory", "PlayTiming", "CardText", "FaqNote",
]


def render_field_table(eff: dict, enums: dict, card: dict) -> list[str]:
    lines = ["| 字段 | 脚本值 | 中文 |", "|---|---|---|"]
    skip = {"CardText", "FaqNote", "__form", "__expr", "__name", "__args"}
    keys = [k for k in FIELD_ORDER if k in eff and k not in skip]
    keys += [k for k in eff if k not in keys and k not in skip and not k.startswith("__")]
    for k in keys:
        node = eff[k]
        raw = norm(raw_of(node))
        if not raw and node.get("k") in ("str", "raw"):
            continue          # 空字符串/空表达式不占一行（否则满屏 `EventCardFilter | `` | `）
        limit = 160 if k in ("Modes", "Actions", "Target", "ContinuousGrants") else 240
        if len(raw) > limit:
            raw = raw[:limit] + " …"
        zh = describe_value(k, node, enums, card)
        if len(zh) > limit:
            zh = zh[:limit] + " …"
        zh = zh.replace("|", "\\|")
        raw = raw.replace("|", "\\|")
        lines.append(f"| `{k}` | `{raw}` | {zh} |")
    return lines


def read_tres_meta(pack: str) -> dict[str, dict]:
    """只取**标识性**字段（卡名 / 费用 / 防御 / 类别 / 子类别），不取任何效果文本。"""
    base = os.path.join(ROOT, "Cards", "Data", "PlayerCards", pack)
    meta = {}
    if not os.path.isdir(base):
        return meta
    cat_names = {1: "角色", 2: "事务", 4: "附属", 8: "任务", 16: "地区", 32: "指示物"}
    for f in os.listdir(base):
        if not f.endswith(".tres"):
            continue
        txt = read(os.path.join(base, f))
        m = {}
        for key in ("CardName", "SubCardName"):
            mm = re.search(r"\b" + key + r'\s*=\s*"([^"]*)"', txt)
            if mm:
                m[key] = mm.group(1)
        for key in ("Cost", "Defense", "CategoryFlag"):
            mm = re.search(r"^" + key + r"\s*=\s*(-?\d+)$", txt, re.M)
            if mm:
                m[key] = int(mm.group(1))
        mm = re.search(r"SubCategories\s*=\s*Array\[String\]\(\[(.*?)\]\)", txt, re.S)
        if mm:
            m["SubCategories"] = [x.strip().strip('"') for x in split_top(mm.group(1)) if x.strip()]
        if "CategoryFlag" in m:
            m["Category"] = "、".join(n for b, n in cat_names.items() if m["CategoryFlag"] & b)
        meta[os.path.splitext(f)[0]] = m
    return meta


def card_meta_line(m: dict) -> str:
    bits = []
    if m.get("Category"):
        bits.append(m["Category"])
    if m.get("SubCategories"):
        bits.append("·".join(m["SubCategories"]))
    if "Cost" in m:
        bits.append(f"费用 {m['Cost']}")
    if "Defense" in m:
        bits.append(f"防御 {m['Defense']}")
    if m.get("SubCardName"):
        bits.append(f"子卡名「{m['SubCardName']}」")
    return " / ".join(bits)


def render_pack(pack: str) -> tuple[str, dict]:
    enum_dir = build_enums()
    base = os.path.join(ROOT, "Cards", "Effects", "PlayerCards", pack)
    if not os.path.isdir(base):
        raise SystemExit(f"找不到卡包目录：{base}")
    files = sorted(f for f in os.listdir(base) if f.endswith(".cs"))
    cards = [parse_card_file(os.path.join(base, f)) for f in files]
    cards = [c for c in cards if c["effects"]]
    meta = read_tres_meta(pack)

    total_eff = sum(len(c["effects"]) for c in cards)
    # 覆盖检查：脚本 ↔ 卡数据（.tres）。缺一边都说明"这张卡在游戏里没有效果"或"脚本没有对应卡"
    tres_dir = os.path.join(ROOT, "Cards", "Data", "PlayerCards", pack)
    tres = set()
    if os.path.isdir(tres_dir):
        tres = {os.path.splitext(f)[0] for f in os.listdir(tres_dir) if f.endswith(".tres")}
    scripted = {c["id"] for c in cards}
    missing_script = sorted(tres - scripted)
    orphan_script = sorted(scripted - tres)
    out = []
    out.append(f"# {pack} 卡包 · 效果脚本反向翻译（脚本口径）")
    out.append("")
    out.append("> **这份文档是怎么来的**：只读 `Cards/Effects/PlayerCards/" + pack + "/*.cs` 的 `EffectData` **字段**，")
    out.append("> 加上引擎枚举（`EffectAction.cs` / `EffectData.cs` / `Enums.cs` / `TargetRule.cs`）的中文注释，")
    out.append("> **不读取 `.tres` 卡文**。每节末尾的『脚本内嵌 CardText / FaqNote』只作**对照**贴出，不参与释义。")
    out.append(">")
    out.append(f"> 生成器：`工具/效果脚本反向翻译.py --pack {pack}`　｜　{len(cards)} 个文件 / {total_eff} 条效果。")
    out.append(f"> 覆盖：卡数据 `Cards/Data/PlayerCards/{pack}` 共 {len(tres)} 张 tres，"
               f"脚本 {len(scripted)} 个；"
               + (f"**有卡无脚本：{'、'.join(missing_script)}**；" if missing_script else "无『有卡无脚本』；")
               + (f"**有脚本无卡：{'、'.join(orphan_script)}**（`ZH…` 前缀是转变面投影，属正常）"
                  if orphan_script else "无『有脚本无卡』。"))
    out.append("> 释义是**模板拼装**的（保真优先、可读第二）；拿不准时以同一段的『字段事实』表为准。")
    out.append("")
    out.append("## 怎么读")
    out.append("")
    out.append("每条效果三块：")
    out.append("")
    out.append("1. **脚本口径中文** —— 把字段拼成一句话（先看这个）；")
    out.append("2. **字段事实** —— 逐字段原值 + 中文释义（有疑问以这里为准）；")
    out.append("3. **对照与提示** —— 脚本内嵌 `CardText` / `FaqNote`（仅对照，不作依据）＋ 启发式可疑点。")
    out.append("")
    out.append("符号：`⇒` 前＝什么时候发生，后＝发生什么；`｜` 分隔目标条件；"
               "`〔 〕`＝动作级修饰（可选 / 『然后』从属 / 前置谓词）；"
               "`门禁`＝事件卡必须满足的条件；`声明`＝持续、光环、自检这类非动作语义。")
    out.append("")

    # 总览
    out.append("## 总览")
    out.append("")
    out.append("| # | 卡（脚本 ID） | 卡名 | 效果条数 | 时机构成 |")
    out.append("|---|---|---|---|---|")
    for i, c in enumerate(cards, 1):
        times = []
        for e in c["effects"]:
            if e.get("__form") == "Keyword":
                times.append("关键词")
                continue
            t = node_raw(e.get("Timing"))
            if t:
                times.append(enum_zh(enum_dir, "EffectTiming", t).split("（")[0])
        from collections import Counter
        cnt = Counter(times)
        comp = "、".join(f"{k}×{v}" if v > 1 else k for k, v in cnt.items()) or "—"
        nm = meta.get(c["id"], {}).get("CardName", "")
        out.append(f"| {i} | `{c['id']}` | {nm} | {len(c['effects'])} | {comp} |")
    out.append("")

    for c in cards:
        nm = meta.get(c["id"], {}).get("CardName", "")
        out.append(f"## `{c['id']}`" + (f" · {nm}" if nm else ""))
        out.append("")
        line = f"`{c['file']}`"
        mline = card_meta_line(meta.get(c["id"], {}))
        if mline:
            line += f"　｜　{mline}"
        out.append(line)
        out.append("")
        if c["card_level"]:
            out.append("**卡级声明**：" + "；".join(
                f"`{k}` = {describe_value(k, v, enum_dir, c) or raw_of(v)}" for k, v in c["card_level"].items()))
            out.append("")
        gaps = [re.sub(r"^[/\s*·]+", "", s).strip() for s in re.split(r"[。\n]", c.get("summary_doc", ""))]

        def is_gap(s: str) -> bool:
            """只认作者**显式**说的缺口；『卡文未写…』这类规则说明不算。"""
            if not s or "卡文" in s:
                return False
            return any(w in s for w in ("待评估", "未实现", "尚未", "未接", "本文件",
                                        "缺通道", "缺前提", "缺时机", "缺原语", "缺两件事",
                                        "⬜", "未写，缺", "未写**，缺"))

        gaps = [s for s in gaps if is_gap(s)]
        for i, e in enumerate(c["effects"], 1):
            form = e.get("__form")
            if form == "Keyword":
                kw = e.get("__name", "")
                zh = KEYWORD_ZH.get(kw, kw)
                eid = raw_of(e.get("EffectId")) if "EffectId" in e else ""
                out.append(f"### {i}. 关键词「{zh}」" + (f"　`{eid}`" if eid else ""))
                out.append("")
                args = e.get("__args") or []
                out.append(f"- **来源**：`KeywordEffects.{kw}({', '.join(args)})`")
                note = KEYWORD_NOTE.get(kw, "")
                if note:
                    out.append(f"- **语义**：{note}")
                if args:
                    out.append(f"- **参数**：{'，'.join(args)}")
                if e.get("CardText"):
                    out.append(f"- **脚本内嵌卡文（仅对照）**：{raw_of(e['CardText'])}")
                out.append("")
                continue
            eid = raw_of(e.get("EffectId")) if "EffectId" in e else e.get("__expr", "（未命名）")
            head = eid if eid else f"效果{i}"
            out.append(f"### {i}. `{head}`")
            out.append("")
            if form in ("Keyword或工厂方法", "表达式"):
                out.append(f"- **形态**：{form}　`{e.get('__expr','')}`（**未能展开**：不是 `new EffectData`，"
                           "请人工看源码）")
                out.append("")
                continue
            out.append(f"**脚本口径中文**：{effect_sentence(e, enum_dir, c)}")
            out.append("")
            out.extend(render_field_table(e, enum_dir, c))
            out.append("")
            card_text = raw_of(e.get("CardText")) if "CardText" in e else ""
            if card_text:
                out.append(f"**脚本内嵌 CardText（仅对照，不作依据）**：{card_text}")
                out.append("")
                hints = cross_check(e, enum_dir, card_text)
                if hints:
                    out.append("**核对提示（启发式，仅供定位）**：")
                    for h in hints:
                        out.append(f"- {h}")
                    out.append("")
            if e.get("FaqNote"):
                out.append(f"**脚本内 FaqNote（仅对照）**：{raw_of(e['FaqNote'])}")
                out.append("")
        if gaps:
            out.append("> **脚本注释自述的缺口**（作者在文件头写的，未逐条核）：")
            for g in gaps[:6]:
                out.append(f"> - {g.strip()}")
            out.append("")
    # 附录：本文档实际用到的动词 / 时机
    from collections import Counter
    vc, tc = Counter(), Counter()
    for c in cards:
        for e in c["effects"]:
            t = node_raw(e.get("Timing"))
            if t:
                tc[t.split(".")[-1]] += 1
            holders = [e.get("Actions")]
            modes = e.get("Modes")
            if modes and modes.get("k") == "list":
                holders += [m["fields"].get("Actions") for m in modes["items"] if m.get("k") == "obj"]
            for h in holders:
                if h and h.get("k") == "list":
                    for it in h["items"]:
                        if it.get("k") == "obj":
                            v = node_raw(it["fields"].get("Verb"))
                            if v:
                                vc[v.split(".")[-1]] += 1
    out.append("## 附录：本文档用到的时机与动作")
    out.append("")
    out.append("| 时机（EffectTiming） | 中文 | 次数 |")
    out.append("|---|---|---|")
    for k, n in tc.most_common():
        out.append(f"| `{k}` | {enum_zh(enum_dir, 'EffectTiming', 'EffectTiming.' + k)} | {n} |")
    out.append("")
    out.append("| 动作（ActionVerb） | 中文 | 次数 |")
    out.append("|---|---|---|")
    for k, n in vc.most_common():
        out.append(f"| `{k}` | {enum_zh(enum_dir, 'ActionVerb', 'ActionVerb.' + k)} | {n} |")
    out.append("")

    return "\n".join(out) + "\n", {"cards": cards, "enums": enum_dir}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pack", default="JZ")
    ap.add_argument("--out", default="")
    ap.add_argument("--json", default="")
    args = ap.parse_args()

    md, data = render_pack(args.pack)
    out_path = args.out or os.path.join(ROOT, "文档", "进度与核查", f"{args.pack}卡包脚本反向翻译.md")
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(md)

    if args.json:
        def plain(o):
            return o
        with open(args.json, "w", encoding="utf-8", newline="\n") as f:
            json.dump({"cards": data["cards"]}, f, ensure_ascii=False, indent=1, default=plain)

    n_cards = len(data["cards"])
    n_eff = sum(len(c["effects"]) for c in data["cards"])
    print(f"[OK] {args.pack}: {n_cards} 文件 / {n_eff} 条效果 → {out_path}")
    print(f"     行数 {md.count(chr(10)) + 1}")


if __name__ == "__main__":
    main()
