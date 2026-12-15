"""从本地模板和注册效果生成探索任务，用普通对局取得逐分支的独立观察。
默认抽取 6 项，每项 1 局。--scan-only 只对账和生成牌表。--history 指向已跑批次，可重复。
--resume 续跑相同输入。使用新目录和 --history 才进入下一轮。
"""
import argparse
import csv
import json
import subprocess
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b

BASE = b.ROOT / "文档/进度与核查/BOT全卡池探索基线-2026-12-12.csv"
CONTRACTS = b.ROOT / "规则/卡片验收承诺.json"
COLD = ("未进入样本卡组", "有候选未打出", "新增牌")
KINDS = dict(play="PlayCard", activate="ActivateAbility", deploy="DeployCovert",
             establish="EstablishAsset", reveal="RevealCovert", advance="AdvancePlan")
LABELS = dict(main="主牌", core="核心区", token="指示物或标志", form="转变面")
STATIC = {"Continuous", "ContinuousDirect", "Static", "StateCondition"}


def table(path, rows):
    if not rows:
        return
    with path.open("w", encoding="utf-8-sig", newline="") as stream:
        out = csv.DictWriter(stream, fieldnames=list(rows[0]))
        out.writeheader()
        out.writerows(rows)


def task_key(code, effect, zone, branch):
    return "|".join((code, effect or "", zone, branch))


