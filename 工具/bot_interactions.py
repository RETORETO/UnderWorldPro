"""组合初筛。保留效果和模式，候选只表示待检验的触发或资源关系。"""
from collections import Counter, defaultdict, deque
from dataclasses import dataclass
import re

import bot_batch as b

LIMITS = {"双卡": 150, "三卡": 50, "循环": 20}
# 来源动作 → 可能观察它的时机。规则刻意保持白名单，未知动词不推断。
EVENTS = {
    "SacrificeChoice": ("OnCardDied", "OnCardLeft"),
    "Flicker": ("EnterTrigger", "EnterTriggerOther"),
    "GenerateToken": ("EnterTriggerOther",),
    "SecretDuel": ("OnSecretDuelEnded", "OnSecretDuelWon", "OnFirstSecretDuelEnded"),
    "Seal": ("OnSealed", "OnSealedOther"),
    "DealDamage": ("OnDamaged",),
    "Discard": ("OnDiscard", "OnEnterGraveyard"),
    "MillTopToGraveyard": ("OnEnterGraveyard", "OnDeckCardsEnteredGraveyard"),
    "Draw": ("OnDraw",), "DrawFromBottom": ("OnDraw",),
    "InvokeCoreAbility": ("CoreAbility", "OnCoreAbilityInvoked"),
    "PlaceCounter": ("OnMarkerPlaced",),
    "Move": ("OnMove", "OnMoveOther"),
    "Tap": ("OnTapped",),
    "Inspect": ("OnInspected",),
    "Uncover": ("UncoverTrigger", "UncoverTriggerOther"),
    "Latent": ("OnLatent",),
    "Attach": ("OnAttached",),
    "DrinkBlood": ("OnAttached",),
    "ReattachTarget": ("OnAttached",),
}
# 基分反映规则出错的后果，不能解释为出错概率。
RISKS = {
    "OnCardDied": (9, "死亡", "区分死亡前监听和离场后的对象版本，核对牺牲顺序"),
    "OnDestroyed": (8, "消灭", "用牺牲替换消灭，比较监听次数"),
    "OnCardLeft": (7, "离场", "比较离场和换区，按旧地区核对"),
    "OnLeaveGraveyard": (10, "离墓", "记录每次真实离墓，移出再放回后旧目标应失效"),
    "OnEnterGraveyard": (8, "入墓", "改变进入墓地的来源区，核对触发次数"),
    "OnDeckCardsEnteredGraveyard": (8, "牌库入墓", "比较单张和同批多张的触发次数"),
    "EnterTrigger": (9, "重新进场", "核对入场对象及新版本，比较现身和直接进场"),
    "EnterTriggerOther": (7, "其他进场", "对照自己和他人进场，核对阵营、地区和次数"),
    "OnSecretDuelEnded": (8, "对抗结束", "核对展示、归还和置入手牌顺序"),
    "OnSecretDuelWon": (8, "对抗获胜", "对照胜负，核对实际收益及展示牌去向"),
    "OnFirstSecretDuelEnded": (7, "首次对抗", "同回合重复对抗，核对仅首次触发"),
    "OnSealed": (8, "封印自身", "查被封印对象和宿主，结算前更换宿主"),
    "OnSealedOther": (8, "封印其他", "改变封印宿主和归属，核对触发实例"),
    "OnDamaged": (9, "受伤", "比较防伤、存活和死亡，分别核伤害及后续创伤"),
    "OnTrauma": (8, "创伤", "对照普通伤害与创伤，核对次数"),
    "OnDiscard": (7, "弃牌", "区分主动弃牌、对手迫使和直接入墓"),
    "OnDraw": (6, "抓牌", "对照抓牌和置入手牌，核对实际次数"),
    "CoreAbility": (8, "核心调用", "响应期间换核，核对被调用的核心和次数"),
    "OnCoreAbilityInvoked": (8, "调用监听", "比较调用成功与失败后的监听"),
    "OnMarkerPlaced": (6, "放标志", "改变标志类别，核查批量和逐个放置"),
    "OnMove": (7, "移动", "对照移动与入场，核对原地区和目的地"),
    "OnMoveOther": (7, "其他移动", "对照自己和其他角色移动"),
    "OnTapped": (6, "横置", "重复横置，核对状态未变时的监听"),
    "OnInspected": (6, "检视", "比较真正检视和留空，核对对象"),
    "UncoverTrigger": (7, "现身", "比较现身与正面打出，核对费用和触发"),
    "UncoverTriggerOther": (7, "其他现身", "检查现身对象、阵营和地区"),
    "OnLatent": (6, "暗藏", "比较转为暗藏前后的实例与版本"),
    "OnAttached": (7, "结附", "替换宿主并移走旧宿主，核对结附状态"),
    "token": (10, "指示物支付", "确认种类及数量，少一份时不得部分扣除"),
    "discount": (10, "一次性降费", "首张合格牌用掉减费，复查下一张费用"),
    "counter": (9, "堆叠终止", "对照正常结算和终止，核对费用及后续监听"),
}
# 池导出没有把牺牲费用列为结算动作。单独维护已审过的费用，绝不从牌名猜测。
# 值为可支付的角色类别（* 表示任意角色指示物）和所需总数。
PAYMENTS = {
    "CQ027_5_GraveyardActionSacrificeThree": ("*", 3),
    "TK008_1_SacrificeThreeDestroyArea": ("邪教徒", 3),
    "BQ052_4_SacrificeThreeTentaclesToPlaceCore": ("触手", 3),
    "XG013_2_CostReduceForBellOrBlood": ("邪教徒", 1),
}
# 限本次覆盖的事务施放。角色或附属被置入场上并非可终止的施放。
SPELL_COUNTERS = {"WM008", "XQ004", "BH002"}

