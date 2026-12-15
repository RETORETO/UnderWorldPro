"""按同一入栈对象验证效果。通用时序检查、固定局面和逐卡结果分别记账。"""
from collections import Counter, defaultdict
from pathlib import Path
import re

import bot_batch as b


# 独立写明结果预期，不从正在运行的动作列表生成断言。
CASES = {
    "JC092": ("JC092_1_ReviveGraveyardCharacterCovert", "Hand", "play", ["PutToArea"]),
    "JZ042": ("JZ042_1_ReplaceCouncil", "Hand", "play", ["ReplaceCouncil"]),
    "JZ060": ("JZ060_1_DeathSpawnNightmare", "AreaZone", "trigger", ["GenerateToken"]),
    "WM026": ("WM026_1_ReturnFromDeathAndTransform", "AreaZone", "trigger", ["MoveToZone", "TransformCard"]),
    "WM048": ("WM048_2_QuickTransform", "AreaZone", "activate", ["TransformCard"]),
    "WM066": ("WM066_3a_NightmareWhenOtherSealed", "AreaZone", "trigger", ["GenerateToken"]),
    "XQ002": ("XQ002_1_ShuffleSelfAndGraveyardThenCurb", "Hand", "play", ["ShuffleIntoDeck", "ShuffleIntoDeck", "Curb"]),
    "XQ045": ("XQ045_1_DestroyCharacterWithSeals", "Hand", "play", ["Destroy"]),
}

# 固定局面对照含负例和边界。与实战回执分别核验，不能互相补足。
FIXTURES = (
    ("JC092", "BotExplorationTests", "TestReviveRequiresOwnGraveCharacterBeforeStartingMultiTargetChoice"),
    ("JC092", "JcAdmissionCTests", "Test墓地双槽_公开可以暗藏进场且混乱复活重新决定落点"),
    ("JZ042", "JzRemainderCardTests", "TestJZ042_实际费用和不可响应替换秘社后以第三个毁灭标志判胜"),
    ("JZ060", "JZCardBatchB3Tests", "TestJZ060_死亡在本地区生成梦魇"),
    ("WM026", "WmCardTextGapTests", "TestWM026_正常死亡入墓清创伤后回原地转变并拒绝过期死亡事件"),
    ("WM048", "BotExplorationTests", "TestTransformDoesNotRespondToItsOwnPendingCopy"),
    ("WM048", "Sys03VersionLockTests", "TestWM048_两面重复发动只有先结算的一条转变"),
    ("WM066", "WmCardTextGapTests", "TestWM066_真实封印只收自身或旁观之一并在所选地区生成梦魇"),
    ("XQ002", "XQLCPlayPathTests", "TestE3_XQ002HonorsChosenPlayer"),
    ("XQ002", "XQCardBatchFTests", "TestXQ002_洗回牌库且自身不进墓地"),
    ("XQ045", "XQCardBatchBTests", "TestXQ045_无封印角色可作目标但不消灭"),
    ("XQ045", "XQCardBatchBTests", "TestXQ045_响应中增减封印按结算时判断"),
    ("WM059", "WmCardTextGapTests", "TestWM059_效果现身和跨区移动各触发一次且同区移动不触发"),
    ("WM070", "WmCardTextGapTests", "TestWM070_进入地区按当前图标取值并持续压制到回合结束"),
    ("WM045", "JzWmCardWiringTests", "TestWM045_真实推进三才牺牲并仅洗同区同方多个暗藏者"),
    ("WM047", "JzWmCardWiringTests", "TestWM047_真实推进五才牺牲并消灭双方有领域的正面角色"),
    ("WM048 / WM066", "BotExplorationTests", "TestContinuousKeywordFollowsMarksAndLossOfSource"),
    ("WM067", "BotExplorationTests", "TestContinuousBlankingStopsOnTapAndLeavingField"),
    ("BH017", "BotExplorationTests", "TestUncoverTriggerPreparesCovertInsteadOfOrdinaryPlay"),
    ("BQ001", "BqThirdBatchTests", "TestBQ001_现身触发选星领域手牌封印本方秘社并抓牌_无星领域手牌时不抓牌"),
    ("XG011", "Sys02EnterRevealTests", "TestXG011_真实现身按隐秘数分档袭击"),
)


def fixed_reference(tests):
    rows = []
    for code, suite, method in FIXTURES:
        records = tests.get((suite, method), [])
        passed = bool(records) and all(s == "passed" for s, _, _ in records)
        rows.append(dict(牌号=code, 套件=suite, 方法=method, 通过=int(passed)))
    return rows


def probe_keys():
    for code, (effect, zone, branch, _) in CASES.items():
        yield "|".join((code, effect, zone, branch))
        if branch == "play":
            yield "|".join((code, "", zone, branch))


def self_death(e, trace):
    before = trace["Enqueued"]
    return (trace["Timing"] == "OnCardDied" and trace["DeathCard"] == trace["EventCard"] == e["SourceUid"]
            and trace["DeathZone"] == e["SourceZone"] and trace["DeathArea"]
            and trace["DeathVersion"] == before["Version"] and before["Zone"] == "Graveyard")


