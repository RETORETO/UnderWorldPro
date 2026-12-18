"""正式完整回归的策略消融。首列 curve-v1，后续是任意不重复的试验版本。
python -B 工具/BOT策略消融.py 基线目录 试验目录 [其他试验目录 ...] -o 输出目录
"""
import argparse
import subprocess
import re
from functools import lru_cache
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b
from bot_decision_audit import analyze, labels
from BOT路线对照 import normalized, read

BASE = "curve-v1"
VARIANTS = ("curve-tenure", "curve-covert", "curve-both")
V6_VARIANTS = ("curve-race", "curve-ambush", "curve-v2", "curve-sweep")
V7_VARIANTS = ("curve-spare", "curve-access", "curve-v3")
V8_VARIANTS = ("curve-redraw", "curve-keep", "curve-asset", "curve-star", "curve-tempo", "curve-spare", "curve-access")
V9_VARIANTS = ("curve-spare", "curve-window", "curve-flex", "curve-host", "curve-v4")
ALL_VARIANTS = tuple(dict.fromkeys(VARIANTS + V6_VARIANTS + V7_VARIANTS + V8_VARIANTS + V9_VARIANTS))


def check_variants(variants):
    keys = set(variants)
    limit = 7 if keys.issubset(V8_VARIANTS) else 5 if keys.issubset(V9_VARIANTS) else 3
    b.require(1 <= len(variants) <= limit, "第五至七批每组需要一至三个试验版本，第八批最多七个，第九批最多五个")
    b.require(keys and len(keys) == len(variants) and
              any(keys.issubset(group) for group in (VARIANTS, V6_VARIANTS, V7_VARIANTS, V8_VARIANTS, V9_VARIANTS)),
              "策略必须属于同一批，不能重复或混用不同批次")


def validate_batches(manifests):
    b.require(2 <= len(manifests) <= 8, "请提供基线及一至七个试验版本")
    base = manifests[0]
    versions = []
    for m in manifests:
        plan = m["Plan"]
        b.require("Replay" not in m and plan["Purpose"] == "regression"
                  and not any(k.startswith("Explore") or k in ("ExplorationPairs", "EvaluationPolicy",
                              "OpeningSeeds", "ReplayOpenings") for k in plan), "不接受重放、探索、校准或非回归批次")
        version = b.seat(plan["Subject"]).get("StrategyVersion")
        b.require(version not in versions and version in (ALL_VARIANTS if versions else (BASE,)), "版本顺序错误、未知或重复")
        versions.append(version)
        b.require(normalized(plan) == normalized(base["Plan"]), "除受测策略外计划必须一致")
        b.require(m["Runtime"] == base["Runtime"], "程序集、牌表或卡牌资源不一致")
    check_variants(versions[1:])
    return versions


DELAY_KEYS = ("RevealSameTurn", "RevealAfter1To2", "RevealAfter3Plus", "NoRevealObserved")
ROUTE_KEYS = ("T2EyeRetained", "VoodooOnTime", "SkuldOnTime")
OFFER_KEYS = ("T2EyeOffered", "VoodooOfferedOnTime", "SkuldOfferedOnTime")


def covert_delays(events):
    """只匹配本席 JC052。重复暗藏开启新记录，旧记录不再接受后续现身。"""
    pending, records = {}, []
    for event in events:
        if event["Kind"] == "DeployCovert":
            record = dict(Uid=event["Source"], DeployIndex=event["Index"], DeployTurn=event["Turn"],
                          RevealIndex=None, RevealTurn=None, Delay=None, Bucket="NoRevealObserved")
            records.append(record)
            pending[event["Source"]] = record
        elif event["Kind"] == "RevealCovert":
            record = pending.pop(event["Source"], None)
            if record is not None:
                delay = event["Turn"] - record["DeployTurn"]
                b.require(delay >= 0, "现身回合早于暗藏回合")
                record.update(RevealIndex=event["Index"], RevealTurn=event["Turn"], Delay=delay,
                              Bucket="RevealSameTurn" if not delay else "RevealAfter1To2" if delay <= 2 else "RevealAfter3Plus")
    return records