# Effects/Modes/*/Effect 和 EachPlayerItems 不在平铺导出中。按脚本逐项校过，
# 只用于发现候选，若实扫将来直接给出这些动作，不再静默使用此表。
NESTED = {
    "CQ028_PickTwo": [
        ("None", (("MillTopToGraveyard", "6"),)), ("Graveyard", (("PutToArea", "正面"),)),
        ("Character", (("Gain", "防御,-1,目标"),)), ("None", (("Draw", "1"),))],
    "BQ050_4_DamageCharacterAndDestroyEnemyCouncilAttachment": [
        ("Character", (("DealDamage", "1"),)), ("Attachment", (("Destroy", ""),))],
    "XG019_2_SelectAreaThenModes": [
        ("Covert", (("Destroy", "槽2"), ("Destroy", "槽3"))),
        ("Area", (("GenerateToken", "TK003_jingcha,2,目标地区"),))],
    "WM084_1_EachPlayerPickOneOrMore": [
        ("Attachment", (("Sacrifice", "目标"), ("Draw", "1"))),
        ("Character", (("Tap", "目标"), ("MoveToZone", "目标,资产区,正面"))),
        ("Graveyard", (("Curb", "2,自己,精确"), ("Bounce", "目标")))],
}


@dataclass(frozen=True)
class Mode:
    code: str
    effect: str
    index: int
    timing: str
    target: str
    actions: tuple  # (动词, 契约动作参数) 按执行顺序保留
    zones: str = ""
    condition: str = ""
    only_self: bool = False
    excludes_self: bool = False
    origin: str = "printed"

    @property
    def key(self):
        return f"{self.code}/{self.effect}#{self.index}"


