"""逐派发寻找与动词相符的正向证据。此层不替代逐卡数值断言和十问场景。"""

# 多种动词都能造成相同的区域变化。已明确的来源、目的区、标志种类单独约束。
_ZONE = {
    "BH055": ("Deck", "AssetZone"), "BQ075": ("Graveyard", "AttachedZone"),
    "BQ077": ("Graveyard", "AreaZone"), "BQ085": ("Graveyard", "AreaZone"),
    "JC124": ("Graveyard", "AreaZone"), "LC009": ("Graveyard", "AreaZone"),
    "XG027": ("Graveyard", "AreaZone"), "XQ010": ("Graveyard", "AreaZone"),
    "JZ029": ("AttachedZone", "Hand"), "XG007": ("Graveyard", "Deck"),
    "CQ027": ("Graveyard", "Deck"), "BQ081": ("Graveyard", "Deck"),
    "BQ078": ("Graveyard", "Hand"), "JZ053": ("Graveyard", "Hand"),
    "WM010": ("Graveyard", "Hand"), "XG028": ("Graveyard", "Hand"),
    "BQ022": (None, "Hand"), "BQ110": (None, "Hand"), "BQ111": (None, "Hand"), "CQ038": (None, "Hand"),
    "WM049": ("AreaZone", "ScoreZone"),
}
_MARKS = {
    "BH008": "锁定标志", "BH029": "护盾标志", "BH059": "名誉点", "BQ043": "名誉点",
    "BQ048": "黑刀", "BQ051": "失控标志", "BQ054": "锁定标志", "BQ062": "黑眼",
    "BQ065": "护盾标志", "BQ106": "护盾标志", "BQ114": "名誉点", "BQ115": "锁定标志",
    "CQ018": "锁定标志", "CQ019": "充能标志", "CQ036": "黑刀", "LC005": "防御力标志",
    "WM036": "时间标志", "WM037": "时间标志", "WM043": "锁定标志", "WM044": "锁定标志",
    "XG007": "时间标志", "XG013": "时间标志", "XG016": "时间标志", "XG032": "复苏标志",
}