def missed_window(match, seat, audit, turn, tag, target=None):
    """Classify observations along the chosen path, without simulating a hidden draw."""
    if not match.get("Opportunities"):
        return None
    metrics = audit["Metrics"]
    if (metrics.get("T2EyeOffered") if target is None else metrics.get(tag + "FirstOfferedTurn", turn+1) <= turn):
        return None
    if match["Result"]["Turn"] < turn:
        return "提前终局"
    start = next((p for sample in match["PhaseSamples"] if sample.get("Turn") == turn and
                  sample.get("Phase") == "ActionFirst" and sample.get("ObservedAt") == "PhaseEntry"
                  for p in sample["Players"] if p["Player"] == seat), None)
    if not start or start.get("Hand") is None:
        return "无行动起点样本"
    hand = start["Hand"]
    if target is None:
        eyes = [c for c in hand if "Eye" in labels(c)]
        if not eyes:
            return "起点手中无黑眼"
        prices = [eye_price(c) for c in eyes]
        if None in prices:
            return "起点黑眼费用未知"
        if any(cost <= 2 for cost, _ in prices):
            return "起点有原价至多二费的眼"
        if not any(cost <= 4 and eligible for cost, eligible in prices):
            return "起点仅有信徒减费后仍超过二费的眼"
        speed = "JC042" in hand or any(not c.get("Hidden") and c.get("Code") == "JC042"
                                      for c in start.get("Field") or [])
        return "起点手中有眼且有信徒" if speed else "起点手中有眼未见信徒"
    used = {e["Kind"] for e in audit["Events"] if e["Turn"] <= turn and e.get("Code") == target}
    if "EstablishAsset" in used and "DeployCovert" in used:
        return "曾建资产及暗藏"
    if "EstablishAsset" in used:
        return "曾建资产"
    if "DeployCovert" in used:
        return "曾暗藏"
    if target not in hand:
        return "起点手中无此牌"
    if start.get("Mana") is not None and start["Mana"] + 1 < turn:
        return "在手且起点费用加一低于原价"
    return "在手待复核"


@lru_cache(None)
def printed_card(code):
    if not code or not re.fullmatch(r"[A-Z]+[0-9]+", code):
        return None
    folder = b.ROOT / "Cards/Data/PlayerCards" / code.rstrip("0123456789")
    card = next(folder.glob(code + "_*.tres"), None)
    return card.read_text(encoding="utf-8-sig") if card else ""


@lru_cache(None)
def eye_price(code):
    text = printed_card(code) or ""
    cost = re.search(r"^Cost = (\d+)$", text, re.M)
    if not cost:
        return None
    # MagicDomain.Blood is 4. This is a printed-cost filter, not an offer.
    domains = re.search(r"^MagicDomains = Array\[int\]\(\[([^\]]*)\]\)", text, re.M)
    eligible = bool(re.search(r'^Organization = "鸣钟教派"$', text, re.M) or
                    domains and "4" in re.findall(r"\d+", domains[1]))
    return int(cost[1]), eligible


@lru_cache(None)
def character(code):
    category = re.search(r"^CategoryFlag = (\d+)", printed_card(code) or "", re.M)
    return bool(int(category[1]) & 1) if category else None


def midgame_samples(match, seat):
    """每局每回合仅保留最后一份完整交接快照，未观察到的回合不填零。"""
    samples = {}
    for index, snapshot in enumerate(match["PhaseSamples"]):
        turn = snapshot["Turn"]
        if snapshot["Phase"] != "EndPassTurn" or turn not in (3, 4, 5) or turn > match["Result"]["Turn"]:
            continue
        p = next((p for p in snapshot["Players"] if p["Player"] == seat), None)
        if not p or not isinstance(p.get("Field"), list) or not isinstance(p.get("Hand"), list) or type(p.get("Assets")) is not int:
            continue
        if any(type(c.get("Hidden")) is not bool for c in p["Field"]):
            continue
        visible = [c for c in p["Field"] if not c["Hidden"]]
        if any(character(c.get("Code")) is None for c in visible):
            continue
        eyes = [c for c in visible if "Eye" in labels(c["Code"])]
        if any(not c.get("Area") for c in eyes):
            continue
        areas = sorted({c["Area"] for c in eyes})
        samples[turn] = dict(Turn=turn, SampleIndex=index, Areas=areas, EyeAreas=len(areas),
                             Hand=len(p["Hand"]), Assets=p["Assets"],
                             Characters=sum(character(c["Code"]) for c in visible))
    return list(samples.values())


def midgame_summary(rows):
    samples = [s for r in rows for s in r["MidgameSamples"]]
    counts = Counter((e["Code"], e["Kind"]) for r in rows for e in r["MidgameUses"])
    result = {}
    for prefix, group in [("Mid", samples)] + [(f"T{t}", [s for s in samples if s["Turn"] == t]) for t in (3, 4, 5)]:
        result[prefix+"Samples"] = len(group)
        result[prefix+"NoEye"] = sum(not s["EyeAreas"] for s in group)
        for field in ("EyeAreas", "Hand", "Assets", "Characters"):
            result[prefix+field] = sum(s[field] for s in group) / len(group) if group else None
    for code in ("JC094", "JC052"):
        for kind in ("EstablishAsset", "DeployCovert"):
            result["Mid"+code+kind] = counts[code, kind]
    return result