def generate(pool, expectations, baseline):
    assigned = {code: deck for deck in pool["Plan"]["Decks"] for code in deck["Targets"]}
    missing = pool["Plan"]["Missing"]
    codes = {c["Code"] for c in pool["Cards"]}
    b.require(not codes.intersection(c["Code"] for c in pool["Forms"]) and
              set(assigned).isdisjoint(missing) and set(assigned).union(missing) == codes and
              len(assigned) == sum(len(d["Targets"]) for d in pool["Plan"]["Decks"]), "索引与构筑分配不一致")
    by_code = defaultdict(list)
    # 转变面的承诺以原牌号登记。按注册后的效果标识分配到对应牌面。
    faces = {(face["Original"], e["Id"]): face["Code"] for face in pool["Forms"] for e in face["Effects"]}
    for item in expectations:
        owner = faces.get((item["cardUid"], item.get("effectId")), item["cardUid"])
        by_code[owner].append({k: item.get(k) for k in (
            "cardUid", "expectationId", "effectId", "cardRuleKey", "nodePath", "requiredScenarios", "decisionStatus")})
    tasks, ledger = {}, []
    for c in pool["Cards"] + pool["Forms"]:
        code, original = c["Code"], c.get("Original")
        b.require(not original or original in codes, f"找不到原牌 {code}")
        deck = assigned.get(original or code, {})
        group = baseline.get(original or code, "新增牌")
        reason = "经原牌转变，不能作为独立牌构筑" if original else missing.get(code, "")
        expectations_for_card = by_code[code]
        start = len(tasks)
        entry = "CoreZone" if c["Kind"] == "core" else "Hand"

        def add(branch, zone, effect=None, note="", contracts=(), timing="", target="", verbs=(), parent=None):
            key = task_key(code, effect, zone, branch)
            b.require(key not in tasks, f"重复分支 {key}")
            tasks[key] = dict(Key=key, Code=code, Uid=c["Uid"], Name=c["Name"], Kind=c["Kind"],
                              Deck=deck.get("Id", ""), Group=group, Branch=branch, Zone=zone, Effect=effect,
                              Timing=timing, Target=target, Parent=parent, Actions=verbs or [], Contracts=list(contracts),
                              Block=reason or note, Attempts=0, Hits=0)

        if c["Normal"]:
            add("play", entry)
        elif c["Kind"] == "main":
            add("play", entry, note="仅能从墓地打出" if c["PlayFromGraveyardOnly"] else
                "隐匿，仅可秘密派遣等其他入口" if c["Hidden"] else
                "卡文禁止正面打出" if c["CannotBePlayedNormally"] else "无正常打出费用")
        if c["PlayableFromGraveyard"] and not c["CannotBePlayedNormally"]:
            add("play", "Graveyard")
        if code == "WM089":
            add("forbidden", "Hand", contracts=[r for r in expectations_for_card
                                                if r["cardRuleKey"] == "CannotBePlayedNormally"])
            add("trigger", "Graveyard", "Keyword_传闻", timing="OnEnterGraveyard",
                contracts=[r for r in expectations_for_card if r["effectId"] == "WM089_2_Famous"])
        if c["Deploy"]:
            add("deploy", "Hand")
            if c["Cost"] >= 0 and not c["CannotBePlayedNormally"]:
                add("reveal", "AreaZone")
        if c["SecretPlan"]:
            # 计划背面显示在地区，但附属牌的推进来源仍为附属区。
            add("advance", "AttachedZone" if c.get("Category") == "Attachment" else "AreaZone")
        if c["Asset"] and any("AssetZone" in e["Zones"] for e in c["Effects"]):
            add("establish", "Hand")
        ids = set()
        for e in c["Effects"]:
            eid, timing = e["Id"], e["Timing"]
            ids.add(eid)
            linked = [r for r in expectations_for_card if r["effectId"] == eid]
            for zone in e["Zones"]:
                note = ""
                if timing == "OnSorceryCast":
                    step = "play"
                    if not c["Normal"]:
                        note = "无直接施放入口"
                elif timing.endswith("Activated"):
                    step = "activate"
                elif timing in STATIC:
                    step, note = "observe", "持续或静止规则需状态对照，不能用出牌代替"
                elif timing == "CoreAbility":
                    step, note = "core", "需命令或任务调用核心能力"
                else:
                    step = "trigger"
                if zone == "AssetZone" and not c["Asset"]:
                    note = "无直接建立资产入口"
                elif zone in ("HeadquartersZone", "SealedZone", "ScoreZone", "Deck", "CouncilZone") and not (
                        timing == "AreaWinTrigger" and zone == "ScoreZone"):
                    note = "需配合进入对应区域"
                elif zone in ("AreaZone", "AttachedZone") and not (c["Normal"] or c["Deploy"]):
                    note = "需配合进场"
                if e.get("Parent"):
                    note = "经宿主、形态或临时授予触发，需独立场景"
                for mode in e["Modes"]:
                    suffix = f":mode:{mode['Index']}" if e["HasModes"] else ""
                    add(step + suffix, zone, eid, note, linked, timing, mode["Target"], mode["Actions"], e.get("Parent"))
        # 保留没有对应效果对象的卡级承诺和待裁定项，绝不借用别的分支的证据。
        for r in expectations_for_card:
            if r["effectId"] and r["effectId"] in ids:
                continue
            rule = r["cardRuleKey"]
            zone = entry if rule in ("ExtraCost", "RequiresCoreLoyalty", "PlayChoice", "SecretPlan") else (
                "Deck" if rule == "RequiredCouncilUid" else "AreaZone" if rule in ("TaskRequiredPower", "UniqueField") else "Unknown")
            add("rule:" + r["expectationId"], zone, r["effectId"] or rule,
                "卡级规则需独立场景" if rule else "承诺未匹配当前牌的注册效果", [r])
        if start == len(tasks):
            add("observe", "Unknown", note="未找到独立行动或效果")
        ledger.append(dict(牌号=code, 牌名=c["Name"], 类别=LABELS[c["Kind"]], 原牌=original or "", 样本分组=group,
                           正面打出=int(c["Normal"]), 可建资产=int(c["Asset"]), 可暗藏=int(c["Deploy"]),
                           效果数=len(c["Effects"]), 承诺数=len(expectations_for_card), 分支数=len(tasks)-start,
                           卡组=deck.get("Id", ""), 秘社=deck.get("Council", ""), 核心=deck.get("Core", ""),
                           可用资产张数=deck.get("AssetCopies", 0), 配合缺口=" | ".join(deck.get("PreparationGaps", [])),
                           限制=reason or ("仅墓地打出" if c["PlayFromGraveyardOnly"] else "隐匿" if c["Hidden"] else "禁止正面打出" if c["CannotBePlayedNormally"]
                                          else "无正常费用" if c["Cost"] < 0 else "")))
    return tasks, ledger


