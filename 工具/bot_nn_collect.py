"""Frozen player-bot collection. Only compact, validated matches enter a split."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import itertools
import json
import os
from pathlib import Path
import time

import bot_batch as b

PLAN = Path(__file__).with_name("bot-nn-v1.json")
ROOT = b.ROOT / "logs/botnn"


def schedule(plan, split, start, count):
    subjects, held = plan["subjects"], plan["holdout"]
    b.require(set(subjects).isdisjoint(held) and len(set(subjects)) == 4 and len(set(held)) == 2,
              "holdout overlaps or incomplete lineup")
    bases = sorted(plan["seeds"].values())
    b.require(len(set(bases)) == 4 and all(y-x >= 100000 for x,y in zip(bases,bases[1:])), "seed overlap")
    pairs = itertools.product(subjects, held) if split == "evaluation" else itertools.combinations(subjects, 2)
    purpose = dict(smoke="regression", train="training", validation="evaluation", evaluation="evaluation")[split]
    slots = list(itertools.product(pairs, [False, True], [1, 2]))
    b.require(0 <= start < start+count <= 100000, "invalid seed range")
    for ix in range(start, start+count):
        pair, reverse, first = slots[ix % len(slots)]
        seats = []
        for key in pair[::(-1 if reverse else 1)]:
            entry = plan["profiles"][key]
            b.require(entry["Id"] == key and entry["Difficulty"] == "Medium", "wrong seat")
            seats.append({k:v for k,v in entry.items() if k != "DeckSha256"})
        config = dict(Full=True, Purpose=purpose, Seed=plan["seeds"][split]+ix, FirstPlayer=first, Seats=seats)
        yield dict(Id=b.sha(b.encode(config)), Input=config)


def validate_match(plan, job, runtime, match):
    b.validate(match, job, runtime)
    b.require(match["FairPlay"] and match["HardDeckReorders"] == [0,0] and
              match["Result"]["Winner"] in (0,1,2), "non-fair or missing result")
    for i,seat in enumerate(job["Input"]["Seats"]):
        b.require(plan["profiles"][seat["Id"]]["DeckSha256"] == match["DeckSha256"][i], "deck drift")


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--split", choices=["smoke","train","validation","evaluation"],default="smoke")
    ap.add_argument("--start",type=int,default=0)
    ap.add_argument("--count",type=int,default=24)
    ap.add_argument("--jobs",type=int,choices=range(1,9),default=3)
    ap.add_argument("--subject",help="restrict smoke tests to games containing this profile")
    ap.add_argument("--opponent",help="pair a smoke subject with one other profile")
    ap.add_argument("--spell-trial",choices=["spell-elder","spell-peace"],help="yellow-white smoke comparison only")
    ap.add_argument("--control",action="store_true",help="same inputs without the neural recorder")
    ap.add_argument("--plan",type=Path,default=PLAN)
    ap.add_argument("--out",type=Path,required=True)
    args=ap.parse_args()
    plan=b.load(args.plan)
    if args.spell_trial:
        b.require(args.split=="smoke" and args.subject=="yellow-white-spells" and not args.control,
                  "spell trials require a recorded yellow-white smoke schedule")
        plan["profiles"][args.subject]["StrategyVersion"]=args.spell_trial
    jobs=list(schedule(plan,args.split,args.start,args.count))
    if args.opponent:
        b.require(args.subject and args.subject!=args.opponent, "choose a different subject and opponent")
        jobs=[j for j in jobs if any(s["Id"]==args.opponent for s in j["Input"]["Seats"])]
    if args.subject:
        b.require(args.split=="smoke" and args.subject in plan["subjects"], "smoke subjects only")
        jobs=[j for j in jobs if any(s["Id"]==args.subject for s in j["Input"]["Seats"])]
        b.require(jobs, "empty subject schedule")
    engine=b.engine_path()
    runtime=b.fingerprint(jobs,{"Purpose":"regression"})
    out=args.out.resolve()
    out.mkdir(parents=True,exist_ok=False)
    stage=out/"stage"
    stage.mkdir()
    os.environ.pop("UW_BOT_LONG_REGRESSION",None)
    os.environ.pop("UW_NN_TRACE_DIR",None)
    os.environ.pop("UW_NN_COMPARE_DIR",None)
    if not args.control:
        os.environ["UW_NN_TRACE_DIR"]=str(stage)
    meta=dict(plan=plan,split=args.split,control=args.control,jobs=jobs,runtime=runtime,parallel=args.jobs)
    b.save(out/"batch.json",meta)

    def play(job):
        uid=job["Id"]
        entry=stage/(uid+".json")
        b.save(entry,job["Input"])
        t=time.perf_counter()
        receipt=dict(id=uid,ok=False)
        try:
            report,log,ok=b.run_suite(engine,stage/(uid+"-runner"),["--only=BotBugScreenTests",f"--bot-experiment={entry}"],320)
            paths=b.match_paths(log)
            b.require(ok and len(paths)==1,"failed game, see runner log")
            source=Path(paths[0])
            raw=source.read_bytes()
            match=json.loads(raw)
            validate_match(plan,job,runtime,match)
            trace=stage/(uid+".jsonl.gz")
            receipt.update(actions=match["ActionsSha256"], decisions=match["DecisionsSha256"],
                           turns=match["Result"]["Turn"],winner=match["Result"]["Winner"],
                           reportBytes=len(raw),reportSha=b.sha(raw),engineMs=match["ElapsedMs"],
                           traceSha=None if args.control else b.sha(trace.read_bytes()))
            # Keep staging private. Only the separate packer can promote a matched pair of files.
            staged = stage/(uid+".report.json")
            try:
                staged.hardlink_to(source)
            except OSError:
                b.save(staged,raw)
            receipt["ok"]=True
        except Exception as exc:
            receipt["error"]=str(exc)
        receipt["seconds"]=round(time.perf_counter()-t,3)
        b.save(out/"receipts"/(uid+".json"),receipt)
        print(job["Input"]["Seed"],receipt.get("error","OK"),flush=True)
        return receipt

    started=time.perf_counter()
    with ThreadPoolExecutor(args.jobs) as pool:
        rows=list(pool.map(play,jobs))
    b.require(runtime==b.fingerprint(jobs,{"Purpose":"regression"}),"runtime changed during collection")
    b.save(out/"result.json",dict(batch=b.sha(b.encode(meta)),rows=rows,seconds=time.perf_counter()-started))
    if not all(r["ok"] for r in rows):
        raise SystemExit("Failed matches quarantined. Inspect receipts before retrying.")


if __name__=="__main__":
    main()

