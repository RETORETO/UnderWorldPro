"""将 BOT 探索局的分支断言与十问、卡片验收承诺和固定场景运行证据分开对账。"""

import argparse
import hashlib
import json
import re
from collections import Counter, defaultdict
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
EXPECTATIONS = ROOT / "规则/卡片验收承诺.json"
BINDINGS = ROOT / "文档/进度与核查/规则契约/生成/scenario-bindings.json"
GUIDE = ROOT / "制作指南/卡文落地十问.md"

# 仅描述探索报告的证据范围。预期和固定用例的绑定分别来自承诺、场景索引。
COMMON = {"sorcery": 1, "priority": 3, "visible-target": 4, "payment": 5,
          "mandatory-target": 6, "stack-entry": 7, "resolved": 7, "seat-view": 9, "unlocked": 10}
BRANCHES = {
    ("WM008", "counter-enemy-sorcery"): (
        "WM008_2_TerminateStackSorcery",
        {**COMMON, "terminated": 7, "victim-graveyard": 10, "no-victim-resolution": 8}),
    ("XQ033", "shuffle-blade-characters"): (
        "XQ033_1_ShuffleBladeCharactersInTargetArea",
        {**COMMON, "eligible-to-owner-deck": 7, "non-targets-unchanged": 4}),
}
MISSES = {"not-in-deck", "not-seen", "no-opportunity", "not-selected", "unresolved", "observed"}
FIXED_QUESTIONS = {
    "SCN-WM-NONASSET-REAL-ACTION": (2,),
    "SCN-WM008-WIRING-06782E3BDB": (2, 3, 4),
    "SCN-WM008-BOUNDARY-06782E3BDB": (4, 7, 10),
    "SCN-XQ033-ADMISSION-104D7F96F6": (4, 8),
    "SCN-XQ033-ADMISSION-9A6FB44C3E": (4, 7),
    "SCN-XQ033-ADMISSION-CONVERTED-HIT": (4, 8),
    "SCN-XQ033-ADMISSION-GRANT-AND-NEGATIVE": (4, 8),
    "SCN-XQ033-ADMISSION-PRINTED-LOST": (4, 8),
    "SCN-XQ033-ATTACHED-AREA-CHARACTER": (4, 7, 10),
}


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def questions():
    table = GUIDE.read_text(encoding="utf-8-sig").split("## 总表", 1)[-1].split("\n###", 1)[0]
    rows = {int(n): q.strip().replace("**", "")
            for n, q in re.findall(r"^\|\s*(\d+)\s*\|([^|]+)\|", table, re.M)}
    if set(rows) != set(range(1, 11)):
        raise ValueError("无法从卡文落地十问总表读取完整的十问")
    return rows


def fixed_results(paths, issues, assemblies):
    """只认报告里真正运行的套件、方法和场景。重复运行时有冲突不能择优取绿。"""
    results = defaultdict(list)
    if not paths:
        issues.append("没有提供 TestsRunner 运行报告")
    for path in paths:
        report = read_json(path)
        if not isinstance(report, dict) or not isinstance(report.get("suites"), list):
            raise ValueError(f"无法读取逐方法报告 {path}")
        clean = (report.get("schemaVersion") == 3 and report.get("status") == "completed"
                 and report.get("ok") is True and all(report.get(k) == 0 for k in (
                     "exitCode", "crashedSuites", "casesFailed", "engineErrors")))
        if not report.get("assemblyId") or report["assemblyId"] not in assemblies:
            issues.append(f"固定报告缺少程序集编号或与对战版本不一致 {path}")
            clean = False
        if not clean:
            issues.append(f"固定报告未成功完成或存在错误 {path}")
        for suite in report["suites"]:
            for method in suite.get("methods") or []:
                status = method.get("status") or "missing"
                if not clean or suite.get("status") != "ok":
                    status = "invalid-report"
                results[suite["name"], method["name"]].append(
                    (status, method.get("scenarios") or [], str(path)))
    return results


def verify_scenario(scenario, bindings, results):
    rows = []
    for suite, method in sorted(bindings[scenario]):
        runs = results[suite, method]
        states = [status if scenario in declared else "missing-declaration"
                  for status, declared, _ in runs]
        rows.append({"suite": suite, "method": method,
                     "passed": bool(states) and all(s == "passed" for s in states),
                     "statuses": states or ["not-run"], "reports": [r[2] for r in runs]})
    return {"passed": bool(rows) and all(row["passed"] for row in rows), "bindings": rows}