def inspect(task, e):
    """返回逐卡断言说明。旧版回执和未成功结算的尝试不补造成功证据。"""
    t = e.get("Resolution")
    if not t:
        return ""
    code, effect, step = task["Code"], task["Effect"], task["Branch"]
    check = b.require
    uid, seat = e["SourceUid"], e["Seat"]
    before = t["Enqueued"]
    check(uid and uid == t["Source"] == before["Uid"] and before["Template"] == task["Uid"],
          "入栈实例与目标模板不一致")
    steps = t["Steps"]
    if t.get("SharedCastEffects"):
        declared = t["SharedCastEffects"]
        check(step == "play" and not t["Effect"] and task["Timing"] == "OnSorceryCast"
              and len(set(declared)) == len(declared) >= 2 and effect in declared, "共栈子效果不符")
        steps = [s for s in steps if s["Effect"] == effect]
        check(not e["MatchedCompleted"] or steps, "共栈结算未派发指定子效果")
    else:
        check(not effect or t["Effect"] == effect, "入栈效果标识不一致")
    check(e["MatchedEnqueued"] == 1 and [s["Verb"] for s in steps] == e["Verbs"], "动作链与栈记录不一致")
    if step.split(":")[0] == "trigger":
        check(e["SourceZone"] == task["Zone"] and not e["Submitted"], "触发区不符或误计为主动提交")
        if e["SourceZone"] == "DuelShown":
            check(t.get("DuelParticipant") and t.get("GateEvent") == "OnSecretDuelEnded" and
                  t.get("Timing") == "OnSecretDuelEnded", "隐秘对抗没有该展示牌的事件凭据")
        if e["SourceZone"] != before["Zone"]:
            if t.get("Timing") == "OnCardDied" and t.get("DeathCard") == uid:
                check(self_death(e, t), "跨区触发缺失同版本死亡事件")
            else:
                check(t.get("GateOrigin") == e["SourceZone"] and t.get("GateEvent")
                      and type(t.get("GateSourceVersion")) is int and 0 <= t["GateSourceVersion"] <= before["Version"],
                      "跨区触发缺失同一来源的收集快照")
    case = CASES.get(code)
    if not case or not e["MatchedCompleted"] or not e.get("Unlocked"):
        return ""
    wanted, zone, branch, verbs = case
    if (zone, branch) != (task["Zone"], step) or effect not in (None, "", wanted):
        return ""
    check(t["Effect"] == wanted and e["MatchedOutcome"] == "Succeeded" and e["MatchedCompleted"] == 1,
          "专项没有对应的成功结算")
    check(e["Verbs"] == verbs and all(s["Effect"] == wanted for s in t["Steps"]), "指定效果派发顺序或次数不符")
    after = t.get("Resolved") or {}
    check(after.get("Uid") == uid and after == e["SourceAfter"], "收尾实例或状态不符")
    if branch != "trigger":
        check(e["Accepted"] and e["Submitted"] and e["SourceBefore"]["Uid"] == uid and
              e["SourceBefore"]["Zone"] == zone and e["SourceBefore"]["Template"] == task["Uid"] and
              type(e["Paid"]) is int and type(e["ManaDelta"]) is int and
              e["Paid"] == e["ManaDelta"] >= 0, "实际支付或主动来源不符")
        if branch == "play":
            check(after["Zone"] == ("Deck" if code == "XQ002" else "Graveyard"), "事务牌收尾所在区错误")
    choices = [c for c in e["Choices"] if c["Seat"] == seat and c["Accepted"] and not c["Cancelled"]]
    if code in ("JZ060", "WM026"):
        check(self_death(e, t), "死亡地、死亡对象或墓地版本不匹配")
    if code in ("JZ060", "WM066"):
        if code == "WM066":
            host = t.get("Host") or {}
            check(t["Timing"] == "OnSealedOther" and t["EventCard"] and t["EventCard"] != uid and
                  t["SealedOn"] and t["SealedOn"] == host.get("Uid") and t["HostController"] == seat and
                  any(s in t["HostCategory"] for s in ("Character", "Attachment")) and t["Purple"],
                  "旁观封印的对象、宿主或紫色资产条件缺失")
        selected = any(c["Effect"] == wanted and c["Kind"] == "SelectTarget" and c["SelectedUid"] == t["Area"] for c in choices)
        check(t["Area"] and (t["Area"] == t["DeathArea"] if code == "JZ060" else selected) and
              len(t["NewTokens"]) == 1 and t["NewTokens"][0] not in t["ExistingTokens"], "指定地区未新增一枚己方梦魇")
        return "同次死亡事件在原地区生成梦魇" if code == "JZ060" else "旁观另一张牌封印在本方宿主上，指定地区新增梦魇"
    if code in ("WM026", "WM048"):
        check(after["Template"].startswith("ZH" + code + "_") and after["Zone"] == "AreaZone" and
              after["AreaUid"] and after["AreaUid"] == (t["DeathArea"] if code == "WM026" else before["AreaUid"])
              and after["Version"] > before["Version"] and any(x["Instance"] == uid and x["Original"] == task["Uid"]
              and x["Face"] == after["Template"] and x["Seat"] == seat for x in e["Transformations"]), "原实例未在指定地区正确转变")
        if code == "WM026":
            check([s["SourceZone"] for s in t["Steps"]] == ["Graveyard", "AreaZone"], "转变早于回场")
        return "回到死亡地区后转变" if code == "WM026" else "原实例在同地区转变"
    if code == "JC092":
        slots = [c["SelectedUid"] for c in choices if c["Kind"] == "MultiTargetSlot" and c["Effect"] == wanted]
        check(len(slots) == 2 and slots[0] == t["Area"], "缺失地区或墓地角色的选取")
        check(any(c["Uid"] == slots[1] and c["Zone"] == "Graveyard" and c["Owner"] == seat for c in e["TargetsBefore"])
              and any(c["Uid"] == slots[1] and c["Zone"] == "AreaZone" and c["Covert"]
                      and c["AreaUid"] == slots[0] for c in t["Targets"]), "墓地角色未暗藏进入指定地区")
        return "两次目标选择与暗藏入场的实例及地区一致"
    if code == "JZ042":
        check(t["CouncilBefore"] != t["CouncilAfter"] and t["CouncilAfter"] == "MSJZ03_morizhong"
              and not e["Responses"], "没有替换为末日钟或出现非法响应")
        return "实际支付后无响应替换本方秘社"
    if code == "XQ002":
        check(any(c["Kind"] == "SelectPlayer" and c["SelectedPlayer"] == t["TargetPlayer"] in (1, 2)
                  for c in choices), "选择玩家与结算目标不一致")
        check(t["Grave"] and Counter(t["Grave"] + [uid]) == Counter(t["InOwnerDeck"]) and
              [s["SourceZone"] for s in t["Steps"]] == ["Stack", "Deck", "Deck"], "自身或目标墓地未按顺序洗回拥有者牌库")
        check(type(t["MarksBefore"]) is int and t["MarksAfter"] == max(0, t["MarksBefore"] - 1), "遏制数量不正确")
        return "洗回自身和目标墓地，移除一个势力标志" if t["MarksBefore"] else "洗回自身和目标墓地，对手零势力"
    check(t["SealsAtDestroy"] and any(c["Uid"] == e["TargetUid"] and c["Zone"] == "Graveyard"
                                     for c in t["Targets"]), "消灭时没有封印或目标未入墓地")
    return "结算时目标仍有封印并进入墓地"


