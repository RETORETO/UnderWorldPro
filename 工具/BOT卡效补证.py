"""复核同一版的 BOT 回执和显式 --effect-trace 的固定测试，保留未覆盖入口。"""
import argparse
from collections import defaultdict
from pathlib import Path

import bot_batch as b
import bot_effect_checks as ec
import bot_result_review as review_results
from bot_action_evidence import action_rows, specific_result
from bot_settlement_checks import CONTRACTS, check_dispatches
import BOT全池核查 as audit
import BOT全卡池探索 as pool
import BOT探索核查 as base

PLAN = Path(__file__).with_name("bot-effect-followup.json")
OK_EVENT = "触发记录吻合"
OK_CHAIN = "顺序与次数吻合"

# 附加局面必须同时满足原合同、指定方法通过、效果、模板、来源、模式和同一条栈记录。
# CQ009 和 CQ036 的执行用例在原合同之外，显式补绑定，禁止跨其他用例拼接。
SUPPLEMENTAL = {
    "CQ006_4a_TokenOnSorceryPlayed":
        ("BotEffectWindowTests", "TestCQ006_FriendlySpellCreatesOneToken"),
    "CQ009_2_ReanimateFromGraveIfWonDuelThisTurn":
        ("Np47Np49Tests", "TestCQ009_结束步骤目标在入栈前选定且落点用触发时快照"),
    "CQ010_3_PrepareStepTokenIfMostCardsInHand":
        ("BotEffectWindowTests", "TestCQ010_HandLeadAtTurnStart"),
    "CQ010_2_EnterDrawDiscardRepeatPerSecret":
        ("BotEffectWindowTests", "TestCQ010_HandLeadAtTurnStart"),
    "CQ013_1_DestroyOrPlaceMark":
        ("BotEffectWindowTests", "TestCQ013_DoomsdayDestroyedAreaGetsMark"),
    "CQ021_4_DeathDrawByIconCount":
        ("BotEffectWindowTests", "TestCQ021_DeathUsesIconSnapshot"),
    "CQ027_4_PrepareStepGraveCardToDeckBottom":
        ("BotEffectWindowTests", "TestCQ027_GraveReturnCreatesOneZombie"),
    "CQ029_4_BarrierOnOtherUniqueAllyEnter":
        ("Cq029LoyaltySubstitutionTests", "TestCq029_真实进场触发保留对象和版本"),
    "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare":
        ("BotEffectWindowTests", "TestCQ032_SealNightmareBeforeTakingControl"),
    "CQ036_1_BlackBladeOnSorceryPlayed":
        ("CqTenQuestionsFinishTests", "TestCQ036_放黑刀后按最终黑刀数严格小于横置本地区敌方角色"),
    "JC048_1_PreparePlaceDamageSacrifice":
        ("BotEffectWindowTests", "TestJC048_CountAfterPlacementThenSacrifice"),
    "JC127_1_ClearPowerMarksThenDestroyAll":
        ("BotEffectWindowTests", "TestJC127_RemoveBothMarksThenDestroy"),
    "JZ044_1_EnterLatentCriminalThenDraw":
        ("BotEffectWindowTests", "TestJZ044_OnlyLocalCriminalThenDraw"),
    "JZ041_2_ExtraTraumaOnHostDamaged":
        ("JZCardBatchCTests", "TestJZ041_宿主受伤追加创伤"),
    "LC002_1_WeiMing":
        ("BotEffectWindowTests", "TestLC002_WinnerMustBeLocal"),
    "WM024_2_UncoverStrikePerExposed":
        ("BotEffectWindowTests", "TestWM024_LethalStrikeOnRenownDraws"),
    "WM067_3_QuickSealOntoIconCharacter":
        ("BotEffectWindowTests", "TestWM067_SealThenTapAndDrawWithSecret"),
    "XQ006_2_SealTappedCharacterOntoCouncil":
        ("BotEffectWindowTests", "TestXQ006_SealOnlyLocalTappedTarget"),
}