def diagnose(m, seat):
    winner = m["Result"]["Winner"]
    b.require(m.get("FairPlay") is True and m.get("HardDeckReorders") == [0, 0]
              and m["Outcome"] == "terminal" and type(winner) is int and winner in (0, 1, 2)
              and not m.get("LastRejection") and not any(x["Rejected"] for x in m["Coverage"]["Choices"]),
              "非公平终局或出现拒绝")
    turns = m["Result"]["Turn"]
    b.require(type(turns) is int and turns > 0, "终局回合数无效")
    wins = m["EvaluationMetrics"][seat-1]["InvestigationWins"]
    b.require(type(wins) is int and wins >= 0 and m["PhaseSamples"] and m["ActionDecisions"] and m["ScoreTraces"],
              "缺少调查或决策证据")
    # 只用于离线对账。缺失或牌号冲突时不猜支付来源。
    codes = defaultdict(set)
    for t in m["ScoreTraces"]:
        if t["Seat"] == seat and t.get("SourceUid") and t.get("TemplateUid"):
            codes[t["SourceUid"]].add(t["TemplateUid"].split("_")[0])
    for phase in m["PhaseSamples"]:
        for p in phase["Players"]:
            if p["Player"] == seat:
                for c in p.get("Field") or []:
                    if c.get("Code"):
                        codes[c["Uid"]].add(c["Code"])

    def code(uid):
        return next(iter(codes[uid])) if len(codes[uid]) == 1 else None

    events = []
    # TurnManager.DeployCovert 只接受本席行动步骤的角色。阶段 3 是当回合先手，
    # 整局 FirstPlayer 只标识开局。独立记录所有角色，避免影响 JC052 的延迟统计。
    deploys, first_reveals, surplus, stage_choices = {}, [], [], []
    mid_uses = []
    counts = Counter()
    for i, action in enumerate(m["ActionDecisions"]):
        if action["Seat"] != seat:
            continue
        kind, args, phase = action["SelectedKind"], action["SelectedArguments"], action["Phase"]
        event = dict(Index=i, Turn=action["Turn"], Phase=phase, Kind=kind)
        if 3 <= action["Turn"] <= 5 and kind in ("EstablishAsset", "DeployCovert") and args:
            source = code(args[0])
            if source in ("JC094", "JC052"):
                mid_uses.append(dict(event, Uid=args[0], Code=source))
        if kind == "ActivateAbility" and len(args) >= 2 and args[1] == "JC044_B_RemoveTimeMarkerToCurb":
            markers = (action.get("ActivationMaterials") or {}).get("Markers") or []
            paid = [dict(Uid=x["Uid"], Code=code(x["Uid"]), Count=x["Count"]) for x in markers
                    if x["Marker"] in ("时间标志", "时间标记") and x["Count"] > 0]
            counts["MarkerIntent"] += int(any(x["Code"] in ("JC045", "TK009") for x in paid))
            counts["UnknownPayment"] += int(not paid or any(not x["Code"] for x in paid))
            events.append(dict(event, Source=args[0], Payment=paid))
        reason = next(((c.get("Plan") or {}).get("Decision") for c in action.get("Candidates") or []
                       if c.get("Key") and c["Key"] == action.get("SelectedKey")), None)
        if reason and reason.startswith("surplus-"):
            stage_choices.append(dict(event, Decision=reason, Key=action["SelectedKey"]))
        if kind in ("DeployCovert", "RevealCovert") and args and args[0]:
            uid = args[0]
            prior = deploys.pop(uid, None)
            if kind == "DeployCovert" and phase in (3, 4):
                deploys[uid] = event
                if reason == "conceal-with-surplus":
                    surplus.append(dict(Uid=uid, Code=code(uid), Turn=action["Turn"], DeployIndex=i, DeployPhase=phase,
                                        Area=args[1] if len(args) > 1 else None, RevealIndex=None, RevealPhase=None,
                                        RevealReason=None))
                    event["Plan"] = surplus[-1]
            if (kind == "RevealCovert" and prior and prior["Turn"] == action["Turn"]
                    and phase in (5, 6, 7, 8)):
                if "Plan" in prior:
                    prior["Plan"].update(RevealIndex=i, RevealPhase=phase, RevealReason=reason)
                if prior["Phase"] == 3:
                    first_reveals.append(dict(Uid=uid, Code=code(uid), Turn=action["Turn"],
                        DeployIndex=prior["Index"], DeployPhase=prior["Phase"], RevealIndex=i, RevealPhase=phase))
        if kind in ("DeployCovert", "RevealCovert") and args and code(args[0]) == "JC052":
            counts[kind] += 1
            if kind == "RevealCovert":
                counts["PreCombat"] += int(phase == 5)
                counts["Combat"] += int(phase in (6, 7, 8))
            events.append(dict(event, Source=args[0]))
    for c in m.get("ChoiceDecisions", []):
        if (c["Seat"] != seat or c["Kind"] != "SelectActivationCost" or
                c.get("Effect") != "JC044_B_RemoveTimeMarkerToCurb" or c["Result"]["Cancelled"]):
            continue
        result = c["Result"]
        uids = set(result.get("SelectedUids") or []) | {result.get("SelectedUid")}
        priests = sorted(x for x in uids if x and x in c["Options"] and code(x) in ("JC045", "TK009"))
        if priests:
            counts["PriestChoice"] += 1
            events.append(dict(Turn=c["Turn"], Phase=c["Phase"], Kind=c["Kind"], Source=c["Source"],
                               RequestId=c["RequestId"], Selected=priests))
    for kind in ("DeployCovert", "RevealCovert"):
        recorded = sum(a["Selected"] for a in m["Coverage"]["Actions"] if a["Seat"] == seat and
                       a["Kind"] == kind and a["TemplateUid"].split("_")[0] == "JC052")
        b.require(counts[kind] == recorded, "诗寇蒂决策与覆盖记录不符")
    audit = analyze(m, seat)
    route = audit["Metrics"]
    misses = {name: missed_window(m, seat, audit, turn, name, target)
              for name, target, turn in (("Eye", None, 2), ("Voodoo", "JC094", 6), ("Skuld", "JC052", 7))}
    return dict(Result="平" if not winner else "胜" if winner == seat else "负",
                T2EyeOffered=route.get("T2EyeOffered", 0) if m.get("Opportunities") else None,
                T2EyeSelected=route.get("T2EyeSelected", 0), T2EyeRetained=route.get("T2EyeRetained", 0),
                VoodooOfferedOnTime=int(route.get("VoodooFirstOfferedTurn", 7) <= 6) if m.get("Opportunities") else None,
                SkuldOfferedOnTime=int(route.get("SkuldFirstOfferedTurn", 8) <= 7) if m.get("Opportunities") else None,
                VoodooOnTime=int(route.get("VoodooFirstPlayedTurn", 7) <= 6),
                SkuldOnTime=int(route.get("SkuldFirstPlayedTurn", 8) <= 7),
                Turns=turns, InvestigationWins=wins, InvestigationWinsPerTurn=wins / turns,
                MidgameSamples=midgame_samples(m, seat), MidgameUses=mid_uses,
                FirstActionReveals=first_reveals, SurplusPlans=surplus, StageChoices=stage_choices, Misses=misses,
                CovertDelays=covert_delays(events), Events=events, **{k: counts[k] for k in (
                    "MarkerIntent", "PriestChoice", "UnknownPayment", "DeployCovert", "RevealCovert", "PreCombat", "Combat")})