def matches(paths):
    seen = set()
    for source in paths:
        for path in sorted(source.glob("*.json")) if source.is_dir() else [source]:
            data = read_json(path)
            if not isinstance(data, dict) or "Exploration" not in data:
                if source.is_dir():
                    continue
                raise ValueError(f"缺少 Exploration 对象 {path}")
            if not isinstance(data["Exploration"], dict) or not data["Exploration"].get("CardUid"):
                raise ValueError(f"探索报告缺少目标卡号 {path}")
            sha = digest(path)
            if sha not in seen:
                seen.add(sha)
                yield path, sha, data


def execution_issues(data, e):
    """Check independent action, seat and effect records before trusting named assertions."""
    problems = []
    seat, uid = e.get("Seat"), e.get("SourceUid")
    card, target = e["CardUid"], e.get("TargetUid")
    arguments = [uid, None, target] if card == "WM008" else [uid, target]
    if not uid or not target or not e.get("SelectedKey") or not any(
            d.get("Seat") == seat and d.get("Turn") == e.get("Turn")
            and d.get("SelectedKey") == e.get("SelectedKey") and d.get("SelectedKind") == "PlayCard"
            and d.get("SelectedArguments") == arguments for d in data.get("ActionDecisions", [])):
        problems.append("缺少相同席位、回合、来源及目标的实际出牌")
    if type(e.get("Paid")) is not int or e["Paid"] < 0 or e["Paid"] != e.get("ExpectedPrice"):
        problems.append("费用记录缺失或不一致")
    coverage = data.get("Coverage") or {}
    def relevant(group):
        return (row for row in coverage.get(group, []) if row.get("Seat") == seat
                and row.get("TemplateUid", "").startswith(card + "_"))
    if not any(a.get("Kind") == "PlayCard" and a.get("SourceZone") == "Hand" and
               a.get("Accepted", 0) > 0 and a.get("CandidateWindows", 0) > 0 for a in relevant("Actions")):
        problems.append("缺少对应手牌的候选和服务端受理证据")
    expected_verb = {"WM008": "TerminateStackPlay", "XQ033": "ShuffleIntoDeck"}.get(card)
    if not any(r.get("EntryKind") == "EventToGraveyard" and r.get("EffectId") == e.get("EffectId")
               and r.get("Completed", 0) > 0 and any(a.get("Verb") == expected_verb and a.get("Dispatched", 0) > 0
               for a in r.get("Actions", [])) for r in relevant("Effects")):
        problems.append("缺少对应动作的派发及结算记录")
    if card == "XQ033" and (not e.get("AreaSlot") or not e.get("AreaTemplate")
                            or not e.get("Eligible") or not e.get("Excluded")):
        problems.append("缺少目标地区、命中或对照牌记录")
    if card == "WM008" and not any(r.get("Terminated", 0) > 0 and r.get("Seat") != seat and
                                    r.get("EntryKind") == "EventToGraveyard" for r in coverage.get("Effects", [])):
        problems.append("缺少对方事务牌被终止的记录")
    return problems


def inspect_match(path, sha, data, expectations):
    e = data["Exploration"]
    card, branch, effect = e["CardUid"], e.get("Branch"), e.get("EffectId")
    status, checks = e.get("Status"), e.get("Checks")
    problems = []
    if data.get("EvaluationPolicy") != "exploration-only" or data.get("AcknowledgedNoOps") != 0:
        problems.append("对局缺少探索标记或存在无效行动")
    if data.get("Outcome") not in ("terminal", "checkpoint"):
        problems.append(f"对局异常 {data.get('Outcome')}")
    if data.get("Rejections") != 0:
        problems.append("服务端拒绝或缺少受理统计")
    if status not in MISSES and status != "asserted":
        problems.append(f"探索状态异常 {status}")
    if e.get("FirstDifference") not in ("", None):
        problems.append("报告记录了首差异")
    if not isinstance(checks, list):
        checks = []
        problems.append("缺少 Checks 数组")
    names = set()
    for check in checks:
        name = check.get("Name") if isinstance(check, dict) else None
        if not isinstance(name, str) or not name.strip() or name in names:
            problems.append(f"断言名无效或重复 {name}")
            continue
        names.add(name)
        if not isinstance(check.get("Detail"), str) or not check["Detail"].strip():
            problems.append(f"断言缺少证据明细 {name}")
        if check.get("Passed") is not True:
            problems.append(f"断言失败 {name} {check.get('Detail', '')}")
    if not branch or (effect or status == "asserted") and effect not in {x.get("effectId") for x in expectations}:
        problems.append("分支或效果与已登记承诺不匹配")
    required = BRANCHES.get((card, branch))
    if not required and any(uid == card for uid, _ in BRANCHES):
        problems.append(f"未知探索分支 {branch}")
    if required and effect != required[0]:
        problems.append("探索分支对应的效果号不符")
    if status == "asserted":
        if not required:
            problems.append("没有登记可验证的探索分支")
        else:
            problems.extend(execution_issues(data, e))
        missing = set(required[1]) - names if required else set()
        if not names or missing:
            problems.append("空断言或缺少必要断言 " + ", ".join(sorted(missing)))
    deck = data.get("DeckSha256")
    if (type(e.get("Seat")) is not int or e["Seat"] not in (1, 2)
            or type(data.get("Seed")) is not int
            or data.get("FirstPlayer") not in (1, 2)
            or not all(data.get(k) for k in ("Case", "Assembly", "ReproduceArgs", "ActionsSha256"))
            or not isinstance(deck, list) or len(deck) != 2 or not all(deck)):
        problems.append("复现信息不完整")
    profiles = (data.get("Experiment") or {}).get("Seats") or []
    opponent = profiles[2 - e["Seat"]].get("Id") if len(profiles) == 2 and e.get("Seat") in (1, 2) else None
    return {**{k: data.get(k) for k in ("Case", "Seed", "Assembly", "DeckSha256", "ReproduceArgs", "Outcome")},
            "opponent": opponent,
            "path": str(path), "sha256": sha, "seat": e.get("Seat"), "status": status, "branch": branch,
            "effectId": effect, "checks": checks, "asserted": status == "asserted" and not problems,
            "detail": e, "firstPlayer": data.get("FirstPlayer"), "actionsSha256": data.get("ActionsSha256"),
            "firstDifference": e.get("FirstDifference") or next(iter(problems), None), "issues": problems}


