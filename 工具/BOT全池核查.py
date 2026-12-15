"""将本地全池探索回执与同程序集固定场景交叉核验。仅生成套件列表时使用 --suites。"""
import argparse
import json
import subprocess
import sys
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as batch
import bot_ten_review as ten
import bot_effect_checks as effect_checks
from bot_card_usage import Usage
import BOT全卡池探索 as pool
import BOT探索核查 as audit

TOKEN_RULE = "SCN-TK007-TIE-BREAK"
TOKEN_PARENT = "EXP-BH001-2-ENTER-SPAWN-WEBSITE"
RULINGS = batch.ROOT / "规则/裁定记录.json"
RELATED = {
    ("TK012", "observe"): TOKEN_PARENT,
    ("WM089", "forbidden"): "EXP-WM089-ADMISSION-64960D78B5",
    ("WM089", "trigger"): "EXP-WM089-ADMISSION-ADC9463FF7",
    ("LC002", "deploy"): "EXP-LC002-ADMISSION-43015395",
    ("LC002", "reveal"): "EXP-LC002-ADMISSION-012594AF",
}
# 契约只用于索引待查题目。场景成功不代表自动回答了契约关联的所有问题。
TOPICS = {
    "CARD.INHERENT_RULES": (1, 2), "SETTLEMENT.LIFECYCLE": (7, 8, 10),
    "TARGET.ELIGIBILITY": (4,), "PRODUCTION.REGISTRATION": (1, 3),
    "CONTINUOUS.LIFECYCLE": (2, 3, 10), "ACTION.COMPLETION": (7, 10),
    "CHOICE.PROTOCOL": (4, 6, 9), "EVENT.HISTORICAL_FACT": (3, 8),
    "IDENTITY.SELECTED_OBJECT": (4, 8), "COST.SHARED_ONESHOT": (5, 6),
    "VISIBILITY.AUTHORIZATION": (9,), "DECK.COUNCIL_RESTRICTION": (1, 2),
    "FILTER.CURRENT_KEYWORD": (2, 4), "EVENT.SEALED_HOST": (3, 8),
}
CHECKS = {**audit.COMMON, "source-zone": 3, "covert-transition": 7, "grave-entry": 7,
          "seal-host": 7, "normal-play-blocked": 3, "predict-dispatched": 8,
          **{k: v for _, d in audit.BRANCHES.values() for k, v in d.items()}}
FIXED_TOPICS = {
    **audit.FIXED_QUESTIONS,
    TOKEN_RULE: (3, 5, 6, 9),
    "SCN-BH001-WEBSITE-ENTRY-AND-SINGLE-WIT": (2, 3, 7),
    "SCN-BH004-COUNTER-ATTACHMENT-AND-PREDICT": (4, 7, 8),
    "SCN-BH004-LOST-TARGET-KEEPS-PREDICTION": (4, 7, 8),
    "SCN-CQ031-DESTROY-PRINTED-MINIMUM": (4, 6, 8),
    "SCN-CQ031-RETURN-BY-CONFUSION": (2, 3, 7),
    "SCN-LC002-ADMISSION-1DA0602DC1": (5,),
    "SCN-LC002-ADMISSION-5FF0065B83": (3, 5),
    "SCN-LC002-ADMISSION-7F0D45AA8A": (2,),
    "SCN-LC002-ADMISSION-9DBDDB85EF": (7,),
    "SCN-LC002-ADMISSION-9FF875B7AA": (2,),
    "SCN-LC002-ADMISSION-A70AFB3EB0": (3,),
    "SCN-LC002-ARRIVAL-BY-MOVE": (3,),
    "SCN-LC002-INHERENT-WEIMING": (2,),
    "SCN-LC002-REVEAL-ARRIVAL": (3,),
    "SCN-LC002-UNCOVER-VERSION": (8, 10),
    "SCN-WM089-BOUNDARY-64960D78B5": (2, 3),
    "SCN-WM089-BOUNDARY-ADC9463FF7": (2, 3, 7),
    "SCN-WM089-WIRING-64960D78B5": (2, 3),
    "SCN-WM089-WIRING-ADC9463FF7": (2,),
}
ENTRY = {"deploy", "establish", "advance"}
STAGES = ("入组", "入手", "机会", "候选", "提交", "受理", "派发", "入栈", "结算", "实战断言", "固定场景", "已核查")


def catalog():
    expectations = {r["expectationId"]: r for r in batch.load(audit.EXPECTATIONS)["expectations"]}
    bindings = defaultdict(set)
    for row in batch.load(audit.BINDINGS)["bindings"]:
        bindings[row["scenarioId"]].add((row["suite"], row["method"]))
    return expectations, bindings


def suite_names(cards=None):
    expectations, bindings = catalog()
    wanted = {s for item in expectations.values() if not cards or item["cardUid"] in cards
              for s in item["requiredScenarios"]}
    if not cards or "TK007" in cards:
        wanted.add(TOKEN_RULE)
    if not cards or "TK012" in cards:
        wanted.update(expectations[TOKEN_PARENT]["requiredScenarios"])
    suites = sorted({suite for scenario in wanted for suite, _ in bindings[scenario]})
    batch.require(suites, "未找到所选牌号对应的场景绑定")
    return sorted(set(suites) | ten.extra_suites(cards, bindings))


def expectation(task, catalog, scenarios, ruling):
    code, branch = task["Code"], task["Branch"]
    keys = {c["expectationId"] for c in task["Contracts"]}
    related = RELATED.get((code, branch))
    if related:
        keys.add(related)
    items = [catalog[key] for key in sorted(keys)]
    required = {s for item in items for s in item.get("requiredScenarios", [])}
    direct = bool(items) and all(e.get("decisionStatus") == "Confirmed" and e.get("semanticClaims")
                                 and e.get("requiredScenarios") for e in items)
    note = ""
    if code == "TK007":
        required.add(TOKEN_RULE)
        note = "R62 先手破平等效系统，非独立卡效"
        direct = bool(ruling)
    elif code == "TK012":
        note = "BH001_2_EnterSpawnWebsite 进场生成网站，地区为宿主，仅证明来源规则"
    elif code == "LC002" and branch in ("deploy", "reveal"):
        note = "隐匿或免费现身的关联场景不能代替普通暗藏或付费现身的独立预期"
        direct = False
    contracts = {c for item in items for c in item.get("contractIds", [])}
    topics = {n for contract in contracts for n in TOPICS.get(contract, ())}
    if task["Timing"]:
        topics.add(3)
    if task["Target"] not in ("None", "", None):
        topics.add(4)
    if branch.split(":")[0] in pool.KINDS:
        topics.update((1, 3, 5, 10))
    fixed = bool(required) and all(scenarios.get(s, {}).get("passed") for s in required)
    return dict(承诺=sorted(keys), 契约=sorted(contracts), 独立预期=direct, 来源说明=note,
                场景=sorted(required), 固定场景=fixed, 关联问题=sorted(topics),
                固定题号=sorted({n for s in required if scenarios.get(s, {}).get("passed")
                                 for n in FIXED_TOPICS.get(s, ())}))