def paired_balance(games, version):
    """同局同回合才比较场面。两张核心卡互有得失时单列，不抵消。"""
    fields = ("EyeAreas", "Hand", "Assets", "Characters")
    counts, deltas = Counter(), Counter()
    groups = {key: Counter() for key in ("Earlier", "Later", "Swap", "Same")}
    for game in games:
        rows = game["Versions"]
        base, trial = rows[BASE], rows[version]
        index = {s["Turn"]: s for s in base["MidgameSamples"]}
        for after in trial["MidgameSamples"]:
            before = index.get(after["Turn"])
            if before is None:
                continue
            counts["Matched"] += 1
            for key in fields:
                deltas[key] += after[key] - before[key]
            old = not before["EyeAreas"] and before["Hand"] <= 2
            new = not after["EyeAreas"] and after["Hand"] <= 2
            counts["DryGained"] += int(new and not old)
            counts["DryAvoided"] += int(old and not new)
        diff = {trial[k] - base[k] for k in ("VoodooOnTime", "SkuldOnTime")}
        label = "Swap" if diff == {-1, 1} else "Earlier" if 1 in diff else "Later" if -1 in diff else "Same"
        groups[label][base["Result"] + "→" + trial["Result"]] += 1
    return dict(Matched=counts["Matched"], DryGained=counts["DryGained"], DryAvoided=counts["DryAvoided"],
                Delta={k: deltas[k] / counts["Matched"] if counts["Matched"] else None for k in fields},
                Deadline={k: dict(v) for k, v in groups.items()})


