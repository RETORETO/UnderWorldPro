"""逐任务复算专项判据，从原始回执关联十问。不得用汇总 CSV 或别的执行替代。"""
from collections import defaultdict
import json

from bot_settlement_checks import CONTRACTS


def clean_game(row):
    return row["终局"] and not any(row[k] for k in ("拒绝", "挂起", "未回执", "无效操作"))


def shared_spell(task, e, actions, effects):
    """复数咒语共用出牌栈。仅一张、一次、同席同区且逐动词相合时给出旁证。"""
    if (task["Code"] != "JC062" or task["Zone"] != "Hand" or task["Branch"] != "play"
            or not task["Effect"] or not e.get("Accepted") or not e.get("Submitted")
            or not e.get("SourceUid") or e.get("IntentKind") != "PlayCard" or e.get("SourceZone") != task["Zone"]):
        return ""
    plays = [a for a in actions if a["Kind"] == "PlayCard" and a["Accepted"]]
    stacks = [x for x in effects if x["EntryKind"] == "EventToGraveyard" and x["Enqueued"]]
    if len(plays) != 1 or plays[0]["Accepted"] != 1 or plays[0]["SourceZone"] != task["Zone"] or len(stacks) != 1:
        return ""
    stack = stacks[0]
    if stack["EffectId"] or stack["Enqueued"] != 1 or stack["Completed"] != 1:
        return ""
    verbs = [(x["EffectId"], x["Verb"], x["Dispatched"]) for x in stack["Actions"]]
    if sorted(verbs) != [("JC062_1_InspectUpToTwoCoverts", "Inspect", 1), ("JC062_2_DrawOne", "Draw", 1)]:
        return ""
    return next((v for effect, v, _ in verbs if effect == task["Effect"]), "")


def targeted_result(e):
    """额外正例仅在同一条目检查，不将未选目标、条件未满足等对照当作失败。"""
    effect = e["EffectId"]
    trace = e["Resolution"]
    steps = trace.get("ActionChanges") or []
    before, after = e.get("TargetBefore") or {}, e.get("TargetAfter") or {}
    target = e.get("TargetUid")
    if (not target or before.get("Uid") != target or after.get("Uid") != target
            or before.get("Template") != after.get("Template")):
        return ""
    if effect == "JC107_1_DestroyAttachmentOrAsset" and [a["Verb"] for a in steps] == ["Destroy"]:
        if (before["Zone"] in ("AssetZone", "AttachedZone") and after["Zone"] in ("Graveyard", "HeadquartersZone")
                and after["Version"] > before["Version"] and any(c["Uid"] == target and c["Field"] == "zone"
                and c["From"] == before["Zone"] and c["To"] == after["Zone"] for c in steps[0]["Changes"])):
            return f"目标 {target} 确认从 {before['Zone']} 进入 {after['Zone']}，版本递增"
    if (effect == "JZ046_1_InspectCovertThenMaybeTapAndLock" and before.get("Covert")
            and (before.get("Template") or "").startswith("BH039_")
            and before.get("AreaUid") and before["AreaUid"] == trace["Enqueued"].get("AreaUid")
            and [a["Verb"] for a in steps] == ["Inspect", "Tap", "PlaceCounter"]
            and all(any(c["Uid"] == target and c["Field"] == field and int(c["To"] or 0) - int(c["From"] or 0) == 1
                        for c in step["Changes"]) for step, field in zip(steps[1:], ("tap", "mark:锁定标志")))):
        return f"同区暗藏的罪犯 BH039 {target} 在检视后横置并增加一枚锁定标志"
    return ""


def matches_source(task, e, branch=None):
    trace = e.get("Resolution") or {}
    entry = trace.get("Enqueued") or {}
    return bool(e.get("SourceUid") and trace.get("Source") == e["SourceUid"] == entry.get("Uid")
                and entry.get("Template") == task["Uid"] and e["CardUid"] == task["Code"]
                and type(entry.get("Version")) is int and entry["Version"] >= 0
                and e.get("EffectId") == task["Effect"] == trace.get("Effect")
                and (branch or e["Branch"]) == task["Branch"]
                and e.get("SourceZone") == task["Zone"] and e.get("MatchedCompleted") == 1
                and e.get("MatchedEnqueued") == 1 and e.get("MatchedOutcome") == "Succeeded"
                and (":mode:" not in task["Branch"] or task["Branch"].split(":")[-1]
                     in (e.get("MatchedModes") or "").split(",")))