def load_queue(folder, expectations):
    scan = batch.load(folder / "scan/pool.json")
    source = batch.load(folder / "queue.json")
    runner = folder / "scan/runner.json"
    batch.require(scan.get("Assembly") and isinstance(source, list), "扫描缺少程序集或队列")
    if runner.is_file():
        report = batch.load(runner)
        batch.require(report["assemblyId"] == scan["Assembly"] and report["ok"] is True, "扫描报告异常或程序集不符")
    tasks = {t["Key"]: t for t in source}
    expected, _ = pool.generate(scan, list(expectations.values()), {})
    batch.require(len(tasks) == len(source) and tasks.keys() == expected.keys(), "队列分支缺失、重复或与扫描不符")
    for key, task in tasks.items():
        batch.require(all(task.get(k) == v for k, v in expected[key].items()
                          if k not in ("Attempts", "Hits", "Group")), f"任务身份或承诺被更改 {key}")
    return tasks, scan


def scope(task, contract):
    """只统计明确可用的入口。触发效果没有用户提交，直接行动不以入栈为前提。"""
    stages = set()
    step = task["Branch"].split(":")[0]
    if contract["场景"]:
        stages.add("固定场景")
    if task["Block"] or step not in set(pool.KINDS) | {"trigger", "forbidden"}:
        return stages
    if task["Kind"] in ("main", "core"):
        stages.add("入组")
    if task["Kind"] == "main":
        stages.add("入手")
    if step in pool.KINDS:
        stages.update(("机会", "候选", "提交", "受理"))
    if step not in ENTRY | {"forbidden"}:
        stages.update(("入栈", "结算"))
        if task["Actions"]:
            stages.add("派发")
    stages.update(("实战断言", "已核查"))
    return stages


def required_checks(task):
    code, step, effect = task["Code"], task["Branch"], task["Effect"]
    if step == "play" and task["Zone"] == "Hand":
        for (card, _), (eid, checks) in audit.BRANCHES.items():
            if (card, eid) == (code, effect):
                return set(checks)
        if code == "BH004" and effect == "BH004_1_TerminateStackAttachmentAndPredict2":
            return set(audit.BRANCHES["WM008", "counter-enemy-sorcery"][1]) | {"predict-dispatched"}
    if step == "trigger" and task["Zone"] == "Graveyard":
        if (code, effect) == ("CQ031", "CQ031_3_PutIntoPlayFromGraveOnDuelWon"):
            return {"source-zone", "resolved", "unlocked", "grave-entry"}
        if (code, effect) == ("WM089", "Keyword_传闻"):
            return {"source-zone", "resolved", "unlocked", "seal-host"}
    if code == "WM089" and step == "forbidden":
        return {"normal-play-blocked", "unlocked"}
    if code == "LC002" and step in ("deploy", "reveal") and not effect:
        return {"source-zone", "priority", "payment", "covert-transition", "unlocked"} | (
            {"resolved"} if step == "reveal" else set())
    return set()


def verify_assertion(task, match, e, effects):
    code, step = task["Code"], task["Branch"]
    expected = required_checks(task)
    names = {c["Name"] for c in e["Checks"]}
    check = batch.require
    check(expected and expected <= names, "未登记的实战断言或缺项 " + ", ".join(sorted(expected - names)))
    check(e.get("Unlocked") is True, "没有解锁证据")
    before, after = e.get("SourceBefore") or {}, e.get("SourceAfter") or {}
    check(before.get("Uid") == e["SourceUid"] == after.get("Uid") and before.get("Template") == task["Uid"]
          and before.get("Zone") == task["Zone"] and all(type(r.get("Version")) is int for r in (before, after)),
          "缺少来源、区域或版本记录")
    if step == "forbidden":
        check(e.get("Submitted") is False and not e["Accepted"] and not e.get("IntentKind") and
              not any(d["Seat"] == e["Seat"] and d["Turn"] == e["Turn"] and d["SelectedKind"] == "PlayCard"
                      and e["SourceUid"] in d["SelectedArguments"] for d in match["ActionDecisions"]),
              "禁止出牌的门禁或未提交证据缺失")
        return
    if step != "trigger":
        check(e["Accepted"] is True and e.get("Submitted") is True and e.get("SelectedKey"), "缺少提交或受理")
        check(type(e.get("ExpectedPrice")) is int and type(e.get("Paid")) is int and
              e["ExpectedPrice"] == e["Paid"] == e.get("ManaDelta") and e["Paid"] >= 0, "支付与报价不符或缺失")
    if step != "deploy":
        check(e["MatchedEnqueued"] > 0 and e["MatchedCompleted"] > 0 and e["MatchedOutcome"] == "Succeeded"
              and any(row["Enqueued"] and row["Completed"] for row in effects), "无同效果入栈、成功结算记录")
    if "covert-transition" in expected:
        check(before.get("Covert") is (step == "reveal") and after.get("Covert") is (step == "deploy")
              and after.get("AreaTemplate") and after.get("AreaSlot", 0) > 0, "暗藏或现身前后状态缺失")
        return
    check(e["MatchedDispatched"] > 0 and e.get("Verbs") and any(
        a["Dispatched"] > 0 and a["Verb"] in e["Verbs"] for row in effects for a in row["Actions"]), "无对应派发")
    if code in ("WM008", "XQ033"):
        flaws = audit.execution_issues(match, e)
        check(not flaws, " / ".join(flaws))
    if code in ("WM008", "BH004"):
        target = e.get("TargetAfter") or {}
        check(e["TargetUid"] and target.get("Uid") == e["TargetUid"] == (e.get("TargetBefore") or {}).get("Uid")
              and target.get("Zone") == "Graveyard" and any(row["Seat"] != e["Seat"] and
              row["TemplateUid"] == target.get("Template") and row["Terminated"] > 0
              for row in match["Coverage"]["Effects"]), "被终止目标的身份或结算位置不符")
    if code == "CQ031":
        check(after.get("Zone") == "AreaZone" and after.get("AreaSlot", 0) > 0 and
              after.get("AreaTemplate") and "MoveToZone" in e["Verbs"] and before["Version"] != after["Version"],
              "墓地进场缺少地区、槽位或版本变化")
    if code == "WM089":
        check(after["Zone"] == "SealedZone" and before["Version"] != after["Version"] and
              e["TargetUid"] and "Seal" in e["Verbs"], "传闻缺少封印及宿主记录")
    if code == "BH004":
        check("Predict" in e["Verbs"] and "TerminateStackPlay" in e["Verbs"], "终止附属牌或预测没有实际派发")