def aggregate(games, version):
    rows = [g["Versions"][version] for g in games]
    changed = [r for r in rows if r["Changed"]]
    turns = sum(r["Turns"] for r in rows)
    wins = sum(r["InvestigationWins"] for r in rows)
    delays = Counter(d["Bucket"] for r in rows for d in r["CovertDelays"])
    def scores(group):
        return [sum(r["Result"] == k for r in group) for k in "胜平负"]
    return dict(Score=scores(rows), Changed=len(changed), ChangedScore=scores(changed),
                Flips=dict(Counter(r["Transition"] for r in changed)),
                InvestigationWins=wins, Turns=turns, InvestigationWinsPerTurn=wins / turns if turns else None,
                **{key: sum(r[key] for r in rows) for key in (*ROUTE_KEYS, "T2EyeSelected")},
                **{key: sum(r[key] for r in rows) if all(r[key] is not None for r in rows) else None
                   for key in OFFER_KEYS},
                **midgame_summary(rows),
                **{key: delays[key] for key in DELAY_KEYS},
                **{tag+"Misses": dict(Counter(r["Misses"][tag] for r in rows if r["Misses"][tag]))
                   for tag in ("Eye", "Voodoo", "Skuld")},
                SurplusCount=sum(len(r["SurplusPlans"]) for r in rows),
                SurplusGames=sum(bool(r["SurplusPlans"]) for r in rows),
                SurplusCompleted=sum(e["RevealIndex"] is not None for r in rows for e in r["SurplusPlans"]),
                SecondSurplus=sum(e["DeployPhase"] == 4 for r in rows for e in r["SurplusPlans"]),
                SecondCompleted=sum(e["DeployPhase"] == 4 and e["RevealIndex"] is not None
                                    for r in rows for e in r["SurplusPlans"]),
                StageChoices=dict(Counter(e["Decision"] for r in rows for e in r["StageChoices"])),
                FirstActionRevealCount=sum(len(r["FirstActionReveals"]) for r in rows),
                FirstActionRevealGames=sum(bool(r["FirstActionReveals"]) for r in rows),
                FirstActionJC044Count=sum(e["Code"] == "JC044" for r in rows for e in r["FirstActionReveals"]),
                MarkerIntent=sum(r["MarkerIntent"] for r in rows),
                PriestChoice=sum(r["PriestChoice"] for r in rows),
                PriestGames=sum(r["PriestChoice"] > 0 for r in rows),
                UnknownPayment=sum(r["UnknownPayment"] for r in rows),
                **{key: sum(r[key] > 0 for r in rows) for key in ("DeployCovert", "RevealCovert", "PreCombat", "Combat")},
                PreOrCombat=sum(bool(r["PreCombat"] or r["Combat"]) for r in rows))


def collect(paths):
    labels.cache_clear()
    printed_card.cache_clear()
    eye_price.cache_clear()
    character.cache_clear()
    digest = b.card_data_sha()
    batches = [read(p, digest) for p in paths]
    versions = validate_batches([m for _, m, _ in batches])
    games = []
    for jobs in zip(*(m["Jobs"] for _, m, _ in batches), strict=True):
        seat, results = jobs[0]["SubjectSeat"], {}
        for version, job, (file, manifest, rows) in zip(versions, jobs, batches, strict=True):
            uid = job["Id"]
            row = rows[uid]
            b.require(seat == job["SubjectSeat"] and not row.get("FirstDifference"), f"席位或重放异常 {uid}")
            match = b.verify_receipt(file.parent, job, manifest, row)
            log = "runner/" + uid + ".log"
            b.require(len(b.match_paths(file.parent / log)) == 1, f"日志不唯一 {uid}")
            exp = match["Experiment"]
            key = (normalized(exp, seat), match["Assembly"], match["Transport"], match["DeckSha256"])
            if version == BASE:
                expected = key
                game = dict(Seed=match["Seed"], Seat=seat, FirstPlayer=match["FirstPlayer"],
                            Opponent=exp["Seats"][2-seat]["Id"], Versions=results)
            b.require(expected == key and exp["Seats"][seat-1]["StrategyVersion"] == version, f"实际对局输入不匹配 {uid}")
            data = diagnose(match, seat)
            trace = [match["ActionsSha256"], match["DecisionsSha256"]]
            if version == BASE:
                original = trace
                outcome = match["Result"]
            b.require(original != trace or outcome == match["Result"], f"相同轨迹终局不一致 {uid}")
            results[version] = dict(Id=uid, Log=log, Report=row["Report"], ReportSha256=row["ReportSha256"],
                                    Changed=trace != original, Transition=results.get(BASE, data)["Result"] + "→" + data["Result"],
                                    Trace=trace, **data)
        games.append(game)
    b.require(digest == b.card_data_sha(), "诊断期间资源变化")
    return dict(Plan=batches[0][1]["Plan"], Runtime=batches[0][1]["Runtime"],
                Batches={v: dict(Manifest=str(p.resolve()), InputSha256=m["InputSha256"],
                                 AssemblySha256=m["Runtime"]["AssemblySha256"], CardDataSha256=digest)
                         for v, (p, m, _) in zip(versions, batches)},
                Summary={v: aggregate(games, v) for v in versions}, Games=games)