def catalog(pool, index):
    """玩家牌与转变面取实扫模式。秘社与动作参数从同版本规则索引补充。"""
    cards = {c["Code"]: c for c in pool["Cards"] + pool["Forms"]}
    nodes = {}
    steps = defaultdict(dict)
    for row in index:
        code, eid = row["cardUid"], row["effectId"]
        if row["source"] == "council":
            cards.setdefault(code, dict(Code=code, Kind="council", Category="Council", Name=code))
        if row["kind"] == "ability":
            b.require(eid not in nodes, f"效果编号重复 {eid}")
            nodes[eid] = row
        elif row["kind"] == "action":
            m = re.search(r"(?:/Modes/(\d+))?/Actions/(\d+)$", row["nodeId"])
            b.require(m, "无法识别动作路径 " + row["nodeId"])
            slot = steps[eid, int(m[1] or 0)]
            # 部分卡同时导出默认动作和模式 0，两者相同才允许合并。
            args = next((s[5:] for s in row["fields"].split(";") if s.startswith("Args=")), "")
            step = (row["verbs"], args)
            b.require(slot.setdefault(int(m[2]), step) == step, "动作序号冲突 " + row["nodeId"])

    modes = []
    for c in pool["Cards"] + pool["Forms"]:
        for e in c["Effects"]:
            eid = e["Id"]
            node = nodes.pop(eid, None)
            b.require((node and node["cardUid"] == (c.get("Original") or c["Code"])
                       and node["timing"] == e["Timing"]) or (not node and e["Origin"] == "death"),
                      "实扫与规则索引不一致 " + eid)
            if eid in NESTED:
                b.require(all(not m["Actions"] for m in e["Modes"]) and
                          len(e["Modes"]) == (1 if eid.startswith("WM084_") else len(NESTED[eid])),
                          "子效果结构已变，复查嵌套模式 " + eid)
                for i, (target, actions) in enumerate(NESTED[eid]):
                    modes.append(Mode(c["Code"], eid, i, e["Timing"], target, actions,
                                      "/".join(e["Zones"]), e["Predicate"] or "", origin="专项映射"))
                continue
            for m in e["Modes"]:
                slot = steps.pop((eid, m["Index"]), {})
                actions = tuple(slot.get(i, (v, "")) for i, v in enumerate(m["Actions"]))
                b.require([a for a, _ in actions] == m["Actions"] and (not node or len(slot) == len(actions)),
                          "模式动作与索引不一致 " + eid)
                modes.append(Mode(c["Code"], eid, m["Index"], e["Timing"], m["Target"] or "None", actions,
                                  "/".join(e["Zones"]), e["Predicate"] or "", e["EventCardMustBeSelf"],
                                  e["EventCardExcludeSelf"], e["Origin"]))
    for eid, row in nodes.items():
        b.require(row["source"] == "council", "卡池遗漏效果 " + eid)
        for i in sorted(j for key, j in steps if key == eid) or [0]:
            slot = steps.pop((eid, i), {})
            modes.append(Mode(row["cardUid"], eid, i, row["timing"], "待查",
                              tuple(slot[j] for j in sorted(slot)), "CouncilZone", row["fields"], origin="council"))
    b.require(not steps and len({m.key for m in modes}) == len(modes), "存在孤立动作或重复模式")
    return cards, sorted(modes, key=lambda m: m.key)


@dataclass(frozen=True)
class Edge:
    src: Mode
    dst: Mode
    event: str
    action: str

    @property
    def key(self):
        return f"{self.src.key} → {self.action}/{self.event} → {self.dst.key}"

    @property
    def score(self):
        return (RISKS[self.event][0] + 2 * int("Graveyard" in (self.src.target, self.dst.target))
                + int(len(self.src.actions) > 1) + int(len(self.dst.actions) > 1)
                + int(self.src.origin != "printed" or self.dst.origin != "printed")
                + int(self.dst.only_self or self.dst.excludes_self))


def events(m, verb, args):
    if verb == "Uncover" and args == "自身":
        return ("UncoverTriggerOther",)
    if verb == "Latent" and m.target != "Character" and "本方角色" not in args:
        return ()
    if verb == "Move" and ("自身" in args or "核心" in args or not args):
        return ("OnMoveOther",)
    if verb == "Attach" and "秘社" in args:
        return ()
    if verb == "DealDamage" and "创伤" in args:
        return ("OnTrauma",)
    if verb == "SacrificeChoice" and "角色" not in args:
        return ()
    if verb == "Destroy":
        if m.target == "Covert":
            return ("OnDestroyed", "OnCardLeft")
        if m.target in ("Attachment", "Asset"):
            return ("OnCardLeft",)
        return ("OnCardDied", "OnCardLeft")
    if verb == "MoveToZone":
        result = []
        if "墓地" in args or m.target == "Graveyard" or "Graveyard" in m.zones or "死亡" in args:
            result.append("OnLeaveGraveyard")
        if ",争夺区,正面" in args:
            result.append("EnterTriggerOther")
            if args.startswith("目标,") and not m.only_self:
                result.append("EnterTrigger")
        return result
    if verb in ("PutToArea", "UnsealToArea", "PlaceHandCardToArea"):
        result = [] if "暗藏" in args else ["EnterTrigger", "EnterTriggerOther"]
        grave = m.target == "Graveyard" or m.code in ("JC092", "JC133", "BQ089")
        return result + (["OnLeaveGraveyard"] if grave else [])
    if verb == "Seal" and args.startswith("墓地"):
        return (*EVENTS[verb], "OnLeaveGraveyard")
    if m.target == "Graveyard" and verb in ("Bounce", "Seal"):
        return (*EVENTS.get(verb, ()), "OnLeaveGraveyard")
    if verb == "Flicker" and m.target != "Character":
        return ("EnterTriggerOther",)
    return EVENTS.get(verb, ())