def family(t):
    timing = t["Timing"]
    for name, group in (
        ("隐秘对抗与展示", ("OnSecretDuelEnded", "OnSecretDuelWon")),
        ("进场与旁观进场", ("EnterTrigger", "EnterTriggerOther")),
        ("暗藏后现身", ("UncoverTrigger", "UncoverTriggerOther")),
        ("死亡或离场", ("OnCardDied", "OnDestroyed", "OnCardLeft")),
        ("弃牌与墓地", ("OnDiscard", "OnEnterGraveyard", "OnLeaveGraveyard", "OnDeckCardsEnteredGraveyard")),
        ("跨回合存活", ("OnTurnStarted", "OnTurnEnded")),
        ("地区与胜负", ("AreaWinTrigger", "OnTaskAreaWon", "OnAreaWon", "OnInvestigationWon",
                     "OnPowerCombatEnded", "OnCombatWon")),
        ("宿主与附着", ("OnAttached", "OnSealedOther", "AttachmentActivated")),
        ("事务支付与选目标", ("OnSorceryCast",)),
    ):
        if timing in group:
            return name
    return "其他独立事件与主动能力"


def from_fixed(t, x):
    """只读单一入栈实例。禁止拿收集记录的门禁填入另一次直接调用。"""
    trigger = t["Branch"].startswith("trigger")
    if x["kind"] in ("Direct", "Collected"):
        return None
    if trigger and x["kind"] != "Trigger":
        return None
    facts = [{k[0].upper() + k[1:]: v for k, v in d.items()} for d in x["decisions"]]
    src = x["source"]
    trace = dict(Source=src, Timing=x.get("timing"), GateEvent=x.get("event"),
                 GateOrigin=x.get("origin"), GateEventCard=x.get("eventCard"), EventCard=x.get("contextCard"),
                 GateSourceVersion=x.get("gateVersion"), DeathCard=x.get("deathCard"),
                 DeathZone=x.get("deathZone"), DeathVersion=x.get("deathVersion"), DeathArea=x.get("deathArea"),
                 Enqueued=dict(Uid=src, Version=x["enqueuedVersion"], Zone=x["zone"]),
                 DispatchSource=dict(Uid=src, Version=x.get("sourceAtDispatch"), Zone=x.get("zoneAtDispatch")),
                 DeathAtDispatch=x.get("deathAtDispatch"),
                 Steps=[dict(Verb=v, Effect=t["Effect"]) for v in x["verbs"]], Decisions=facts)
    return dict(证据=dict(SourceUid=src, SourceZone=x.get("origin") or x["zone"],
                        Resolution=trace, MatchedOutcome=x.get("outcome")), 调用席牌表=[x.get("core")])


def missing_event_hint(task, attempts):
    """仅用于安排下一次探索。同席总数不能证明指定实例满足了条件。"""
    if any(r["同席同效果结算"] for r in attempts):
        return "同效果有结算，需区分实例、模式和来源区"
    if task["Timing"] == "UncoverTrigger":
        if any(r["同席同牌准备"].get("RevealCovert") for r in attempts):
            return "同牌现身已受理，检查触发条件与目标"
        if any(r["同席同牌准备"].get("DeployCovert") for r in attempts):
            return "同牌已暗藏，未见现身受理"
        return "未见同牌暗藏或现身受理"
    if task["Zone"] == "DuelShown":
        return "未取得目标展示牌的对抗结束触发"
    if task["Zone"] == "DeckRegistered":
        return "牌库监听需配套事件"
    if task["Zone"] == "ScoreZone":
        return "未见任务地区得分后的指定触发"
    field = any(r["同席同牌区域"]["FieldEntries"] for r in attempts)
    grave = any(r["同席同牌区域"]["GraveyardEntries"] for r in attempts)
    if task["Zone"] in ("AreaZone", "AttachedZone") and not field:
        return "同席同牌未进场"
    if task["Zone"] == "Graveyard" and not grave:
        return "同席同牌未入墓"
    if task["Timing"] == "OnCardDied" and not grave:
        return "同席同牌进场未入墓，核对死亡对象与去向"
    if task["Timing"] in ("OnTurnStarted", "OnTurnEnded"):
        return "核对跨回合存活、姿态及阶段前置"
    if task["Timing"] in ("EnterTrigger", "EnterTriggerOther"):
        return "已有进场记录，核对类别、忠诚、秘社与选目标"
    return "核对事件发起方、对象、目标与前置"


