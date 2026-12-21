"""Train the offline Anglican marker-timing gate using fresh paired terminal results."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from math import sqrt
from statistics import mean

import bot_win_train as w
import bot_batch as b

TARGET = "MSLC04_2_TapMonkThenMark"


def branch_check(base, run, p, mode):
    b.require("error" not in run and "error" not in base, run.get("error") or base.get("error"))
    b.require(run["decks"] == base["decks"], "deck mismatch")
    packets = run["packets"]
    if mode == "mark-late":
        b.require(len(packets) in (1, 2) and packets[0] == {**p, "Context": "waited"}, "late anchor mismatch")
        if len(packets) == 1:
            b.require(run["actionHash"] == base["actionHash"] and run["decisionHash"] == base["decisionHash"],
                      "unverified divergence without delayed move")
            return "missed"
        moved = packets[1]
        b.require(moved["Selected"] and moved["Index"] > p["Index"] and moved["Turn"] == p["Turn"]
                  and moved["Phase"] == p["Phase"], "late candidate not same window")
        a, c = base["actions"], run["actions"]
        first = next(((i,x,y) for i,(x,y) in enumerate(zip(a,c)) if x!=y),None)
        if first is None:
            b.require(a == c and base["winner"] == run["winner"] and
                      any(w.accepted(line,base["seat"],moved["AltKind"],moved["AltArgs"]) for line in c),
                      "delayed marker was not accepted")
            return "natural"
        i, x, y = first
        b.require(w.accepted(x,base["seat"],moved["BaseKind"],moved["BaseArgs"]) and
                  w.accepted(y,base["seat"],moved["AltKind"],moved["AltArgs"]) and
                  any(w.accepted(line,base["seat"],p["BaseKind"],p["BaseArgs"]) for line in c[:i]),
                  "delayed marker or original asset not accepted")
        return "applied"
    b.require(len(packets)==1 and packets[0] == {**p, "Selected": True}, "early anchor mismatch")
    if mode == "mark-same":
        b.require(all(run[k] == base[k] for k in ("actionHash","decisionHash","winner")), "same replay diverged")
        return "same"
    first = next(((x,y) for x,y in zip(base["actions"], run["actions"]) if x!=y),None)
    b.require(first and w.accepted(first[0],base["seat"],p["BaseKind"],p["BaseArgs"])
              and w.accepted(first[1],base["seat"],p["AltKind"],p["AltArgs"]), "wrong first effective change")
    return "applied"


def stats(rows, key="delta"):
    d=[r[key] for r in rows if r.get(key) is not None]
    return dict(n=len(d),up=sum(x>0 for x in d),down=sum(x<0 for x in d),mean=mean(d) if d else None)


def fit(rows):
    # Conservative: if delaying actually worked, early must beat both choices.
    grouped=defaultdict(list)
    for r in rows:
        y=r["delta"] if r["late"] is None or r["lateStatus"]=="missed" else min(r["delta"],r["lead"])
        grouped[r["context"].split("|")[0]].append(y)
        grouped[r["context"]].append(y)
    return {k:dict(n=len(v),effect=sum(v)/(len(v)+12)) for k,v in grouped.items()}


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("out",type=Path)
    ap.add_argument("--workers",type=int,default=6)
    ap.add_argument("--train",type=int,default=160)
    ap.add_argument("--dev",type=int,default=100)
    ap.add_argument("--eval",type=int,default=800)
    ap.add_argument("--diagnostic-only",action="store_true")
    arg=ap.parse_args()
    out=arg.out.resolve()
    out.mkdir(parents=True,exist_ok=False)
    m=w.Match(out,b.engine_path())
    b.save(out/"manifest.json",dict(assembly=m.assembly,cards=m.cards,decks=m.decks,engine=str(m.engine),
          trainSeed=620000,devSeed=640000,evaluationSeed=670000,train=w.TRAIN,held=w.HELD,
          trainN=arg.train,devN=arg.dev,evalN=arg.eval,gateCut=.025,minCell=12))
    def run(key,job,seat,mode,p=None,weights=None):
        return m.run(key,job,seat,mode,target=p,weights=weights)

    # Replay the actual earlier checkpoint; no future data enters the new split.
    old=b.ROOT/"logs/bot-win-v1-attempt2/dev/0010"
    job=b.load(old/"base/input.json")
    prev=b.load(old/"economy/control.json")["Target"]
    spot=run("known/base",job,2,"mark-collect")
    try:
        b.require("error" not in spot, spot.get("error"))
        # Debug replay uses original frozen snapshot and offer digest even if marker guard abstains.
        p={**prev,"Family":"marker","Context": "EstablishAsset|low|spare|late|normal"}
        known={}
        # Read the recomputed context from a valid early receipt, require old action and state identity.
        e=run("known/early",job,2,"mark-early",p)
        b.require("error" not in e,e.get("error"))
        b.require(len(e["packets"])==1,"known branch not reached")
        p={**e["packets"][0],"Selected":False}
        b.require(all(p[k]==prev[k] for k in ("State","CandidateSet","Original","Pick","Index","Turn","Phase")),
                  "known position digest drifted")
        known["early"]=branch_check(spot,e,p,"mark-early")
        same=run("known/same",job,2,"mark-same",p)
        known["same"]=branch_check(spot,same,p,"mark-same")
        late=run("known/late",job,2,"mark-late",p)
        known["late"]=branch_check(spot,late,p,"mark-late")
        known.update(winners={k:x["winner"] for k,x in (("base",spot),("early",e),("late",late))},context=p["Context"],
                     guarded=any(x["Index"]==p["Index"] for x in spot["packets"]))
        b.save(out/"known.json",known)
        print("known",known,flush=True)
    except (ValueError,KeyError) as err:
        b.save(out/"known-error.json",dict(error=str(err)))
        raise
    if arg.diagnostic_only: return

    def collect(case):
        i,seat,job=case; key=f"train/{i:04}"
        base=run(key+"/base",job,seat,"mark-collect")
        if "error" in base: return dict(error=base["error"],seed=job["Seed"])
        opportunities=base["packets"]
        if not opportunities:return dict(skip="no guarded opportunity",seed=job["Seed"])
        p=opportunities[0]   # same first eligible window used at deployment
        try:
            early=run(key+"/early",job,seat,"mark-early",p)
            branch_check(base,early,p,"mark-early")
            late=None; status="not-asset"
            if p["BaseKind"]=="EstablishAsset":
                delay=run(key+"/late",job,seat,"mark-late",p)
                status=branch_check(base,delay,p,"mark-late")
                late=w.reward(delay["winner"],seat)
            a=w.reward(base["winner"],seat); e=w.reward(early["winner"],seat)
            return dict(seed=job["Seed"],context=p["Context"],turn=p["Turn"],delta=e-a,
                        late=(late-a if late is not None else None),lead=(e-late if late is not None else None),
                        lateStatus=status)
        except (ValueError,KeyError) as err:return dict(error=str(err),seed=job["Seed"])

    def evaluate(tag,weights,case):
        i,seat,job=case; key=f"{tag}/{i:04}"
        base=run(key+"/base",job,seat,"mark-policy",weights={})
        cand=run(key+"/candidate",job,seat,"mark-policy",weights=weights)
        try:
            b.require("error" not in base and "error" not in cand,base.get("error") or cand.get("error"))
            b.require(base["decks"]==cand["decks"],"evaluation deck difference")
            if cand["packets"]:
                b.require(len(cand["packets"])==1,"too many changes")
                branch_check(base,cand,{**cand["packets"][0],"Selected":False},"mark-early")
            else:
                b.require(all(base[k]==cand[k] for k in ("actionHash","decisionHash","winner")),"silent change")
            return dict(seed=job["Seed"],opponent=job["Seats"][2-seat]["Id"],active=bool(cand["packets"]),
                        delta=w.reward(cand["winner"],seat)-w.reward(base["winner"],seat))
        except (ValueError,KeyError) as err:return dict(error=str(err),seed=job["Seed"])

    def batch(pool,tag,fn,cases):
        items=[]
        for i,r in enumerate(pool.map(fn,cases),1):
            items.append(r)
            if i%10==0 or i==len(cases):
                b.save(out/(tag+".json"),items)
                print(tag,i,"errors",sum("error" in r for r in items),flush=True)
        return [r for r in items if "error" not in r and "skip" not in r],sum("error" in r for r in items)

    with ThreadPoolExecutor(arg.workers) as pool:
        rows,bad=batch(pool,"training",collect,w.get_cases(620000,arg.train,w.TRAIN,"training"))
        late=Counter(r["lateStatus"] for r in rows)
        # Exclude unrealized delayed actions from the estimates comparing actual timing.
        established=[r for r in rows if r["lateStatus"] in ("applied","natural")]
        cells=fit(rows)
        weights={k:v["effect"] for k,v in cells.items() if v["n"]>=12 and v["effect"]>=.025}
        # Explicit nonpositive overrides prevent a well-sampled negative cell from inheriting a better coarse score.
        weights.update({k:0. for k,v in cells.items() if "|" in k and v["n"]>=12 and v["effect"]<.025})
        summary=dict(known=known,training=stats(rows),lateStatuses=dict(late),earlyVsActualLate=stats(established,"lead"),
                     actualLateVsBase=stats(established,"late"),trainErrors=bad,
                     positiveCells=sum(v>0 for v in weights.values()),result="no-training-candidate")
        b.save(out/"model.json",dict(cells=cells,weights=weights))
        b.save(out/"summary.json",summary)
        if not any(v>0 for v in weights.values()) or len(rows)<30 or bad>arg.train//10:
            print(summary,flush=True)
            return
        dev,bad=batch(pool,"development",lambda case:evaluate("dev",weights,case),
                      w.get_cases(640000,arg.dev,w.TRAIN,"evaluation"))
        summary.update(development=stats(dev),devErrors=bad,devChanged=sum(r["active"] for r in dev),
                       result="development-gate-not-passed")
        b.save(out/"summary.json",summary)
        if len(dev)<.9*arg.dev or summary["devChanged"]<12 or sum(r["delta"] for r in dev)<2:
            print(summary,flush=True)
            return
        evals,bad=batch(pool,"evaluation",lambda case:evaluate("eval",weights,case),
                        w.get_cases(670000,arg.eval,w.TRAIN+w.HELD,"evaluation"))
        d=[r["delta"] for r in evals]; mu=mean(d) if d else 0
        lo=mu-1.96*sqrt(sum((x-mu)**2 for x in d)/(len(d)-1)/len(d)) if len(d)>1 else -1
        by={k:stats([r for r in evals if r["opponent"]==k]) for k in w.TRAIN+w.HELD}
        summary.update(evaluation=stats(evals),evalErrors=bad,lower95=lo,byOpponent=by,
                       result="provisional-pass" if len(d)>=.9*arg.eval and mu>=.02 and lo>0 and
                       all(v["mean"] is not None and v["mean"]>=-.05 for v in by.values()) else "hold-baseline")
        b.save(out/"summary.json",summary)
        print(summary,flush=True)


if __name__=="__main__":
    main()
