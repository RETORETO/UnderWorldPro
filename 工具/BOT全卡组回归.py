"""保留原 33 场完整回归，新增卡组各补三场。--smoke 仅跑三档各一场。"""
import argparse
import csv
import shlex
import subprocess
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import bot_batch as b
from BOT冻结版本 import catalog


ORIGINAL = ("white-anglican", "green-black-renown", "yellow-white-spells", "blue-dragon-feast",
            "shoggoth-locking", "red-monastery", "purple-matriarch", "black-purple-criminals",
            "yellow-purple-baku", "grey-white-exposure", "rumor-radio")


def matrix(smoke=False):
    ids = list(catalog())
    b.require(set(ORIGINAL) <= set(ids), "缺少历史回归卡组")
    if not smoke:
        yield from historical()
    for i, left in enumerate([ORIGINAL[0]] if smoke else [x for x in ids if x not in ORIGINAL]):
        for phase, level in enumerate(("normal", "medium", "hard")):
            right = ORIGINAL[(1 + i + phase) % len(ORIGINAL)]
            decks = [right, left] if phase == 1 else [left, right]
            yield (f"--only=BotBugScreenTests --seed={103 + i*3 + phase} --bot-pair={','.join(decks)} "
                   f"--bot-full --bot-difficulty={level},{level} --bot-first-player={1 + phase // 2}")


def historical():
    ids = ORIGINAL
    levels = ["normal,normal", "medium,hard", "hard,hard", "hard,medium"]
    for phase, seed in enumerate([71, 83, 91]):
        for i, left in enumerate(ids):
            right = ids[(i+1) % len(ids)]
            decks = [right, left] if phase == 1 else [left, right]
            first = 1 + (i + int(phase != 0)) % 2
            difficulty = levels[(i + int(phase == 1)) % 4]
            yield (f"--only=BotBugScreenTests --seed={seed + i % 5} --bot-pair={','.join(decks)} "
                   f"--bot-full --bot-difficulty={difficulty} --bot-first-player={first}")


def run(args):
    out = args.out.resolve()
    exe = b.prepare(args)
    stamp = b.fingerprint([], {"Purpose":"regression"})
    cases = list(matrix(args.smoke))
    ms = out / "plan.json"
    plan = dict(Runtime=stamp, Inputs=cases)
    if args.resume:
        b.require(b.load(ms) == plan, "复测输入或引擎已变")
    else:
        b.require(not ms.exists(), "指定新目录或使用 --resume")
        b.save(ms, plan)

    def validate(index, case):
        target = out / "matches" / f"{index}.json"
        receipt = b.load(out / "runner" / f"{index}.json")
        raw = target.read_bytes()
        m = b.load(target)
        flags = dict(arg.split("=", 1) for arg in case.split() if "=" in arg)
        b.require(receipt["ok"] and m["Assembly"] == receipt["assemblyId"] and m["AssemblySha256"] == stamp["AssemblySha256"]
                  and m.get("FairPlay") is True and m["HardDeckReorders"] == [0, 0] and
                  m["Purpose"] == "regression" and m["Outcome"] == "terminal" and m.get("Exploration") is None and
                  m["EvaluationPolicy"] is None and m["Experiment"] is None and m["Seed"] == int(flags["--seed"]) and
                  m["FirstPlayer"] == int(flags["--bot-first-player"]) and m["Case"] == "screen-"+flags["--bot-pair"].replace(",","-") and
                  ",".join(m["Difficulties"]).lower() == flags["--bot-difficulty"] and
                  b.sha("\n".join(m["Actions"]).encode()) == m["ActionsSha256"], "非指定基线回归或未完成终局")
        stats = b.diagnostics(m)
        b.require(all(stats[k] == 0 for k in ("Rejections", "NoOps", "Pending", "Unacknowledged"))
                  and all(c["Replies"] == c["Accepted"] for c in m["Coverage"]["Choices"]), "拒绝、无效、回包或结算异常")
        return dict(Index=index, OK=True, Case=m["Case"], Seed=m["Seed"], Winner=m["Result"]["Winner"],
                    Actions=len(m["ActionDecisions"]), Choices=len(m["ChoiceDecisions"]), P95Ms=[t["P95Ms"] for t in stats["Timing"]],
                    Args=case, Report=str(target), Sha256=b.sha(raw), Assembly=m["Assembly"])

    fresh = set()

    def play(item):
        i, case = item
        receipt = out / "receipts" / f"{i}.json"
        if args.resume and receipt.exists():
            try:
                previous = b.load(receipt)
                verified = validate(i, case)
                if previous["OK"]:
                    if verified == previous:
                        return previous
                elif previous["Args"] == case:
                    # 工具在终局之后中断或校验失败时，仍须与引擎原始输出逐字节核对。
                    log = out / "runner" / f"{i}.log"
                    paths = b.match_paths(log)
                    if len(paths) == 1 and b.sha(Path(paths[0]).read_bytes()) == verified["Sha256"]:
                        b.save(receipt, verified)
                        return verified
            except b.BAD_DATA:
                pass
        fresh.add(i)
        try:
            _, log, ok = b.run_suite(exe, out / "runner" / str(i), shlex.split(case), args.timeout)
            paths = b.match_paths(log)
            b.require(ok and len(paths) == 1, f"引擎未通过 {log}")
            b.save(out / "matches" / f"{i}.json", Path(paths[0]).read_bytes())
            row = validate(i, case)
        except (*b.BAD_DATA, subprocess.SubprocessError) as e:
            row = dict(Index=i, OK=False, Args=case, Error=str(e))
        b.save(receipt, row)
        print(i, row.get("Error", "OK"), flush=True)
        return row

    start = time.perf_counter()
    with ThreadPoolExecutor(max_workers=args.jobs) as workers:
        items = list(workers.map(play, enumerate(cases, 1)))
    elapsed = time.perf_counter() - start
    completed = sum(r["OK"] for r in items if r["Index"] in fresh)
    timing = dict(Jobs=args.jobs, Seconds=elapsed, Started=len(fresh), Completed=completed,
                  Reused=len(items)-len(fresh), GamesPerHour=3600*completed/elapsed if completed else None)
    b.save(out / "timing.json", timing)
    print(timing)
    b.require(stamp == b.fingerprint([], {"Purpose":"regression"}), "回归过程中程序集或牌表已改变")
    b.save(out / "results.json", items)
    with (out / "回归清单.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(dict.fromkeys(k for r in items for k in r)))
        writer.writeheader()
        writer.writerows(items)
    return int(any(not item["OK"] for item in items))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("-o", "--out", type=Path, required=True)
    parser.add_argument("--smoke", action="store_true", help="只跑三档各一场")
    b.add_options(parser)
    opts = parser.parse_args()
    if opts.budget is not None:
        parser.error("回归按选定矩阵计，不设置局数预算")
    raise SystemExit(run(opts))