def evidence(task, rule, cores, row):
    e = row["证据"]
    trace = e.get("Resolution") or {}
    gate, chain, observed, expected = "", "", [], []
    trigger = task["Branch"].startswith("trigger")
    if trigger:
        gate = ec.event_result(task, rule, row) if trace else "未入栈"
    elif trace and e.get("SourceZone") != task["Zone"]:
        gate = "支付前来源区待核"
    if len(task["Actions"]) > 1:
        expected = ec.expanded_actions(task, row, cores)
        chain, observed = ec.chain_result(task, row, expected, ec.step_specs(task, rule))
    elif task["Effect"] == "JC012_2_Tap":
        # 原复合项修正为发动时牺牲、结算时横置。支付前区、入栈区和唯一派发都必须对应。
        expected = ["Tap"]
        chain, observed = ec.chain_result(task, row, expected, ec.step_specs(task, rule))
        if trace and (trace["Enqueued"]["Zone"] != "Graveyard" or task["Actions"] != expected):
            chain = "发动时牺牲或结算声明不符"
    if chain and trace and "Decisions" not in trace:
        chain = "分步记录不完整"
    success = e.get("MatchedOutcome") == "Succeeded" and bool(trace)
    full = success and gate in ("", OK_EVENT) and chain in ("", OK_CHAIN)
    return dict(触发=gate, 复合=chain, 结算=e.get("MatchedOutcome") or "", 完整=int(full),
                预期=" → ".join(expected), 派发=" → ".join(observed),
                来源实例=trace.get("Source"), 实际事件=trace.get("GateEvent"), 事件对象=ec.event_subject(trace)[0],
                来源区=e.get("SourceZone"), 入栈区=(trace.get("Enqueued") or {}).get("Zone"),
                逐步记录=trace.get("Decisions") or [])


def result_evidence(task, row, tests, rec):
    """十问和补证用同一个原始结算条目。空操作对照不当正例。"""
    effect, e = task["Effect"], row["证据"]
    change, facts = ec.natural_change(effect, e)
    steps = action_rows(e)
    if change is None:
        change, facts = specific_result(effect, e, steps)
    checks = review_results.CASES["动作"].get(effect)
    if checks:
        status, explanation = review_results.classify(e)
        rec.update(动作结果=status, 专项说明=explanation,
                   实卡对照通过=int(review_results.fixed_ok(checks, tests)), 对照方法=" | ".join(checks))
        if change is None and status == review_results.POSITIVE:
            change, facts = True, explanation
    rec.update(结果核验=change, 结算变化=facts, 动作核查=steps,
               逐步判据=check_dispatches(e) if task["Key"] in CONTRACTS else [])
    if change is False:
        rec["完整"] = 0
    return rec


def fixed_table(files):
    index = defaultdict(list)
    for path in files:
        for suite in b.load(path)["suites"]:
            for method in suite["methods"]:
                if method["status"] == "passed":
                    index[suite["name"], method["name"]].extend(method.get("effectTraces") or [])
    return index


def bound(task, refs, index):
    for ref in sorted(refs):
        for trace in index.get(ref, ()):
            if (trace["effect"], trace["template"]) != (task["Effect"], task["Uid"]):
                continue
            if ":mode:" in task["Branch"] and task["Branch"].split(":")[-1] not in (trace.get("modes") or "").split(","):
                continue
            yield ".".join(ref), trace


