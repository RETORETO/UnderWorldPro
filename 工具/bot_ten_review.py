"""逐分支题号的独立断言。只把已审过的具体场景和当前运行的实证计入题号。"""
import csv
import re
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as batch

INDEX = Path(__file__).with_name("bot-ten-reviewed.csv")
MECHANISMS = Path(__file__).with_name("bot-ten-boundaries.csv")
OPENINGS = INDEX.with_name("bot-ten-openings.json")


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def registry():
    rows = read(INDEX)
    entries = {r["任务"]: r for r in rows}
    seeds = batch.load(OPENINGS)
    batch.require(len(entries) == len(rows) == len(seeds) == 226 and entries.keys() == {s["Key"] for s in seeds},
                  "十问复核清单或开局缺项、重复或不一致")
    for key, row in entries.items():
        questions = set(row["原缺题号"])
        na = set(exemptions(row))
        batch.require(questions and questions <= set("123456789") and row["场景"] and row["范围"]
                      and set(row["补登记"]) <= questions and na <= set(map(int, questions))
                      and not na.intersection(map(int, row["补登记"])), "复核题号冲突 " + key)
    return entries


def exemptions(row):
    return {int(n): reason for item in row.get("不适用", "").split(";") if item
            for n, reason in [item.split("=", 1)] if reason.strip()}


def check_window(e, requests, spec):
    """按实际来源、子效果、回合与回包定位，不能借同卡的另一个窗口。"""
    kind = spec.lstrip("?")
    expected = not spec.startswith("?")
    selected = [r for r in requests if r["Source"] == e["SourceUid"] and r["Effect"] == e["EffectId"]
                and r["Kind"] == kind and r["Turn"] == e["Turn"]]
    if not selected:
        return False
    answers = list(e["Choices"])
    for req in selected:
        got = req["Result"]
        if req["ForceChoice"] is not expected or got["Cancelled"]:
            return False
        if kind == "SelectEffectMode":
            idx = got["SelectedIndices"]
            # OptionDisabled 是历史名称，服务端 true 表示该项可选。
            enabled = req["OptionDisabled"]
            modes = req["ModeOptions"] or list(range(len(req["Labels"])))
            if (len(idx) != 1 or not 0 <= idx[0] < len(modes) or
                    (enabled and (len(enabled) != len(modes) or not enabled[idx[0]])) or
                    e["Branch"].split(":")[-1] != str(modes[idx[0]])):
                return False
        elif kind == "SelectPlayer":
            if got["SelectedPlayerId"] not in req["PlayerOptions"]:
                return False
        else:
            ids = got["SelectedUids"] or [got["SelectedUid"]]
            if not ids or len(set(ids)) != len(ids) or not set(ids) <= set(req["Options"]):
                return False
        reply = next((a for a in answers if a["Seat"] == req["Seat"] and a["Kind"] == kind
                      and a["Effect"] == e["EffectId"] and a["Accepted"] and not a["Cancelled"]
                      and a["SelectedUid"] == got["SelectedUid"] and a["SelectedUids"] == got["SelectedUids"]
                      and a["SelectedIndices"] == got["SelectedIndices"]
                      and a["SelectedPlayer"] == got["SelectedPlayerId"]), None)
        if not reply:
            return False
        answers.remove(reply)
    if e["CardUid"] == "CQ033":
        return {r["Seat"] for r in selected} == {1, 2}
    return True