def eligible(src, dst, cards, event, verb, args):
    card = cards[dst.code]
    if event == "OnEnterGraveyard":
        if dst.code in ("JZ007", "WM055"):  # 宿主闪烁、事务结算均不能以弃牌/磨牌代替
            return False
        if dst.code == "BQ077" and verb != "MillTopToGraveyard":
            return False
    if event == "OnCardDied" and dst.code == "JZ010":
        return False  # 要求伯劳本人的袭击
    if event == "OnCardLeft" and src.target in ("Covert", "Attachment", "Asset"):
        return False
    if event == "OnAttached" and dst.code == "BQ041" and verb != "DrinkBlood":
        return False
    if event == "UncoverTrigger":
        trait = {"WM064": "罪犯", "BQ037": "吸血鬼"}.get(src.code)
        if trait and trait not in card["Traits"]:
            return False
    if event == "EnterTrigger":
        if card["Category"] not in ("Character", "CharacterOrAttachment") or card["Kind"] != "main":
            return False
        traits = set(card.get("Traits", []))
        if src.code == "BQ082" and "学者" in traits:
            return False
        if src.code == "BQ085" and "食尸鬼" not in traits:
            return False
        if src.code == "JZ014" and "仙灵" not in traits:
            return False
        if src.code == "JZ001" and "法师" not in traits:
            return False
        if src.code == "CQ009" and (card["Cost"] > 3 or not traits.intersection({"吸血鬼", "法师", "魔宠"})):
            return False
        if src.code == "BQ089" and card["Cost"] > 5:
            return False
        if src.code == "CQ028" and card["Cost"] > 2:
            return False
    if event == "OnMarkerPlaced":
        kind = args.split(",")[0]
        if dst.code == "BH029":
            return kind in ("锁定标志", "锁定标记")
        # 威名、声望与计划推进不由普通 PlaceCounter 产生。
        return dst.code in ("CQ023", "WM031") and kind not in ("名誉点", "暴露", "隐秘") and "自身" not in args
    if event == "OnLeaveGraveyard" and src.code in ("BQ017", "BQ061", "WM033", "WM086"):
        return False
    if event == "OnDiscard" and "自己" in args and "Enemy" in dst.condition:
        return False
    if event == "EnterTriggerOther":
        # 以上进场来源不产生圣甲虫产业附属。用指示物模板时可以直接查类别。
        if dst.code in ("BQ076", "BQ080", "BQ093"):
            return False
        entrant = None
        if verb == "GenerateToken":
            entrant = cards[args.split("_")[0]]
            if entrant["Category"] != "TokenCharacter" or dst.code in ("BH033", "LC002", "BQ056", "CQ029"):
                return False
        elif args.startswith("自身,") or (verb == "Flicker" and src.target == "None" and src.code != "BH054"):
            entrant = cards[src.code]
        if entrant:
            if "Character" not in entrant["Category"] or (dst.code == "LC002" and entrant["Cost"] < 5):
                return False
            if dst.code == "BQ056" and entrant["Kind"] != "core":
                return False
            need = {"XG013": "邪教徒", "WM060": "罪犯", "XQ005": "法师", "BQ008": "法师",
                    "BQ037": "吸血鬼", "BQ004": "梦境", "JZ071": "式神"}.get(dst.code)
            if need and need not in entrant["Traits"]:
                return False
            if dst.code == "JZ003" and "人类" in entrant["Traits"]:
                return False
    return True


def discounted(card, args):
    if not args.startswith("费用减少,") or "一次性" not in args:
        return False
    for condition in args.split(",")[2].split("|"):
        if condition == "有域图标" and set(card["Domains"]) - {"-1"}:
            return True
        if condition == "域:血" and "Blood" in card["Domains"]:
            return True
        if condition.startswith("子类别:") and condition[4:] in card["Traits"]:
            return True
        if condition.removeprefix("组织:") == card["Organization"] and card["Organization"]:
            return True
    return False