def merge_groups(roots, variants):
    """从每组清单逐局复验，只允许更换种子。"""
    b.require(len(roots) >= 2, "至少指定两组不同种子的目录")
    check_variants(variants)
    versions = [BASE, *variants]
    games, sources, used = [], [], set()
    identity = None
    for root in roots:
        report = collect([root / v for v in versions])
        b.require(list(report["Batches"]) == versions, "组内实际策略与目录不符")
        plan = dict(report["Plan"])
        seeds = plan.pop("Seeds")
        b.require(len(set(seeds)) == len(seeds) and not used.intersection(seeds), "分组种子重复")
        used.update(seeds)
        if identity is None:
            identity = plan, report["Runtime"]
        b.require(identity == (plan, report["Runtime"]), "跨组计划或运行环境不同")
        sources.append(dict(Batches=report["Batches"], Seeds=seeds, Summary=report["Summary"]))
        games.extend(dict(g, Group=len(sources)) for g in report["Games"])
    return dict(Groups=sources, Summary={v: aggregate(games, v) for v in versions}, Games=games)


def markdown(report):
    stats = report["Summary"]
    lines = ["# 玩家 BOT 策略分组对照", "", f"每版 {len(report['Games'])} 局。仅用于开发回归，不作独立强度评测。",
             "", "| 指标 | " + " | ".join(stats) + " |", "|---|" + "---:|" * len(stats)]
    for key, name in (("Score", "胜 / 平 / 负"), ("Changed", "相对基线轨迹变化局数"),
                      ("ChangedScore", "变化局胜 / 平 / 负"), ("Flips", "变化局基线→本版"),
                      ("T2EyeOffered", "第二回合有正面使用黑眼机会局数"),
                      ("T2EyeSelected", "第二回合选择正面使用黑眼局数"),
                      ("T2EyeRetained", "第二回合结束时保有黑眼局数"),
                      ("VoodooOfferedOnTime", "第六回合及以前有正面使用 JC094 机会局数"),
                      ("VoodooOnTime", "第六回合及以前正面使用 JC094 局数"),
                      ("SkuldOfferedOnTime", "第七回合及以前有正面使用 JC052 机会局数"),
                      ("SkuldOnTime", "第七回合及以前正面使用 JC052 局数"),
                      ("EyeMisses", "第二回合无黑眼机会的局面"),
                      ("VoodooMisses", "第六回合内无 JC094 机会的局面"),
                      ("SkuldMisses", "第七回合内无 JC052 机会的局面"),
                      ("MidSamples", "第 3–5 回合完整交接样本数"),
                      ("MidEyeAreas", "平均有黑眼地区数"), ("MidNoEye", "无黑眼回合数"),
                      ("MidHand", "平均手牌数"), ("MidAssets", "平均资产数"), ("MidCharacters", "平均正面角色数"),
                      ("MidJC094EstablishAsset", "第 3–5 回合 JC094 建资产次数"),
                      ("MidJC094DeployCovert", "第 3–5 回合 JC094 暗藏次数"),
                      ("MidJC052EstablishAsset", "第 3–5 回合 JC052 建资产次数"),
                      ("MidJC052DeployCovert", "第 3–5 回合 JC052 暗藏次数"),
                      ("Turns", "总回合数"), ("InvestigationWins", "调查获胜次数"),
                      ("InvestigationWinsPerTurn", "每回合调查胜次"), ("MarkerIntent", "JC044 拟支付祭司时间标志次数"),
                      ("PriestChoice", "正式支付选择中确认祭司次数"), ("PriestGames", "支付选择中确认祭司局数"),
                      ("UnknownPayment", "JC044 支付来源不明次数"), ("DeployCovert", "JC052 暗藏局数"),
                      ("RevealCovert", "JC052 现身局数"), ("PreCombat", "对抗前现身局数"),
                      ("Combat", "对抗期现身局数"), ("PreOrCombat", "对抗前或对抗期现身局数"),
                      ("SurplusCount", "明确由余费计划改为暗藏的次数"),
                      ("SurplusGames", "余费计划涉及局数"),
                      ("SurplusCompleted", "余费计划当回合对抗前或对抗中现身次数"),
                      ("SecondSurplus", "其中后手行动暗藏次数"),
                      ("SecondCompleted", "其中后手当回合对抗前或对抗中现身次数"),
                      ("StageChoices", "逐阶段决策标记"),
                      ("FirstActionRevealCount", "先手行动暗藏后当回合对抗前或对抗中现身次数（全部角色）"),
                      ("FirstActionRevealGames", "上述现身涉及局数"),
                      ("FirstActionJC044Count", "其中 JC044 现身次数"),
                      ("RevealSameTurn", "JC052 暗藏当回合现身次数"),
                      ("RevealAfter1To2", "JC052 暗藏后 1–2 回合现身次数"),
                      ("RevealAfter3Plus", "JC052 暗藏后至少 3 回合现身次数"),
                      ("NoRevealObserved", "JC052 暗藏后未见现身次数")):
        cells = []
        for row in stats.values():
            value = row[key] if row[key] is not None else "—"
            if isinstance(value, list):
                value = " / ".join(map(str, value))
            if isinstance(value, dict):
                value = "，".join(f"{k}×{v}" for k, v in sorted(value.items())) or "—"
            cells.append(f"{value:.4f}" if isinstance(value, float) else str(value))
        lines.append("| " + name + " | " + " | ".join(cells) + " |")
    for turn in (3, 4, 5):
        fields = ("Samples", "EyeAreas", "Hand", "Assets", "Characters", "NoEye")
        cells = []
        for row in stats.values():
            values = [row[f"T{turn}{field}"] for field in fields]
            cells.append(" / ".join("—" if v is None else f"{v:.2f}" if isinstance(v, float) else str(v) for v in values))
        lines.append(f"| T{turn} 样本 / 黑眼地区均数 / 手牌均数 / 资产均数 / 角色均数 / 无眼回合 | " + " | ".join(cells) + " |")
    for group in report.get("Groups", []):
        seeds = group["Seeds"]
        lines.append(f"| 种子 {min(seeds)} 至 {max(seeds)} 胜场 | " +
                     " | ".join(str(group["Summary"][v]["Score"][0]) for v in stats) + " |")
    for opponent in sorted({g["Opponent"] for g in report["Games"]}):
        selected = [g for g in report["Games"] if g["Opponent"] == opponent]
        scores = [sum(g["Versions"][v]["Result"] == "胜" for g in selected) for v in stats]
        lines.append(f"| {opponent} 胜场（各 {len(selected)} 局） | " + " | ".join(map(str, scores)) + " |")
    lines += ["", "## 与基线逐局配对", "",
              "| 策略 | 共同交接样本 | 黑眼地区差 | 手牌差 | 资产差 | 角色差 | 无眼且手牌至多两张新增 / 避免 | 多达成 / 少达成 / 互换 | 多达成时负转胜 / 胜转负 |",
              "|---|---:|---:|---:|---:|---:|---:|---:|---:|"]
    for version in stats:
        if version == BASE:
            continue
        pair = paired_balance(report["Games"], version)
        outcomes = pair["Deadline"]
        delta = " | ".join("—" if v is None else f"{v:+.3f}" for v in pair["Delta"].values())
        changes = " / ".join(str(sum(outcomes[k].values())) for k in ("Earlier", "Later", "Swap"))
        gains = outcomes["Earlier"]
        lines.append(f"| {version} | {pair['Matched']} | {delta} | {pair['DryGained']} / {pair['DryAvoided']} | "
                     f"{changes} | {gains.get('负→胜', 0)} / {gains.get('胜→负', 0)} |")
    lines += ["", "场面差值按两版都有交接快照的同一局、同一回合取本版减基线再求均值。无眼少牌按回合计。",
              "两个期限分别是六回合内使用 JC094、七回合内使用 JC052。多达成指至少多完成一项且没有丢失另一项，互换指一增一减。按局计，包含提前终局。期限变化与胜负的关联只用于定位对局。"]
    lines += ["", "轨迹变化指动作或选择摘要不同。每个版本的变化集合单独计算。",
              "未见机会按提前终局、样本缺失、同号牌去向、手牌与费用顺序分组。起点取当回合先手行动开始时，手牌和场上信徒均仅查受测席。费用加一未计减费与忠诚，分组只用于定位日志。",
              "机会只统计本席本局实际经过的决策窗口。未记录机会时显示破折号，无法据此推断换一种行动顺序是否有机会。",
              "起点手中有眼且有信徒、未见信徒两项只统计经一次信徒减费在二费以内的三至四费黑眼。仅按印刷费用、组织和魔法领域分组，未推断忠诚、实际可支付费用或落点。",
              "第 3–5 回合各取本席最后一份完整交接快照。缺场面或提前结束未交接不补零。同地区多张正面黑眼只算一个地区，角色数不含附属。建资产与暗藏按操作决定计，含终局前未交接的回合。",
              "黑眼按交接回合时场上正面牌的印刷调查值统计。正面使用按选择出牌或现身计算，提前终局且未达成的局也留在分母中。",
              "拟支付按行动意向计。确认选择只统计正式选择请求中选中祭司的回包，均不推断最终效果结算。",
              "每回合调查胜次按总调查胜次除以总终局回合数。JC052 延迟按每次暗藏计，只匹配本席同一 UID 下一次现身决策。再次暗藏或终局前未匹配记为未见现身，不推断原因。",
              "余费计划按实际选择的派遣标记分先手与后手。逐阶段标记按选择动作计，draw、battle、power 表示准备争夺的下一项对抗，wait 表示当次让过，removal 表示改用解牌。一次计划可能多次让过，标记不代表对抗获胜。",
              "先手行动按每回合阶段 3 的本席派遣识别，匹配当回合同一 UID 的下一次现身决策。逐局 FirstActionReveals 记录从零开始的决策索引。",
              "对抗前为阶段 5，对抗期为调查、战力及势力阶段 6–8。现身选择不代表效果已结算。"]
    return "\n".join(lines) + "\n"