def shared_cast(task, e, rows):
    """共用一个事务栈项时，以来源实例和逐动作派发区分子效果。"""
    trace = e["Resolution"]
    declared = trace["SharedCastEffects"]
    source = trace.get("Enqueued") or {}
    effect = task["Effect"]
    batch.require(task["Branch"] == "play" and task["Timing"] == "OnSorceryCast"
                  and e["Accepted"] and e["MatchedEnqueued"] == 1
                  and e["SourceUid"] == trace["Source"] == source.get("Uid")
                  and source.get("Template") == task["Uid"] and not trace.get("Effect")
                  and len(declared) == len(set(declared)) >= 2 and effect in declared
                  and all(key.startswith(task["Code"] + "_") for key in declared),
                  "共栈事务缺少同实例声明")
    parents = [r for r in rows if not r["EffectId"] and r["EntryKind"] == "EventToGraveyard" and r["Enqueued"]]
    batch.require(len(parents) == 1, "共栈事务无唯一父项")
    counts = Counter()
    for a in parents[0]["Actions"]:
        counts[a["EffectId"], a["Verb"]] += a["Dispatched"]
    dispatched = [(s["Effect"], s["Verb"]) for s in trace["Steps"]]
    verbs = [verb for key, verb in dispatched if key == effect]
    batch.require(all(key in declared for key, _ in dispatched)
                  and not (Counter(dispatched) - counts) and verbs == e["Verbs"]
                  and e["MatchedDispatched"] == len(verbs) and (not e["MatchedCompleted"] or verbs)
                  and all(v in task["Actions"] for v in verbs), "共栈结算缺少对应子效果派发")
    return parents


def witness(task, match):
    e = match["Exploration"]
    seat, uid = match["Experiment"]["ExploreSeat"], task["Uid"]
    step = task["Branch"].split(":")[0]
    check = batch.require
    alias = audit.BRANCHES.get((task["Code"], e["Branch"]))
    branch = "play" if alias and task["Effect"] == alias[0] else e["Branch"]
    if task["Code"] == "BH004" and e["Branch"] == "counter-enemy-attachment":
        branch = "play"
    check((e["CardUid"], e["Seat"], e["EffectId"], branch) ==
          (task["Code"], seat, task["Effect"], task["Branch"]), "任务、效果、分支或席位不符")
    check(e["Status"] in audit.MISSES | {"asserted", "trigger-missed", "branch-missed"}
          and not e.get("FirstDifference"), "异常或未知断言状态")
    checks = e["Checks"]
    check(isinstance(checks, list) and all(c.get("Name") and c.get("Passed") is True and
          str(c.get("Detail") or "").strip() for c in checks), "断言缺少明细或存在失败")

    def rows(name):
        return [r for r in match["Coverage"][name] if r["Seat"] == seat and r["TemplateUid"] == uid]

    card = next(iter(rows("Cards")), {})
    effects = [r for r in rows("Effects") if not task["Effect"] or r["EffectId"] == task["Effect"]]
    if (e.get("Resolution") or {}).get("SharedCastEffects"):
        effects = shared_cast(task, e, rows("Effects"))
    kinds = {pool.KINDS.get(step)}
    if step == "activate":
        kinds.add("ActivateAreaAbility")
    actions = [r for r in rows("Actions") if r["Kind"] in kinds and r["SourceZone"] == task["Zone"] and
               (step != "activate" or r["EffectId"] == task["Effect"])]
    submitted = e.get("Submitted", bool(e.get("IntentKind")))
    if submitted or e["Accepted"]:
        check(submitted and e["IntentKind"] in kinds and e["SourceZone"] == task["Zone"] and
              e.get("SourceUid") and e.get("SelectedKey"), "提交信息与来源或任务不符")
        choices = [d["SelectedArguments"] for d in match["ActionDecisions"] if d["Seat"] == seat
                   and d["Turn"] == e["Turn"] and d["SelectedKey"] == e["SelectedKey"]
                   and d["SelectedKind"] == e["IntentKind"] and d["SelectedArguments"]
                   and d["SelectedArguments"][0] == e["SourceUid"]
                   and (step not in ("play", "deploy") or not required_checks(task) or
                        not e.get("TargetUid") or e["TargetUid"] in d["SelectedArguments"])]
        check(choices, "未找到实际出牌或选择目标的决策")
        if e["Accepted"]:
            prefix = f'P{seat} {e["IntentKind"]} '
            check(any(json.loads(line[len(prefix):].split(" -> ", 1)[0]) in choices for line in match["Actions"]
                      if line.startswith(prefix)), "动作流缺少相同出牌或操作")
            check(any(a["Accepted"] > 0 and a["Selected"] > 0 and a["CandidateWindows"] > 0 for a in actions),
                  "没有同来源、动作和效果的候选受理记录")
    check(0 <= e["MatchedCompleted"] <= e["MatchedEnqueued"] <= sum(r["Enqueued"] for r in effects)
          and e["MatchedCompleted"] <= sum(r["Completed"] for r in effects),
          "入栈或结算次数超过同席位、同牌、同效果的覆盖记录")
    check(0 <= e["MatchedDispatched"] <= sum(a["Dispatched"] for r in effects for a in r["Actions"]) and
          (not e["MatchedDispatched"] or e["MatchedEnqueued"] > 0), "派发次数与同效果的动作记录不符")
    if "Verbs" in e:
        check(len(e["Verbs"]) == e["MatchedDispatched"], "登记的派发动词与次数不符")
    if e["MatchedEnqueued"]:
        check(e.get("SourceUid") and e["SourceZone"] == task["Zone"] and
              (step == "trigger" or e["Accepted"]), "入栈无来源、受理凭据")
        if ":mode:" in task["Branch"]:
            mode = task["Branch"].split(":")[-1]
            check(mode in (e.get("MatchedModes") or "").split(",") and any(
                mode in m["Indices"].split(",") and m["Enqueued"] for r in effects for m in r["Modes"]), "缺少模式入栈")
    if e["Status"] == "asserted":
        verify_assertion(task, match, e, effects)
    proof = effect_checks.inspect(task, e)
    stages = dict(入组=card.get("DeckCopies", 0) > 0, 入手=card.get("OpeningHand", 0) + card.get("HandEntries", 0) > 0,
                  机会=e["ReadyWindows"] > 0 or any(a["Opportunities"] > 0 for a in actions),
                  候选=e["CandidateWindows"] > 0 or any(a["CandidateWindows"] > 0 for a in actions),
                  提交=bool(submitted), 受理=e["Accepted"], 派发=e["MatchedDispatched"] > 0,
                  入栈=e["MatchedEnqueued"] > 0, 结算=e["MatchedCompleted"] > 0,
                  实战断言=e["Status"] == "asserted" or bool(proof and task["Effect"]))
    hit = stages["实战断言"] or (stages["受理"] if step in ENTRY else stages["结算"])
    # 同席汇总可能包含别的实例、区域、模式或稍后的另一次尝试，只作为未命中排查线索。
    shared = ""
    if task["Code"] == "JC062" and not hit:
        from bot_pool_proofs import shared_spell
        shared = shared_spell(task, e, rows("Actions"), rows("Effects"))
    return dict(阶段=stages, 命中=hit, 状态=e["Status"], 说明=e.get("Reason"), 证据=e, 卡效断言=proof,
                规范分支=branch, 共栈派发旁证=shared,
                调用席牌表=[r["TemplateUid"] for r in match["Coverage"]["Cards"] if r["Seat"] == seat and
                       r.get("DeckCopies", 0) > 0] if "InvokeCoreAbility" in (task.get("Actions") or []) else [],
                同席同牌准备={kind: sum(a["Accepted"] for a in rows("Actions") if a["Kind"] == kind)
                        for kind in ("DeployCovert", "RevealCovert")} if task.get("Timing") == "UncoverTrigger" else {},
                同席同牌区域={kind: card.get(kind, 0) for kind in
                        ("FieldEntries", "GraveyardEntries", "SealedEntries", "AssetEntries")},
                同席同牌结算=sum(r["Completed"] for r in rows("Effects")),
                同席同效果结算=sum(r["Completed"] for r in effects) if task["Effect"] else 0)


