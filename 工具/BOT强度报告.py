"""按原始配对清单核对终局。训练与预留评测分开输出，拒绝混入的散装对局。

python 工具/BOT强度报告.py logs/paired/manifest.json -o logs/paired --strict
python 工具/BOT强度报告.py logs/held-out --purpose evaluation -o logs/held-out
"""

import argparse
from collections import Counter
from pathlib import Path

from bot_batch import BAD_DATA, STRENGTH, compare, load, manifest_data, require, save, verify_receipt


def decision_profile(match, seat):
    """只统计受测席的真实决定，评分记录按决策窗口去重，不能当作合法动作全集。"""
    actions = [a for a in match["ActionDecisions"] if a["Seat"] == seat]
    choices = [c for c in match["ChoiceDecisions"] if c["Seat"] == seat]
    windows = {t["DecisionIndex"] for t in match.get("ScoreTraces") or [] if t["Seat"] == seat}
    timing = next(t for t in match["DecisionTiming"] if t["Seat"] == seat)
    return dict(ActionCount=len(actions), ChoiceCount=len(choices), ScoredWindows=len(windows),
                Actions=dict(Counter(a.get("SelectedKind") or "Unknown" for a in actions)),
                Choices=dict(Counter(c.get("Kind") or "Unknown" for c in choices)),
                DecisionP95Ms=timing["P95Ms"], ElapsedMs=match.get("ElapsedMs"))


def check_pair(matches, job):
    old, new = matches
    seat = job["SubjectSeat"]
    a, b = (m["Experiment"]["Seats"] for m in matches)
    require(a[2 - seat] == b[2 - seat], "对手配置变化")
    before, after = a[seat - 1].copy(), b[seat - 1].copy()
    for profile in (before, after):
        profile.pop("ParameterVersion")
    same = before == after
    require(all(old[k] == new[k] for k in ("Assembly", "DeckSha256", "Difficulties", "FirstPlayer", "Seed"))
            and all(before[k] == after[k] for k in ("Id", "Name", "DeckPath", "Archetype")), "受测席位或对战条件变化")
    diff = compare(old, new)
    require(not same or not diff, "相同参数复现不一致，" + str(diff))
    def result(match):
        winner = match["Result"]["Winner"]
        return "Draw" if not winner else "Win" if winner == seat else "Loss"
    return dict(Pair=job["Pair"], Seed=old["Seed"], Seat=seat, FirstPlayer=old["FirstPlayer"],
                Opponent=a[2 - seat]["Id"], SameParameters=same, FirstDifference=diff,
                Decisions=dict(Baseline=decision_profile(old, seat), Candidate=decision_profile(new, seat)),
                Baseline=result(old), Candidate=result(new))


def classify(path):
    data = load(path)
    if isinstance(data, dict) and "Plan" in data:
        return manifest_data(path)
    if isinstance(data, dict):
        if data.get("Exploration") or data.get("Purpose") == "exploration":
            raise ValueError("探索局")
        if data.get("EvaluationPolicy"):
            raise ValueError("校准或非正式规则")
        if data.get("Outcome") != "terminal":
            raise ValueError("非终局")
    raise ValueError("缺少配对清单")


def summarize(paths, purpose=None):
    excluded, pairs, seen = [], {}, {}
    duplicates = 0
    stamp = None
    for path in paths:
        if path.is_dir():
            path /= "manifest.json"
        try:
            manifest = classify(path)
            use = manifest["Plan"]["Purpose"]
            require(use in STRENGTH and use == (purpose or use), f"用途混入 {use}")
            require(stamp is None or stamp == manifest["InputSha256"], "配对计划、卡组或程序集不一致")
            stamp, purpose = manifest["InputSha256"], use
            rows = {r["Id"]: r for r in manifest["Rows"]}
            jobs = manifest["Jobs"]
        except BAD_DATA as exc:
            excluded.append(dict(Source=str(path), Reason=str(exc)))
            continue
        for base, candidate in zip(jobs[::2], jobs[1::2]):
            key = base["Pair"]
            if not any(job["Id"] in rows for job in (base, candidate)):
                continue
            try:
                matches = []
                for job in (base, candidate):
                    row = rows.get(job["Id"])
                    require(row, f"缺少 {job['Variant']} 结果")
                    matches.append(verify_receipt(path.parent, job, manifest, row))
                item = check_pair(matches, base)
                digest = [(m["ActionsSha256"], m["DecisionsSha256"], m["Result"]) for m in matches]
                if key in seen:
                    duplicates += 1
                    if seen[key] != digest:
                        pairs.pop(key, None)
                        raise ValueError("同一输入重复运行结果不一致")
                else:
                    seen[key], pairs[key] = digest, item
            except BAD_DATA as exc:
                excluded.append(dict(Source=str(path), Pair=key, Reason=str(exc)))
    totals = {}
    for version in ("Baseline", "Candidate"):
        results = Counter(pair[version] for pair in pairs.values())
        totals[version] = {k: results[k] for k in ("Win", "Draw", "Loss")}
    return dict(Purpose=purpose, InputSha256=stamp, ValidPairs=len(pairs), DuplicatePairs=duplicates,
                Totals=totals, Pairs=list(pairs.values()), Excluded=excluded)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", type=Path, help="只统计同一计划的完整配对，支持批次目录或 manifest.json")
    parser.add_argument("-o", "--out", required=True, type=Path)
    parser.add_argument("--purpose", choices=STRENGTH, help="默认使用第一份合格清单的用途")
    parser.add_argument("--strict", action="store_true", help="有任何剔除记录即返回失败")
    args = parser.parse_args()
    report = summarize(args.paths, args.purpose)
    save(args.out / "强度报告.json", report)
    print(f"{report['Purpose']} 有效 {report['ValidPairs']} 对，重复 {report['DuplicatePairs']} 对，"
          f"剔除 {len(report['Excluded'])} 项。详见 {args.out / '强度报告.json'}")
    for name, counts in report["Totals"].items():
        print(f"{name} 胜 {counts['Win']} 平 {counts['Draw']} 负 {counts['Loss']}")
    return int(not report["ValidPairs"] or bool(args.strict and report["Excluded"]))


if __name__ == "__main__":
    raise SystemExit(main())