# 只列举用例中实际读过并断言的字段对应效果。同牌其他效果不自动获得实卡覆盖。
LIFECYCLES = {
    "TestJZ018_WinterAndFairyCount":
        "JZ018_4_CouncilLegality JZ018_5a_DefenseEqualsFairyCount JZ018_5b_BladeAndStarPerFairy",
    "TestJC060_NoPrintedDomainAndIndependentGrantWithdrawal": "JC060_Aura",
    "TestJC059_XG017_LocalAndGlobalDefense": "JC059_A_AuraDefenseLocalZone XG017_3_RenownAura",
    "TestXG016_OpposingDefensePerMarker": "XG016_4_DefensePerTimeMarker",
    "TestBH039_BH050_MarksAndSeals": "BH039_1_ScaleWhiteEyePerSecret BH050_2_ScaleBlackEyePerSealed",
    "TestBH052_WolfMovesAndLeaves": "BH052_4_ScalePerOtherLocalWolf",
    "TestJC018_AssetDomainCountAndRemoval": "JC018_A_XinLingHeiDao",
    "TestCQ006_JC051_FairyAndOrganization": "CQ006_3_AuraBlackEyeToSprites JC051_B_AuraWhiteStarToSect",
    "TestCQ017_LocalFactionAndStackedBlade": "CQ017_3_AuraGrayAlliesLocal",
    "TestJC045_TimeCountersChangePowerAndLeave": "JC045_2_BlackStarPerTimeMarker",
    "TestWM050_TwoCouncilsAddAndWithdrawIndependently":
        "WM050_4a_BlackBladesPerOwnExposed WM050_4b_BlackBladesPerEnemyExposed",
    "TestWM050_WM068_OverlappingAlternativesDoNotRevokeEarly":
        "WM050_3_RenownGuardDivineIfDuskDreamOrSealed WM068_2_SpiritManeuverIfDuskDreamOrSealed",
    "TestWM075_TwoIndependentAttachmentsAndPrintedIcons": "WM075_4a_WhiteEyeForNonHost WM075_4b_BlackEyeForHost",
    "TestJC109_WM029_SealCountAndIndependentCounter":
        "JC109_2_BlackBladePerSealed WM029_2_RenownIfHasMarker WM029_2b_BarrierIfSealed",
    "TestBQ056_WM078_OpposingMarkerTypesAndMovement": "BQ056_1_WhiteEyeWithLocalLockedEnemy WM078_2_LocalEnemyMarker",
    "TestBQ096_BQ097_SevenSealsAndBothSides":
        "BQ096_3_CouncilSealed7ThreeWhiteEyes BQ097_3_CouncilSealed7BlackEyeBlackStar",
    "TestCQ001_FriendlyCategoryUnionAndLastSourceLeaves":
        "CQ001_1_AuraBlackEyeToAndroids CQ001_2_AuraBlackBladeToConstructs "
        "CQ001_3a_BarrierIfControlsAndroid CQ001_3b_ManeuverIfControlsConstruct",
    "TestJC016_JZ048_FriendlyAndEnemyPresence": "JC016_C_NoEnemyInAreaIcons JZ048_1_BlackStarIfOtherCrook",
    "TestLC030_TwoWeaponsAndNonWeapon": "LC030_2_BlackBladeAndDefensePerWeapon",
    "TestJC084_XG026_MarksAndMovement":
        "JC084_A_OwnMarkWhiteStar JC084_B_EnemyMarkWhiteEye XG026_2_WhiteStar",
}

# 单项用例与声明按完整效果编号绑定。由源文件列出应执行的测试，避免漏跑时分母随回执缩小。
for _part in ("Matrix", "Hosts"):
    _source = Path(__file__).resolve().parents[1] / "Script" / "Tests" / f"BotPassiveLifecycleTests.{_part}.cs"
    for _key in re.findall(r"^\s*public void TestGrant_(\w+)\(\)", _source.read_text(encoding="utf-8-sig"), re.M):
        LIFECYCLES["TestGrant_" + _key] = _key