def identity(config, match):
    seats = [{**s, "DeckPath": digest} for s, digest in zip(config["Seats"], match["DeckSha256"])]
    return batch.sha(batch.encode(dict(config, Seats=seats)))


def failure(folder, row, reason):
    """失败局仅供定位。即使终局完整，也不能拿它来证明某个分支。"""
    uid = row["Id"]
    details = dict(首差异=row.get("FirstDifference") or str(reason), 日志=row.get("Log"),
                   拒绝=row.get("Rejections"), 无效操作=row.get("NoOps"), 挂起=row.get("Pending"))
    path = folder / "matches" / (uid + ".json")
    if not path.is_file() or row.get("Report") != f"matches/{uid}.json":
        return details
    details["对局"] = str(path)
    if batch.sha(path.read_bytes()) != row.get("ReportSha256"):
        return details
    match = batch.load(path)
    details.update(终局状态=match.get("Outcome"), 最近拒绝=match.get("LastRejection"),
                   按原因拒绝=match.get("RejectionsByReason"), 备注=match.get("Detail"),
                   快照=match.get("FailureAuthoritySnapshotPath"))
    if not row.get("OK") and not row.get("FirstDifference"):
        # 检查点的 Detail 可能只说明局面已经收尾，优先展示导致失败的第一项拒绝原因。
        details["首差异"] = ((match.get("Exploration") or {}).get("FirstDifference")
                         or next(iter(match.get("RejectionsByReason") or {}), None)
                         or match.get("LastRejection") or match.get("Detail") or str(reason))
    return details


def count_cards(coverage, counts):
    """两席所有可见统计按模板合并，同一局同牌只计一次。没有来源区/分支保证，不能转为断言。"""
    present = defaultdict(set)
    for row in coverage["Cards"]:
        if row["DeckCopies"]:
            present[row["TemplateUid"]].add("入组")
        if row["OpeningHand"] + row["HandEntries"]:
            present[row["TemplateUid"]].add("入手")
    for row in coverage["Actions"]:
        if not row["TemplateUid"]:
            continue
        for src, dst in (("Opportunities", "机会"), ("CandidateWindows", "候选"),
                         ("Selected", "选中"), ("Accepted", "受理")):
            if row[src]:
                present[row["TemplateUid"]].add(dst)
        if row["Accepted"] and row["Kind"] == "PlayCard":
            present[row["TemplateUid"]].add("打出受理")
    for row in coverage["Effects"]:
        if not row["TemplateUid"]:
            continue
        for flag, dst in ((row["Enqueued"], "入栈"), (row["Completed"], "结算"),
                          (any(a["Dispatched"] for a in row["Actions"]), "派发")):
            if flag:
                present[row["TemplateUid"]].add(dst)
    for uid, seen in present.items():
        counts[uid].update(seen)


def collect(folders, tasks, assembly, problems, counts=None, usage=None):
    seen, runs, pending, duplicates = {}, [], [], 0
    versions = set()
    for folder in folders:
        if not (folder / "manifest.json").exists() and folder == folders[0]:
            continue
        manifest = batch.manifest_data(folder / "manifest.json")
        batch.require(manifest["Plan"]["Purpose"] == "exploration", "禁止混入训练、校准或竞赛对局")
        versions.add((manifest["Runtime"]["AssemblySha256"], manifest["Runtime"].get("CardDataSha256")))
        rows = {r["Id"]: r for r in manifest["Rows"]}
        for job in manifest["Jobs"]:
            uid, config = job["Id"], job["Input"]
            key = pool.task_key(config["ExploreCard"], config.get("ExploreEffect"), config["ExploreZone"], config["ExploreBranch"])
            batch.require(key in tasks, "任务不在扫描队列中 " + key)
            command = subprocess.list2cmdline(["godot", "--headless", "--path", ".", "res://Scenes/TestsRunner.tscn",
                                              "--", "--only=BotBugScreenTests", f"--bot-experiment={folder / 'inputs' / (uid + '.json')}"])
            base = dict(任务=key, 清单=str(folder / "manifest.json"), 回执=uid, 种子=config["Seed"],
                        席位=config["ExploreSeat"], 先手=config["FirstPlayer"], 完整局配置=config["Full"],
                        卡组=[s["Id"] for s in config["Seats"]], 配合步骤=config.get("ExploreSetup") or [], 复现命令=command)
            if uid not in rows:
                pending.append(base)
                continue
            row = rows[uid]
            try:
                batch.require(row.get("OK"), row.get("FirstDifference") or row.get("Error") or "无正常回执")
                batch.require(row["Assembly"] == assembly, "扫描与对局程序集不符")
                match = batch.verify_receipt(folder, job, manifest, row)
                result = witness(tasks[key], match)
                e = match["Exploration"]
                result["本次选项"] = [q for q in match.get("ChoiceDecisions", [])
                                  if q.get("Source") and q["Source"] == e.get("SourceUid")
                                  and q.get("Turn") == e.get("Turn") and q.get("Effect") in (None, e.get("EffectId"))]
                if e.get("CardUid") == "JZ046" and e.get("SourceUid"):
                    result["本回合对抗前来源"] = next((c for sample in match["PhaseSamples"]
                            if sample["Turn"] == e["Turn"] and sample["Phase"] == "PreCombat"
                            for player in sample["Players"] if player["Player"] == e["Seat"]
                            for c in player["Field"] if c["Uid"] == e["SourceUid"]), None)
                token = identity(config, match)
                fingerprint = (match["ActionsSha256"], match["DecisionsSha256"], result["状态"], result["命中"])
                if token in seen:
                    batch.require(seen[token] == fingerprint, "同一输入重复运行的动作、选择或断言不一致")
                    duplicates += 1
                    continue
                if usage is not None:
                    usage.record(match, token)
                if counts is not None:
                    count_cards(match["Coverage"], counts)
                seen[token] = fingerprint
                runs.append(dict(**base, **result, 标识=token, 对局=str(folder / row["Report"]),
                                 报告摘要=row["ReportSha256"], 程序集=assembly, 卡组摘要=match["DeckSha256"],
                                 动作摘要=match["ActionsSha256"], 选择摘要=match["DecisionsSha256"],
                                 终局=match["Outcome"] == "terminal", 挂起=row["Pending"], 未回执=row["Unacknowledged"],
                                 拒绝=row["Rejections"], 无效操作=row["NoOps"]))
            except batch.BAD_DATA as exc:
                problems.append(dict(**base, **failure(folder, row, exc)))
    batch.require(len(versions) <= 1, "探索批次混入不同程序集摘要或卡牌数据版本")
    return runs, pending, duplicates