def relationships(cards, modes):
    listeners = defaultdict(list)
    for mode in modes:
        listeners[mode.timing].append(mode)
    pay = [m for m in modes if m.effect in PAYMENTS]
    counters = [m for m in modes if m.code in SPELL_COUNTERS and any(a == "TerminateStackPlay" for a, _ in m.actions)]
    for src in modes:
        if src.effect in PAYMENTS:
            kind, count = PAYMENTS[src.effect]
            for dst in listeners["OnCardDied"]:
                if dst.code == src.code or dst.code == "JZ010":
                    continue
                if dst.only_self and kind != "*" and kind not in cards[dst.code]["Traits"]:
                    continue
                yield Edge(src, dst, "OnCardDied", f"牺牲费用({kind}×{count})")
        if src.timing == "OnSorceryCast":
            for dst in counters:
                if src.code != dst.code:
                    yield Edge(src, dst, "counter", "OnSorceryCast")
        for i, (verb, args) in enumerate(src.actions):
            action = f"{i}.{verb}"
            for event in events(src, verb, args):
                for dst in listeners[event]:
                    if not eligible(src, dst, cards, event, verb, args):
                        continue
                    if src.code == dst.code and (dst.excludes_self or src != dst):
                        continue  # 跨能力回路需要额外的桥接证据
                    if src == dst and (dst.only_self or event not in ("EnterTrigger", "OnDraw", "OnMarkerPlaced",
                                                                     "OnSecretDuelEnded", "OnSecretDuelWon")):
                        continue
                    yield Edge(src, dst, event, action)
            if verb == "GenerateToken":
                token = args.split("_")[0]
                for dst in pay:
                    kind, count = PAYMENTS[dst.effect]
                    if cards[token]["Category"] == "TokenCharacter" and (kind == "*" or kind in cards[token]["Traits"]):
                        yield Edge(src, dst, "token", f"{action}({token}，共需{count}份)")
            if verb == "Gain" and "费用减少" in args:
                for dst in listeners["OnSorceryCast"]:
                    card = cards[dst.code]
                    if discounted(card, args):
                        yield Edge(src, dst, "discount", action)


def short_cycles(edges):
    """只沿同一能力同一模式继续。终止边不是产生下一次触发的正边。"""
    graph = defaultdict(list)
    for edge in edges:
        # 消耗自身、转变、每回合首次的路径无法沿同一节点原样重启。
        if edge.event in ("counter", "OnFirstSecretDuelEnded"):
            continue
        if any(a in ("Sacrifice", "TransformCard") for a, _ in edge.src.actions):
            continue
        if edge.src.effect in ("XQ005_1_AllyMageEnterTapCharacter", "BQ031_2_OnAttachedDiscardEnemy"):
            continue
        graph[edge.src].append(edge)

    def walk(path):
        first, last = path[0].src, path[-1].dst
        if first == last:
            # 若必须牺牲“另一个”角色，复活同一具尸体不能令牺牲来源重新进场。
            if len(path) == 2 and any(e.event == "OnCardDied" and e.dst.code in ("JC124", "LC009")
                                      and any("另一个角色" in args for _, args in e.src.actions) for e in path):
                return
            yield path
        elif len(path) < 3 and first.code < last.code and all(e.src.code != last.code for e in path):
            for nxt in graph.get(last, ()):
                yield from walk((*path, nxt))

    for group in graph.values():
        for e in group:
            yield from walk((e,))


def disruptions(edges, modes):
    """针对一条候选关系改变一个因素。干扰作用于来源或目标，不拼接无关的第三张牌。"""
    counters = defaultdict(list)
    guards = defaultdict(list)
    for e in edges:
        if e.event == "counter":
            counters[e.src].append(e.dst)
    for m in modes:
        for verb, _ in m.actions:
            if verb == "PreventDamage" and m.code == "JC078":
                guards["OnDamaged"].append((m, "防伤", "先防止伤害，比较实际伤害与受伤触发"))
            if verb == "PreventDestructionUntilTurnEnd":
                guards["OnCardDied"].append((m, "保护", "满足保护前置后尝试消灭，比较离场与死亡触发"))
            if verb == "Flicker" and m.target == "Character" and m.code in ("JZ005", "BH054"):
                guards["换版"].append((m, "闪烁", "选定后使角色闪烁，检查旧目标及其他合法动作"))
    for edge in edges:
        if edge.event == "counter" or edge.src.code == edge.dst.code:
            continue
        options = [(m, "终止", "终止来源事务，分别核对支付、堆叠与后续触发") for m in counters[edge.src]]
        if edge.event == "OnDamaged" or (edge.event == "OnCardDied" and edge.action.endswith(".Destroy")):
            options.extend(guards[edge.event])
        if edge.src.target == "Character" and edge.event in ("OnDamaged", "OnCardDied", "OnTapped", "OnMove"):
            options.extend(guards["换版"])
        for guard, kind, check in options:
            if guard.code not in (edge.src.code, edge.dst.code):
                yield edge, guard, kind, check