def cost_ok(code, rule, e, card, requests, after=None):
    if not e["Submitted"] or not e["Accepted"]:
        return False
    if rule == "4-mage":
        picks = [q for q in e["Choices"] if q["Kind"] == "SelectHandCards" and q["Effect"] is None
                 and q["Seat"] == e["Seat"] and q["Accepted"] and not q["Cancelled"]]
        if len(picks) != 1 or code != "BQ013" or card["Cost"] != 4:
            return False
        ids = picks[0]["SelectedUids"]
        candidates = [w for w in requests if w["Kind"] == "SelectHandCards" and w["Effect"] is None
                      and w["Seat"] == e["Seat"] and w["Source"] == e["SourceUid"] and w["Turn"] == e["Turn"]
                      and not w["Result"]["Cancelled"] and w["Result"]["SelectedUids"] == ids]
        if (not ids or len(set(ids)) != len(ids) or len(candidates) != 1
                or not set(ids) <= set(candidates[0]["Options"])):
            return False
        price = max(0, 4 - len(ids))
    elif rule == "tap":
        # 直接检查同回合对抗前的来源实例，目标暗藏者也可能横置，不能混用。
        return (code == "JZ046" and e["CostText"] == f"横置《{card['Name']}》" and e["ManaDelta"] == e["Paid"] == 0
                and after is not None and after["Uid"] == e["SourceUid"] and after["Code"] == code
                and after["Area"] == e["SourceBefore"]["AreaUid"] and after["Tapped"] is True)
    elif rule == "self":
        source = e["Resolution"]["Enqueued"]
        return (code == "JZ040" and e["ManaDelta"] == e["Paid"] == 0 and source["Zone"] == "Graveyard"
                and source["Uid"] == e["SourceUid"] and e["SourceBefore"]["Zone"] == "AttachedZone")
    else:
        price = int(rule)
        if card["Cost"] != price:
            return False
    return e["Paid"] == e["ManaDelta"] == price


def specific(rule, e):
    r = e["Resolution"]
    target = e["TargetUid"]
    steps = [s for s in r["Steps"] if s["Effect"] == e["EffectId"]]
    def changes(verb):
        return [d for a in r["ActionChanges"] if a["Effect"] == e["EffectId"] and a["Verb"] == verb
                for d in a["Changes"]]
    if rule == "direct":
        t = e["TargetBefore"]
        return (e["Accepted"] and target and t and t["Uid"] == target and
                (t["Covert"] if e["CardUid"] == "JZ046" else t["Zone"] == "Graveyard")
                and e["SelectedKey"].endswith("@" + target)
                and any(s["Target"] == target for s in steps))
    if rule == "predict":
        return (any(q["Kind"] == "SelectTriggerOrder" and q["Accepted"] and q["SelectedIndices"]
                    and not q["Cancelled"] for q in e["Choices"]) and
                any(q["Effect"] == e["EffectId"] and q["Kind"] == "Prediction" and q["Accepted"]
                    and q["Amount"] > 0 and not q["Cancelled"] for q in e["Choices"])
                and any(s["Verb"] == "Predict" for s in steps))
    if rule == "seal":
        return target and any(d["Field"] == "seal" and d["To"] == target for d in changes("Seal"))
    if rule == "strike":
        before = e["TargetBefore"]
        return (r["GateEvent"] == r["Timing"] == "UncoverTrigger" and before and not before["Covert"]
                and before["Uid"] == target and before["AreaUid"] == e["SourceBefore"]["AreaUid"]
                and any(s["Target"] == target and s["Verb"] == "DealDamage" for s in steps)
                and any(d["Uid"] == target and d["Field"] in ("zone", "damage", "trauma")
                        and d["To"] != d["From"] for d in changes("DealDamage")))
    if rule == "win":
        return (r["GateEvent"] == r["Timing"] == "OnCombatWon"
                and r["Area"] and r["Area"] == e["SourceBefore"]["AreaUid"]
                and any(d["Field"] == "power" + str(e["Seat"]) and d["Uid"] == r["Area"]
                        and int(d["To"] or 0) == int(d["From"] or 0) + 1 for d in changes("PlaceToken")))
    raise ValueError("未知十问断言 " + rule)