def observe(match, task, uid):
    seat, audit = match["Experiment"]["ExploreSeat"], match["Exploration"]
    code, step = task["Code"], task["Branch"].split(":")[0]
    b.require(audit["CardUid"] == code and seat == audit["Seat"] and audit["EffectId"] == task["Effect"],
              "回执牌号、席位或效果不一致")
    if audit.get("Accepted"):
        b.require(audit["SourceZone"] == task["Zone"] and audit["IntentKind"] in
                  ([KINDS.get(step), "ActivateAreaAbility"] if step == "activate" else [KINDS.get(step)]),
                  "受理的动作或来源与任务不符")
    cards = match["Coverage"]["Cards"]
    card = next((c for c in cards if c["Seat"] == seat and c["TemplateUid"] == task["Uid"]), {})
    if ":mode:" in task["Branch"] and audit["MatchedEnqueued"]:
        b.require(task["Branch"].split(":")[-1] in (audit.get("MatchedModes") or "").split(","), "分支模式不符")
    hit = audit["MatchedCompleted"] > 0
    if step in ("establish", "deploy", "advance") and not task["Effect"]:
        hit = bool(audit["Accepted"])
    passed = {c["Name"] for c in audit.get("Checks", []) if c["Passed"]}
    if step == "forbidden":
        hit = audit["Status"] == "asserted" and not audit["Accepted"] and "normal-play-blocked" in passed
    if step == "reveal" and audit["Status"] == "asserted":
        hit = audit["Accepted"] and "covert-transition" in passed
    if audit["Status"] == "asserted":
        b.require(hit and audit["Checks"] and all(c["Passed"] for c in audit["Checks"]), "断言与实际结算不符")
    return dict(牌号=code, 牌名=task["Name"], 样本分组=task["Group"], 任务=task["Key"], 卡组=task["Deck"],
                种子=match["Seed"], 席位=seat, 先手=match["FirstPlayer"], 构筑张数=card.get("DeckCopies", 0),
                起手=card.get("OpeningHand", 0), 后续入手=card.get("HandEntries", 0), 机会=audit["ReadyWindows"],
                计分候选窗口=audit["CandidateWindows"], 提交=int(bool(audit["IntentKind"])), 受理=int(audit["Accepted"]),
                入栈=audit["MatchedEnqueued"], 派发=audit["MatchedDispatched"], 结算=audit["MatchedCompleted"],
                结算结果=audit.get("MatchedOutcome") or "", 命中=int(hit), 断言通过=int(audit["Status"] == "asserted"), 状态=audit["Status"],
                说明=audit["Reason"], 回执=uid)


def collect(folder, tasks, assembly, strict=True):
    manifest = b.manifest_data(folder / "manifest.json")
    b.require(manifest["Plan"]["Purpose"] == "exploration", "历史只接收探索对局")
    if "CardDataSha256" in manifest["Runtime"]:
        b.require(manifest["Runtime"]["CardDataSha256"] == b.card_data_sha(), "历史卡牌数据已变化")
    jobs = {j["Id"]: j for j in manifest["Jobs"]}
    records = {}
    for row in manifest["Rows"]:
        if not row["OK"] and not strict:
            continue
        job = jobs[row["Id"]]
        config = job["Input"]
        b.require("ExploreZone" in config and "ExploreBranch" in config, "历史须使用全卡池分支清单")
        key = task_key(config["ExploreCard"], config.get("ExploreEffect"), config["ExploreZone"], config["ExploreBranch"])
        b.require(key in tasks and row.get("Assembly") == assembly, "历史任务或程序集已改变，请开启新一轮")
        match = b.verify_receipt(folder, job, manifest, row)
        # 同一对局拷贝到不同输出目录后路径会变，按实际卡组内容去重。
        normalized = [{**s, "DeckPath": sha} for s, sha in zip(config["Seats"], match["DeckSha256"])]
        identity = b.sha(b.encode(dict(config, Seats=normalized)))
        records[identity] = observe(match, tasks[key], job["Id"])
    return records