def passive_rows(scan, branches, tests):
    """生效区、前置、实际授予分别取证。只在同构建的测试套件全部通过时采纳实卡证据。"""
    def passed(method):
        suite = "BotPassiveLifecycleTests" if method in LIFECYCLES else "BotExplorationTests"
        records = tests.get((suite, method), [])
        return bool(records) and all(s == "passed" for s, _, _ in records)

    real = {}
    for key in ("WM048_1_StealthRenown", "WM066_1_SpiritIfSecret", "WM066_2_FamousIfSecret"):
        real[key] = "TestContinuousKeywordFollowsMarksAndLossOfSource"
    real["WM067_2_BlankSecretBox"] = "TestContinuousBlankingStopsOnTapAndLeavingField"
    real.update((key, method) for method, keys in LIFECYCLES.items() for key in keys.split())
    bound = defaultdict(list)
    for row in branches:
        if row["入口"] == "observe":
            bound[row["牌号"], row["效果"]].append(row)
    result, errors = [], []
    for card in scan["Cards"] + scan["Forms"]:
        for e in card["Effects"]:
            if e["Timing"] not in ("Continuous", "Static", "ContinuousDirect", "StateCondition"):
                continue
            key = e["Id"]
            declared = e["Origin"] == "printed" and e["Timing"] in ("Continuous", "Static")
            record = e.get("Passive") or {}
            expected, actual = set(e["Zones"]), set(record.get("Active", []))
            tested = record.get("Tested", 0)
            # 当前 13 种 CardZone 至少都要遍历，不能只提供一个负例。
            valid = bool(declared and actual == expected and expected and type(tested) is int
                         and tested >= 13 and tested > len(expected))
            gate, states = record.get("Condition"), record.get("States")
            expected_states = [True, False, True] if gate == "SelfUntapped" else [False, True, False]
            known = gate in ("CouncilMark", "SelfUntapped", "DomainLoyalty", "GraveyardAtLeast")
            ok = known and states == expected_states and all(type(v) is bool for v in states)
            method = real.get(key)
            live = bool(method and passed(method))
            links = bound[card["Code"], key]
            fixed = bool(links) and all(row["固定场景"] for row in links)
            if declared and not valid:
                errors.append(f"{key} 生效区缺证或不符")
            if known and not ok:
                errors.append(f"{key} 前置开关异常或缺证")
            if method and not live:
                errors.append(f"{key} 实卡授予或撤销未通过")
            result.append(dict(牌号=card["Code"], 牌名=card["Name"], 效果=key, 时机=e["Timing"], 来源=e["Origin"],
                               声明区域=" | ".join(sorted(expected)), 生效区域=" | ".join(sorted(actual)),
                               实测区域数=record.get("Tested", 0), 区域通过=int(valid), 前置=gate or "",
                               开关轨迹=" → ".join("开" if x else "关" for x in states or []),
                               前置通过=int(ok), 实卡生效及撤销=int(live), 实卡用例=method or "", 绑定固定场景通过=int(fixed)))
    return result, errors


# 这些效果的派发成功允许合法的空操作。只在同一条目内比较结果，不读取下一次发动。
def natural_change(effect, e):
    t = e.get("Resolution") or {}
    before, after = t.get("BeforeAction") or {}, t.get("AfterAction") or {}
    src, end = e.get("SourceBefore") or {}, e.get("SourceAfter") or {}
    target = e.get("TargetAfter") or {}
    same = bool(src.get("Uid")) and src["Uid"] == end.get("Uid") == t.get("Source")
    moved = (same and src.get("Zone") == end.get("Zone") == "AreaZone" and bool(src.get("AreaUid"))
             and bool(end.get("AreaUid")) and src["AreaUid"] != end["AreaUid"])

    def diff(k, amount):
        return type(before.get(k)) is int and type(after.get(k)) is int and after[k] - before[k] == amount

    def cleared(k):
        return type(before.get(k)) is int and before[k] > 0 and after.get(k) == 0

    if effect == "BH027_1_PrepareTraumaRemoveOutOfControlOptionalDraw":
        ok = diff("runaway", -1) and diff("trauma", 1) and diff("hand", 1)
    elif effect == "BH033_2_ForcedDestroyOvercostedEntry":
        ok = same and end.get("Zone") == target.get("Zone") == "Graveyard" and target.get("Uid") == t.get("GateEventCard")
    elif effect == "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters":
        ok = before.get("payer") in (1, 2) and diff("payer", 0) and diff("mana", -1) and diff("hand", 1)
    elif effect == "BQ038_2_DrinkOnEachFriendlyStrike":
        ok = bool(t.get("GateEventCard")) and diff("blood", 1)
    elif effect == "BQ045_2_TapTentacleDestroyLockedAndRenown":
        ok = target.get("Zone") == "Graveyard" and diff("renown", 1)
    elif effect == "BQ047_3_DestroyAreaAndSacrificeAssetsForDoomsdayClock":
        ok = diff("assets", -4) and diff("enemyAssets", -4)
    elif effect == "CQ008_2_PrepareStepSearchUniqueVampire":
        ok = before.get("sisters") == 3 and diff("vampires", 1)
    elif effect == "CQ013_1_DestroyOrPlaceMark":
        ok = diff("destroyed", 1) or before.get("destroyed") == 1 and diff("marks", 1)
    elif effect == "CQ033_2_WinAreaIfSecretAndSevenSealed":
        ok = before.get("seals", 0) >= 7 and t.get("AreaWinResolved") is True
    elif effect == "JC048_1_PreparePlaceDamageSacrifice":
        ok = same and end.get("Zone") == "Graveyard" and "DealDamage" in e.get("Verbs", ())
    elif effect == "JC082_C_DrawOnInvestigationWon":
        ok = diff("hand", 1)
    elif effect == "JC114_1_RevealHandOptionalSacrificeDiscard":
        ok = same and end.get("Zone") == "Graveyard" and diff("hands", -1)
    elif effect == "JC127_1_ClearPowerMarksThenDestroyAll":
        ok = cleared("marks") and cleared("characters")
    elif effect == "JZ003_2_EnemyNonHumanEntersPayFlicker":
        ok = (same and src.get("Zone") == end.get("Zone") == "AreaZone"
              and type(src.get("Version")) is int and end.get("Version", -1) > src["Version"])
    elif effect == "JZ010_2_MoveAndLatentAfterStrike":
        ok = moved and end.get("Covert") is True and target.get("Zone") == "Graveyard"
    elif effect == "JZ018_B_Maneuver":
        ok = moved
    elif effect == "JZ023_1_VampireUncover":
        ok = diff("hands", -1)
    elif effect in ("JZ036_1_BloodRitual", "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea"):
        ok = diff("destroyed", 1)
    elif effect in ("LC002_1_WeiMing", "WM068_1_SealedOnSelfPlaceMark"):
        ok = diff("marks", 1)
    elif effect == "WM049_3_PrepToScoreIfTripleSecret":
        ok = same and end.get("Zone") == "ScoreZone"
    elif effect in ("WM092_5_Inspect", "WM092_5_Destroy"):
        ok = diff("hand", 2)
    elif effect == "WM098_3_SealEnemyFamousFromGraveyard":
        ok = diff("sealed", 1) and target.get("Zone") == "SealedZone"
    else:
        return None, ""
    labels = {"blood": "袭击者结附鲜血", "mana": "可用费用", "payer": "支付席", "hands": "双方手牌合计",
              "hand": "手牌", "marks": "势力标志", "characters": "同区角色", "runaway": "失控", "trauma": "创伤",
              "sisters": "三姐妹", "vampires": "独有吸血鬼", "seals": "封印", "sealed": "事件牌封在枯井上",
              "assets": "本方资产", "enemyAssets": "敌方资产", "destroyed": "地区毁灭", "renown": "名誉点"}
    facts = [f"{labels.get(k, k)} {value}→{after.get(k, '?')}" for k, value in before.items()]
    if same:
        for field, label in (("AreaSlot", "槽位"), ("Zone", "来源区"), ("Version", "实例版本"), ("Covert", "暗藏")):
            if src.get(field) != end.get(field) and end.get(field) is not None:
                facts.append(f"{label} {src.get(field)}→{end[field]}")
    if target.get("Zone") == "Graveyard":
        facts.append("目标入墓")
    if t.get("AreaWinResolved"):
        facts.append("本地区赢取已结算")
    return bool(ok and t.get("Effect") == effect), "，".join(facts)


