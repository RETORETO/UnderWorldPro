"""Frozen matched games. The pivot policy may act repeatedly. No single-choice labels."""
import argparse
from pathlib import Path
import os
from concurrent.futures import ThreadPoolExecutor, as_completed
from collections import Counter
import bot_batch as b
import bot_win_train as w
import bot_eye_policy as policy
import bot_district_batch as batch
import bot_timing_collect as collector


def schedule(seed, reserve=0):
    # 600 familiar, 200 held-out. Exact balance in all four turn/seat combinations.
    for offset in range(800):
        i=offset if offset<600 else offset-600
        pool=w.TRAIN if offset<600 else w.HELD
        seat,job=w.make_game(seed+offset+800*reserve,i,pool,"evaluation")
        yield offset,seat,job


def pair(m,case):
    i,seat,job=case
    name=str(job["Seed"])
    try:
        base=batch.checked(m,name+"/base",job,seat,"off")
        alt=policy.audit(batch.checked(m,name+"/candidate",job,seat,"timing-pivot"),seat,base)
        return dict(seed=job["Seed"],slot=i,seat=seat,first=job["FirstPlayer"]==seat,
                    opponent=job["Seats"][2-seat]["Id"],held=i>=600,
                    base=w.reward(base["winner"],seat),candidate=w.reward(alt["winner"],seat),
                    interventions=[p["Family"] for p in alt["packets"]],
                    hashes=[base["reportSha"],alt["reportSha"]])
    except (ValueError,KeyError,IndexError,OSError,TypeError) as e:
        return dict(seed=job["Seed"],slot=i,error=repr(e))


def run(root,workers,seed):
    root.mkdir(parents=True,exist_ok=True)
    os.environ["UW_TIMING_REPORT_DIR"]=str(root/"reports")
    engine=b.engine_path()
    def freeze():
        m=w.Match(root,engine)
        return dict(**collector.freeze(m,seed,800),games=list(schedule(seed)),
                    reserve=list(schedule(seed,1)),mode="timing-pivot",
                    preset="800 matched pairs; at most one fresh replacement per invalid slot",
                    scripts={f.name:b.sha(f.read_bytes()) for f in [Path(__file__),Path(batch.__file__),
                        Path(policy.__file__),Path(b.__file__),b.ROOT/"Script/Net/Godot/BotTactics.Pivot.cs",
                        b.ROOT/"Script/Tests/BotWinBranchPolicy.cs"]})
    cfg=freeze()
    manifest=root/"manifest.json"
    if manifest.exists():
        b.require(b.encode(cfg)==b.encode(b.load(manifest)),"different frozen build")
    else:
        b.save(manifest,cfg)
    match=w.Match(root,engine)
    rows=[]
    invalid=[]
    with ThreadPoolExecutor(workers) as pool:
        def execute(cases):
            failures=[]
            futures=[pool.submit(pair,match,c) for c in cases]
            for f in as_completed(futures):
                row=f.result()
                if "error" in row:
                    failures.append(row)
                else:
                    rows.append(row)
            invalid.extend(failures)
            return failures
        for start in range(0,800,40):
            failed=execute(cfg["games"][start:start+40])
            b.require(b.encode(cfg)==b.encode(freeze()),"build changed")
            b.require(len(failed)<5,"multiple errors; inspect this block")
            if failed:
                execute([cfg["reserve"][r["slot"]] for r in failed])
            b.save(root/"progress.json",dict(slots=start+40,valid=len(rows),excluded=len(invalid)))
            print(start+40,len(rows),len(invalid),flush=True)
    b.require(b.encode(cfg)==b.encode(freeze()),"build changed")
    b.require(len({r["slot"] for r in rows})==len(rows),"repeated slot")
    b.save(root/"excluded.json",invalid)
    b.save(root/"pairs.json",sorted(rows,key=lambda r:r["slot"]))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--seed",type=int,default=9020000)
    parser.add_argument("--workers",type=int,default=10)
    args=parser.parse_args()
    run(args.root.resolve(),args.workers,args.seed)