def runtime(spec, task, card, run):
    e = run["证据"]
    if not (run["终局"] and run["命中"] and run["阶段"]["实战断言"] and e.get("MatchedOutcome") == "Succeeded"
            and not any(run[k] for k in ("挂起", "拒绝", "未回执", "无效操作"))):
        return {}
    source = e["SourceBefore"] or {}
    if (task["Uid"] != card["Uid"] or source.get("Template") != card["Uid"]
            or not e["SourceUid"] or e["SourceUid"] != source.get("Uid")
            or e["EffectId"] != task["Effect"] or e["Resolution"]["Source"] != e["SourceUid"]):
        return {}
    result = {}
    if category := spec["类别"]:
        if card["Category"] == category:
            result[1] = "实际来源模板与预期类别 " + category
    if price := spec["费用"]:
        if cost_ok(task["Code"], price, e, card, run["本次选项"], run.get("本回合对抗前来源")):
            result[5] = {"tap": "零法力且同回合对抗前来源本体横置", "self": "零法力且入栈时自身已牺牲入墓", "4-mage": "印刷费4减去本次横置所选数量"}.get(
                price, "印刷费用、实际支付和法力扣减均为 " + price)
    if why := spec["无需指定目标"]:
        if task["Target"] == "None" and not any(q["Effect"] == task["Effect"] and
                q["Kind"] in ("SelectTarget", "SelectPlayer", "SelectZoneCard") for q in e["Choices"]):
            result[4] = "无指定目标声明与对应选目标窗，" + why
    if req := spec["窗口"]:
        requests = run["本次选项"]
        if all(check_window(e, requests, part) for part in req.split("+")):
            result[6] = "核对窗口必选或可选标记 " + req
            result[9] = "同实例选项和实际回包 " + req
    if (rule := spec["专项"]) and specific(rule, e):
        q, note = {
            "direct": ((6, 9), "行动直接指定目标，与实际派发目标一致"),
            "predict": ((6,), "接受预测请求并实际执行"),
            "seal": ((4,), "墓地牌实际封印在指定角色"),
            "strike": ((4, 8), "现身时同区正面目标实际受伤或离场"),
            "win": ((8,), "赢得战斗后本地区本方势力增加一"),
        }[rule]
        result.update(dict.fromkeys(q, note))
    return {n: v for n, v in result.items() if str(n) in spec["原缺题号"] and str(n) not in spec["补登记"]}