def prioritize(tasks, records, seed):
    attempts = Counter(row["任务"] for row in records.values())
    hits = Counter(row["任务"] for row in records.values() if row["命中"])
    for key, t in tasks.items():
        t.update(Hits=hits[key], Attempts=attempts[key])

    def rank(t):
        # 未命中优先。相同命中数时先轮转未尝试任务，冷门样本和直接入口优先。
        step = t["Branch"].split(":")[0]
        priority = 0 if step == "play" and t["Effect"] is None else 1 if step in ("activate", "play") else 2
        return (bool(t["Block"]), t["Hits"], t["Attempts"], t["Group"] not in COLD, priority,
                b.sha(b.encode([seed, t["Key"]])))
    return sorted(tasks.values(), key=rank)


def sample(queue, limit, codes, branch=None, effect=None):
    available = [t for t in queue if not t["Block"] and (not codes or t["Code"] in codes)
                 and (not branch or t["Branch"] == branch) and (not effect or t["Effect"] == effect)]
    # 首轮为两类冷门样本各留一个同等命中及尝试次数的席位。
    if available and not codes and limit > 1:
        first = available[0]
        second = next((t for t in available if t["Group"] in COLD and t["Group"] != first["Group"] and
                       (t["Hits"], t["Attempts"]) == (first["Hits"], first["Attempts"])), None)
        if second:
            available.remove(second)
            available.insert(1, second)
    return available[:limit]


def export(out, pool, ledger, queue, choices, rows, failed, remaining, history):
    table(out / "卡池对账.csv", [r for r in ledger if not r["原牌"]])
    table(out / "转变面.csv", [r for r in ledger if r["原牌"]])
    b.save(out / "queue.json", queue)
    table(out / "分支队列.csv", [dict(牌号=t["Code"], 牌名=t["Name"], 效果或规则=t["Effect"], 来源区=t["Zone"],
          分支=t["Branch"], 时机=t["Timing"], 目标=t["Target"], 卡组=t["Deck"], 尝试局数=t["Attempts"],
          命中局数=t["Hits"], 限制=t["Block"], 承诺=" | ".join(c["expectationId"] for c in t["Contracts"])) for t in queue])
    table(out / "对局观察.csv", rows)
    table(out / "历史观察.csv", list(history.values()))
    summary = dict(程序集=pool["Assembly"], 索引牌号=len(pool["Cards"]), 转变面=len(pool["Forms"]),
                   索引分类=Counter(c["Kind"] for c in pool["Cards"]), 卡组数=len(pool["Plan"]["Decks"]),
                   构筑目标数=sum(len(d["Targets"]) for d in pool["Plan"]["Decks"]), 未构筑=pool["Plan"]["Missing"],
                   注册效果数=sum(r["效果数"] for r in ledger), 关联承诺数=sum(r["承诺数"] for r in ledger),
                   分支数=len(queue), 可调度=sum(not t["Block"] for t in queue),
                   暂无入口或待专项=Counter(t["Block"] for t in queue if t["Block"]),
                   已尝试分支=sum(t["Attempts"] > 0 for t in queue), 已命中分支=sum(t["Hits"] > 0 for t in queue),
                   含历史去重局数=sum(t["Attempts"] for t in queue), 含历史命中局数=sum(t["Hits"] for t in queue),
                   本轮任务=[t["Key"] for t in choices], 本轮有效局=len(rows), 本轮失败=failed, 待跑=remaining,
                   本轮统计={k: sum(row[k] for row in rows) for k in ("提交", "受理", "入栈", "派发", "结算", "命中", "断言通过")})
    b.save(out / "探索摘要.json", summary)
    print(f"索引 {summary['索引牌号']}，转变面 {summary['转变面']}，卡组 {summary['卡组数']}，"
          f"分支 {len(queue)}，可调度 {summary['可调度']}，本轮有效 {len(rows)}，失败 {len(failed)}，"
          f"命中 {summary['本轮统计']['命中']}，断言 {summary['本轮统计']['断言通过']}，"
          f"含历史命中 {summary['含历史命中局数']}/{summary['含历史去重局数']} 局")