def event_subject(trace):
    # 触发门禁先取致因卡，后取事件上下文。结算目标不一定是它们中的任何一张。
    if trace.get("GateEventCard"):
        return trace["GateEventCard"], "门禁检查对象"
    return trace.get("EventCard"), "上下文对象" if trace.get("EventCard") else ""


def death_at_dispatch(e, t):
    # 同步排序可在 ResolveDeath 尚未移区时入栈，保存独立的首个派发时快照。
    before = t["Enqueued"]
    after = t.get("DispatchSource") or {}
    return (before["Zone"] == e["SourceZone"] == t.get("DeathZone") and
            before["Version"] == t.get("DeathVersion") == t.get("GateSourceVersion") and
            t.get("DeathCard") == t.get("EventCard") == e["SourceUid"] and t.get("DeathArea") and
            after.get("Uid") == e["SourceUid"] and type(t.get("DeathAtDispatch")) is int and
            t["DeathAtDispatch"] > before["Version"] and
            type(after.get("Version")) is int and
            # 被夺控的角色会恢复控制权再离场，版本可能增加不止一次。以同一死亡事件的最终版本为准。
            ((after["Version"] == t["DeathAtDispatch"] and after.get("Zone") == "Graveyard") or
             # 同一张 JZ030 可以在第一次预测前已复活、再次死亡。每个条目必须携带各自的死亡版本。
             after["Version"] > t["DeathAtDispatch"] == before["Version"] + 1))


def rumor_seal(task, e, t):
    """旧回执的传闻按关键词临时建立，不带注册监听器的 Gate 字段。验证实际入墓与封印链。"""
    if (task.get("Effect") != "Keyword_传闻" or task.get("Zone") != "Graveyard"
            or task.get("Timing") != "OnEnterGraveyard" or t.get("Effect") != task["Effect"]
            or any(t.get(k) is not None for k in ("GateOrigin", "GateEvent", "GateSourceVersion", "GateEventCard"))
            or e.get("MatchedOutcome") != "Succeeded" or e.get("MatchedCompleted") != 1):
        return False
    before, after, entry = e.get("SourceBefore") or {}, e.get("SourceAfter") or {}, t.get("Enqueued") or {}
    source = t.get("Source")
    steps, changes = t.get("Steps") or [], t.get("ActionChanges") or []
    if not source or len(steps) != 1 or len(changes) != 1:
        return False
    step, action = steps[0], changes[0]
    target = step.get("Target")
    moves = {(c["Field"], c.get("From"), c.get("To")) for c in action.get("Changes", []) if c["Uid"] == source}
    return bool(target and source == e.get("SourceUid") == t.get("EventCard") == before.get("Uid")
                == entry.get("Uid") == after.get("Uid") and task["Zone"] == before.get("Zone") == entry.get("Zone")
                == step.get("SourceZone") == e.get("SourceZone") and after.get("Zone") == "SealedZone"
                and type(entry.get("Version")) is int and type(after.get("Version")) is int
                and entry["Version"] == before.get("Version") == step.get("Version") < after["Version"]
                and step.get("Verb") == action.get("Verb") == "Seal"
                and step.get("Effect") == action.get("Effect") == task["Effect"]
                and ("zone", "Graveyard", "SealedZone") in moves and ("seal", None, target) in moves)