def boundaries(required, scenarios, observations):
    # 仅列出实际通过且显式点名该范围的场景。选择取消只表示观察到回包，不能推出规则正确。
    methods = [(s, m) for s in required if scenarios.get(s, {}).get("passed")
               for m in scenarios[s].get("bindings", []) if m["passed"]]
    return dict(界面固定=sorted({s for s, m in methods if "Gui" in m["suite"] or "GUI" in m["method"]}),
                取消固定=sorted({s for s, m in methods if "取消" in m["method"] or s == TOKEN_RULE}),
                双端固定=sorted({s for s, m in methods if "双端" in m["method"] or "两席" in m["method"]}),
                选择回包=sum(len(r["证据"].get("Choices") or []) for r in observations),
                实战取消=sum(c.get("Cancelled") is True for r in observations for c in r["证据"].get("Choices") or []),
                响应数=sum(len(r["证据"].get("Responses") or []) for r in observations))


def assess(tasks, expectations, scenarios, ruling, runs, problems):
    indexed, errors = defaultdict(list), defaultdict(list)
    for run in runs:
        indexed[run["任务"]].append(run)
    for problem in problems:
        errors[problem["任务"]].append(problem["首差异"])
    branches = []
    for key, task in sorted(tasks.items()):
        ev = expectation(task, expectations, scenarios, ruling)
        stages = scope(task, ev)
        observations = indexed[key]
        hits = [r for r in observations if r["命中"]]
        assertions = [r for r in observations if r["阶段"]["实战断言"]]
        answers = {CHECKS[c["Name"]] for r in assertions for c in r["证据"]["Checks"] if c["Name"] in CHECKS}
        answers.update(n for r in assertions for n in r.get("补证题号", ()))
        if any(r.get("卡效断言") for r in assertions):
            answers.update((7, 8))
        verified = bool(assertions and ev["独立预期"] and ev["固定场景"] and not errors[key])
        flags = {stage: any(r["阶段"].get(stage) for r in observations) for stage in STAGES}
        flags.update(固定场景=ev["固定场景"], 已核查=verified)
        if errors[key]:
            status = "异常"
        elif verified:
            status = "已核查"
        elif assertions:
            status = "待核查"
        elif hits:
            status = "仅观察"
        elif observations:
            status = "未命中"
        elif task["Code"] in ("TK007", "TK012") and not (ev["独立预期"] and ev["固定场景"]):
            status = "待核查"
        elif task["Block"]:
            status = "不适用" if task["Kind"] == "token" or (task["Branch"] == "play" and
                task["Zone"] == "Hand" and not task["Effect"]) else "待核查"
        else:
            status = "未尝试"
        gaps = []
        if not ev["独立预期"]:
            gaps.append("缺独立预期或裁定")
        if not ev["固定场景"]:
            gaps.append("固定场景证据不完整" if ev["场景"] else "缺场景绑定")
        if not assertions:
            gaps.append("缺同分支实战断言")
        if task["Block"]:
            gaps.append(task["Block"])
        branches.append(dict(牌号=task["Code"], 牌名=task["Name"], 任务=key, 效果=task["Effect"],
                             来源区=task["Zone"], 分支=task["Branch"], 入口=task["Branch"].split(":")[0],
                             状态=status, 限制=task["Block"], 适用阶段=[s for s in STAGES if s in stages],
                             阶段=flags, 尝试=len(observations), 命中=len(hits), 断言局数=len(assertions),
                             首差异=next(iter(errors[key]), None), 实战题号=sorted(answers),
                             未取证题号=sorted(set(range(1, 11)) - answers - set(ev["固定题号"])),
                             缺口=errors[key]+gaps, 对局=[r["标识"] for r in observations],
                             **boundaries(ev["场景"], scenarios, observations), **ev))
    return branches


def totals(branches):
    def fraction(stage):
        applicable = [b for b in branches if stage in b["适用阶段"]]
        hits = sum(b["阶段"][stage] for b in applicable)
        return dict(命中=hits, 分母=len(applicable), 覆盖率=round(hits / len(applicable), 6) if applicable else None)
    return {stage: fraction(stage) for stage in STAGES}


def rates(runs):
    hits = {r["任务"] for r in runs if r["命中"]}
    count = len(runs)
    return dict(去重局数=count, 新增分支=len(hits), 每百局新增分支=round(100 * len(hits) / count, 3) if count else None,
                断言分支=len({r["任务"] for r in runs if r["阶段"]["实战断言"]}))


def hundred_blocks(runs):
    seen, proven, rows = set(), set(), []
    for start in range(0, len(runs), 100):
        block = runs[start:start+100]
        before, previous = len(seen), len(proven)
        seen.update(r["任务"] for r in block if r["命中"])
        proven.update(r["任务"] for r in block if r["阶段"]["实战断言"])
        rows.append(dict(起始局=start+1, 结束局=start+len(block), 样本数=len(block),
                         新增命中=len(seen)-before, 新增实战断言=len(proven)-previous,
                         累计命中=len(seen), 累计实战断言=len(proven)))
    return rows