def opening_seeds(pool, chosen, seat, salt, swaps=None):
    """探索专用，按正常洗牌后的两席起手给目标、配合牌及忠诚来源排序。"""
    templates = {c["Code"]: c for c in pool["Cards"]}
    decks = {d["Id"]: [Path(entry["templatePath"]).stem.split("_")[0]
                       for entry in json.loads(d["DeckJson"])["cards"] for _ in range(entry["copies"])]
             for d in pool["Plan"]["Decks"]}
    result = {}
    variants = {task["Code"] for task in chosen if task.get("Key") in (swaps or {}) or task.get("Setup")}
    for task in chosen:
        code, deck = task["Code"], decks[task["Deck"]]
        swap = (swaps or {}).get(task.get("Key"), {})
        if swap:
            deck = [swap.get(c, c) for c in deck]
        if code in result or len(deck) != 50:
            continue
        target = templates[code]
        steps = [s.split(":") for s in task.get("Setup", [])]
        helpers = Counter(c for phase, c in steps if phase in ("before", "after", "asset", "discard")
                          and c in templates and c != code)
        rivals = Counter(c for phase, c in steps if phase in ("rival", "respond") and c in templates)
        other = decks.get(task.get("Partner"), [])
        if code not in deck and not (helpers or rivals):
            continue
        options = []
        for hint in pool["OpeningHints"]:
            hand = [deck[i] for i in hint["FirstSeat" if seat == 1 else "SecondSeat"]]
            if code in deck and code not in hand:
                continue
            assets = [templates[k] for k in hand if k != code and templates[k]["Asset"]]
            loyalty = sum(min(req["Amount"], sum(req["Key"] in c[field] for c in assets))
                          for reqs, field in (("ColorCosts", "Colors"), ("DomainCosts", "Domains"))
                          for req in target[reqs])
            support = 0
            if task.get("Timing") in ("OnSecretDuelEnded", "OnSecretDuelWon") and code != "CQ031":
                support = 6 * int("WM083" in hand) + int("WM002" in hand or "BQ002" in hand)
            elif task.get("Timing") in ("OnDiscard", "OnEnterGraveyard") and "WM001" in swap.values():
                support = 6 * int("WM001" in hand) + 2 * int(any("Yellow" in c["Colors"] and c["Code"] != "WM001" for c in assets))
            elif code in ("BH044", "XQ035", "WM089", "CQ031", "WM086", "BQ061", "JC092", "XQ002"):
                support = 3 * int("WM001" in hand) + int(any("Yellow" in c["Colors"] and c["Code"] != "WM001" for c in assets))
            elif code in ("WM066", "XQ045"):
                support = 4 * int("XQ040" in hand) + int("WM067" in hand)
            elif code in ("XQ019", "XG041", "JZ042"):
                support = hand.count("BH021")
            if helpers:
                support += 10 * sum((helpers & Counter(hand)).values())
            if rivals and len(other) == 50:
                partner_hand = Counter(other[i] for i in hint["SecondSeat" if seat == 1 else "FirstSeat"])
                support += 10 * sum((rivals & partner_hand).values())
            options.append((loyalty + support, len(assets), hint["Seed"]))
        if options:
            # 同样的输入得到相同种子，不同轮次在可行起手间轮换。
            options.sort(reverse=True)
            best = [s for score, _, s in options if score == options[0][0]]
            # 同一张牌的两条触发可能采用不同配合牌，不能让最后一条覆盖另一条的起手。
            result[task["Key"] if code in variants else code] = best[salt % len(best)]
    return result


