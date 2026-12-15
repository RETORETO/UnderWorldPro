"""复用已编译的桌面程序集，重放全池开局并核对实际命中、自然终局和跨回合/异常用例。"""
import argparse
import csv
import json
import re
import subprocess
import sys
from pathlib import Path

import bot_batch as b
from BOT全卡池探索 import task_key

TOOLS = Path(__file__).resolve().parent
PLANS = dict(natural="bot-natural-230", positive="bot-result-positive", controls="bot-result-controls",
             base="bot-replay-base", follow="bot-coverage-followup", combo="bot-combo-13",
             special="bot-replay-extra")
BOUNDARIES = ("BotTurnBoundaryTests", "BotExceptionPathTests")


def opening(case):
    keys = ("Key", "OpeningSeeds", "First", "Deck", "Opponent", "Setup", "Swap", "Council")
    return b.encode([case.get(k, "white-anglican" if k == "Opponent" else None) for k in keys])


def plans():
    rows = {name: b.load(TOOLS / (path + ".json")) for name, path in PLANS.items()}
    # 检查点不能替代十问终局。仅复用双方牌组、先手、席位、种子及前置步骤都相同的终局。
    completed = {opening(c) for name in rows if name != "base" for c in rows[name]}
    rows["ten"] = [c for c in b.load(TOOLS / "bot-ten-openings.json") if opening(c) not in completed]
    return rows


def cards(deck, swaps):
    result = []
    for entry in deck["cards"]:
        code = Path(entry["templatePath"]).stem.split("_")[0]
        result.append((swaps.get(code, code), entry["copies"]))
    return sorted(result)


def check_inputs(rows, root):
    queue = b.load(root / "natural/queue.json")
    available = {t["Key"] for t in queue if not t["Block"]}
    defaults = {t["Key"]: t["Deck"] for t in queue}
    decks = {d["Id"]: json.loads(d["DeckJson"])
             for d in b.load(root / "natural/scan/pool.json")["Plan"]["Decks"]}
    planned = [c["Key"] for c in rows["natural"] + rows["base"]]
    b.require(len(planned) == len(available) and set(planned) == available, "基础和专项方案须恰好覆盖每个可调度入口一次")
    for name, cases in rows.items():
        if not cases:
            continue
        manifest = b.manifest_data(root / name / "manifest.json")
        by_key = {c["Key"]: c for c in cases}
        actual = set()
        for job in manifest["Jobs"]:
            x = job["Input"]
            key = task_key(x["ExploreCard"], x.get("ExploreEffect"), x["ExploreZone"], x["ExploreBranch"])
            c = by_key[key]
            seat = x["ExploreSeat"]
            subject, opponent = x["Seats"][seat - 1], x["Seats"][2 - seat]
            b.require(opponent["Id"] == c.get("Opponent", "white-anglican")
                      and (x.get("ExploreSetup") or []) == c.get("Setup", []), "对手或配合步骤不符 " + key)
            base = c.get("Deck", defaults[key])
            deck = b.load(Path(subject["DeckPath"]))
            council = c.get("Council")
            expected_id = base + ("-" + council if council else "")
            if "Swap" in c:
                expected_id += "-" + b.sha(b.encode(deck))[:10]
            b.require(subject["Id"] == expected_id, "目标卡组不符 " + key)
            b.require(cards(deck, {}) == cards(decks[base], c.get("Swap", {})), "换牌方案不符 " + key)
            if council:
                b.require([Path(v["templatePath"]).stem.split("_")[0] for v in deck["councils"]] == [council],
                          "秘社方案不符 " + key)
            else:
                b.require(deck.get("councils") == decks[base].get("councils"), "默认秘社不符 " + key)
            actual.add((key, x["Seed"], x["ExploreSeat"], x["FirstPlayer"], x["Full"]))
        expected = {(c["Key"], seed, int(seat), c["First"], name != "base")
                    for c in cases for seat, seed in c["OpeningSeeds"].items()}
        b.require(len(manifest["Jobs"]) == len(cases) == len(expected) and actual == expected,
                  "开局与重放方案不一致 " + name)


