"""批量运行测试专用的冷门卡对战，并用同一程序集的场景运行记录核查卡文分支。"""

import argparse
import csv
import itertools
import json
import os
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
# All profiles load through the lobby and the normal deck validator. No hand injection or deck editing.
PLANS = {
    "WM008": ("yellow-white-spells", ("white-anglican", "yellow-purple-baku")),
    "XQ033": ("white-anglican", ("green-black-renown", "red-monastery")),
}
SCENARIOS = ROOT / "文档/进度与核查/规则契约/生成/scenario-bindings.json"
CONTRACTS = ROOT / "规则/卡片验收承诺.json"


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def engine_path():
    if os.environ.get("GODOT_BIN"):
        return Path(os.environ["GODOT_BIN"])
    lines = (ROOT / "GodotPath.txt").read_text(encoding="utf-8-sig").splitlines()
    path = Path(next(line.strip() for line in lines if line.strip() and not line.lstrip().startswith("#")))
    console = path.with_name(path.stem + "_console.exe")
    return console if console.exists() else path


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
    work = dest / "runs"
    work.mkdir(exist_ok=False)
    engine = args.engine.resolve() if args.engine else engine_path()
    if not engine.is_file():
        raise ValueError("找不到 Godot .NET，请指定 --engine")
    if not args.no_build:
        subprocess.run(["dotnet", "build", "-v:q"], cwd=ROOT, check=True)
    seeds = list(dict.fromkeys(args.seeds))
    if any(seed < 0 or seed > 2147483647 for seed in seeds):
        raise ValueError("种子须在非负 32 位整数范围内")

    def run(name, flags):
        report = work / (name + ".json")
        log = work / (name + ".log")
        command = [str(engine), "--headless", "--path", str(ROOT), "res://Scenes/TestsRunner.tscn",
                   "--", *flags, f"--report={report}"]
        with log.open("wb") as stream:
            try:
                status = subprocess.run(command, cwd=ROOT, stdout=stream, stderr=subprocess.STDOUT, timeout=320).returncode
            except subprocess.TimeoutExpired:
                status = -1
        ok = (status == 0 and report.exists() and load(report).get("ok") is True)
        return report, log, ok

    tasks = []
    for card in cards:
        deck, opponents = PLANS[card]
        for opponent, seed, seat, first in itertools.product(opponents, seeds, (1, 2), (1, 2)):
            pair = (deck, opponent) if seat == 1 else (opponent, deck)
            tasks.append((card, seed, seat, first, pair))

    def play(task):
        card, seed, seat, first, pair = task
        flags = ["--only=BotBugScreenTests", f"--seed={seed}", "--bot-pair=" + ",".join(pair),
                 f"--bot-explore={card}", f"--bot-explore-seat={seat}", f"--bot-first-player={first}"]
        if args.full:
            flags.append("--bot-full")
        _, log, ok = run(f"{card}-{seed}-p{seat}-f{first}-{'-'.join(pair)}", flags)
        found = re.findall(r"\[SeededBotMatch\] \S+ seed=\d+ actions=\d+ (.+?\.json)\s*$",
                           log.read_text(encoding="utf-8-sig", errors="replace"), re.M)
        path = Path(found[0]) if len(found) == 1 else None
        match = load(path) if path and path.is_file() else {}
        e = match.get("Exploration") or {}
        ok = bool(ok and e.get("CardUid") == card and e.get("Seat") == seat and match.get("Seed") == seed
                  and match.get("FirstPlayer") == first and match.get("EvaluationPolicy") == "exploration-only"
                  and match.get("Case") == f"explore-{card}-p{seat}-{'-'.join(pair)}")
        status = e.get("Status", "missing")
        print(f"{card} {seed} P{seat} first=P{first} {'/'.join(pair)} {status} {'OK' if ok else 'ERROR'}", flush=True)
        return {"args": flags, "log": str(log), "report": str(path) if match else None, "ok": ok,
                "status": status, "reason": e.get("Reason"), "firstDifference": e.get("FirstDifference")}

    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        rows = list(pool.map(play, tasks))
    if args.tests:
        test_file, fixed_ok = args.tests.resolve(), True
    else:
        test_file, _, fixed_ok = run("fixed", ["--only=" + ",".join(suites(cards))])
    evidence = [row["report"] for row in rows if row["report"]]
    manifest = {"cases": rows, "tests": str(test_file), "planned": len(tasks), "reported": len(evidence)}
    (dest / "探索清单.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    if not evidence or not test_file.exists():
        raise ValueError(f"缺少运行证据，请检查 {work}")
    result = subprocess.run([sys.executable, str(ROOT / "工具/BOT探索核查.py"), *evidence, "--tests", str(test_file),
                             "--cards", *cards, "-o", str(dest), "--strict"], cwd=ROOT)
    return int(result.returncode != 0 or not fixed_ok or not all(row["ok"] for row in rows))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cards", nargs="+", choices=list(PLANS), help="显式选择分支，优先于队列")
    parser.add_argument("--coverage", type=Path, help="上一轮 BOT对战覆盖.py 生成的卡牌总览.csv")
    parser.add_argument("--max-plays", type=int, default=0, help="打出不超过该次数的牌进入队列")
    parser.add_argument("--seeds", nargs="+", type=int, default=[71, 72])
    parser.add_argument("--jobs", type=int, choices=range(1, 9), default=3)
    parser.add_argument("--engine", type=Path, help="Godot .NET 的可执行文件")
    parser.add_argument("--tests", type=Path, help="复用同一程序集的 TestsRunner v3 报告")
    parser.add_argument("--full", action="store_true", help="一直运行到终局")
    parser.add_argument("--no-build", action="store_true", help="复用已编译程序集")
    parser.add_argument("-o", "--out", type=Path, default=ROOT / "logs/bot-exploration" / datetime.now().strftime("%Y%m%d-%H%M%S"))
    try:
        raise SystemExit(main(parser.parse_args()))
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        parser.error(str(exc))
