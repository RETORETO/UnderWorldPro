"""逐效果匹配已执行的实卡用例。把正向变化、规则允许的无变化、证据不足分开。"""
import json
from pathlib import Path

from bot_action_evidence import action_rows

CASES = json.loads(Path(__file__).with_name("bot-result-cases.json").read_text(encoding="utf-8-sig"))
POSITIVE = "正向结果"
NOOP = "合法空操作"
BLOCKED = "支付阻止"
STALE = "宿主失效"
UNKNOWN = "待核"
PREDICTIONS = {"JZ030": 1, "JZ067": 2, "WM001": 1, "WM052": 1, "XG023": 1}
CONTROLS = {k: NOOP for k in ("BQ034", "BQ044", "BQ048", "BQ053", "BQ117", "CQ021", "JC040", "WM045", "XG033")}
CONTROLS.update(BQ041=BLOCKED, JZ041=STALE)


def required_suites():
    return {method.split(".")[0] for cases in CASES.values() for refs in cases.values() for method in refs}


def fixed_ok(refs, tests):
    for key in refs:
        rows = tests.get(tuple(key.split(".")))
        if not rows or not all(result[0] == "passed" for result in rows):
            return False
    return bool(refs)


def passive_evidence(passive, tests):
    for row in passive:
        refs = CASES["持续"].get(row["效果"], [])
        # 历史生命周期用例保留原口径。区域枚举、只读模板或同牌的其他用例均不替代实卡。
        row["逐卡用例"] = " | ".join(refs)
        row["实卡专项通过"] = int(fixed_ok(refs, tests))
        row["实卡验证通过"] = int(bool(row["实卡生效及撤销"] or row["实卡专项通过"]))