def _step(e, segments, index):
    step = segments[index]
    changes = step["Changes"]
    verb, seat = step["Verb"], e["Seat"]
    code, source, target = e["CardUid"], e["SourceUid"], e.get("TargetUid")
    trace = e["Resolution"]
    dispatched = [s for s in trace.get("Decisions", []) if s["Reason"] == "Dispatch"]
    obj = dispatched[index].get("Target") if len(dispatched) == len(segments) else None
    replies = e.get("Choices") or []
    start, end = step["ReplyStart"], step["ReplyEnd"]
    if not (type(start) is int and type(end) is int and 0 <= start <= end <= len(replies)):
        return "无效", "选择记录越界"

    def choice(kind):
        return any(q.get("Accepted") is True and not q.get("Cancelled") and q.get("Effect") == step["Effect"]
                   and q.get("Kind") == kind for q in replies[start:end])

    def changed(field, sign=1, uid=None, n=None):
        for c in changes:
            if (uid is None or c["Uid"] == uid) and c["Field"] == field:
                delta = sign * (int(c["To"] or 0) - int(c["From"] or 0))
                if delta > 0 and (n is None or delta == n):
                    return True
        return False

    def zone(start=None, end=None, uid=None):
        # 法术自身正常离开堆叠不能证明消灭、弃牌或牺牲生效。
        return {c["Uid"] for c in changes if c["Field"] == "zone" and c["From"] != c["To"]
                and (start == c["From"] if start else c["From"] != "Stack")
                and (end is None or c["To"] == end) and (uid is None or uid == c["Uid"])}

    def link(field, uid=None, to=None, existing=False):
        return any(c["Field"] == field and c["To"] and c["To"] != c["From"]
                   and (not existing or c["From"]) and (not uid or uid == c["Uid"])
                   and (to is None or c["To"] == to) for c in changes)

    def matches(*fields):
        return any(c["Field"].startswith(fields) and changed(c["Field"], uid=c["Uid"]) for c in changes)

    ok = False
    if verb in ("Draw", "DrawFromBottom"):
        count = len(zone("Deck", "Hand"))
        required = 2 if code in ("JZ007", "LC006", "WM088", "WM037") else None
        ok = count > 0 and (not required or count == required) and changed("hand", uid=f"P{seat}", n=count)
    elif verb == "Discard":
        ok = zone("Hand", "Graveyard")
    elif verb == "MillTopToGraveyard":
        ok = zone("Deck", "Graveyard")
    elif verb in ("Destroy", "DestroyAll", "SacrificeChoice", "Sacrifice", "SacrificeSelfOptional", "RandomDestroyLowestCost"):
        victims = zone(end="Graveyard") - zone("Hand") - zone("Deck")
        if verb in ("Sacrifice", "SacrificeSelfOptional"):
            ok = source in victims
        elif verb == "Destroy" and obj:
            ok = obj in victims
        else:
            ok = victims
    elif verb == "DealDamage":
        def hurt(obj):
            return (changed("damage", uid=obj) or changed("trauma", uid=obj)
                    or zone("AreaZone", "Graveyard", obj) or zone("AttachedZone", "Graveyard", obj))
        ok = hurt(source if code == "BH027" else obj)
    elif verb in ("Tap", "Untap", "TapFriendlyAttachmentsForCount"):
        ok = changed("tap", -1 if verb == "Untap" else 1, source if code in ("XQ011", "XG028") else obj)
    elif verb == "AdvancePlan":
        ok = changed("mark:推进标志", uid=target)
    elif verb in ("PlaceCounter", "CopyCounter"):
        mark = _MARKS.get(code)
        if e["EffectId"] == "BH029_3_LockEnemyPowerAndRenown":
            mark = "名誉点"
        if code == "BQ079":
            mark = "黑刀" if index == 0 else "防御力标志"
        if code == "BQ112":
            mark = "名誉点" if index == 0 else "护盾标志"
        if code == "XG018":
            ok = len({c["Uid"] for c in changes if c["Field"] == "mark:暴露" and changed("mark:暴露", uid=c["Uid"])}) == 2
        elif mark == "名誉点":
            ok = changed("renown", uid=f"P{seat}") and changed("mark:名誉点")
        elif mark:
            ok = changed("mark:" + mark, uid=None if code in ("BQ065", "BQ112", "BQ051", "XG032") else obj)
        else:
            ok = matches("mark:")
    elif verb == "RemoveCounter":
        ok = any(c["Field"].startswith("mark:") and changed(c["Field"], -1, c["Uid"])
                 and not zone(uid=c["Uid"]) for c in changes)
    elif verb == "PlaceToken":
        # 地区上敌我势力标志抵消。
        ok = changed(f"power{seat}") or changed(f"power{3 - seat}", -1)
    elif verb == "Curb":
        ok = changed(f"power{3 - seat}", -1)
    elif verb == "RemoveToken":
        ok = changed("power1", -1) or changed("power2", -1)
    elif verb == "GenerateToken":
        ok = any(c["Field"] == "zone" and c["From"] is None and c["To"] in ("AreaZone", "AttachedZone")
                 for c in changes)
    elif verb == "DestroyArea":
        ok = changed("destroy")
    elif verb == "Gain":
        if code == "CQ029":
            recipient = source if index == 0 else trace.get("GateEventCard")
            ok = recipient and (index == 0 or recipient != source) and changed("guard", uid=recipient)
        else:
            ok = matches("attribute:", "keyword:", "guard", "barrier", "renown")
    elif verb == "PreventDestructionUntilTurnEnd":
        ok = changed("protection")
    elif verb == "Flicker":
        ok = any(c["Field"] == "version" and c["From"] and changed("version", uid=c["Uid"])
                 and not zone(uid=c["Uid"]) for c in changes)
    elif verb == "Latent":
        ok = changed("covert")
    elif verb == "Seal":
        ok = link("seal")
    elif verb in ("UnsealToArea", "PutToArea", "PlaceHandCardToArea"):
        origin = "Hand" if verb == "PlaceHandCardToArea" else "SealedZone" if code == "BQ101" else "Graveyard"
        ok = zone(origin, "AreaZone")
        if code in ("BH040", "WM052"):
            ok = any(changed("covert", uid=uid) for uid in ok)
    elif verb == "MoveCoreFromCoreArea":
        ok = zone("CoreZone", "Hand" if code == "BH059" else "AreaZone")
    elif verb == "MoveToZone":
        if code not in _ZONE:
            return "未建规则", "需要指定来源与目的区"
        expected = source if code in ("BQ022", "BQ075", "BQ077", "BQ110", "BQ111", "CQ038", "JZ029", "WM010", "WM049",
                                      "XG007", "XG027", "XQ010") else target if code in (
                                          "BQ085", "JC124", "JZ053", "LC009", "XG028") else None
        ok = zone(*_ZONE[code], uid=expected)
        if code in ("BH055", "BQ085", "XG027"):
            ok = any(changed("covert" if code == "XG027" else "tap", uid=uid) for uid in ok)
    elif verb == "Move":
        ok = link("area", existing=True)
    elif verb in ("Bounce", "TakeAllMatchingFromGraveyard"):
        ok = zone("Graveyard", "Hand")
    elif verb == "TransformForm" and code == "BH015":
        ok = changed("sub:法师", uid=source) and all(
            any(c["Uid"] == source and c["Field"] == k and c["To"] == v for c in changes)
            for k, v in (("defense", "2"), ("investigate", "2"), ("fight", "1")))
    elif verb in ("TransformForm", "TransformCard"):
        ok = changed("form" if verb == "TransformForm" else "face")
    elif verb == "GainControl":
        ok = link("controller", target, str(seat), existing=True)
    elif verb in ("Attach", "DrinkBlood"):
        ok = any(link("host", uid) and (verb != "DrinkBlood" or changed("blood", uid=uid))
                 for uid in zone(end="AttachedZone"))
    elif verb == "ReattachTarget":
        ok = link("host", target, existing=True) or link("area", target, existing=True)
    elif verb == "RevealUntilCharacterAndReattachSource":
        ok = any(link("host", source, uid) and changed("tap", uid=source) for uid in zone("Deck", "AreaZone"))
    elif verb == "SacrificeTargetHostAttachmentToTerminate":
        ok = zone("AttachedZone", "Graveyard") and changed("stack", -1)
    elif verb == "TerminateStackPlay":
        ok = zone("Stack", "Graveyard", target) and changed("stack", -1, target)
    elif verb == "PayOrTerminateCausePlay":
        ok = changed("mana", -1) or bool(zone("Stack", "Graveyard") - {source})
    elif verb == "EntrantsOpponentMayPayToDraw":
        ok = any(changed("mana", -1, player, 1) and changed("hand", 1, player, 1) for player in ("P1", "P2"))
    elif verb == "EachPlayerSacrificeAssetBatch":
        ok = len(zone("AssetZone", "Graveyard")) == 8
    elif verb == "Win":
        ok = trace.get("AreaWinResolved") is True
    elif verb == "PayToPreventFollowup":
        ok = changed("mana", -1)
        if not ok and index + 1 < len(segments) and segments[index+1]["Verb"] == "Discard":
            return "分支", "进入未支付的后续弃牌步骤"
    elif verb == "ReturnGraveCardToBottomOrSacrificeSource":
        ok = zone("Graveyard", "Deck") or zone("AreaZone", "Graveyard", source)
    elif verb == "RandomHandDisposition":
        ok = zone("Hand", "Deck")
    elif verb == "ShuffleIntoDeck":
        ok = zone(end="Deck") or zone("Stack", "Deck", source)
    elif verb == "EachPlayerPick":
        ok = zone("AreaZone", "SealedZone" if code == "CQ033" else "Graveyard")
    elif verb == "SecretDuel":
        ok = zone("Hand", "Deck") and zone("Deck", "Hand")
    elif verb == "Search":
        ok = zone("Deck")
        if not ok and choice("SelectDeckCard"):
            return "选择", "收到选牌回执，未核实最终位置"
    elif verb == "Shuffle":
        ok = changed("reordered")
    elif verb in ("Predict", "Inspect"):
        if verb == "Predict" and changed("reordered"):
            return "变化", "牌库相对次序改变"
        if choice("Prediction" if verb == "Predict" else "InspectCards"):
            return "选择", "收到本次回执，未断言牌序或牌面"
    elif verb == "ChooseInvokedCoreTarget" and index + 1 < len(segments):
        if segments[index+1]["Effect"] == step["Effect"] and segments[index+1]["Verb"] == "PlaceCounter":
            return "分支", "核心选择后进入同一能力的放置标志步骤"
    else:
        return "未建规则", "需要逐卡核验"
    return ("变化", "命中对应状态变化") if ok else ("缺变化", "可能为空操作、已满足或缺少记录")