def review(folders, files, plan):
    catalog, bindings = audit.catalog()
    tasks, scan = audit.load_queue(folders[0], catalog)
    assembly = scan["Assembly"]
    issues, invalid = [], []
    tests = base.fixed_results(files, issues, {assembly})
    scenarios = {s: base.verify_scenario(s, bindings, tests) for s in bindings}
    index = fixed_table(files)
    cases = {c["Key"]: c for c in plan}
    b.require(len(cases) == len(plan) and cases.keys() <= tasks.keys(), "未知或重复的补测任务")
    for k, case in cases.items():
        old = case.get("PreviousKey", k).split("|")
        b.require(old[:2] + old[3:] == k.split("|")[:2] + k.split("|")[3:] and
                  (old[2] == tasks[k]["Zone"] or (old[2], tasks[k]["Zone"]) in
                   {("AreaZone", "DuelShown"), ("AreaZone", "ScoreZone"), ("AreaZone", "DeckRegistered")}),
                  "来源区以外的任务身份发生变化 " + k)
    runs, pending, duplicates = audit.collect(folders, tasks, assembly, invalid)
    by_task = defaultdict(list)
    for row in runs:
        by_task[row["任务"]].append(row)
    b.require(by_task.keys() <= cases.keys(), "对局超出所选清单")
    passive, errors = ec.passive_rows(scan, [], tests)
    review_results.passive_evidence(passive, tests)
    for item in passive:
        item.pop("绑定固定场景通过")  # 这里只核持续效果，不加载全池 observe 分支。
    issues.extend(errors)
    promised = {e for ids in ec.LIFECYCLES.values() for e in ids.split()}
    issues.extend("实卡持续效果缺失 " + k for k in sorted(promised - {r["效果"] for r in passive}))
    reg = {(c["Code"], e["Id"]): e for c in scan["Cards"] + scan["Forms"] for e in c["Effects"]}
    cores = {c["Uid"]: (["ChooseInvokedCoreTarget"] if e["Id"] == "BQ045_3_CoreLockAndCurb" else []) +
             e["Modes"][0]["Actions"] for c in scan["Cards"] if c["Kind"] == "core"
             for e in c["Effects"] if e["Timing"] == "CoreAbility" and len(e["Modes"]) == 1}
    results, details = [], {}
    for key, case in cases.items():
        task = tasks[key]
        rule = reg[task["Code"], task["Effect"]]
        contract = audit.expectation(task, catalog, scenarios, False)
        ready = contract["独立预期"] and contract["固定场景"]
        if not ready or not by_task[key]:
            issues.append("未通过对应固定场景或缺少有效对局 " + key)
        if [s["Verb"] for s in ec.step_specs(task, rule)] != task["Actions"]:
            issues.append("分步声明不符 " + key)
        refs = {(r["suite"], r["method"]) for s in contract["场景"]
                for r in scenarios[s]["bindings"] if r["passed"]}
        supplement = SUPPLEMENTAL.get(task["Effect"])
        if supplement:
            reports = tests.get(supplement, [])
            if reports and all(status == "passed" for status, _, _ in reports):
                refs.add(supplement)
            else:
                issues.append("附加固定用例缺失或未通过 " + ".".join(supplement))
        bot, fixed, other = [], [], []
        for row in by_task[key]:
            rec = evidence(task, rule, cores, row)
            result_evidence(task, row, tests, rec)
            if any(s["结果"] == "无效" for s in rec["动作核查"]):
                issues.append(f"{key} {row['标识']} 动作记录与派发不一致")
            bot.append(dict(**rec, 标识=row["标识"], 种子=row["种子"], 状态=row["状态"], 席位=row["席位"],
                            终局=row["终局"]))
            if rec["触发"] not in ("", OK_EVENT, "未入栈") or rec["复合"].endswith(("不符", "不一致", "不完整")):
                issues.append(f"{key} {row['标识']} {rec['触发']} {rec['复合']}")
        for method, trace in bound(task, refs, index):
            row = from_fixed(task, trace)
            if row is None:
                other.append(dict(方法=method, 记录=trace))
                continue
            rec = evidence(task, rule, cores, row)
            fixed.append(dict(**rec, 方法=method, 记录=trace))
            if rec["结算"] == "Succeeded" and (rec["触发"] not in ("", OK_EVENT, "支付前来源区待核")
                                            or rec["复合"].endswith(("不符", "不一致", "不完整"))):
                issues.append(f"{key} {method} {rec['触发']} {rec['复合']}")
        details[key] = dict(场景=contract["场景"], 附加用例=supplement, BOT=bot, 固定=fixed, 非入栈=other)
        hits = sorted((x for x in bot if x["完整"]), key=lambda x: not x["终局"])
        proofs = [x for x in fixed if x["完整"]]
        direct = [x for x in other if x["记录"]["kind"] == "Direct" and x["记录"]["verbs"]]
        gates = [x for x in other if x["记录"]["kind"] == "Collected" and x["记录"]["origin"] == task["Zone"]]
        status = ("证据无效" if not ready else "BOT完整结算" if hits else "仅固定完整结算" if proofs else
                  "仅部分入栈证据" if fixed else "收集及直接调用" if gates and direct else "仅收集" if gates else
                  "仅直接调用" if direct else "仅绑定场景")
        def negative(rows):
            return " / ".join(sorted({v for x in rows for v in (x["触发"], x["复合"], x["结算"])
                                     if v not in ("", OK_EVENT, OK_CHAIN, "Succeeded")}))
        if hits:
            reason = "同次完整结算"
        elif any(r["结果核验"] is False and r["结算"] == "Succeeded" for r in bot):
            reason = "已结算但实效缺失或缺状态证据"
        elif any(r["命中"] for r in by_task[key]):
            reason = "成功结算但未走完全部步骤"
        elif any(r["阶段"]["入栈"] for r in by_task[key]):
            reason = "已入栈后跳过或未完成"
        elif task["Branch"].startswith("trigger"):
            reason = "未见指定来源和时机入栈"
        elif any(r["阶段"]["受理"] for r in by_task[key]):
            reason = "受理后未进入指定分支"
        else:
            reason = "未形成可用窗口或目标"
        hint = missing_event_hint(task, by_task[key]) if reason == "未见指定来源和时机入栈" else reason
        results.append(dict(任务=key, 牌号=task["Code"], 牌名=task["Name"], 时机=task["Timing"], 共性=family(task),
                            原缺证=" / ".join(case["Topics"]), 原反复未命中=int(case["Repeated"]),
                            原归因=case["PreviousCause"], 本轮BOT观察=reason, 排查线索=hint,
                            同席同牌入场=sum(q["同席同牌区域"]["FieldEntries"] for q in by_task[key]),
                            同席同牌入墓=sum(q["同席同牌区域"]["GraveyardEntries"] for q in by_task[key]),
                            前置=rule.get("Predicate"), 限自身=int(rule["EventCardMustBeSelf"]),
                            排除自身=int(rule["EventCardExcludeSelf"]), 结论=status, 固定场景通过=int(ready),
                            BOT尝试=len(bot), BOT成功=sum(r["命中"] for r in by_task[key]),
                            BOT完整=len(hits), BOT完整且终局=sum(x["终局"] for x in hits),
                            固定完整=len(proofs), 仅收集记录数=len(gates), 直接调用数=len(direct),
                            BOT其他路径=negative(bot), 固定其他路径=negative(fixed),
                            复现标识=next((x["标识"] for x in hits), bot[0]["标识"] if bot else ""),
                            用例=" | ".join(sorted({x["方法"] for x in proofs or fixed or direct or gates}))))
    return dict(程序集=assembly, 问题=issues, 异常回执=invalid, 待运行=pending, 重复回执=duplicates,
                固定报告=[str(f) for f in files], 固定用例=len(index), 分支=results, 证据=details, 对局=runs,
                持续效果=passive)