def classify(e):
    """只读一次结算里的差量和裁判计数。不能以别的局或后续同名触发补齐。"""
    effect, code, me = e.get("EffectId"), e.get("CardUid"), e.get("Seat")
    trace, result = e.get("Resolution") or {}, e.get("MatchedOutcome")
    parts = trace.get("ActionChanges") or []
    if (effect not in CASES["动作"] or code != effect.split("_")[0] or me not in (1, 2)
            or result not in ("Succeeded", "Incomplete") or not parts
            or any(p.get("Effect") != effect or not isinstance(p.get("Facts"), dict)
                   or any(type(n) is not int for n in p["Facts"].values()) for p in parts)
            or any(r["结果"] == "无效" for r in action_rows(e))):
        return UNKNOWN, "缺同源派发或结算记录"
    steps = {p["Verb"]: p for p in parts}
    target = e.get("TargetUid")
    foe = 3 - me

    def changes(verb):
        return steps.get(verb, {}).get("Changes", [])

    def facts(verb):
        return steps.get(verb, {}).get("Facts") or {}

    def delta(verb, field, uid=None):
        return sum(int(c["To"] or 0) - int(c["From"] or 0) for c in changes(verb)
                   if c["Field"] == field and (uid is None or c["Uid"] == uid))

    def moved(verb, start, end):
        return {c["Uid"] for c in changes(verb) if c["Field"] == "zone" and c["From"] in start and c["To"] == end}

    def replies(kind, seat, key=effect):
        return [q["SelectedUid"] for q in e["Choices"] if q["Kind"] == kind and q["Seat"] == seat
                and q["Effect"] == key and q["Accepted"] and not q["Cancelled"]]

    def power_change(verb, area=None):
        return delta(verb, f"power{me}", area) - delta(verb, f"power{foe}", area)

    def proven(detail):
        return (POSITIVE, detail) if result == "Succeeded" else (UNKNOWN, "结算未成功")

    field = {"AreaZone", "AttachedZone"}
    if code in PREDICTIONS:
        p = facts("Predict")
        n = PREDICTIONS[code]
        if (p.get("requests") == 1 and p.get("count") == n and p.get("orderMatched") == 1
                and 0 <= p.get("top", -1) <= n):
            return proven(f"预测 {n}，置顶 {p['top']}，置底 {n - p['top']}，整副牌库顺序与回执相符")
    if code == "XG009" and facts("Search").get("selectedOnTop") == 1 and len(replies("SelectDeckCard", me)) == 1:
        return proven("检索的余弦切在洗牌后位于牌库顶")
    if code == "WM044":
        p = facts("Inspect")
        if p.get("requests") == p.get("privateTarget") == 1 and len(replies("InspectCards", me)) == 1:
            return proven("仅检视席收到一次指定对象的检视请求，引用与目标一致")
    if code == "WM045":
        p = facts("ShuffleCovert")
        flipped = [s for s in parts if s["Verb"] == "Latent"]
        if (p.get("sameMembers") == p.get("groupEvents") == 1 and flipped
                and all(any(c["Field"] == "covert" and c["To"] == "1" for c in s["Changes"]) for s in flipped)
                and e.get("SourceUid") in moved("Sacrifice", field, "Graveyard")):
            if p.get("groups", -1) > 0:
                return proven(f"混洗 {p['groups']} 组，按地区和操控者核对人数与成员集合")
            if p.get("groups") == 0:
                return NOOP, "各地区均无同方多名暗藏者，不产生混洗事件"
    if code == "BQ115":
        picks = replies("SelectTarget", me, "BQ045_3_CoreLockAndCurb")
        targets = [x.get("Target") for x in trace["Decisions"] if x["Reason"] == "Dispatch" and x["Verb"] == "PlaceCounter"]
        if (len(picks) == 1 and picks[0] and targets == picks and delta("PlaceCounter", "mark:锁定标志", picks[0]) == 1
                and power_change("Curb") == 1 and any(c["Field"] == "area" and c["To"] == e["SourceUid"] for c in changes("Move"))):
            return proven("核心选定对象与锁定实例一致，遏制 1，移动至任务地区")
    if code == "BQ041":
        verb = "PayToPreventFollowup"
        available = facts(verb).get("available")
        if (available == 0 and not changes(verb) and delta("Discard", "hand", f"P{foe}") == -1
                and len(moved("Discard", {"Hand"}, "Graveyard")) == 1):
            return proven("对手可用费用为 0，未支付并实际弃 1 张")
        if (available is not None and available >= 2 and delta(verb, "mana", f"P{foe}") == -2
                and replies("ForceChoice", foe) == ["__direct_yes"] and "Discard" not in steps and result == "Incomplete"):
            return BLOCKED, "对手支付 2 点，后段弃牌被阻止"
    if code == "BQ034":
        verb = "SacrificeTargetHostAttachmentToTerminate"
        p = facts(verb)
        if p.get("friendlyHost") == 1:
            if p.get("attachments") == 0 and not changes(verb):
                return NOOP, "被指定的本方宿主上无可牺牲的本方附属"
            sacrificed = moved(verb, {"AttachedZone"}, "Graveyard")
            if (len(sacrificed) == 1 and replies("SelectZoneCard", me) == list(sacrificed)
                    and any(c["Field"] == "host" and c["Uid"] in sacrificed and c["From"] == target for c in changes(verb))
                    and trace["GateEventCard"] in moved(verb, {"Stack"}, "Graveyard")
                    and delta(verb, "stack", trace["GateEventCard"]) == -1):
                return proven("选中宿主附属移墓，触发此次指定的卡从堆叠移墓")
    if code == "BQ044" and replies("ForceChoice", me) == ["__optpay_yes"]:
        verb = "SacrificeChoice"
        count = facts(verb).get("victims")
        if count == 0 and not changes(verb):
            return NOOP, "选择支付时对方无合法牺牲对象"
        sacrifices = moved(verb, field, "Graveyard")
        if (count and len(sacrifices) == 1 and any(c["Uid"] in sacrifices and c["Field"] == "controller"
                and c["From"] == str(foe) for c in changes(verb))):
            return proven("同意支付后对方从角色或附属中牺牲 1 张")
    if code == "BQ048" and delta("PlaceCounter", "mark:黑刀") == 1:
        if facts("Untap").get("tapped") == 0 and not changes("Untap"):
            return NOOP, "本方核心已重置，后段仍增加 1 枚黑刀标志"
        if (facts("Untap").get("tapped") == 1 and delta("Untap", "tap") == -1
                and any(c["Field"] == "tap" and c["From"] == "1" and delta("PlaceCounter", "mark:黑刀", c["Uid"]) == 1
                        for c in changes("Untap"))):
            return proven("核心重置并增加 1 枚黑刀标志")
    if code == "BQ053":
        n = facts("RemoveCounter").get("runaway")
        if n == 0 and not changes("RemoveCounter"):
            return NOOP, "离场时本方秘社没有失控标志"
        if n and delta("RemoveCounter", "mark:失控标志") == -1:
            return proven("离场时实际移除 1 枚失控标志")
    if code in ("BQ117", "CQ021"):
        area, p = trace["Area"], facts("PlaceToken")
        if code == "CQ021" and p.get("cap", 0) > 0 and p.get("placed") == p["cap"] and not changes("PlaceToken"):
            return NOOP, "同次广播中同区同席声望标志已达上限"
        n = 1 if code == "CQ021" else p.get("undead")
        if n == 0 and area and not changes("PlaceToken"):
            return NOOP, "目标区本方不死生物数量为 0"
        if area and n and power_change("PlaceToken", area) == n:
            return proven(f"目标地区势力净变化 {n}，包括抵消敌方标志")
    if code == "JC040":
        n = facts("Curb").get("enemyMarks")
        if n == 0 and not changes("Curb"):
            return NOOP, "对方所有地区均无势力标志可移除"
        if n and delta("Curb", f"power{foe}") == -1:
            return proven("对方弃牌后实际移除 1 枚对方势力标志")
    if code == "JZ041" and target and trace["GateEventCard"] == target:
        p = facts("DealDamage")
        if p.get("inPlay") == 0 and p.get("trauma") == p.get("afterTrauma") == 0 and result == "Incomplete":
            return STALE, "原宿主已死亡，失效条目没有给墓地牌增加创伤"
        if p.get("inPlay") == 1:
            if (delta("DealDamage", "trauma", target) == 1 and "trauma" in p
                    and p.get("afterTrauma") == p["trauma"] + 1):
                return proven("原宿主实际追加 1 点创伤")
            if target in moved("DealDamage", field, "Graveyard") and e["SourceUid"] in moved("DealDamage", field, "Graveyard"):
                return proven("受伤宿主仍在场，追加创伤阶段宿主及附属移墓，精确伤量另由存活用例核对")
    if code == "XG033":
        n = facts("DestroyAll").get("wounded")
        victims = moved("DestroyAll", field, "Graveyard")
        picks = replies("SelectTarget", foe)
        if n == 0 and not victims and len(picks) == 1 and picks[0] in moved("DealDamage", field, "Graveyard"):
            return NOOP, "初次创伤已致死，群体消灭时场上无带创伤角色"
        wounded = {c["Uid"] for c in changes("DestroyAll") if c["Field"] == "trauma" and int(c["From"] or 0) > 0}
        if n and len(picks) == 1 and picks[0] in victims and delta("DealDamage", "trauma", picks[0]) == 1 and len(victims) == n and victims == wounded:
            return proven(f"初次创伤后目标仍存活，群体阶段消灭全部 {n} 名带创伤角色")
    return UNKNOWN, "尚无逐卡结果证明"