def boundaries(folder, assembly):
    required = {(s, m) for s in BOUNDARIES
                for m in re.findall(r"public void (Test\w+)\(",
                                    (b.ROOT / "Script/Tests" / (s + ".cs")).read_text("utf-8-sig"))}
    seen = set()
    result = []
    for f in sorted(folder.glob("*.json")):
        report = b.load(f)
        b.require(report["assemblyId"] == assembly and report["ok"] and report["status"] == "completed"
                  and not any(report[k] for k in ("engineErrors", "casesFailed", "casesKnownFailed", "crashedSuites")),
                  f"固定测试未完整通过或版本不符 {f}")
        for suite in report["suites"]:
            s = suite["name"]
            if s in BOUNDARIES:
                for method in suite["methods"]:
                    key = s, method["name"]
                    b.require(key not in seen and method["status"] == "passed", f"重复或失败的固定用例 {key}")
                    seen.add(key)
                    result.append((4 + BOUNDARIES.index(s), *key, method["status"], f.name))
    b.require(seen == required and {s for s, _ in seen} == set(BOUNDARIES),
              "固定局面与源码不一致 " + str(sorted(seen ^ required)))
    return sorted(result)


def check_hits(report):
    missed = [r["任务"] for r in report["分支"] if not r["限制"] and not r["命中"]]
    b.require(not missed, f"{len(missed)} 个已调度入口未命中 {missed[:10]}")
    bad = [r["回执"] for r in report["对局"] if r["拒绝"] or r["无效操作"] or
           (r["完整局配置"] and not r["终局"]) or (r["终局"] and (r["挂起"] or r["未回执"]))]
    b.require(not bad, f"{len(bad)} 局出现异常或没有按配置到达终局 {bad[:5]}")


def call(script, *args):
    subprocess.run([sys.executable, "-B", TOOLS / (script + ".py"), *map(str, args)], check=True)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("root", type=Path, help="本轮探索目录，已有清单按原输入续跑")
    p.add_argument("--tests", type=Path, required=True, help="同版 --effect-trace 固定用例 JSON 目录")
    p.add_argument("-o", "--out", required=True, type=Path)
    p.add_argument("--jobs", type=int, default=4)
    p.add_argument("--audit-only", action="store_true", help="只复核已有对局")
    args = p.parse_args()
    root, fixed, out = args.root.resolve(), args.tests.resolve(), args.out.resolve()
    rows = plans()
    if not args.audit_only:
        for name, cases in rows.items():
            if not cases:
                continue
            folder = root / name
            plan = root / "ten-plan.json" if name == "ten" else TOOLS / (PLANS[name] + ".json")
            if name == "ten":
                b.save(plan, cases)
            flags = [] if name == "base" else ["--full"]
            if (folder / "manifest.json").exists():
                flags.append("--resume")
            call("BOT全卡池探索", "--no-build", "--jobs", args.jobs, "--explore-group", 4, "--timeout", 780,
                 "--replay-openings", "--scenarios", plan, "-o", folder, *flags)
    check_inputs(rows, root)
    sets = [root / n for n, cases in rows.items() if cases]
    call("BOT全池核查", *sets, "--tests", fixed, "--link-results", "--require-effects", "--require-usage",
         "--require-review", "--combo-batch", root / "combo", "-o", out / "全池核查")
    call("BOT卡效补证", root / "natural", root / "positive", root / "controls", "--tests", fixed,
         "--plan", TOOLS / "bot-natural-230.json", "--require-results", "--require-dispatch", "--require-complete",
         "--require-terminal", "--require-clean-games", "--require-natural", "-o", out / "专项230")
    report = b.load(out / "全池核查/全池核查.json")
    results = boundaries(fixed, report["程序集"])
    with (out / "第四五批.csv").open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(("批次", "套件", "用例", "结果", "报告"))
        writer.writerows(results)
    check_hits(report)
    print(f"跨回合及异常用例 {len(results)} 项，可调度入口全部命中，终局无挂起或未回执")


if __name__ == "__main__":
    main()
