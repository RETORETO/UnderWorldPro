"""同一次结算的实效检查。未满足正例形状只返回待复核，不能据此断言规则异常。"""

from pathlib import Path
import json

from bot_action_evidence import action_rows

CONTRACTS = json.loads(Path(__file__).with_name("bot-dispatch-contracts.json").read_text(encoding="utf-8"))

# 对照卡文。每项独立指定数值、对象或区域，不能用同局其他卡的变化补齐。
_MARKS = {
    "BH008": "锁定标志", "BH029": "护盾标志", "BQ054": "锁定标志", "BQ062": "黑眼",
    "BQ065": "护盾标志", "BQ106": "护盾标志", "BQ112": "护盾标志", "CQ018": "锁定标志", "CQ019": "充能标志",
    "CQ036": "黑刀", "LC005": "防御力标志", "WM036": "时间标志", "WM037": "时间标志",
    "WM043": "锁定标志", "WM044": "锁定标志", "XG007": "时间标志", "XG013": "时间标志",
    "XG016": "时间标志", "XG017": "推进标志", "XG032": "复苏标志",
}
_RENOWN = {"BH029": 1, "BH059": 2, "BQ043": 1, "BQ112": 2, "BQ114": 1}
_MOVE = {
    "BH055": ("Deck", "AssetZone"), "BQ075": ("Graveyard", "AttachedZone"),
    "BQ077": ("Graveyard", "AreaZone"), "BQ085": ("Graveyard", "AreaZone"),
    "JC124": ("Graveyard", "AreaZone"), "LC009": ("Graveyard", "AreaZone"),
    "XG027": ("Graveyard", "AreaZone"), "XQ010": ("Graveyard", "AreaZone"),
    "JZ029": ("AttachedZone", "Hand"), "XG007": ("Graveyard", "Deck"),
    "CQ027": ("Graveyard", "Deck"), "BQ081": ("Graveyard", "Deck"),
    "BQ078": ("Graveyard", "Hand"), "JZ053": ("Graveyard", "Hand"),
    "WM010": ("Graveyard", "Hand"), "XG028": ("Graveyard", "Hand"),
    "BQ022": (None, "Hand"), "BQ110": (None, "Hand"), "BQ111": (None, "Hand"), "CQ038": (None, "Hand"),
}