def evaluate(branches, tasks, runs, scan, scenarios, issues, *, required=False):
    cards = {c["Code"]: c for c in scan["Cards"] + scan["Forms"]}
    specs = registry()
    observed = defaultdict(list)
    openings = {r["Key"]: r for r in batch.load(OPENINGS)} if required else {}
    for run in runs:
        observed[run["任务"]].append(run)
    detail, review = [], []
    for branch in branches:
        key = branch["任务"]
        spec = specs.get(key)
        na = exemptions(spec or {})
        original = set(map(int, spec["原缺题号"])) if spec else set()
        fixed = set(branch["固定题号"])
        live = set(branch["实战题号"])
        related = set(branch["关联问题"]) | original
        notes = {}
        newly = set()
        mapped = set()
        seen = observed.get(key, [])
        if required and key in openings:
            plan = openings[key]
            seen = [r for r in seen if r["终局"] and r["阶段"]["实战断言"] and r["命中"]
                    and not any(r[k] for k in ("拒绝", "无效操作", "未回执", "挂起"))
                    and r["先手"] == plan["First"] and {str(r["席位"]): r["种子"]} == plan["OpeningSeeds"]
                    and r["卡组"][2 - r["席位"]] == plan["Opponent"]
                    and r["配合步骤"] == plan.get("Setup", [])]
            if not seen:
                issues.append("缺指定开局同版实战断言 " + key)
        refs = []
        if spec:
            refs = spec["场景"].split()
            if set(refs) <= set(branch["场景"]) and all(scenarios.get(s, {}).get("passed") for s in refs):
                mapped = set(map(int, spec["补登记"]))
                fixed.update(mapped)
            elif required:
                issues.append("复核绑定或运行证据不全 " + key)
            for run in seen:
                checks = runtime(spec, tasks[key], cards[branch["牌号"]], run)
                for q, value in checks.items():
                    notes[q] = value + " @" + run["标识"][:12]
                newly.update(checks)
            live.update(newly)
        old = set(map(int, spec["补登记"])) if spec else set()
        omitted = original - old - na.keys()
        # 不能用别的通用断言或别的场景回答了同一题，替代已指定的反例。
        pending = (related - fixed - live - na.keys()) | (omitted - newly) | (old - mapped)
        branch.update(固定题号=sorted(fixed), 实战题号=sorted(live), 关联问题=sorted(related),
                      未取证题号=sorted(set(range(1, 11)) - fixed - live - na.keys()),
                      关联未取证=sorted(pending), 不适用题号=sorted(na),
                      关联题通过=bool(related and not pending and branch["状态"] == "已核查"
                                and (not required or key not in openings or seen)))
        for q in sorted(related):
            if q in na:
                state, text = "不适用", na[q]
            elif branch["状态"] == "异常":
                state, text = "失败", str(branch["首差异"])
            elif q in pending:
                state, text = "未取证", "缺少同分支明确证据"
            else:
                state = "通过"
                text = (notes.get(q) or (spec["范围"] if q in mapped else
                        ("实战断言" if q in live else "既有固定题号映射")))
            detail.append(dict(任务=key, 题号=q, 状态=state, 依据=text,
                               绑定场景=" ".join(refs) if q in mapped else "",
                               实战=int(q in live), 固定=int(q in fixed)))
        if spec:
            status = "通过" if branch["关联题通过"] else "未通过"
            if required and status != "通过":
                issues.append(f"十问复核未通过 {key} {sorted(pending)} {branch['状态']}")
            review.append(dict(牌号=branch["牌号"], 任务=key, 原缺题号=" | ".join(spec["原缺题号"]),
                               原题号归因="含漏测" if omitted else ("仅缺登记" if not na else "含不适用"),
                               原场景可补登记=" | ".join(spec["补登记"]), 实际缺专项断言=" | ".join(map(str, sorted(omitted))),
                               不适用=spec["不适用"], 绑定场景=spec["场景"], 断言范围=spec["范围"],
                               新增复验=" | ".join(f"第{n}问 {notes[n]}" for n in sorted(notes)),
                               尚缺关联题=" | ".join(map(str, sorted(pending))), 结果=status))
    if required:
        issues.extend("复核任务缺失 " + key for key in sorted(specs.keys() - tasks.keys()))
    return {"逐题": detail, "复核": review, "归因": Counter(r["原题号归因"] for r in review),
            "复核通过": sum(r["结果"] == "通过" for r in review),
            "逐题状态": Counter(r["状态"] for r in detail)}


def boundary_scenarios():
    rows = read(MECHANISMS)
    batch.require(len(rows) == len({r["牌号"] for r in rows}) == 22, "同机制清单缺项或重复")
    return [(r, ["SCN-" + s for s in r["场景"].split()]) for r in rows]


def extra_suites(cards, bindings):
    selected = {"BotCombinationTests", "BotComboLoopTests"}
    for row, ids in boundary_scenarios():
        if not cards or row["牌号"] in cards:
            selected.update(s for k in ids for s, _ in bindings.get(k, ()))
    actions = batch.load(INDEX.with_name("bot-result-cases.json"))["动作"]
    for key in registry():
        code, effect, *_ = key.split("|")
        if not cards or code in cards:
            selected.update(ref.split(".")[0] for ref in actions.get(effect, ()))
    return selected


