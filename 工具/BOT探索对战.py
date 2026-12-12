"""批量运行测试专用的冷门卡对战，并用同一程序集的场景运行记录核查卡文分支。"""

import argparse
import csv
import subprocess
import sys
from datetime import datetime
from pathlib import Path

from bot_batch import ROOT, add_options, batch, load, run_suite, save

# All profiles load through the lobby and the normal deck validator. No hand injection or deck editing.
PLANS = {
    "WM008": ("yellow-white-spells", ("white-anglican", "yellow-purple-baku")),
    "XQ033": ("white-anglican", ("green-black-renown", "red-monastery")),
}
SCENARIOS = ROOT / "文档/进度与核查/规则契约/生成/scenario-bindings.json"
CONTRACTS = ROOT / "规则/卡片验收承诺.json"


def suites(cards):
    ids = {s for e in load(CONTRACTS)["expectations"] if e["cardUid"] in cards for s in e["requiredScenarios"]}
    return sorted({b["suite"] for b in load(SCENARIOS)["bindings"] if b["scenarioId"] in ids})


def queue(path, dest, limit):
    """Preserve gaps even for cards with no exploration policy. Only declared branches may pass."""
    with path.open(encoding="utf-8-sig", newline="") as fp:
        cold = [r for r in csv.DictReader(fp) if int(r["实际打出"]) <= limit]
    cold.sort(key=lambda r: (int(r["实际打出"]), -int(r["初筛可打未入选窗口"]),
                             -int(r["出牌候选窗口"]), r["牌号"]))
    expectations = load(CONTRACTS)["expectations"]
    with (dest / "冷门卡队列.csv").open("w", encoding="utf-8-sig", newline="") as fp:
        out = csv.writer(fp)
        keys = ["牌号", "牌名", "实际打出", "初筛可打窗口", "出牌候选窗口", "出牌提交", "触发派发", "入栈"]
        out.writerow([*keys, "关联固定场景数", "探索状态"])
        for row in cold:
            uid = row["牌号"]
            ids = {s for e in expectations if e["cardUid"] == uid for s in e["requiredScenarios"]}
            out.writerow([*(row[k] for k in keys), len(ids), "可运行分支" if uid in PLANS else "待登记适用分支"])
    return [r["牌号"] for r in cold if r["牌号"] in PLANS]


def main(args):
    dest = args.out.resolve()
    dest.mkdir(exist_ok=True, parents=True)
    queued = queue(args.coverage, dest, args.max_plays) if args.coverage else list(PLANS)
    cards = list(dict.fromkeys(args.cards or queued))
    if not cards:
        raise ValueError("队列中没有已登记的探索分支，请查看冷门卡队列.csv")
    pairs = [[card, PLANS[card][0], opponent] for card in cards for opponent in PLANS[card][1]]
    plan = dict(Purpose="exploration", ExplorationPairs=pairs, Seeds=args.seeds, Full=args.full)
    manifest, engine = batch(args, plan)
    rows = []
    for run in manifest["Rows"]:
        path = dest / run["Report"] if run.get("Report") else None
        audit = (load(path).get("Exploration") if path else None) or {}
        flags = ["--only=BotBugScreenTests", f"--bot-experiment={dest / 'inputs' / (run['Id'] + '.json')}"]
        rows.append(dict(args=flags, log=run["Log"], report=str(path) if path else None, ok=run["OK"],
                         status=audit.get("Status", "missing"), reason=run.get("Error", audit.get("Reason")),
                         firstDifference=run.get("FirstDifference")))
    evidence = [r["report"] for r in rows if r["report"]]
    test_file = args.tests.resolve() if args.tests else dest / "runner/fixed.json"
    save(dest / "探索清单.json", dict(cases=rows, tests=str(test_file), planned=len(manifest["Jobs"]),
                                    reported=len(evidence), remaining=manifest["Remaining"]))
    if manifest["Remaining"]:
        print("预算已用完。续跑完成后统一核查固定场景与对战证据。")
        return int(not all(row["ok"] for row in rows))
    if not args.tests:
        _, _, ok = run_suite(engine, test_file.with_suffix(""), ["--only=" + ",".join(suites(cards))], args.timeout)
        if not ok:
            raise ValueError(f"固定场景执行失败，请检查 {test_file}")
    if not evidence or not test_file.is_file():
        raise ValueError(f"缺少运行证据，请检查 {dest / 'runner'}")
    result = subprocess.run([sys.executable, str(ROOT / "工具/BOT探索核查.py"), *evidence, "--tests", str(test_file),
                             "--cards", *cards, "-o", str(dest), "--strict"], cwd=ROOT)
    return int(result.returncode != 0 or not all(row["ok"] for row in rows))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cards", nargs="+", choices=list(PLANS), help="显式选择分支，优先于队列")
    parser.add_argument("--coverage", type=Path, help="上一轮 BOT对战覆盖.py 生成的卡牌总览.csv")
    parser.add_argument("--max-plays", type=int, default=0, help="打出不超过该次数的牌进入队列")
    parser.add_argument("--seeds", nargs="+", type=int, default=[71, 72])
    add_options(parser)
    parser.add_argument("--tests", type=Path, help="复用同一程序集的 TestsRunner v3 报告")
    parser.add_argument("--full", action="store_true", help="一直运行到终局")
    parser.add_argument("-o", "--out", type=Path, default=ROOT / "logs/bot-exploration" / datetime.now().strftime("%Y%m%d-%H%M%S"))
    try:
        raise SystemExit(main(parser.parse_args()))
    except (ValueError, OSError, subprocess.SubprocessError) as exc:
        parser.error(str(exc))