def _one(e, index, decisions):
    trace = e["Resolution"]
    segments = trace["ActionChanges"]
    step = segments[index]
    changes, verb = step["Changes"], step["Verb"]
    code, me = e["CardUid"], e["Seat"]
    mine, rival = f"P{me}", f"P{3-me}"
    source, target = e["SourceUid"], e.get("TargetUid")
    area = trace.get("Area")
    obj = decisions[index].get("Target") or target
    # 只比较当前派发区间。不能以本方另一角色的横置、法术自身入墓等代替。
    def changed(field, uid, n=1):
        return bool(uid) and any(c["Uid"] == uid and c["Field"] == field and
                                 int(c["To"] or 0) - int(c["From"] or 0) == n for c in changes)

    def zone(start, end):
        return {c["Uid"] for c in changes if c["Field"] == "zone" and c["From"] != c["To"]
                and c["To"] == end and c["From"] in start}

    def link(field, uid, dest=None):
        return bool(uid) and any(c["Uid"] == uid and c["Field"] == field and c["To"] and
                                 c["From"] != c["To"] and (not dest or dest == c["To"]) for c in changes)

    def single(field, n=1, uid=None):
        return len([c for c in changes if c["Field"] == field and (uid is None or c["Uid"] == uid)
                    and changed(field, c["Uid"], n)]) == 1

    def prior(field, end):
        return {c["Uid"] for a in segments[:index] for c in a["Changes"]
                if c["Field"] == field and c["To"] == end}

    def unique(entities, expected=None):
        return len(entities) == 1 and (expected is None or expected in entities)

    dead = zone(("AreaZone", "AttachedZone"), "Graveyard")
    drawn = zone(("Deck",), "Hand")
    discarded = zone(("Hand",), "Graveyard")
    if verb in ("Draw", "DrawFromBottom"):
        n = 2 if code in ("JZ007", "LC006", "WM088", "WM037") else 1
        if code == "CQ021":
            return bool(drawn) and changed("hand", mine, len(drawn)), (
                f"牌库入手 {len(drawn)} 张与本方手牌净增一致，死亡时图标数另核")
        return n > 0 and len(drawn) == n and changed("hand", mine, n), f"本方牌库入手和手牌净增 {n}"
    if verb == "Discard":
        if code == "BH037":
            return len(drawn) == len(discarded) > 0, "手牌弃置与等量补抓"
        seats = [mine, rival] if code == "JC041" else [rival] if code in ("BQ031", "WM022", "JC038") else [mine]
        if code in ("BQ033", "CQ010", "JC031"):
            seats = [f"P{trace.get('TargetPlayer')}"]
        return len(discarded) == len(seats) and all(changed("hand", p, -1) for p in seats), f"{seats} 各弃一张"
    if verb in ("PlaceCounter", "AdvancePlan"):
        if code in _RENOWN and not (code == "BH029" and "SecretShield" in e["EffectId"] or code == "BQ112" and index):
            n = _RENOWN[code]
            return changed("renown", mine, n) and single("mark:名誉点", n), f"本方名誉及秘社标志 +{n}"
        if code == "XG018":
            ids = {c["Uid"] for c in changes if c["Field"] == "mark:暴露" and changed(c["Field"], c["Uid"])}
            return len(ids) == 2, "两个不同秘社各增加一次暴露"
        if code == "BQ051":
            return any(c["Field"] == "mark:失控标志" and c["To"] == "3" and int(c["From"] or 0) < 3
                       for c in changes), "失控标志补至三枚"
        key = _MARKS.get(code)
        who = target
        if code == "BQ079":
            key = ["黑刀", "防御力标志"][index]
        if code in ("BH029", "BQ079", "CQ019", "CQ036", "XG007") or (
                code == "XG016" and "OnEnter" in e["EffectId"] or code == "BQ106" and "Duel" in e["EffectId"]):
            who = source
        if code in ("BQ065", "BQ112"):
            recipients = prior("zone", "AreaZone")
            who = next(iter(recipients)) if len(recipients) == 1 else None
        if code == "XG032":
            return single("mark:复苏标志"), "复苏标志 +1"
        if not key or not who:
            return False, "待确认计数对象"
        if code == "XG016" and "ByDestroy" in e["EffectId"]:
            return any(c["Field"] == "mark:时间标志" and c["Uid"] == who and
                       int(c["To"] or 0) > int(c["From"] or 0) for c in changes), f"时间标志落在 {who}，毁灭地区数另核"
        return changed("mark:" + key, who), f"{who} {key} +1"
    if verb in ("CopyCounter", "RemoveCounter"):
        n = 1 if verb == "CopyCounter" else -1
        return any(c["Field"].startswith("mark:") and changed(c["Field"], target, n) and
                   (code != "WM088" or c["Field"] == "mark:暴露") for c in changes), f"{target} 标志变化 {n}"
    if verb in ("Tap", "Untap"):
        who = source if code in ("BQ005", "XG028", "XQ011") else obj
        if code == "CQ036" and not decisions[index].get("Target"):
            return single("tap"), "另一个角色横置一次"
        n = 1 if verb == "Tap" else -1
        return changed("tap", who, n), f"{who} 横置状态变化 {n}"
    if verb == "Gain":
        expected = {"BH008": ["", "attribute:调查"], "BQ018": ["attribute:先手战斗", "attribute:战斗", "guard"],
                    "BQ019": ["guard"], "WM016": ["attribute:先手调查"], "WM029": ["keyword:声望", "guard"],
                    "BQ093": ["attribute:调查"]}.get(code, [])
        if index >= len(expected):
            return False, "待核加值类型"
        field = expected[index]
        uid = source if code in ("BH008", "BQ018") else target
        if code in ("WM029", "BQ093"):
            return single(field), f"受益角色 {field} +1"
        return changed(field, uid), f"{uid} {field} +1"
    if verb == "PreventDestructionUntilTurnEnd":
        return changed("protection", target), f"{target} 消灭保护生效"
    if verb == "PlaceToken":
        dest = area if code in ("BH029", "BH039", "JZ034", "XG014") else target
        if code == "XQ008":
            dest = next((c["From"] for a in segments[:index] for c in a["Changes"]
                         if c["Uid"] == target and c["Field"] == "area"), None)
        return changed(f"power{me}", dest) or changed(f"power{3-me}", dest, -1), f"{dest} 本方势力增加或抵消 1"
    if verb in ("MoveToZone", "Bounce", "TakeAllMatchingFromGraveyard"):
        start, end = ("Graveyard", "Hand") if verb != "MoveToZone" else _MOVE.get(code, (None, None))
        if not end:
            return False, "待核区域"
        moved = zone((start,) if start else ("Deck", "Graveyard", "AreaZone", "AttachedZone", "SealedZone"), end)
        expected = source if code in ("BQ022", "BQ075", "BQ077", "BQ110", "BQ111", "CQ038", "JZ029", "WM010",
                                      "XG007", "XG027", "XQ010") else target if code in (
                                      "BQ085", "JC124", "JZ053", "LC009", "XG028", "BH045", "JC086") else None
        ok = unique(moved, expected)
        if verb == "TakeAllMatchingFromGraveyard":
            ok = bool(moved) and changed("hand", mine, len(moved))
        if code in ("BH055", "BQ085", "XG027"):
            ok = ok and all(changed("covert" if code == "XG027" else "tap", u) for u in moved)
        return ok, f"{expected or sorted(moved)} 从 {start or '原区'} 到 {end}"
    if verb in ("Destroy", "Sacrifice", "SacrificeChoice", "RandomDestroyLowestCost"):
        victim = source if verb == "Sacrifice" else obj if verb == "Destroy" else None
        return unique(dead, victim), f"从场上进墓地 {victim or sorted(dead)}"
    if verb == "DealDamage":
        if code == "BH025":
            obj = next((c["From"] for c in changes if c["Field"] == "host" and c["Uid"] == source), None)
        n = {"BQ013": 4, "JZ028": 2}.get(code, 1)
        if obj and obj in dead:
            return True, f"伤害对象 {obj} 同步离场，数值待独立验证"
        return changed("damage", obj, n) or changed("trauma", obj, n), f"同一目标 {obj} 受到 {n} 点"
    if verb == "Seal":
        card = source if code in ("BQ010", "JZ066", "WM067", "WM069", "XG022", "XG025") else (
            target if code in ("BQ008", "BQ070", "XQ006") else trace.get("GateEventCard") if code == "JC105" else None)
        host = area if code == "JZ066" else source if code == "BQ070" else (
            target if code in ("CQ032", "JC099", "JC105", "WM067", "WM069", "XG022", "XG025") else None)
        if code == "BQ070":
            return link("seal", card, host), f"{card} 转封在 {host}"
        start = {"BQ004": "Hand", "BQ008": "AreaZone", "BQ010": "Deck", "JC099": "Deck",
                 "JZ071": "Deck", "WM067": "AreaZone", "WM069": "Deck", "XQ006": "AreaZone"}.get(code, "Graveyard")
        ids = zone((start,), "SealedZone")
        return unique(ids, card) and all(link("seal", u, host) for u in ids), f"{sorted(ids)} 从 {start} 封印，核对宿主"
    if verb == "Attach":
        card, host = (target, source) if code == "BQ017" else (source, None if code == "JZ007" else target)
        return unique(zone(("Graveyard",), "AttachedZone"), card) and link("host", card, host), f"{card} 从墓地结附"
    if verb in ("GenerateToken", "MoveCoreFromCoreArea", "PutToArea", "UnsealToArea"):
        origin = {"GenerateToken": None, "MoveCoreFromCoreArea": "CoreZone"}.get(
            verb, "SealedZone" if code == "BQ101" else "Graveyard")
        dest = "Hand" if code == "BH059" else "AreaZone"
        ids = zone((origin,), dest)
        ok = unique(ids, target if verb in ("PutToArea", "UnsealToArea") and code != "BQ101" else None)
        if verb == "GenerateToken":
            ok = ok and all(changed("controller", u, me) for u in ids)
        if dest == "AreaZone":
            location = target if code in ("BQ049", "BQ117", "CQ027") else None if code in ("BQ087", "BQ112") else area
            ok = ok and all(link("area", u, location) for u in ids)
        if code in ("BH040", "BQ088", "JZ053", "CQ027"):
            ok = ok and all(changed("covert" if code == "BH040" else "tap", u) for u in ids)
        return ok, f"{sorted(ids)} 从 {origin or '生成'} 到 {dest}"
    if verb == "Move":
        to = source if code in ("BH058", "BQ112", "BQ113", "BQ114", "BQ116") else area if code == "CQ003" else None
        moved = [c["Uid"] for c in changes if c["Field"] == "area" and c["From"] and link("area", c["Uid"], to)]
        return unique(moved, target if code in ("BH058", "CQ003") else None), f"一次实际跨区 {moved}"
    if verb in ("GainControl", "ReattachTarget"):
        if verb == "GainControl":
            return changed("controller", target, me - (3 - me)), f"{target} 从对方转为本方"
        return link("area", target) or link("host", target), f"同一结附牌 {target} 换宿主"
    if verb == "Search":
        dest = {"JZ028": "AreaZone", "XG035": "AreaZone", "WM027": "SealedZone", "JZ061": "Hand"}.get(code)
        return bool(dest and unique(zone(("Deck",), dest))), f"检索一张入 {dest}"
    if verb == "SecretDuel":
        returned = zone(("Hand",), "Deck")
        exchanges = len(returned) + sum(c["Field"] == "reordered" and c["Uid"] in (mine, rival) for c in changes)
        return len(returned) == len(drawn) and exchanges == 2, "双方对抗换牌或原牌回顶，手牌进出数量一致"
    if verb == "EachPlayerPick":
        if code == "CQ033":
            ids = zone(("AreaZone",), "SealedZone")
            return len(ids) == 2 and all(link("seal", u, source) for u in ids), "两个不同角色封印在来源上"
        return unique(dead) and any(q.get("Accepted") and not q.get("Cancelled") and
            q.get("SelectedUid") in dead for q in e["Choices"]), "被选中的角色实际离场"
    if verb == "PayOrTerminateCausePlay":
        return changed("mana", rival, -1) and single("tap"), "对方横置并支付 1"
    if verb == "TerminateStackPlay":
        return target in zone(("Stack",), "Graveyard") and changed("stack", target, -1), f"指定堆叠牌 {target} 进墓地"
    if verb == "ShuffleIntoDeck":
        return unique(zone(("SealedZone",), "Deck")) and changed("reordered", mine), "封印牌洗回本方牌库"
    if verb == "ReturnGraveCardToBottomOrSacrificeSource":
        return unique(dead, source) or unique(zone(("Graveyard",), "Deck")), "来源牺牲或一张墓地牌返回牌库"
    if verb == "TransformForm":
        return changed("form", source) or (code == "BH015" and changed("sub:法师", source) and
            all(any(c["Uid"] == source and c["Field"] == key and c["To"] == n for c in changes)
                for key, n in (("defense", "2"), ("investigate", "2"), ("fight", "1")))), "原实例变形"
    if verb == "TapFriendlyAttachmentsForCount":
        return single("tap"), "一张配合附属横置"
    if verb == "Predict":
        return changed("reordered", mine), "本方牌库顺序改变，牌序另核"
    if verb == "MillTopToGraveyard":
        return unique(zone(("Deck",), "Graveyard")), "一张牌从牌库入墓"
    if verb == "Flicker":
        who = source if code == "JZ001" else target
        return changed("version", who, 2) and who not in dead, f"闪烁对象 {who} 离场再入场"
    if verb == "Latent":
        return changed("covert", source if code == "BQ080" else target), "指定角色变为暗藏"
    if verb == "DestroyArea":
        return changed("destroy", target), f"指定地区 {target} 被毁灭"
    return False, "无独立判据"