def write(out, report, tasks):
    out.mkdir(parents=True, exist_ok=True)
    for name in ("实效关联", "间接入口", "逐局回执"):
        path = out / (name + ".csv")
        path.unlink(missing_ok=True)
        if report.get(name):
            pool.table(path, report[name])
    todo = out / "卡效待补测.json"
    followup = todo.with_suffix(".csv")
    followup.unlink(missing_ok=True)
    if extra := report.get("卡效核查"):
        batch.save(todo, extra["待补测"])
        pool.table(followup, list(effect_checks.followup_rows(extra, report["使用遍历"])))
    else:
        todo.unlink(missing_ok=True)
    for name in ("专项", "固定对照", "触发条件", "复合结算", "持续效果"):
        path = out / ("卡效" + name + ".csv")
        path.unlink(missing_ok=True)
        if report.get("卡效核查"):
            pool.table(path, report["卡效核查"][name])
    if usage := report.get("使用遍历"):
        pool.table(out / "逐牌使用.csv", usage["逐牌"])
        pool.table(out / "特殊入口.csv", usage["特殊入口"])
        (out / "分支归因.csv").unlink(missing_ok=True)
        pool.table(out / "分支归因.csv", usage["分支归因"])
        batch.save(out / "待补打出.json", usage["待补打出"])
        (out / "未打出归因.csv").unlink(missing_ok=True)
        pool.table(out / "未打出归因.csv", [x for x in usage["逐牌"] if x["入口"] == "打出" and not x["打出次数"]])
    review = report.get("题号复核", {})
    for key, title in (("逐题", "逐分支关联题"), ("复核", "旧缺口226项"), ("同机制", "同机制22张"),
                       ("新增同机制候选", "待排查同机制新牌"),
                       ("组合", "组合固定回归"), ("循环", "循环固定回归"), ("组合实战", "组合专项13项")):
        path = out / (title + ".csv")
        if review.get(key):
            pool.table(path, review[key])
        else:
            path.unlink(missing_ok=True)
    branches = report["分支"]
    entries = defaultdict(list)
    for row in branches:
        entries[row["牌号"]].append(row)
    pool.table(out / "逐牌核查.csv", [dict(牌号=k, 牌名=rows[0]["牌名"], 分支=len(rows),
               已尝试=sum(r["尝试"] > 0 for r in rows), 已命中=sum(r["命中"] > 0 for r in rows),
               固定场景通过=sum(r["固定场景"] for r in rows), 实战断言=sum(bool(r["断言局数"]) for r in rows),
               已核查=sum(r["状态"] == "已核查" for r in rows), 异常=sum(r["状态"] == "异常" for r in rows))
               for k, rows in entries.items()])
    def flat(row):
        return {k: " | ".join(map(str, v)) if isinstance(v, list) else v for k, v in row.items()
                if k not in ("阶段", "固定场景", "适用阶段")}
    csv_rows = [{**flat(row), **{s: int(row["阶段"][s]) if s in row["适用阶段"] else "—" for s in STAGES}}
                for row in branches]
    pool.table(out / "逐分支十问.csv", csv_rows)
    pool.table(out / "剩余缺口.csv", [r for r in csv_rows if r["状态"] != "已核查"])
    replay = [{k: row.get(k, "") for k in ("任务", "种子", "席位", "先手", "卡组", "状态", "说明",
             "首差异", "拒绝", "最近拒绝", "无效操作", "终局", "挂起", "未回执", "复现命令", "回执", "清单", "对局", "日志", "标识")}
              for row in report["异常"] + report["对局"]]
    pool.table(out / "复现清单.csv", replay)
    pool.table(out / "同场牌号覆盖.csv", report["同场牌号"])
    pool.table(out / "十问索引.csv", [dict(题号=n, 问题=prompt,
               关联分支=sum(n in r["关联问题"] for r in branches),
               有明确固定证据的分支=sum(n in r["固定题号"] for r in branches),
               有明确实战断言的分支=sum(n in r["实战题号"] for r in branches))
               for n, prompt in report["十问"].items()])
    pool.table(out / "每百局新增.csv", report["汇总"]["分段新增"])
    pool.table(out / "场景运行.csv", [dict(场景=s, 通过=int(result["passed"]),
               套件=item["suite"], 方法=item["method"], 方法通过=int(item["passed"]),
               状态=" | ".join(item["statuses"]), 报告=" | ".join(item["reports"]))
               for s, result in report["固定场景"].items() for item in result["bindings"]])
    batch.save(out / "待补测.json", [tasks[r["任务"]] for r in branches if not r["限制"] and
               r["状态"] in ("异常", "未尝试", "未命中")])
    batch.save(out / "全池核查.json", report)
    summary = report["汇总"]
    lines = ["# 全卡池探索证据核查", "", f'程序集 `{report["程序集"]}`，索引 {summary["索引"]} 张，'
             f'转变面 {summary["转变面"]} 张，分支 {len(branches)} 个。', "",
             "已核查要求同一分支的独立预期、绑定固定场景和实战断言同时成立。仅观察表示动作或效果已发生，"
             "仍需独立验证。未取证题号包括可能不适用的题目，不能推断为缺陷。", "",
             "| 阶段 | 命中分支 | 适用分支 | 覆盖率 |", "|---|---:|---:|---:|"]
    if usage:
        used = usage["汇总"]
        lines[4:4] = [
            f'两席合计打出 {used["已打出"]}/{used["可打出"]} 个可打出牌号，共受理 {used["打出总次数"]} 次。'
            '详见逐牌使用.csv。建立资产、暗藏和现身分开计数。',
            '特殊入口.csv 按实际入场、换面、发动或触发分别记账。派发和结算列包含该牌在全局的所有效果，'
            '不代表某次打出的所有效果均正确。首次入口对局可用复现清单.csv 的标识检索。', '',
            f'使用遍历验收{"通过" if usage["使用遍历通过"] else "未通过"}。尚缺 {len(usage["未覆盖牌号"])} 个牌号，'
            f'{len(usage["未执行分支"])} 个可调度分支没有有效回执。'
            f'分支归因.csv 中有 {used["反复未命中分支"]} 个分支至少两次尝试仍无命中。', '']
    for stage, stats in summary["阶段"].items():
        pct = "—" if stats["覆盖率"] is None else f'{stats["覆盖率"]:.2%}'
        lines.append(f'| {stage} | {stats["命中"]} | {stats["分母"]} | {pct} |')
    lines.extend(["", "按任务分支计数。入手只计主牌，触发无主动操作，门禁验证无需实际打出。"
                  "固定场景按已关联的分支计算。受限或无独立行动入口的任务保留在逐分支表。"
                  "机会按投影预检统计，待服务端确认的动作也可能进入候选，两个数字不保证单调。", "",
                  "同场牌号覆盖表另按两席所有牌的模板汇总出现局数，包含非任务牌。选中和受理包含建立资产等操作，"
                  "打出受理列单独限于 PlayCard。该表不用于分支断言。", "",
                  "| 实战范围 | 去重局数 | 新增分支 | 每百局新增 | 断言分支 |", "|---|---:|---:|---:|---:|"])
    for name, stat in summary["实战"].items():
        rate = stat["每百局新增分支"]
        lines.append(f'| {name} | {stat["去重局数"]} | {stat["新增分支"]} | {rate if rate is not None else "—"} | {stat["断言分支"]} |')
    lines += ["", "每一范围单独从空集开始去重。完整终局和检查点的新增数可能重合。"
              "每百局新增表按传入清单顺序分段，末段按实际样本数计。", "",
              "## 逐分支状态", "",
              "，".join(f"{state} {count}" for state, count in sorted(summary["状态"].items())) + "。", "",
              "## 证据边界", "", "十问与契约的关联用于检索。仅有场景绑定或实战出牌不证明十问全部通过。"
              "界面、取消、双端列只列绑定方法明确点名且成功的场景。取消回包只作观察，双端标记并不证明所有权限通过。", "",
              "TK007 追溯裁定 R62 与 SCN-TK007-TIE-BREAK。TK012 追溯 BH001 进场生成网站的承诺及来源场景。",
              "", f'发现 {len(report["异常"])} 项异常，待跑 {len(report["待跑"])} 局，重复输入 {report["重复局"]} 局。',
              "", *[f"- {p}" for p in report["核查问题"][:25]]]
    if extra := report.get("卡效核查"):
        lines.extend(["", "## 卡效专项", "", "，".join(f"{k} {v}" for k, v in extra["汇总"].items()) + "。",
                      "卡效专项.csv 分列原任务和指定效果任务。卡效触发条件.csv 和卡效复合结算.csv 按尝试保留。"
                      "触发时机、对象和执行顺序吻合只能证明记录一致。未执行的可选动作需结合条件复核。",
                      "卡效持续效果.csv 分列生效区域、前置谓词和实卡授予及撤销。仅有区域记录不能证明效果数值。",
                      "卡效待补测.json 可直接传给 --scenarios。按任务合并触发与复合缺口，保留部分结算和群体次数待核的任务。"])
    if review:
        lines.extend(["", "## 十问复核", "",
                      f"旧清单同版复核通过 {review['复核通过']}/226。已核查表示分支验收通过，关联题通过还要求逐题证据齐备。",
                      "逐分支关联题.csv 按适用题目列出范围。未关联题保留待评估。未运行的固定局面不会补登记。",
                      "旧缺口226项.csv 中漏测限于原绑定和原回执缺少该断言，未推断其他入口。"])
        if "组合" in review:
            lines.append(f"同机制 {sum(r['结果']=='通过' for r in review['同机制'])}/22，"
                         f"组合 {len(review['组合'])} 组，循环与对照 {len(review['循环'])} 例，待排查新牌 {len(review['新增同机制候选'])} 张。")
    (out / "全池核查.md").write_text("\n".join(lines) + "\n", encoding="utf-8")