def event_result(task, rule, row):
    e = row["证据"]
    t = e.get("Resolution")
    if not t:
        return "缺入栈快照"
    if t["Timing"] != task["Timing"]:
        return "时机待复核"
    if "GateOrigin" in t:
        if rumor_seal(task, e, t):
            return "触发记录吻合"
        # 部分监听器复用基础事件。移动进入地区也能触发监听其他角色进入的效果。
        aliases = {"EnterTriggerOther": ("EnterTrigger", "OnMove"), "UncoverTriggerOther": ("UncoverTrigger",),
                   "OnMoveOther": ("OnMove",), "OnSealedOther": ("OnSealed",)}
        # 落单的麋鹿写的是进入地区。移动本人至目标地区也满足，不能放宽普通进场触发。
        if (task.get("Effect") == "WM082_2_DrawInMatchingArea" and t.get("GateEvent") == "OnMove"
                and t.get("Source") and t["Source"] == t.get("GateEventCard") == t.get("EventCard")
                == t["Enqueued"].get("Uid") and t.get("Area") and t["Area"] == t["Enqueued"].get("AreaUid")):
            aliases["EnterTrigger"] = ("OnMove",)
        if task["Timing"] == "OnSecretDuelEnded" and task["Zone"] != "DuelShown":
            # 留场监听者 BQ007 在归还展示牌前收集，展示牌本身仍只认对抗结束事件。
            aliases["OnSecretDuelEnded"] = ("OnSecretDuelEndingBeforeShownReturn",)
        if t.get("GateEvent") not in (task["Timing"], *aliases.get(task["Timing"], ())):
            return "实际收集事件不符"
        version = t.get("GateSourceVersion")
        if (t.get("GateOrigin") != task["Zone"] or type(version) is not int
                or not 0 <= version <= t["Enqueued"]["Version"]):
            return "事件来源区或版本不符"
    subject, _ = event_subject(t)
    if rule and rule.get("EventCardExcludeSelf") and (not subject or subject == t["Source"]):
        return "应排除自身的事件待复核"
    if t["Timing"] == "UncoverTrigger" and t.get("GateEventCard") != t["Source"]:
        return "现身事件对象待复核"
    if rule and rule.get("EventCardMustBeSelf"):
        if not t.get("GateEventCard") or subject != t["Source"] or subject != t["Enqueued"]["Uid"]:
            return "事件对象待复核"
        if t["Timing"] == "OnCardDied" and not (self_death(e, t) or death_at_dispatch(e, t)):
            return "死亡快照待复核"
    if t["Timing"] == "OnSealedOther" and (not t["EventCard"] or t["EventCard"] == t["Source"]):
        return "封印对象待复核"
    return "触发记录吻合"


def expanded_actions(task, row, cores):
    actions = task["Actions"]
    if "InvokeCoreAbility" not in actions:
        return actions
    selected = [cores[uid] for uid in set(row.get("调用席牌表", [])) if uid in cores]
    if len(selected) != 1:
        return actions
    invocation = selected[0]
    return [verb for action in actions for verb in (invocation if action == "InvokeCoreAbility" else [action])]


def step_specs(task, rule):
    if not rule:
        return []
    branch = task["Branch"]
    index = int(branch.split(":")[-1]) if ":mode:" in branch else 0
    mode = next((m for m in rule["Modes"] if m["Index"] == index), None)
    return (mode.get("Steps") or []) if mode else []


def decision_result(expected, specs, verbs, decisions):
    """以单次入栈为界。逐目标动作须逐一匹配当次筛选顺序，可选决定发生在派发之后。"""
    if [s["Verb"] for s in decisions if s["Reason"] == "Dispatch"] != verbs:
        return "分步记录与派发不一致"
    if [s["Verb"] for s in specs] != expected:
        # 同一条目快照的核心固定，BQ063 会连续调用两次。按声明逐处展开，不能吞掉末尾独立遏制。
        calls = sum(s["Verb"] == "InvokeCoreAbility" for s in specs)
        if not calls:
            return "分步声明待复核"
        start = next(i for i, s in enumerate(specs) if s["Verb"] == "InvokeCoreAbility")
        size, remainder = divmod(len(expected) - len(specs) + calls, calls)
        block = expected[start:start+size]
        specs = [step for spec in specs for step in (
            [dict(Verb=v) for v in block] if spec["Verb"] == "InvokeCoreAbility" else [spec])]
        if size <= 0 or remainder or [s["Verb"] for s in specs] != expected:
            return "调用核心展开待复核"
    i, skipped = 0, []
    for step in specs:
        verb = step["Verb"]
        if i >= len(decisions) or decisions[i]["Verb"] != verb:
            return "部分执行待复核" if not decisions[i:] else "动作位置待复核"
        fact = decisions[i]
        why = fact["Reason"]
        if why in ("ConditionFalse", "DependencyFailed", "VersionChanged"):
            if not {"ConditionFalse": bool(step.get("RequirePredicate")) and
                    fact.get("Predicate") == step.get("RequirePredicate"),
                    "DependencyFailed": step.get("ThenDependent"),
                    "VersionChanged": step.get("RequireSourceVersionUnchanged")}[why]:
                return "跳过依据与声明不符"
            skipped.append({"ConditionFalse": "条件未满足", "DependencyFailed": "依赖未成立",
                            "VersionChanged": "来源版本变化"}[why])
            i += 1
            continue
        if step.get("PerTarget"):
            if why != "MassBegin":
                return "缺逐目标起点"
            i += 1
            seen = set()
            while i < len(decisions) and decisions[i]["Reason"] == "Eligible":
                target = decisions[i].get("Target")
                if (not target or target in seen or decisions[i]["Verb"] != verb or i + 1 >= len(decisions)
                        or decisions[i+1]["Reason"] != "Dispatch" or decisions[i+1]["Verb"] != verb
                        or decisions[i+1].get("Target") != target):
                    return "逐目标对象或次数不符"
                seen.add(target)
                i += 2
            if i >= len(decisions) or decisions[i]["Reason"] != "MassEnd" or decisions[i]["Verb"] != verb:
                return "逐目标区间不完整"
            if not seen:
                skipped.append("无符合目标")
            i += 1
            continue
        if why != "Dispatch":
            return "动作位置待复核"
        i += 1
        if i < len(decisions) and decisions[i]["Reason"] in ("OptionalAccepted", "OptionalDeclined"):
            if not step.get("Optional") or decisions[i]["Verb"] != verb:
                return "可选决定与声明不符"
            if decisions[i]["Reason"] == "OptionalDeclined":
                skipped.append("放弃可选步骤")
            i += 1
    if i != len(decisions):
        return "顺序或额外动作待复核"
    return "、".join(dict.fromkeys(skipped)) or "顺序与次数吻合"