def action_rows(e):
    trace = e.get("Resolution") or {}
    segments, steps = trace.get("ActionChanges") or [], trace.get("Steps") or []
    if not segments:
        return [dict(序号=0, 动作="", 结果="无记录", 说明="未派发或旧版记录")]
    if (not trace.get("Source") or trace["Source"] != e.get("SourceUid") or trace.get("Effect") != e.get("EffectId")
            or len(segments) != len(steps) or [s["Verb"] for s in segments] != e.get("Verbs")
            or any(d["Verb"] != s["Verb"] or d["Effect"] != s["Effect"] for d, s in zip(segments, steps))
            or any(a["ReplyEnd"] != b["ReplyStart"] for a, b in zip(segments, segments[1:]))):
        return [dict(序号=0, 动作="", 结果="无效", 说明="来源、动作、顺序或回执区间不符")]
    rows = []
    for i, d in enumerate(segments):
        result, detail = _step(e, segments, i)
        rows.append(dict(序号=i+1, 动作=d["Verb"], 结果=result, 说明=detail))
    return rows


_DRINK = {
    "BH016_2_EnterDrinkBloodIfSecret": "source",
    "BQ027_2_AfterSecretDuelDrinkBlood": "target",
    "BQ031_3_OnSecretDuelWonDrinkBlood": "source",
    "BQ034_2_ShownInSecretDuelDrinksWithTarget": "target",
}


