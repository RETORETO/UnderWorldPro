"""对同一牌表的两个策略做双方困难牌库控制对照。仅生成 challenge 诊断。"""
import argparse
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import bot_batch as b
from BOT困难对照 import check


def run(plan, dest, seeds, workers):
    b.require(plan["Purpose"] == "training" and plan["Subject"]["Difficulty"] == "Hard", "需要困难受测席训练计划")
    b.require(not set(seeds).intersection(plan["Seeds"] + plan["Holdout"]["Seeds"]), "诊断须使用单独种子")
    opponents = [dict(o, Difficulty="Hard") for o in plan["Opponents"]]
    schedule = dict(plan, Seeds=seeds, Opponents=opponents)
    jobs = b.schedule(schedule)
    for job in jobs:
        job["Input"]["Purpose"] = "challenge"
        job["Id"] = b.sha(b.encode(job["Input"]))
    engine = b.engine_path()
    runtime = b.fingerprint(jobs, schedule)
    dest.mkdir(parents=True, exist_ok=False)
    b.save(dest / "plan.json", dict(Purpose="challenge", Runtime=runtime, Jobs=jobs))

    def play(job):
        uid, seat = job["Id"], job["SubjectSeat"]
        entry = dest / "inputs" / (uid + ".json")
        b.save(entry, job["Input"])
        _, log, ok = b.run_suite(engine, dest / "runner" / uid,
                                 ["--only=BotBugScreenTests", f"--bot-experiment={entry}"], 180)
        paths = b.match_paths(log)
        b.require(ok and len(paths) == 1, f"对战失败 {log}")
        raw = Path(paths[0]).read_bytes()
        match = json.loads(raw)
        b.validate(match, job, runtime)
        check(match, log)
        b.verify_payment_log(log.read_bytes())
        b.require(match["Difficulties"] == ["Hard", "Hard"], "双方必须均为困难")
        b.save(dest / "matches" / (uid + ".json"), raw)
        return dict(Id=uid, Pair=job["Pair"], Variant=job["Variant"], Seed=match["Seed"], Seat=seat,
                    First=match["FirstPlayer"], Opponent=match["Experiment"]["Seats"][2-seat]["Id"],
                    Decks=match["DeckSha256"], Win=int(match["Result"]["Winner"] == seat),
                    Reorders=match["HardDeckReorders"], LogSha256=b.sha(log.read_bytes()), ReportSha256=b.sha(raw))

    with ThreadPoolExecutor(workers) as pool:
        games = list(pool.map(play, jobs))
    b.require(runtime == b.fingerprint(jobs, schedule), "运行版本漂移")
    pairs = {}
    for game in games:
        pairs.setdefault(game["Pair"], {})[game["Variant"]] = game
    for pair in pairs.values():
        b.require(all(pair["baseline"][key] == pair["candidate"][key]
                      for key in ("Seed", "Seat", "First", "Opponent", "Decks")), "配对条件不一致")
    b.save(dest / "challenge.json", dict(Purpose="challenge", FairPlay=False, Games=games))
    print(len(pairs), {v: sum(g["Win"] for g in games if g["Variant"] == v) for v in ("baseline", "candidate")})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("-o", type=Path, required=True)
    parser.add_argument("--seeds", nargs="+", type=int, required=True)
    parser.add_argument("--jobs", type=int, choices=range(1, 9), default=4)
    args = parser.parse_args()
    run(b.load(args.plan), args.o.resolve(), args.seeds, args.jobs)