# 已有回归的连接点，只用来排除重复线索。线索通常缺少完整启动组件。
KNOWN = {
    "TestVision_BQ015_MSJC010_WM004_WM002": ("愿景与貘组", {
        "WM002_3_EnterSecretDuel": "OnSecretDuelEnded", "WM004_1_FlickerAfterDuelIfYellow3": "EnterTrigger"}),
    "TestCultists_CQ012_CQ014_XG013_BQ047": ("召令与灭世魔", {
        "CQ014_2_TokensAcrossAreas": "token", "XG013_2_CostReduceForBellOrBlood": "discount"}),
    "TestGrave_CQ027_BQ085_JZ053": ("尸舞与骨根", {
        "CQ027_5_GraveyardActionSacrificeThree": "OnCardDied", "BQ085_2_ReturnGhoulOnFriendlyDeath": "OnLeaveGraveyard",
        "JZ053_2_RaiseZombieWhenCharacterLeavesGrave": "token"}),
}


def known_loop(path):
    if any(e.src.index != 0 for e in path):
        return ""
    actual = {e.src.effect: e.event for e in path}
    return next((method for method, (_, expected) in KNOWN.items() if expected == actual), "")


@dataclass(frozen=True)
class Candidate:
    kind: str
    codes: tuple
    group: str
    score: int
    path: str
    check: str
    prior: str = ""

    @property
    def key(self):
        return tuple(sorted(self.codes))


def candidates(edges, modes, existing):
    for e in edges:
        if e.src.code != e.dst.code:
            codes = (e.src.code, e.dst.code)
            _, label, check = RISKS[e.event]
            yield Candidate("双卡", codes, label, e.score, e.key, check, existing.get(tuple(sorted(codes)), ""))
    for e, guard, kind, check in disruptions(edges, modes):
        codes = (e.src.code, e.dst.code, guard.code)
        yield Candidate("三卡", codes, kind + "·" + RISKS[e.event][1], e.score + 2,
                        f"{e.key} | {kind} {guard.key}", check, existing.get(tuple(sorted(codes)), ""))
    for path in short_cycles(edges):
        codes = tuple(e.src.code for e in path)
        events = sorted(RISKS[e.event][1] for e in path)
        score = max(e.score for e in path) + 4 + (3 - len(path)) * 3
        yield Candidate("循环", codes, "＋".join(events), score, " | ".join(e.key for e in path),
                        "逐步核对合法目标、费用、牌库及版本。尝试重启，再打断一环。记录每轮净变化和停止点",
                        known_loop(path))


def shortlist(rows, limit):
    """先按牌号去重，再轮换机制和来源。固定牌号下不同路径仍在原始明细中。"""
    best = {}
    for row in rows:
        if not row.prior:
            old = best.get(row.key)
            if not old or (-row.score, row.path) < (-old.score, old.path):
                best[row.key] = row
    by_group = defaultdict(list)
    for row in sorted(best.values(), key=lambda c: (-c.score, c.path)):
        by_group[row.group.split("·")[0]].append(row)
    picked, counts, coverage = [], Counter(), Counter()
    groups = deque(by_group.values())
    while groups and len(picked) < limit:
        group = groups.popleft()
        choice = min(group, key=lambda r: (coverage[r.group], sum(counts[c] for c in r.codes) - r.score,
                                           max(counts[c] for c in r.codes), -r.score, r.path))
        group.remove(choice)
        picked.append(choice)
        counts.update(choice.codes)
        coverage[choice.group] += 1
        if group:
            groups.append(group)
    return picked