def link(runs, tasks, scan, tests, problems):
    # 延迟导入，补证命令本身也复用全池的原始回执校验器。
    import BOT卡效补证 as review
    reg = {(c["Uid"], e["Id"]): e for c in scan["Cards"] + scan["Forms"] for e in c["Effects"]}
    cores = {c["Uid"]: (["ChooseInvokedCoreTarget"] if e["Id"] == "BQ045_3_CoreLockAndCurb" else []) +
             e["Modes"][0]["Actions"] for c in scan["Cards"] if c["Kind"] == "core"
             for e in c["Effects"] if e["Timing"] == "CoreAbility" and len(e["Modes"]) == 1}
    rows, accepted = [], defaultdict(list)
    for run in runs:
        key, e = run["任务"], run["证据"]
        task = tasks[key]
        effect = task["Effect"]
        rule = reg.get((task["Uid"], effect))
        # 全池 witness 已逐单校验保留专项别名、来源和席位；打出旁证允许已断言检查点。
        if rule is None or not matches_source(task, e, run.get("规范分支")):
            continue
        if (task["Branch"].startswith("play") and e.get("Accepted") and e.get("IntentKind") == "PlayCard"
                and not any(run[k] for k in ("拒绝", "挂起", "未回执", "无效操作"))):
            # 仅供通用打出入口追溯，不给另一任务加命中数、实战断言或十问题号。
            accepted[(task["Code"], task["Zone"])].append(run["标识"])
        if not clean_game(run):
            continue
        rec = review.evidence(task, rule, cores, run)
        review.result_evidence(task, run, tests, rec)
        checks = rec["逐步判据"]
        method = ""
        if rec["完整"] and rec.get("实卡对照通过", True):
            if extra := targeted_result(e):
                rec.update(结果核验=True, 专项说明=extra)
            if rec["结果核验"] is True:
                method = "逐卡专项"
            elif checks and all(x["符合"] for x in checks):
                method = "逐步实效"
        if not method and key not in CONTRACTS and not rec.get("动作结果"):
            continue
        topics = []
        if method:
            if rec["触发"] == review.OK_EVENT:
                topics.append(3)
            if checks or rec["动作核查"] and rec["结果核验"] is True:
                topics.append(7)
            if rec["复合"] == review.OK_CHAIN:
                topics.append(8)
            if topics:
                run.update(补证题号=topics, 补证类型=method)
                run["阶段"]["实战断言"] = True
        if any(s["结果"] == "无效" for s in rec["动作核查"]):
            problems.append("派发轨迹不一致 " + key + " " + run["标识"])
        rows.append(dict(任务=key, 标识=run["标识"], 程序集=run["程序集"], 种子=run["种子"],
                         目标席=run["席位"], 先手=run["先手"], 回合=e.get("Turn"), 来源实例=e["SourceUid"],
                         来源区=e["SourceZone"], 入栈版本=e["Resolution"]["Enqueued"].get("Version"),
                         模式=e.get("MatchedModes"), 目标=e.get("TargetUid"), 支付=e.get("Paid"),
                         响应数=len(e.get("Responses") or []), 取消数=sum(q.get("Cancelled") is True
                             for q in e.get("Choices") or []), 方法=method, 实战题号=" | ".join(map(str, topics)),
                         判据=rec.get("专项说明") or rec["结算变化"] or " | ".join(
                             ("通过 " if x["符合"] else "待核 ") + x["判据"] for x in checks)))
    return rows, accepted


def receipts(runs):
    """每次尝试均留痕，保留失败前置和合法空操作。响应按回执顺序记录，禁止用先后顺序推断栈深。"""
    def pack(value):
        return json.dumps(value, ensure_ascii=False, separators=(",", ":")) if value else ""

    rows = []
    for run in runs:
        e = run["证据"]
        trace = e.get("Resolution") or {}
        before, after = e.get("SourceBefore") or {}, e.get("SourceAfter") or {}
        entry = trace.get("Enqueued") or {}
        steps = trace.get("ActionChanges") or []
        changes = {c["Uid"] for s in steps for c in s["Changes"] if c.get("Uid")}
        rows.append(dict(任务=run["任务"], 标识=run["标识"], 程序集=run["程序集"], 种子=run["种子"],
            席位=run["席位"], 先手=run["先手"], 终局=int(run["终局"]), 回合=e.get("Turn"),
            行动=e.get("IntentKind"), 行动窗口=e.get("ReadyWindows"), 行动受理=e.get("Accepted"),
            来源实例=e.get("SourceUid"), 支付前区=e.get("SourceZone"), 原版本=before.get("Version"),
            入栈区=entry.get("Zone"), 入栈版本=entry.get("Version"), 结束区=after.get("Zone"),
            结束版本=after.get("Version"), 效果=trace.get("Effect"), 模式=e.get("MatchedModes"),
            触发事件=trace.get("GateEvent"), 事件对象=trace.get("GateEventCard"), 目标=e.get("TargetUid"),
            变更对象=" | ".join(sorted(changes)), 地区=e.get("AreaTemplate"), 槽位=e.get("AreaSlot"),
            实付=e.get("Paid"), 费用变化=e.get("ManaDelta"), 支付材料=pack(e.get("MaterialsBefore")),
            选择回包=pack(e.get("Choices")), 取消数=sum(v.get("Cancelled") is True for v in e.get("Choices") or []),
            响应条目=pack(e.get("Responses")), 分步依据=pack(trace.get("Decisions")), 结算=e.get("MatchedOutcome"),
            共栈派发旁证=run.get("共栈派发旁证"), 状态=run["状态"], 原因=run.get("说明"),
            对局=run["对局"], 报告摘要=run["报告摘要"]))
    return rows