def experiment(args):
    from BOT新卡组试训 import plans
    import BOT多轮训练 as multi
    b.require(not args.folders and args.start is not None, "运行分组对战时指定 --start，无需输入目录")
    check_variants(args.variants)
    stages, study, _ = plans(b.load(args.plan), args.level, args.start, [])
    opening = stages["openings"]
    versions = [BASE, *args.variants]
    root = args.out.resolve()
    b.require(args.resume or not (root / BASE / "manifest.json").exists(), "请另选目录或续跑")
    engine = b.prepare(args)
    multi.immutable(root / "groups.json", dict(Plan=study, Variants=versions, Level=args.level, Start=args.start))
    remaining = args.budget
    for version in versions:
        plan = dict(opening, Subject=dict(opening["Subject"], StrategyVersion=version))
        folder = root / version
        multi.immutable(root / (version + ".json"), plan)
        opts = argparse.Namespace(**{**vars(args), "out": folder, "no_build": True, "engine": engine,
            "budget": remaining, "resume": (folder / "manifest.json").exists()})
        manifest, _ = b.batch(opts, plan)
        b.require(all(r["OK"] for r in manifest["Rows"]), f"{version} 有异常局，停止对照")
        if version == BASE and manifest["Rows"]:
            runtime = manifest["Runtime"]
            first = b.verify_receipt(folder, manifest["Jobs"][0], manifest, manifest["Rows"][0])
            owner = b.sha(b.encode([str(root), versions, plan, runtime]))
            multi.register(b.ROOT / "logs/player-training/bot-history.json", owner,
                           dict(study, Seeds=plan["Seeds"]), first, runtime)
        if remaining is not None:
            remaining -= manifest["Launched"]
        if manifest["Remaining"] or remaining == 0 and version != versions[-1]:
            return None
    return [root / v for v in versions]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folders", nargs="*", type=Path)
    parser.add_argument("--plan", type=Path, help="使用名单外试训计划运行分组并登记开发种子")
    parser.add_argument("--merge", action="store_true", help="从多个完整分组目录复核回执并合并")
    parser.add_argument("--start", type=int, help="自然起手首个种子，每个训练对手使用八局")
    parser.add_argument("--level", choices=("Normal", "Medium", "Hard"), default="Hard")
    parser.add_argument("--variants", nargs="+", choices=ALL_VARIANTS, default=list(VARIANTS))
    b.add_options(parser)
    parser.add_argument("-o", "--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        check_variants(args.variants)
        if args.merge:
            b.require(not args.plan and args.start is None, "合并只接受现有分组")
            data = merge_groups(args.folders, args.variants)
        else:
            folders = experiment(args) if args.plan else args.folders
            if folders is None:
                return
            b.require(2 <= len(folders) <= 8, "指定 --plan 与 --start 或提供二至八组完整回归目录")
            data = collect(folders)
        text = markdown(data)
        b.save(args.out / "策略消融.json", data)
        b.save(args.out / "策略消融.md", text.encode())
        print(text)
    except (*b.BAD_DATA, subprocess.SubprocessError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