def summarize(rows):
    return dict(任务数=len(rows), BOT成功任务=sum(x["BOT成功"] > 0 for x in rows),
                BOT完整任务=sum(x["BOT完整"] > 0 for x in rows),
                BOT完整且终局=sum(x["BOT完整且终局"] > 0 for x in rows),
                固定完整任务=sum(x["固定完整"] > 0 for x in rows),
                仅固定完整任务=sum(x["固定完整"] > 0 and not x["BOT完整"] for x in rows),
                仍缺完整结算=sum(not (x["固定完整"] or x["BOT完整"]) for x in rows))


def natural_evidence(report):
    """保留逐局反例，只有无异常的完整局能独立证明一个分支。"""
    attempts = {x["标识"]: x for x in report["对局"]}
    for key, detail in report["证据"].items():
        for rec in detail["BOT"]:
            game = attempts[rec["标识"]]
            clean = (game["完整局配置"] and game["终局"] and
                     all(game[k] == 0 for k in ("挂起", "未回执", "拒绝", "无效操作")))
            complete = bool(clean and rec["完整"] and rec.get("结果核验") is not False)
            checked = rec.get("结果核验")
            note = ("同次结算已核对状态变化" if complete and checked is True else
                    "未取得预期的状态变化" if checked is False else game["说明"])
            yield dict(任务=key, 标识=rec["标识"], 席位=game["席位"], 先手=game["先手"], 种子=game["种子"],
                       卡组=" / ".join(game["卡组"]), 配合步骤=" ".join(game.get("配合步骤", ())),
                       合格终局=int(clean), 同次完整结算=int(complete),
                       结果核验=rec.get("结果核验"), 结算变化=rec.get("结算变化", ""),
                       触发=rec["触发"], 结算=rec["结算"], 复合=rec["复合"],
                       进场=game["同席同牌区域"]["FieldEntries"], 入墓=game["同席同牌区域"]["GraveyardEntries"],
                       说明=note, 复现命令=game["复现命令"])


