"""Matched whole-policy diagnostics. Independent of one-choice win labels."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import bot_batch as b
import bot_eye_policy as policy
import bot_timing_collect as collect
import bot_win_train as w
from bot_timing_study import baseline

MODES = ("cover", "future", "budget", "safe")


def run(root, workers):
    cfg = b.load(root/"manifest.json")
    match = w.Match(root, b.engine_path())
    def verify():
        frozen = collect.freeze(match, cfg["seed"], cfg["starts"])
        b.require(b.encode(cfg)==b.encode(frozen) and match.assembly==b.sha(b.DLL.read_bytes())
                  and match.cards==b.card_data_sha(), "source drift")
    verify()
    trial = root/"ladder"
    trial.mkdir(exist_ok=False)
    b.save(trial/"source.json", dict(modes=MODES, policyOnly=True,
           scripts={p.name:b.sha(p.read_bytes()) for p in (Path(__file__), Path(policy.__file__))}))
    cases = w.get_cases(cfg["seed"],cfg["starts"],w.TRAIN,"training")
    witnesses = [w.get_cases(first,i+1,w.TRAIN,"training")[i]
                 for first,i in [(784000,70),(785000,30),(785000,33)]]
    def play(case):
        i,seat,job = case
        seed = job["Seed"]
        prefix = "ladder/"+str(seed)
        try:
            base = (match.run(prefix+"/base",job,seat,"off",timing_trace=True)
                    if case in witnesses else baseline(root/f"{i:04}/base",job))
            b.require("error" not in base,base.get("error","missing baseline"))
            prev = base
            row = dict(seed=seed,seat=seat,i=i,opponent=job["Seats"][2-seat]["Id"],
                       base=w.reward(base["winner"],seat),changed={},first={})
            for mode in MODES:
                result = policy.audit(match.run(prefix+"/"+mode,job,seat,"timing-"+mode,
                                                timing_trace=True),seat,base)
                row[mode] = w.reward(result["winner"],seat)
                changed = result["actionHash"]!=prev["actionHash"]
                row["changed"][mode] = changed
                if changed:
                    first = next(n for n,(a,z) in enumerate(zip(prev["actions"],result["actions"])) if a!=z)
                    row["first"][mode] = dict(index=first,old=prev["actions"][first],new=result["actions"][first])
                else:
                    b.require(result["winner"]==prev["winner"],"outcome drift")
                prev = result
            return row
        except (ValueError,TypeError,KeyError,IndexError,OSError,StopIteration) as exc:
            return dict(seed=seed,error=repr(exc))
    results = []
    with ThreadPoolExecutor(workers) as pool:
        for row in pool.map(play,witnesses+cases):
            results.append(row)
            print(row["seed"],row.get("error", [row.get(k) for k in ("base",)+MODES]),flush=True)
    verify()
    b.save(trial/"witnesses.json",results[:len(witnesses)])
    b.save(trial/"games.json",results[len(witnesses):])


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--workers",type=int,default=6)
    args=parser.parse_args()
    run(args.root.resolve(),args.workers)