def specific_result(effect, e, rows):
    """需要同一条目内指定实例、动作、选择与落点同时吻合的逐卡断言。"""
    t = e.get("Resolution") or {}
    steps = t.get("ActionChanges") or []
    if not steps:
        return None, ""
    clean = (effect == t.get("Effect") == e.get("EffectId") and e.get("MatchedOutcome") == "Succeeded"
             and len(rows) == len(steps) and all(x["结果"] == "变化" for x in rows)
             and all(s["Effect"] == effect for s in steps))
    source = t.get("Source")
    changes = steps[0]["Changes"]

    def has(uid, field, end):
        return bool(uid and end) and any(c["Uid"] == uid and c["Field"] == field and c["To"] == end
                                          and c["From"] != end for c in changes)

    if effect in _DRINK:
        host = source if _DRINK[effect] == "source" else e.get("TargetUid")
        start, end = steps[0]["ReplyStart"], steps[0]["ReplyEnd"]
        picked = [uid for q in (e.get("Choices") or [])[start:end]
                  if q["Kind"] == "SelectHandCards" and q["Effect"] == effect and q["Seat"] == e["Seat"]
                  and q["Accepted"] and not q["Cancelled"] for uid in q["SelectedUids"]]
        good = (clean and e["Verbs"] == ["DrinkBlood"] and len(picked) == 1
                and has(picked[0], "zone", "AttachedZone") and has(picked[0], "blood", "1")
                and has(picked[0], "host", host))
        return bool(good), f"选择鲜血 {picked}，预期接收者 {host}"
    if effect == "CQ029_4_BarrierOnOtherUniqueAllyEnter":
        other = t.get("GateEventCard")
        good = (clean and e["Verbs"] == ["Gain", "Gain"] and other and other != source
                and other == t.get("EventCard") and has(source, "guard", "1")
                and any(c["Uid"] == other and c["Field"] == "guard" and c["To"] == "1"
                        for c in steps[1]["Changes"]))
        return bool(good), f"核对屏障对象，来源 {source}，进场者 {other}"
    if effect == "JZ020_1_SacrificeSearchAndTransform":
        replies = e.get("Choices") or []
        start, end = steps[0]["ReplyStart"], steps[0]["ReplyEnd"]
        payments = [q["SelectedUids"] for q in replies[:start] if q["Kind"] == "SelectHandCards"
                    and not q.get("Effect") and q["Accepted"] and q["Confirmed"] and not q["Cancelled"]
                    and q["Seat"] == e["Seat"]]
        found = [q["SelectedUid"] for q in replies[start:end] if q["Kind"] == "SelectDeckCard"
                 and q["Effect"] == effect and q["Accepted"] and not q["Cancelled"] and q["Seat"] == e["Seat"]]
        good = (clean and e["Verbs"] == ["Search", "TransformCard"] and len(payments) == len(found) == 1
                and payments[0] and len(set(payments[0])) == len(payments[0])
                and has(found[0], "sub:仙灵", "1") and has(found[0], "controller", str(e["Seat"]))
                and any(c["Field"] == "zone" and c["Uid"] == found[0] and c["From"] == "Deck"
                        and c["To"] == "AreaZone" for c in changes)
                and (t.get("CouncilBefore") or "").startswith("MSJZ02_")
                and (t.get("CouncilAfter") or "").startswith("ZHMSJZ02_"))
        return bool(good), f"牺牲选择 {payments}，检索进场 {found}，秘社 {t.get('CouncilBefore')} → {t.get('CouncilAfter')}"
    if effect == "BQ025_2_RevealAndReattachAfterHostDeath":
        area = t.get("DeathArea")
        found = [c["Uid"] for c in changes if c["Field"] == "zone" and c["From"] == "Deck" and c["To"] == "AreaZone"]
        good = (clean and e["Verbs"] == ["RevealUntilCharacterAndReattachSource"] and len(found) == 1
                and has(found[0], "area", area) and has(source, "zone", "AttachedZone")
                and has(source, "host", found[0]) and has(source, "tap", "1"))
        return bool(good), f"死亡地区 {area}，新角色 {found}，原附属 {source} 横置结附"
    return None, ""