def write_report(report, plan, out):
    out.mkdir(exist_ok=True, parents=True)
    rows, passive = report["分支"], report["持续效果"]
    games = list(natural_evidence(report))
    proven = {g["任务"] for g in games if g["同次完整结算"]}
    valid = {g["标识"] for g in games if g["同次完整结算"]}
    actions, all_steps, exact = [], set(), set()
    checks, checked = [], set()
    verified, controls = [], []
    by_id = {x["标识"]: x for x in games}
    names = {r["任务"]: r["牌名"] for r in rows}
    for key, detail in report["证据"].items():
        for rec in detail["BOT"]:
            ok = rec["标识"] in valid
            steps = rec.get("动作核查") or []
            rules = rec.get("逐步判据") or []
            checks.extend(dict(任务=key, 标识=rec["标识"], 合格完整结算=int(ok), **r) for r in rules)
            if ok and rules and all(r["符合"] for r in rules):
                checked.add(key)
            actions.extend(dict(任务=key, 标识=rec["标识"], 合格完整结算=int(ok), **s) for s in steps)
            if ok and rec.get("结果核验") is True:
                exact.add(key)
            if ok and steps and all(s["结果"] == "变化" for s in steps):
                all_steps.add(key)
            if "动作结果" in rec:
                game = by_id[rec["标识"]]
                positive = rec["动作结果"] == review_results.POSITIVE
                proof = dict(任务=key, 牌号=key.split("|")[0], 牌名=names[key], 结果=rec["动作结果"], 依据=rec["专项说明"],
                             实卡对照通过=rec["实卡对照通过"], 合格终局=game["合格终局"],
                             同次完整结算=int(ok), 种子=game["种子"], 席位=game["席位"], 先手=game["先手"],
                             对照方法=rec["对照方法"], 标识=game["标识"], 复现命令=game["复现命令"])
                (verified if positive else controls).append(proof)
    for row in rows:
        key = row["任务"]
        row.update(专项结果核验=int(key in exact), 全部派发有对应变化=int(key in all_steps),
                   逐步判据通过=int(key in checked), 实效判据通过=int(key in checked | exact))
    missing = [r for r in rows if r["任务"] not in (exact | all_steps)]
    todo = [r for r in rows if not r["BOT完整"] and not r["固定完整"]]
    repeated = [r for r in rows if r["原反复未命中"]]
    summary = dict(全部=summarize(rows), 原反复未命中=summarize(repeated),
                   原部分命中=summarize([x for x in rows if not x["原反复未命中"]]),
                   有效对局=len(report["对局"]), 完整终局=sum(x["终局"] for x in report["对局"]),
                   合格终局=sum(g["合格终局"] for g in games), BOT自然完整任务=len(proven),
                   专项结果核验任务=len(exact), 全部派发有对应变化任务=len(all_steps),
                   两类证据去重任务=len(exact | all_steps), 待核动作任务=len(missing),
                   同次实效验证通过局数=sum(g["同次完整结算"] and g["结果核验"] is True for g in games),
                   持续区域=sum(x["区域通过"] for x in passive), 持续前置=sum(x["前置通过"] for x in passive),
                   实卡持续=sum(x["实卡生效及撤销"] for x in passive),
                   逐卡专项持续=sum(x["实卡专项通过"] for x in passive),
                   持续实卡去重=sum(x["实卡验证通过"] for x in passive),
                   专项正向任务=len({x["任务"] for x in verified if x["实卡对照通过"] and x["同次完整结算"]}),
                   专项已判任务=len({x["任务"] for x in verified + controls if x["实卡对照通过"] and
                                  x["合格终局"] and x["结果"] != review_results.UNKNOWN}))
    for label in ("触发条件", "复合结算"):
        eligible = [r for r in rows if label in r["原缺证"]]
        def proved(r, channel):
            return any(x.get("结果核验") is not False and x["结算"] == "Succeeded" and x["触发"] in ("", OK_EVENT)
                       and (label == "触发条件" or x["复合"] == OK_CHAIN)
                       for x in report["证据"][r["任务"]][channel])
        summary[label] = dict(原缺证=len(eligible), BOT=sum(proved(x, "BOT") for x in eligible),
                              固定=sum(proved(x, "固定") for x in eligible),
                              合并去重=sum(proved(x, "BOT") or proved(x, "固定") for x in eligible))
    summary.update(逐步判据通过=len(checked), 实效判据通过=len(checked | exact))
    report["汇总"] = summary
    origin = {x["Key"]: x for x in plan}
    b.save(out / "卡效补证.json", report)
    b.save(out / "仍缺完整结算.json", [origin[r["任务"]] for r in todo])
    b.save(out / "仍缺BOT完整结算.json", [origin[r["任务"]] for r in rows if not r["BOT完整"]])
    def table(name, items):
        if items:
            pool.table(out / (name + ".csv"), items)
        else:
            (out / (name + ".csv")).write_text("任务,牌号,牌名,结论\n", encoding="utf-8-sig")
    table("分支核查", rows)
    table("逐动作取证", actions)
    table("逐步判据", checks)
    table("待核动作", missing)
    b.save(out / "待核动作.json", [origin[r["任务"]] for r in missing])
    table("逐卡结果", sorted(verified + controls, key=lambda x: x["任务"]))
    table("持续待补", [x for x in passive if not x["实卡验证通过"]])
    table("持续专项", [x for x in passive if x["逐卡用例"]])
    table("自然对战逐局", games)
    table("仍缺自然完整结算", [r for r in rows if r["任务"] not in proven])
    b.save(out / "仍缺自然完整结算.json", [origin[r["任务"]] for r in rows if r["任务"] not in proven])
    table("仍缺完整结算", todo)
    table("持续实卡", [x for x in passive if x["实卡用例"]])
    table("持续效果", passive)
    table("反复未命中归因", [dict(维度=field, 类别=k, **summarize([r for r in repeated if r[field] == k]))
                          for field in ("原归因", "共性", "时机", "本轮BOT观察", "排查线索")
                          for k in sorted({r[field] for r in repeated})])
    attempts = []
    for r in rows:
        for channel in ("BOT", "固定"):
            for x in report["证据"][r["任务"]][channel]:
                reasons = " → ".join(f"{s.get('Verb')}({s.get('Reason')},{s.get('Target') or ''})"
                                     for s in x["逐步记录"])
                attempts.append(dict(任务=r["任务"], 来源=channel, 样本=x.get("标识") or x["方法"],
                                     种子=x.get("种子"), 席位=x.get("席位"), 终局=x.get("终局"), 前置=r["前置"], 过程=reasons,
                                     **{k: v for k, v in x.items() if k not in
                                        ("席位", "种子", "方法", "标识", "状态", "记录", "逐步记录", "动作核查", "终局",
                                         "专项说明", "动作结果", "实卡对照通过", "对照方法")}))
    table("触发核查", [x for x in attempts if x["任务"].split("|")[-1].startswith("trigger")])
    table("复合核查", [x for x in attempts if x["预期"]])
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folders", type=Path, nargs="+", help="同版 BOT全卡池探索 输出目录")
    parser.add_argument("--tests", type=Path, help="同版固定报告所在目录，重复执行的结果须一致")
    parser.add_argument("--suites", action="store_true", help="按本轮扫描和清单输出必须以 --effect-trace 跑的套件")
    parser.add_argument("--require-results", action="store_true", help="核对逐卡动作和持续效果。须包含主清单、正例、对照局和同版固定报告")
    parser.add_argument("--require-dispatch", action="store_true", help="要求当前计划中每项有合格终局的逐步判据或专项正例")
    parser.add_argument("--plan", type=Path, default=PLAN)
    parser.add_argument("-o", "--out", type=Path)
    parser.add_argument("--require-complete", action="store_true", help="任一任务缺完整正例也返回失败")
    parser.add_argument("--require-terminal", action="store_true", help="有 BOT 完整正例的每个任务还须有打到终局的正例")
    parser.add_argument("--require-natural", action="store_true", help="每项任务必须有 BOT 同局完整结算的合格终局，固定局面不补缺")
    parser.add_argument("--require-clean-games", action="store_true", help="所有有效对局须为完整局且无挂起、未回执、拒绝或无效操作")
    args = parser.parse_args()
    plan = b.load(args.plan)
    if args.suites:
        catalog, bindings = audit.catalog()
        tasks, _ = audit.load_queue(args.folders[0], catalog)
        required = {s for x in plan for s in audit.expectation(tasks[x["Key"]], catalog, {}, False)["场景"]}
        suites = {suite for s in required for suite, _ in bindings[s]}
        suites.update(suite for suite, _ in SUPPLEMENTAL.values())
        suites.update(suite for _, suite, _ in ec.FIXTURES)
        if args.require_results:
            suites.update(review_results.required_suites())
        suites.update({"BotPoolTests", "BotExplorationTests", "BotPassiveLifecycleTests", "OnlineEffectChainTests",
                       "P3AreaWinTriggerEffectsTests", "P5VictoryAndUniqueTests", "HostSubCategoryPrereqTests",
                       "CouncilBatch4Tests"})
        print(",".join(sorted(suites)))
        return 0
    if not args.tests or not args.out:
        parser.error("核查需要 --tests 和 --out")
    if args.require_clean_games:
        # 同组共用一份服务端日志。复核旧回执时也要拦住异步费用流程结束后的拒绝。
        for folder in args.folders:
            manifest = b.manifest_data(folder / "manifest.json")
            for log in {Path(r["Log"]) for r in manifest["Rows"] if r["OK"]}:
                local = folder / log.parent.name / log.name
                b.require(b.match_paths(local), f"未找到对局日志凭据 {local}")
    report = review(args.folders, sorted(args.tests.glob("*.json")), plan)
    if args.require_results:
        report["问题"].extend(review_results.gaps(report))
    summary = write_report(report, plan, args.out)
    print(summary)
    for problem in report["问题"][:10]:
        print(problem)
    return int(bool(report["问题"] or report["异常回执"] or report["待运行"]
                    or (args.require_dispatch and summary["实效判据通过"] != len(plan))
                    or (args.require_natural and summary["BOT自然完整任务"] != len(plan))
                    or (args.require_clean_games and summary["合格终局"] != summary["有效对局"])
                    or (args.require_terminal and summary["全部"]["BOT完整任务"] != summary["全部"]["BOT完整且终局"])
                    or (args.require_complete and summary["全部"]["仍缺完整结算"])))


if __name__ == "__main__":
    raise SystemExit(main())