def chain_result(task, row, expected, specs=()):
    t = row["证据"].get("Resolution")
    if not t:
        return "缺入栈快照", []
    verbs = [s["Verb"] for s in t["Steps"] if s["Effect"] == task["Effect"]]
    if "Decisions" in t and specs:
        facts = [s for s in t["Decisions"] if s["Effect"] == task["Effect"]]
        if verbs != expected and Counter(verbs) == Counter(expected):
            return "同一分支动作次序不符", verbs
        return decision_result(expected, specs, verbs, facts), verbs
    if verbs == expected:
        return "顺序与次数吻合", verbs
    if Counter(verbs) == Counter(expected):
        return "同一分支动作次序不符", verbs
    # 只合并声明为逐目标执行且在本链中唯一的步骤。两个独立洗回必须保留两次。
    mass = {s["Verb"] for s in specs if s["PerTarget"] and expected.count(s["Verb"]) == 1}
    if mass:
        compact = []
        for v in verbs:
            if not compact or compact[-1] != v or v not in mass:
                compact.append(v)
        if compact == expected:
            return "逐目标顺序吻合，数量待核", verbs
        if Counter(compact) == Counter(expected):
            return "同一分支动作次序不符", verbs
    # 可选或条件动作允许不执行，避免把它们判为规则错误，也不按完整链取证。
    remaining = iter(expected)
    if all(v in remaining for v in verbs):
        return "部分执行待复核", verbs
    return "顺序或额外动作待复核", verbs


def remaining_effects(triggers, chains):
    """同一任务可同时缺少触发和复合证据。按任务去重后直接交给 --scenarios。"""
    missing = defaultdict(list)
    for rows, wanted, topic in ((triggers, "触发记录吻合", "触发条件"), (chains, "顺序与次数吻合", "复合结算")):
        passed = {x["任务"] for x in rows if x["成功结算"] and x["核查"] == wanted}
        for task in sorted({x["任务"] for x in rows if not x["限制"]} - passed):
            missing[task].append(topic)
    return [dict(Key=k, Topics=missing[k]) for k in sorted(missing)]


def followup_rows(extra, usage):
    """提供可直接排查的失败阶段。一次成功可结束补测，其他尝试仍在逐局表中。"""
    misses = {x["任务"]: x for x in usage["分支归因"]}
    groups = defaultdict(list)
    for topic in ("触发条件", "复合结算"):
        for row in extra[topic]:
            groups[row["任务"], topic].append(row)
    for item in extra["待补测"]:
        key = item["Key"]
        record = misses.get(key, {})
        topic = item["Topics"][-1]
        attempts = groups[key, topic]
        best = max(attempts, key=lambda a: (a["成功结算"], bool(a["结算"]), a["核查"] != "未入栈",
                                           bool(a.get("同牌现身")), bool(a.get("同牌暗藏"))))
        hint = record.get("建议") or "核对逐目标数量、条件动作和可选步骤"
        if best["时机"] == "UncoverTrigger" and best["核查"] == "未入栈":
            hint = ("同牌有现身，核对事件对象、合法目标和来源版本" if best.get("同牌现身") else
                    "同牌有暗藏，核对现身费用、忠诚与行动窗口" if best.get("同牌暗藏") else
                    "核对起手、暗藏资格和可用地区")
        yield dict(任务=key, 牌号=best["牌号"], 牌名=best["牌名"], 缺证=" / ".join(item["Topics"]),
                   反复未命中=record.get("反复未命中", 0), 尝试=best["尝试"], 时机=best["时机"],
                   触发条件=(groups[key, "触发条件"] or [{}])[0].get("条件"),
                   核查=best["核查"], 结算=best["结算"], 预期顺序=best.get("预期顺序"),
                   实际顺序=best.get("实际顺序"), 归因=record.get("归因") or best["核查"],
                   建议=hint,
                   复现标识=best["复现标识"], 种子=best["种子"])