def main(args):
    out = args.out.resolve()
    replay = getattr(args, "replay_openings", False)
    if replay:
        b.require(args.scenarios and not args.scan_only and not args.target_opening and not args.seeds
                  and args.seats == args.first == [1], "逐项复现只从 --scenarios 读取种子、席位和先手")
    b.require(args.limit > 0 and not (args.resume and args.scan_only), "任务数必须为正，扫描无需续跑")
    b.require((out / "manifest.json").exists() == args.resume, "已有对战目录需 --resume，首次运行请使用新目录")
    engine = b.prepare(args)
    scan = out / "scan" / "pool.json"
    scan.parent.mkdir(parents=True, exist_ok=True)
    scan.unlink(missing_ok=True)
    runner, log, ok = b.run_suite(engine, scan.parent / "runner", ["--only=BotPoolTests", f"--bot-pool={scan}"], args.timeout)
    b.require(ok and scan.is_file(), f"扫描或构筑失败，见 {log}")
    pool = b.load(scan)
    b.require(pool["Assembly"] == b.load(runner)["assemblyId"], "扫描与测试程序集不符")
    with BASE.open(encoding="utf-8-sig") as stream:
        baseline = {r["牌号"]: r["样本分组"] for r in csv.DictReader(stream)}
    tasks, ledger = generate(pool, b.load(CONTRACTS)["expectations"], baseline)
    history = {}
    for folder in args.history:
        b.require(folder.resolve() != out, "轮转使用新目录，续跑使用 --resume")
        history.update(collect(folder.resolve(), tasks, pool["Assembly"]))
    seeds = args.seeds or [71 + len(args.history)]
    queue = prioritize(tasks, history, seeds[0])
    codes = set(filter(None, args.cards.upper().split(",")))
    b.require(codes <= {c["Code"] for c in pool["Cards"] + pool["Forms"]}, "请求了索引以外的牌号")
    chosen = [] if args.scan_only else sample(queue, args.limit, codes, args.branch, args.effect)
    partners, councils, swaps = {}, {}, {}
    explicit_openings = {}
    replay_openings = {}
    if not args.scan_only and getattr(args, "scenarios", None):
        chosen = []
        for case in b.load(args.scenarios):
            key = case["Key"]
            b.require(key in tasks and not tasks[key]["Block"] and key not in partners, f"不可调度或重复的目标 {key}")
            if codes and tasks[key]["Code"] not in codes:
                continue
            task = dict(tasks[key])
            if replay:
                selected = case.get("OpeningSeeds")
                b.require(isinstance(selected, dict) and len(selected) == 1 and set(selected) <= {"1", "2"}
                          and type(case.get("First")) is int and case["First"] in (1, 2), f"缺少唯一席位或先手 {key}")
                pos, value = next(iter(selected.items()))
                replay_openings[key] = [value, int(pos), case["First"]]
            if "OpeningSeeds" in case:
                selected = case["OpeningSeeds"]
                b.require(isinstance(selected, dict) and selected and set(selected) <= {"1", "2"} and
                          all(type(v) is int and 0 <= v <= 2147483647 for v in selected.values()),
                          f"复现种子需按目标席位给出非负整数 {key}")
                if getattr(args, "target_opening", False) and str(args.seats[0]) in selected:
                    explicit_openings[key] = selected[str(args.seats[0])]
            if "Deck" in case:
                replacement = next((d for d in pool["Plan"]["Decks"] if d["Id"] == case["Deck"]), None)
                b.require(replacement, f"未生成目标卡组 {key}")
                members = {Path(e["templatePath"]).stem.split("_")[0]
                           for e in json.loads(replacement["DeckJson"])["cards"]}
                b.require(task["Code"] in members or task["Code"] == replacement.get("Core")
                          or task["Code"] in case.get("Swap", {}).values(), f"配合卡组缺目标牌 {key}")
                task["Deck"] = case["Deck"]
            if "Setup" in case:
                setup = case["Setup"]
                b.require(isinstance(setup, list) and setup and all(isinstance(s, str) and
                          s.count(":") == 1 for s in setup), f"无效配合步骤 {key}")
                task["Setup"] = setup
            chosen.append(task)
            partners[key] = case.get("Opponent", args.opponent)
            task["Partner"] = partners[key]
            if "Swap" in case:
                mapping = case["Swap"]
                b.require(isinstance(mapping, dict) and mapping and tasks[key]["Code"] not in mapping and
                          set(mapping.values()) <= {c["Code"] for c in pool["Cards"] if c["Kind"] == "main"},
                          f"只能替换非目标主牌 {key}")
                swaps[key] = mapping
            if "Council" in case:
                prefix = case["Council"]
                b.require(prefix.isalnum(), "专项秘社编号不合法")
                matches = list((b.ROOT / "Cards/Data/CouncilCards").glob(f"*/{prefix}_*.tres"))
                b.require(len(matches) == 1, f"专项秘社不存在或不唯一 {prefix}")
                councils[key] = prefix, "res://" + matches[0].relative_to(b.ROOT).as_posix()
    elif not args.scan_only and getattr(args, "cover_decks", False):
        # One primary task per generated deck per pass. A history moves exhausted tasks to the back.
        by_deck = {}
        for task in queue:
            if not task["Block"]:
                by_deck.setdefault(task["Deck"], task)
        chosen = list(by_deck.values())
    decks = {}
    for deck in pool["Plan"]["Decks"]:
        path = out / "decks" / (deck["Id"] + ".json")
        body = deck["DeckJson"].encode()
        if args.resume:
            b.require(path.read_bytes() == body, f"生成牌表已改变 {path}")
        else:
            b.save(path, body)
        decks[deck["Id"]] = dict(Id=deck["Id"], Archetype="generic", DeckPath=str(path))
    if not chosen:
        export(out, pool, ledger, queue, [], [], [], 0, history)
        b.require(args.scan_only, "没有符合条件的可调度分支，请查看分支队列中的限制")
        return 0
    def opponent(task):
        name = partners.get(task["Key"], getattr(args, "partner_deck", None) or args.opponent)
        if name.startswith("auto-"):
            b.require(name in decks, f"协作卡组未生成 {name}")
            return decks[name]
        return {"Id": name}
    def subject(task):
        base = decks[task["Deck"]]
        key = task["Key"]
        if key not in councils and key not in swaps:
            return base
        # 专项只替换离线实验的秘社或配合牌。新牌表仍须通过大厅校验，不能改变原始自动构筑。
        body = b.load(Path(base["DeckPath"]))
        variant = base["Id"]
        if key in councils:
            code, template_path = councils[key]
            variant += "-" + code
            body["councils"] = [dict(templatePath=template_path, copies=1)]
        if key in swaps:
            entries = {Path(e["templatePath"]).stem.split("_")[0]: e for e in body["cards"]}
            b.require(set(swaps[key]) <= entries.keys(), f"配合牌替换来源不存在 {key}")
            for original, replacement in swaps[key].items():
                paths = list((b.ROOT / "Cards/Data/PlayerCards").glob(f"*/{replacement}_*.tres"))
                b.require(len(paths) == 1, f"配合牌模板不存在或不唯一 {replacement}")
                entries[original]["templatePath"] = "res://" + paths[0].relative_to(b.ROOT).as_posix()
            b.require(len({e["templatePath"] for e in body["cards"]}) == len(body["cards"]), "配合牌重复")
            variant += "-" + b.sha(b.encode(body))[:10]
        path = out / "decks" / (variant + ".json")
        if args.resume:
            b.require(b.load(path) == body, "专项秘社牌表已改变")
        else:
            b.save(path, body)
        return dict(base, Id=variant, DeckPath=str(path))
    pairs = [[t["Code"], subject(t), opponent(t),
              dict(ExploreEffect=t["Effect"], ExploreZone=t["Zone"], ExploreBranch=t["Branch"],
                   **({"ExploreSetup": t["Setup"]} if t.get("Setup") else {}))] for t in chosen]
    plan = dict(Purpose="exploration", Seeds=seeds, SubjectSeats=args.seats, FirstPlayers=args.first,
                Full=args.full, ExplorationPairs=pairs, PoolSha256=b.sha(b.encode([pool, tasks, sorted(history)])))
    if replay:
        plan["ReplayOpenings"] = replay_openings
    elif getattr(args, "target_opening", False):
        b.require(len(args.seats) == len(seeds) == 1 and seeds[0] >= 0, "起手筛选每轮仅指定一席和一个非负轮换数")
        plan["OpeningSeeds"] = opening_seeds(pool, chosen, args.seats[0], seeds[0], swaps)
        plan["OpeningSeeds"].update(explicit_openings)
    args.no_build = True
    manifest, _ = b.batch(args, plan)
    records = collect(out, tasks, pool["Assembly"], strict=False)
    failed = [{"Id": r["Id"], "Error": r.get("Error")} for r in manifest["Rows"] if not r["OK"]]
    queue = prioritize(tasks, {**history, **records}, seeds[0])
    export(out, pool, ledger, queue, chosen, list(records.values()), failed, manifest["Remaining"], history)
    return int(bool(failed))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("-o", "--out", type=Path, required=True)
    b.add_options(parser)
    parser.add_argument("--scan-only", action="store_true")
    parser.add_argument("--cards", default="", help="按逗号分隔的牌号限制试跑范围，也可过滤 --scenarios，仍导出完整队列")
    parser.add_argument("--branch", help="限定分支，例如 play、activate、play:mode:0")
    parser.add_argument("--effect", help="限定一个注册效果标识")
    parser.add_argument("--history", type=Path, action="append", default=[])
    parser.add_argument("--limit", type=int, default=6, help="本轮抽取任务数，默认 6")
    parser.add_argument("--seeds", type=int, nargs="+")
    parser.add_argument("--target-opening", action="store_true", help="探索专用，根据目标牌筛选正常洗牌种子，--seeds 指定单个轮换数")
    parser.add_argument("--replay-openings", action="store_true", help="按清单中每个分支的 OpeningSeeds 和 First 各复现一局")
    parser.add_argument("--seats", type=int, nargs="+", choices=(1, 2), default=[1])
    parser.add_argument("--first", type=int, nargs="+", choices=(1, 2), default=[1])
    parser.add_argument("--full", action="store_true", help="到终局才停止")
    parser.add_argument("--opponent", default="white-anglican")
    parser.add_argument("--partner-deck", help="指定同轮生成的协作卡组 ID")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--scenarios", type=Path, help="按清单指定 Key、双方 Deck/Opponent、Council、Swap 和配合步骤 Setup")
    mode.add_argument("--cover-decks", action="store_true", help="本轮每套生成牌表选取一个优先任务")
    try:
        raise SystemExit(main(parser.parse_args()))
    except (ValueError, OSError, TypeError, KeyError, subprocess.SubprocessError) as exc:
        parser.error(str(exc))