def gaps(report):
    """严格验收必须实际观察每条正例。原局允许的零变化不替代正例。"""
    problems = []
    passive = {row["效果"]: row for row in report["持续效果"]}
    for key in CASES["持续"]:
        if not passive.get(key, {}).get("实卡专项通过"):
            problems.append("持续效果实卡对照未通过 " + key)
    for key, row in passive.items():
        if not row["实卡验证通过"]:
            problems.append("缺实卡验证 " + key)
    games = {g["标识"]: g for g in report["对局"]}
    found, controls = set(), set()
    for task, detail in report["证据"].items():
        key = task.split("|")[1]
        if key not in CASES["动作"]:
            continue
        for rec in detail["BOT"]:
            g = games[rec["标识"]]
            if (not rec.get("实卡对照通过") or not g["完整局配置"] or not g["终局"]
                    or any(g[x] != 0 for x in ("挂起", "未回执", "拒绝", "无效操作"))):
                problems.append("缺合格终局或实卡对照 " + key)
            elif rec.get("动作结果") == POSITIVE and rec["完整"]:
                found.add(key)
            elif (rec.get("动作结果") in (NOOP, STALE, BLOCKED)
                  and CONTROLS.get(g["证据"]["CardUid"]) == rec["动作结果"]
                  and bool(rec["完整"]) == (rec["动作结果"] == NOOP)):
                controls.add(g["证据"]["CardUid"])
            else:
                problems.append("专项结果缺失或不一致 " + key)
    problems.extend("缺自然对战正向结果 " + key for key in sorted(CASES["动作"].keys() - found))
    problems.extend("缺对照局 " + code for code in sorted(CONTROLS.keys() - controls))
    return problems