def report(scan, tasks, branches, runs, tests):
    by_task = defaultdict(list)
    for row in runs:
        by_task[row["任务"]].append(row)
    registry = {(card["Code"], e["Id"]): e for card in scan["Cards"] + scan["Forms"] for e in card["Effects"]}
    cores = {card["Uid"]: (["ChooseInvokedCoreTarget"] if e["Id"] == "BQ045_3_CoreLockAndCurb" else []) +
             e["Modes"][0]["Actions"] for card in scan["Cards"] if card["Kind"] == "core"
             for e in card["Effects"] if e["Timing"] == "CoreAbility" and len(e["Modes"]) == 1}
    passive, errors = passive_rows(scan, branches, tests)
    fixtures = fixed_reference(tests)
    errors.extend("缺专项固定对照或未通过 " + x["方法"] for x in fixtures if not x["通过"])
    active, triggers, chains, cases = {r["任务"]: r for r in branches}, [], [], []
    for key in probe_keys():
        rows = by_task[key]
        proven = [r for r in rows if r.get("卡效断言")]
        if not proven or (key.split("|")[1] and active[key]["状态"] != "已核查"):
            errors.append("缺专项断言或同分支固定证据 " + key)
        example = next((r for r in proven if r["证据"]["Resolution"]["MarksBefore"]), next(iter(proven), {}))
        cases.append(dict(牌号=key[:5], 牌名=tasks[key]["Name"] if key in tasks else "", 任务=key, 总局=len(rows),
                          通过局=len(proven), 结果=example.get("卡效断言", ""), 种子=example.get("种子"),
                          席位=example.get("席位"), 先手=example.get("先手"), 复现标识=example.get("标识", "")))
    if not any(r.get("卡效断言") and r["任务"].startswith("XQ002|") and
               r["证据"]["Resolution"]["MarksBefore"] > 0 for r in runs):
        errors.append("XQ002 未实际移除势力标志")
    for key, task in sorted(tasks.items()):
        trigger = task["Branch"].split(":")[0] == "trigger"
        compound = len(task["Actions"]) > 1
        if not (trigger or compound):
            continue
        rows = by_task[key]
        rule = registry.get((task["Code"], task["Effect"]))
        specs = step_specs(task, rule)
        if compound and not task["Block"] and [s["Verb"] for s in specs] != task["Actions"]:
            errors.append("缺失或不匹配的分步规则 " + key)
        base = dict(牌号=task["Code"], 牌名=task["Name"], 任务=key, 时机=task["Timing"],
                    限制=task["Block"], 尝试=len(rows), 绑定固定场景通过=int(active[key]["固定场景"]))
        if not rows and not task["Block"]:
            errors.append("缺少可调度任务 " + key)
        # 每次尝试单独保留证据，避免后一次成功掩盖旧的跳过或失效。
        for row in rows or [None]:
            e = row["证据"] if row else {}
            t = e.get("Resolution") or {}
            setup = (row or {}).get("同席同牌准备") or {}
            item = dict(base, 复现标识=row["标识"] if row else "", 种子=row["种子"] if row else "",
                        同牌暗藏=setup.get("DeployCovert"), 同牌现身=setup.get("RevealCovert"),
                        结算=e.get("MatchedOutcome") or "", 成功结算=int(bool(e.get("MatchedCompleted"))),
                        独立结果断言=row.get("卡效断言", "") if row else "")
            state = ("受限" if task["Block"] else "待调度") if not row else (
                "未入栈" if not e.get("MatchedEnqueued") else "")
            if not state and not t:
                errors.append(f"{key} {item['复现标识']} 已入栈却缺少结算快照")
            if trigger:
                event = state or event_result(task, rule, row)
                if not state and t and event != "触发记录吻合":
                    errors.append(f"{key} {item['复现标识']} {event}")
                subject, basis = event_subject(t)
                triggers.append(dict(item, 核查=event, 条件=(rule or {}).get("Predicate"),
                                     限自身=bool((rule or {}).get("EventCardMustBeSelf")),
                                     排除自身=bool((rule or {}).get("EventCardExcludeSelf")),
                                     来源区=e.get("SourceZone"), 来源实例=t.get("Source"),
                                     入栈区=(t.get("Enqueued") or {}).get("Zone"), 上下文对象=t.get("EventCard"),
                                     事件对象=subject, 对象依据=basis,
                                     死亡地=t.get("DeathArea"), 死亡版本=t.get("DeathVersion"),
                                     封印宿主=t.get("SealedOn"), 目标地区=t.get("Area")))
            if compound:
                expected = expanded_actions(task, row or {}, cores)
                verdict, verbs = (state, []) if state else chain_result(task, row, expected, specs)
                if verdict == "同一分支动作次序不符" or verdict.endswith(("不一致", "不符", "不完整")):
                    errors.append(f"{key} {verdict}")
                chains.append(dict(item, 核查=verdict, 声明顺序=" → ".join(task["Actions"]),
                                   可选步骤=[i for i, s in enumerate(specs, 1) if s["Optional"]],
                                   依赖前步=[i for i, s in enumerate(specs, 1) if s["ThenDependent"]],
                                   逐目标步骤=[i for i, s in enumerate(specs, 1) if s["PerTarget"]],
                                   预期顺序=" → ".join(expected), 实际顺序=" → ".join(verbs)))
    def count(items, good):
        return len({x["任务"] for x in items if x["核查"] == good and x["成功结算"]})
    retries = remaining_effects(triggers, chains)
    totals = dict(专项通过=sum(x["通过局"] > 0 for x in cases),
                  可调度触发=len({x["任务"] for x in triggers if not x["限制"]}),
                  触发记录吻合且成功=count(triggers, "触发记录吻合"),
                  可调度复合=len({x["任务"] for x in chains if not x["限制"]}),
                  复合顺序吻合且成功=count(chains, "顺序与次数吻合"), 作用区通过=sum(x["区域通过"] for x in passive),
                  前置开关通过=sum(x["前置通过"] for x in passive), 实卡开关通过=sum(x["实卡生效及撤销"] for x in passive),
                  待补测任务=len(retries))
    return dict(专项=cases, 固定对照=fixtures, 触发条件=triggers, 复合结算=chains, 持续效果=passive,
                汇总=totals, 待补测=retries, 缺口=errors)