def review_suites(bindings, expectations):
    selected = extra_suites(None, bindings)
    branch_ids = registry()
    wanted = {k for spec in branch_ids.values() for k in spec["场景"].split()}
    # 同分支可能有多个独立承诺，题号补登记只引用其中一部分。
    scoped = {tuple(k.split("|")[:2]) for k in branch_ids}
    for item in expectations.values():
        key = (item["cardUid"], item.get("effectId") or "")
        if key in scoped or (key[0], "") in scoped:
            wanted.update(item["requiredScenarios"])
    for scenario in wanted:
        selected.update(s for s, _ in bindings[scenario])
    return selected


def mechanisms(scan):
    # 基于直接声明给复查表标注范围。派生效果与间接赋值仍要单独检查。
    found = defaultdict(list)
    for card in scan["Cards"] + scan["Forms"]:
        code = card["Code"]
        if card["Category"] == "CharacterOrAttachment":
            found[code].append("双类别")
        if sum(e["Timing"] == "OnSorceryCast" and not e.get("Parent") for e in card["Effects"]) > 1:
            found[code].append("同栈多施放效果")
    checks = [(r'"锁定墓地对象"', "墓地对象版本"), (r"\bSacrificeManyCost\s*=(?!=)", "同批牺牲"),
              (r"\bSequentialSlots\s*=\s*true\b", "逐槽选择"), (r"\bModePickCount\s*=(?!=)", "模式选取")]
    for path in (batch.ROOT / "Cards/Effects/PlayerCards").glob("*/*.cs"):
        if not re.match(r"^[A-Z]{2,4}\d{3}_", path.name):
            continue
        body = re.sub(r"//[^\n]*|/\*.*?\*/", "", path.read_text(encoding="utf-8-sig"), flags=re.S)
        for pattern, label in checks:
            if re.search(pattern, body):
                found[path.stem.split("_")[0]].append(label)
    return found


def combination_reports(files, scenarios, assembly, issues, scan):
    import BOT组合核查 as combo
    boundary = []
    detected = mechanisms(scan)
    for spec, refs in boundary_scenarios():
        missing = [s for s in refs if not scenarios.get(s, {}).get("passed")]
        labels = detected.pop(spec["牌号"], [])
        ok = bool(labels and refs and not missing)
        if not ok:
            issues.append("同机制声明或证据缺失 " + spec["牌号"] + " " + " ".join(missing))
        boundary.append(dict(牌号=spec["牌号"], 机制="、".join(labels), 检查范围=spec["范围"], 绑定=" ".join(refs),
                             缺失=" ".join(missing), 结果="通过" if ok else "未通过"))
    suites = {}
    for path in files:
        report = batch.load(path)
        for s in report["suites"]:
            name = s["name"]
            if name not in ("BotCombinationTests", "BotComboLoopTests"):
                continue
            batch.require(report["assemblyId"] == assembly and report["ok"] and s["status"] == "ok",
                          "组合测试程序集或状态异常")
            batch.require(name not in suites, "请只输入一份完整组合套件 " + name)
            for m in s["methods"]:
                scn = "SCN-BOT-" + m["name"][4:].replace("_", "-").upper()
                refs = scenarios.get(scn, {})
                if not refs.get("passed") or not any(row["suite"] == name and row["method"] == m["name"]
                                                      for row in refs.get("bindings", ())):
                    issues.append("组合绑定未验证 " + scn)
            suites[name] = s
    batch.require(set(suites) == {"BotCombinationTests", "BotComboLoopTests"}, "缺少组合或循环固定回归")
    pairs, loops = combo.fixed(dict(ok=True, status="completed", casesKnownFailed=0, suites=list(suites.values())))
    batch.require(Counter(r["类型"] for r in pairs)["双卡"] >= 79 and
                  Counter(r["类型"] for r in pairs)["三卡"] >= 20, "缺少既有组合")
    return dict(同机制=boundary, 新增同机制候选=[dict(牌号=k, 机制="、".join(v)) for k, v in sorted(detected.items())],
                组合=pairs, 循环=loops)