def review(card, runs, expectations, bindings, tests, prompts, issues):
    ids = {s for e in expectations for s in e["requiredScenarios"]}
    fixed = {s: verify_scenario(s, bindings, tests) for s in sorted(ids)}
    hit = [r for r in runs if r["asserted"]]
    failed = [r for r in runs if r["issues"]]
    missing = [s for s in fixed if not fixed[s]["passed"]]
    if not hit:
        issues.append(f"{card} 没有完整命中的探索局")
    if failed:
        issues.append(f"{card} 有 {len(failed)} 局存在差异或证据异常")
    if not expectations or any(e["decisionStatus"] != "Confirmed" or not e["requiredScenarios"]
                               for e in expectations):
        issues.append(f"{card} 缺少已确认的承诺或必要场景")
    if missing:
        issues.append(f"{card} 未通过或缺少运行证据的场景 {', '.join(missing)}")
    per_question = []
    for n, title in prompts.items():
        sources = [s for s in fixed if fixed[s]["passed"] and n in FIXED_QUESTIONS.get(s, ())]
        checks = sorted({k for run in hit for k, q in BRANCHES.get((card, run["branch"]), ("", {}))[1].items()
                         if q == n})
        per_question.append({"number": n, "question": title, "fixed": sources, "matchChecks": checks,
                             "scope": "partial" if sources or checks else "unverified"})
    return {"matches": len(runs), "asserted": len(hit), "failed": len(failed),
            "misses": dict(Counter(r["status"] for r in runs if not r["issues"] and not r["asserted"])),
            "firstDifference": failed[0]["firstDifference"] if failed else None,
            "expectations": expectations, "scenarios": fixed, "questions": per_question, "runs": runs}


def md(value):
    return str(value).replace("|", "\\|").replace("\n", " ").replace("\r", " ")