def run(args):
    folders = [path.resolve() for path in args.batches]
    args.tests = [item.resolve() for p in args.tests for item in (sorted(p.glob("*.json")) if p.is_dir() else [p])]
    expectations, bindings = catalog()
    tasks, scan = load_queue(folders[0], expectations)
    assembly = scan["Assembly"]
    ruling = next((r for r in batch.load(RULINGS)["rulings"] if r["rulingId"] == "R62"
                   and "TK007" in r["scope"]["affectedCards"] and r["status"] == "Confirmed"), None)
    problems, issues = [], []
    tests = audit.fixed_results(args.tests, issues, {assembly})
    if any("程序集" in issue for issue in issues):
        tests.clear()
    scenarios = {s: audit.verify_scenario(s, bindings, tests) for s in bindings}
    if not any(s["passed"] for s in scenarios.values()):
        issues.append("没有与本版本对应的通过场景")
    counts = defaultdict(Counter)
    usage = Usage(scan)
    runs, pending, duplicates = collect(folders, tasks, assembly, problems, counts, usage)
    linked, indirect, accepted = [], [], {}
    if getattr(args, "link_results", False):
        import bot_pool_proofs as proofs
        linked, accepted = proofs.link(runs, tasks, scan, tests, issues)
        if not issues:
            indirect = proofs.indirect(tasks, args.tests, tests)
    fields = ("入组", "入手", "机会", "候选", "选中", "受理", "打出受理", "派发", "入栈", "结算")
    cards = [dict(牌号=c["Code"], 牌名=c["Name"], 类型=c["Kind"],
                  **{s: counts[c["Uid"]][s] for s in fields}) for c in scan["Cards"] + scan["Forms"]]
    branches = assess(tasks, expectations, scenarios, ruling, runs, problems)
    review = ten.evaluate(branches, tasks, runs, scan, scenarios, issues,
                          required=getattr(args, "require_review", False))
    if getattr(args, "require_combos", False) or getattr(args, "require_review", False):
        review.update(ten.combination_reports(args.tests, scenarios, assembly, issues, scan))
    if getattr(args, "combo_batch", None):
        import BOT组合核查 as combo
        combo_folder = args.combo_batch.resolve()
        combo_run = batch.load(combo_folder / "manifest.json")["Runtime"]
        first = batch.load(folders[0] / "manifest.json")["Runtime"]
        batch.require(all(first.get(k) and first[k] == combo_run.get(k)
                          for k in ("AssemblySha256", "CardDataSha256")), "组合专项与对战的程序集或卡池不同")
        review["组合实战"] = combo.matches(combo_folder, assembly)
    if getattr(args, "require_ten", False):
        wanted = set(args.cards or ())
        scope = [r for r in branches if not r["限制"] and (not wanted or r["牌号"] in wanted)]
        if not scope:
            issues.append("无适用十问分支")
        issues.extend("没有可调度分支 " + code for code in sorted(wanted - {r["牌号"] for r in scope}))
        issues.extend("关联题或分支未通过 " + r["任务"] for r in scope if not r["关联题通过"])
    if getattr(args, "link_results", False):
        for r in branches:
            r["同区具体打出凭据"] = (accepted.get((r["牌号"], r["来源区"]), [])
                              if r["分支"] == "play" and not r["效果"] else [])
    extra = None
    if getattr(args, "require_effects", False):
        extra = effect_checks.report(scan, tasks, branches, runs, tests)
        issues.extend(extra["缺口"])
        print("卡效核查", extra["汇总"], "缺口", len(extra["缺口"]))
    errors = [r["任务"] for r in branches if r["断言局数"] and not r["固定场景"]]
    issues.extend("断言缺固定场景 " + key for key in errors)
    if not runs:
        issues.append("没有合格的探索对局")
    verified = {r["牌号"] for r in branches if r["状态"] == "已核查"}
    if args.strict and not verified:
        issues.append("没有证据完整的分支")
    if args.strict:
        issues.extend("指定牌号没有完整分支 " + code for code in sorted(set(args.cards or ()) - verified))
    summary = dict(索引=len(scan["Cards"]), 转变面=len(scan["Forms"]), 状态=Counter(r["状态"] for r in branches),
                   分段新增=hundred_blocks(runs), 同场索引牌号={s: sum(c[s] > 0 and c["类型"] != "form" for c in cards)
                                                      for s in fields},
                   阶段=totals(branches), 按入口={k: totals([r for r in branches if r["入口"] == k])
                      for k in sorted({r["入口"] for r in branches})},
                   未分类=[r["任务"] for r in branches if not r["适用阶段"]],
                   实战={"全部": rates(runs), "完整终局": rates([r for r in runs if r["终局"]]),
                       "检查点": rates([r for r in runs if not r["终局"]])})
    files = [ten.INDEX, ten.MECHANISMS, ten.OPENINGS, Path(ten.__file__), audit.EXPECTATIONS,
             audit.BINDINGS, audit.GUIDE, RULINGS, folders[0]/"queue.json",
             folders[0]/"scan/pool.json", *args.tests, *(f/"manifest.json" for f in folders if (f/"manifest.json").exists())]
    if "组合" in review:
        files.append(Path(__file__).with_name("BOT组合核查.py"))
    if "组合实战" in review:
        files.extend([combo.CASES, args.combo_batch / "manifest.json", args.combo_batch / "queue.json"])
    report = dict(版本=2, 题号复核=review, 程序集=assembly, 来源摘要={str(p): audit.digest(p) for p in files}, 十问=audit.questions(),
                  题号索引=dict(固定场景=FIXED_TOPICS, 专项断言=CHECKS, 契约=TOPICS),
                  汇总=summary, 同场牌号=cards, 分支=branches, 对局=runs, 待跑=pending, 重复局=duplicates, 异常=problems, 核查问题=issues,
                  固定场景=scenarios, 承诺=expectations, 等效裁定=ruling, 证据校验无异常=not (problems or issues),
                  全池完成=not (problems or issues or pending) and all(r["状态"] == "不适用" or r["关联题通过"] for r in branches))
    if extra:
        report["卡效核查"] = extra
    if getattr(args, "link_results", False):
        report.update(实效关联=linked, 间接入口=indirect, 逐局回执=proofs.receipts(runs))
        for name in ("bot-dispatch-contracts.json", "bot-result-cases.json", "bot_settlement_checks.py",
                     "bot_pool_proofs.py", "bot_result_review.py", "BOT卡效补证.py", "bot_action_evidence.py",
                     "bot_effect_checks.py", "BOT全池核查.py"):
            path = Path(__file__).with_name(name)
            report["来源摘要"][str(path)] = audit.digest(path)
    report["使用遍历"] = usage.report(runs, problems, tasks, scenarios)
    missing = [r["牌号"] for r in report["使用遍历"]["逐牌"] if r["状态"] not in ("已观察", "固定场景通过")]
    untried = [t["任务"] for t in branches if not t["限制"] and not t["尝试"]]
    report["使用遍历"].update(未覆盖牌号=missing, 未执行分支=untried,
                            使用遍历通过=not (missing or untried or problems or issues or pending))
    write(args.out, report, tasks)
    print(f"{len(branches)} 分支，去重 {len(runs)} 局，已核查 {summary['状态']['已核查']}，"
          f"异常 {len(problems)}，缺证 {len(issues)}，输出 {args.out}")
    if getattr(args, "require_usage", False):
        print(f"未覆盖牌号 {len(missing)}，未执行可调度分支 {len(untried)}，待跑 {len(pending)}")
        return int(not report["使用遍历"]["使用遍历通过"])
    return int(bool(problems or issues or (extra and pending)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batches", nargs="*", type=Path, help="首目录包含 queue.json 和 scan/pool.json，可追加多批目录")
    parser.add_argument("--suites", action="store_true", help="输出当前验收承诺实际绑定的测试套件，供 --only 使用")
    parser.add_argument("--cards", nargs="+", help="--suites 时限定套件或 --strict 时要求命中的牌号")
    parser.add_argument("--tests", action="append", type=Path, default=[], help="TestsRunner v3 固定报告文件或仅含固定报告的目录，可重复")
    parser.add_argument("-o", "--out", type=Path)
    parser.add_argument("--strict", action="store_true", help="要求指定牌号各自至少一个分支有独立预期、固定场景及实战断言")
    parser.add_argument("--require-usage", action="store_true", help="要求全部可调度分支已运行、逐牌打出和特殊入口均有证据")
    parser.add_argument("--require-effects", action="store_true", help="要求八项实战断言、全部可调度触发与复合任务回执、持续区域及开关验证")
    parser.add_argument("--link-results", action="store_true", help="用原始终局重算逐卡与逐步实效，按同实例、来源和模式关联十问")
    parser.add_argument("--combo-batch", type=Path, help="增加同程序集的13项专项对局回执目录，逐项重算实际效果")
    parser.add_argument("--require-ten", action="store_true", help="要求选定牌号或全池的每个可调度分支及关联题均通过")
    parser.add_argument("--require-combos", action="store_true", help="要求22张同机制牌及组合循环回归，固定报告须带 --effect-trace")
    parser.add_argument("--require-review", action="store_true", help="要求旧226个分支逐题通过及组合循环回归，自动关联实效")
    args = parser.parse_args()
    if args.combo_batch:
        args.require_combos = True
    if args.require_review or args.require_ten:
        args.link_results = True
    if args.suites:
        if args.require_review:
            expectations, bindings = catalog()
            suites = ten.review_suites(bindings, expectations)
        else:
            suites = set(suite_names(args.cards))
            if args.require_combos:
                suites.update(ten.extra_suites(None, catalog()[1]))
        if args.require_effects:
            suites.update(suite for _, suite, _ in effect_checks.FIXTURES)
            suites.add("BotPassiveLifecycleTests")
            suites.add("BotEffectWindowTests")
        print(",".join(sorted(suites)))
        return 0
    if not args.batches or args.out is None:
        parser.error("需要输入目录及 -o 输出目录")
    return run(args)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except batch.BAD_DATA as error:
        sys.exit(f"核查失败 {error}")