def check_dispatches(e):
    """返回每步判据。只为同来源、模式、分步证据完整的正例计数。"""
    trace = e.get("Resolution") or {}
    entry = trace.get("Enqueued") or {}
    if (e.get("MatchedOutcome") != "Succeeded" or e.get("MatchedCompleted") != 1
            or e.get("MatchedEnqueued") != 1 or not e.get("EffectId") or e["EffectId"] != trace.get("Effect")
            or entry.get("Uid") != trace.get("Source") or type(entry.get("Version")) is not int
            or entry["Version"] < 0):
        return []
    key = "|".join((e["CardUid"], e["EffectId"], e["SourceZone"], e["Branch"]))
    expected = CONTRACTS.get(key)
    if not expected or not trace.get("Source") or trace["Source"] != e["SourceUid"]:
        return []
    segments = trace.get("ActionChanges") or []
    decisions = [x for x in trace.get("Decisions", []) if x["Reason"] == "Dispatch"]
    # 群体动作允许每个不同对象各出现一次，不合并相邻同名的普通动作。
    cursor = 0
    for name in expected:
        group = name.endswith("+")
        targets = set()
        while cursor < len(decisions) and decisions[cursor]["Verb"] == name.rstrip("+"):
            obj = decisions[cursor].get("Target")
            if group and (not obj or obj in targets):
                return []
            targets.add(obj)
            cursor += 1
            if not group:
                break
        if not targets:
            return []
    if cursor != len(decisions):
        return []
    if not segments or len(decisions) != len(segments) or any(
            d["Verb"] != a["Verb"] or d["Effect"] != a["Effect"] or d["Effect"] != trace["Effect"]
            for d, a in zip(decisions, segments)):
        return []
    if ":mode:" in e["Branch"] and e["Branch"].split(":")[-1] not in (e.get("MatchedModes") or "").split(","):
        return []
    rows = action_rows(e)
    if len(rows) != len(segments) or any(s["结果"] == "无效" for s in rows):
        return []
    results = []
    for i, row in enumerate(rows):
        ok, reason = _one(e, i, decisions)
        results.append(dict(序号=i+1, 动作=row["动作"], 符合=int(bool(ok) and row["结果"] == "变化"), 判据=reason))
    return results