def markdown(report):
    lines = ["# BOT 探索核查", "", "仅核对指定分支和固定场景。十问列出已有的部分证据。"
             "其余入口、失败与取消、双端权限、挂起展示和 GUI 仍需分别核查。", "",
             "| 牌号 | 探索局 | 实断言命中 | 未命中 | 异常 | 承诺 | 固定场景通过 |",
             "| --- | ---: | ---: | ---: | ---: | ---: | ---: |"]
    for uid, row in report["cards"].items():
        fixed = row["scenarios"]
        passed = sum(s["passed"] for s in fixed.values())
        lines.append(f"| {uid} | {row['matches']} | {row['asserted']} | {sum(row['misses'].values())} | "
                     f"{row['failed']} | {len(row['expectations'])} | {passed}/{len(fixed)} |")
    if report["issues"]:
        lines += ["", "## 待核对", ""] + ["- " + md(x) for x in report["issues"]]
    for uid, row in report["cards"].items():
        lines += ["", f"## {uid}", ""]
        for e in row["expectations"]:
            lines.append(f"- `{e['expectationId']}`　{md(' '.join(e['semanticClaims']))}")
        lines += ["", "| 种子 | 探索席 / 先手 | 对手 | 结果 | 证据 |", "| --- | --- | --- | --- | --- |"]
        for run in row["runs"]:
            e = run["detail"]
            pair = (re.search(r"--bot-pair=([^ ]+)", run.get("ReproduceArgs") or "") or [None, ""])[1].split(",")
            opponent = run.get("opponent") or (pair[2 - run["seat"]] if len(pair) == 2 and run["seat"] in (1, 2) else "—")
            label = "断言通过" if run["asserted"] else "证据异常" if run["issues"] else "未命中"
            detail = run["firstDifference"] or e.get("Reason", run["status"])
            if run["asserted"]:
                detail = f"第 {e['Turn']} 回合，支付 {e['Paid']}。"
                if uid == "XQ033":
                    detail += (f"{e['AreaTemplate'].split('_')[0]} 槽位 {e['AreaSlot']}，"
                               f"洗回 {len(e['Eligible'])} 张，对照 {len(e['Excluded'])} 张")
                else:
                    detail += next(c["Detail"] for c in run["checks"] if c["Name"] == "visible-target")
            lines.append(f"| {run['Seed']} | P{run['seat']} / P{run['firstPlayer']} | {md(opponent)} | {label} | {md(detail)} |")
        for run in row["runs"]:
            if run["issues"]:
                lines += ["", f"差异或证据异常　{md(run['firstDifference'])}　{md(run['path'])}",
                          "", f"复现　`{md(run['ReproduceArgs'])}`"]
        lines += ["", "| 固定场景 | 套件与方法 | 运行结果 |", "| --- | --- | --- |"]
        for sid, evidence in row["scenarios"].items():
            if not evidence["bindings"]:
                lines.append(f"| {sid} | — | 无绑定 |")
            for b in evidence["bindings"]:
                lines.append(f"| {sid} | {b['suite']}.{b['method']} | {', '.join(b['statuses'])} |")
        lines += ["", "| 十问 | 已通过固定场景 | 命中局中的断言 |", "| --- | --- | --- |"]
        for q in row["questions"]:
            lines.append(f"| {q['number']}. {md(q['question'])} | "
                         f"{'、'.join(q['fixed']) or '待核对'} | {'、'.join(q['matchChecks']) or '待核对'} |")
    return "\n".join(lines) + "\n"


def main(args):
    issues, prompts = [], questions()
    expectations, bindings, runs = defaultdict(list), defaultdict(set), defaultdict(list)
    for item in read_json(EXPECTATIONS)["expectations"]:
        expectations[item["cardUid"]].append(item)
    for item in read_json(BINDINGS)["bindings"]:
        bindings[item["scenarioId"]].add((item["suite"], item["method"]))
    for path, sha, data in matches(args.paths):
        uid = data["Exploration"]["CardUid"]
        runs[uid].append(inspect_match(path, sha, data, expectations[uid]))
    if not runs:
        issues.append("没有可核查的探索局")
    assemblies = {r["Assembly"] for batch in runs.values() for r in batch}
    tests = fixed_results(args.tests, issues, assemblies)
    if len(assemblies) > 1:
        issues.append("探索局来自多个程序集，请分开核对")
    cards = {uid: review(uid, runs[uid], expectations[uid], bindings, tests, prompts, issues)
             for uid in sorted(set(runs) | set(args.cards))}
    sources = {str(p): digest(p) for p in (GUIDE, EXPECTATIONS, BINDINGS, *args.tests)}
    report = {"schemaVersion": 1, "evidenceComplete": not issues, "issues": issues,
              "sourceSha256": sources, "cards": cards}
    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "探索核查.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    (args.out / "探索核查.md").write_text(markdown(report), encoding="utf-8")
    print(f"{len(cards)} 个牌号，{sum(c['asserted'] for c in cards.values())} 局实断言命中，"
          f"{len(issues)} 项缺证或差异。输出到 {args.out}")
    return 1 if args.strict and issues else 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", type=Path, nargs="+", help="探索单局 JSON 或目录，只读第一层")
    parser.add_argument("--tests", type=Path, action="append", default=[], help="TestsRunner v3 报告，可重复")
    parser.add_argument("--cards", nargs="+", default=[], help="额外要求的牌号，防止整组探索缺失")
    parser.add_argument("-o", "--out", type=Path, required=True, help="报告输出目录")
    parser.add_argument("--strict", action="store_true", help="未命中任何实断言、固定证据缺失或存在异常时返回 1")
    try:
        raise SystemExit(main(parser.parse_args()))
    except (OSError, KeyError, ValueError, TypeError, AttributeError) as error:
        parser.error(str(error))