# 方法层的规则证明，单列，不能补写成同一来源区的独立栈成功。
INDIRECT = {
    "BH022": "BqCoreAreaTests.TestBH022_核心构筑与权威忠诚_只按本方秘社隐秘变动_先真牺牲再加隐秘",
    "BQ043": "BqCoreAreaTests.TestBQ043_TK010_真实核心调用生成触手_防御绑定选定核心且白刀看实时地区",
    "BQ044": "BqCoreAreaTests.TestBQ044_命令调用核心_本方牺牲后抓牌且遏制",
    "BQ045": "BqCoreAreaTests.TestBQ045_核心标记暗藏者并遏制_实际行动支付费用横置触手后消灭并得名誉",
    "BQ046": "BqCoreAreaTests.TestBQ063_换核后此前入栈的两次调用仍预测三_随后独立命令执行新核心",
    "BQ111": "BqTacticalEffectsTests.TestBQ111_敌方宿主获得防御并在死亡时磨自己的牌库_面具回拥有者",
    "CQ015": "Cq015BladesNp76Tests.TestCQ015发动_宿主横置双剑回手并封印同名",
    "JC019": "P3GrantedAbilityTests.TestGranted_发动横置宿主并造成不可防止伤害",
    "JC110": "BtSealedHostTests.TestS02_真实三卡本方敌方角色宿主均触发",
    "TK011": "BqCoreAreaTests.TestTK011_实际打出JZ042更换秘社时区内和区外核心均保留原身份与休整",
    "ZHWM026": "WMCardBatchLTests.TestZHWM026_灵体与准备步骤转变",
}


def indirect(tasks, files, tests):
    """间接入口保留完整来源、模式与方法。核心内联、直接调用和收集记录另列。"""
    import BOT卡效补证 as review
    index = review.fixed_table(files)
    by_effect = defaultdict(list)
    for ref, traces in index.items():
        if not tests.get(ref) or not all(status == "passed" for status, _, _ in tests[ref]):
            continue
        for t in traces:
            by_effect[(t["template"], t["effect"])].append((".".join(ref), t))
    rows = []
    for k, task in sorted(tasks.items()):
        if not task["Block"] or task["Branch"].split(":")[0] not in {"trigger", "activate", "core"}:
            continue
        refs = by_effect[task["Uid"], task["Effect"]]
        matched = []
        for method, trace in refs:
            if trace.get("outcome") != "Succeeded" or trace["kind"] in ("Direct", "Collected"):
                continue
            if (trace.get("origin") or trace.get("zone")) != task["Zone"]:
                continue
            if ":mode:" in k and k.split(":")[-1] not in (trace.get("modes") or "").split(","):
                continue
            if not trace.get("source") or trace.get("enqueuedVersion", -1) < 0:
                continue
            matched.append(method)
        related = INDIRECT.get(task["Code"], "")
        if task["Zone"] == "HeadquartersZone":
            related = "BqHeadquartersTests.TestBQ095_真实结附建立总部_迁移既有牌_自己可取而敌方不能指定"
        statuses = tests.get(tuple(related.split(".")), [])
        level = ("有独立同源栈" if matched else "需逐卡切换总部并核区" if task["Zone"] == "HeadquartersZone" else
                 "仅宿主触发，模式分开待核" if task["Code"] == "JC110" else "核心内联" if task["Branch"] == "core"
                 else "经宿主、形态或持久区域核验")
        rows.append(dict(任务=k, 牌号=task["Code"], 限制=task["Block"], 同源成功条目=len(matched),
                         证据范围=level, 相关规则方法=related, 相关规则通过=int(bool(statuses) and
                         all(s == "passed" for s, _, _ in statuses)),
                         直接调用=sum(t["kind"] == "Direct" for _, t in refs),
                         收集=sum(t["kind"] == "Collected" for _, t in refs),
                         方法=" | ".join(sorted(set(matched)))))
    return rows
