"""Whole-game offline policy diagnostics, not one-decision training labels."""
import argparse
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import bot_timing_collect as collector
import bot_win_train as w
import bot_batch as b
from bot_timing_study import baseline, frames, code


def audit(result, seat, base):
    b.require("error" not in result, result.get("error","bad game"))
    b.require(result["decks"]==base["decks"], "deck drift")
    decisions = b.load(Path(result["path"]))["ActionDecisions"]
    seen = set()
    for p in result["packets"]:
        n = p["Index"]
        a = decisions[n]
        b.require(n not in seen and p["Selected"] and a["Seat"]==seat and
                  (a["SelectedKind"],a["SelectedArguments"] or [])==(p["AltKind"],p["AltArgs"]) and
                  (a["Turn"],a["Phase"],a["AreaSlot"])==(p["Turn"],p["Phase"],p["Area"]), "decision mismatch")
        seen.add(n)
    if not seen:
        b.require(all(result[k]==base[k] for k in ("actionHash","decisionHash","winner")), "neutral drift")
    else:
        first = next((pair for pair in zip(base["actions"],result["actions"]) if pair[0]!=pair[1]),None)
        p = result["packets"][0]
        b.require(first and w.accepted(first[0],seat,p["BaseKind"],p["BaseArgs"])
                  and w.accepted(first[1],seat,p["AltKind"],p["AltArgs"]), "prefix mismatch")
    return result


def run(out,workers):
    cfg=b.load(out/"manifest.json")
    m=w.Match(out,b.engine_path())
    def check():
        b.require(b.encode(cfg)==b.encode(collector.freeze(m,cfg["seed"],cfg["starts"])) and
                  m.assembly==b.sha(b.DLL.read_bytes()) and m.cards==b.card_data_sha(),"build drift")
    check()
    trial=out/"eye"
    trial.mkdir(exist_ok=False)
    b.save(trial/"source.json",dict(sha=b.sha(Path(__file__).read_bytes()),type="policy-diagnostic"))
    cases=w.get_cases(cfg["seed"],cfg["starts"],w.TRAIN,"training")
    _,seat,job=w.get_cases(784000,71,w.TRAIN,"training")[70]
    witness=(None,seat,job)
    def play(case):
        i,seat,job=case
        prefix="eye/example" if i is None else f"eye/{i:04}"
        try:
            base=baseline(out/f"{i:04}/base",job) if i is not None else m.run(
                prefix+"/base",job,seat,"off",timing_trace=True)
            b.require("error" not in base,base.get("error","missing baseline"))
            row=dict(seed=job["Seed"],seat=seat,opponent=job["Seats"][2-seat]["Id"],
                     base=w.reward(base["winner"],seat))
            for mode in ("eye","cover"):
                alt=audit(m.run(prefix+"/"+mode,job,seat,"timing-"+mode,timing_trace=True),seat,base)
                row[mode]=w.reward(alt["winner"],seat)
                row[mode+"Changes"]=len(alt["packets"])
            return row
        except (ValueError,TypeError,KeyError,IndexError,OSError) as e:
            return dict(seed=job["Seed"],error=str(e))
    with ThreadPoolExecutor(workers) as pool:
        rows=[]
        for r in pool.map(play,[witness]+cases):
            print(r,flush=True)
            rows.append(r)
    check()
    b.save(trial/"example.json",rows[0])
    b.save(trial/"games.json",rows[1:])


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--workers",type=int,default=6)
    args=parser.parse_args()
    run(args.root.resolve(),args.workers)
