"""Offline asset-card search: keep the establish-asset action, change only its card."""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
from math import sqrt
from pathlib import Path
import random
from statistics import mean, stdev

import bot_batch as b
import bot_win_train as w

ROOT = b.ROOT
GAP = 5
TURNS = 4
TRAIN_SEED = 710000
DEV_SEED = 730000
RULES = ("preserve-cheap-character", "preserve-character", "near-tie")


def key(uid):
    return "asset:" + uid


def inspect(packets, report, cards):
    traces = {(r["Seat"], r["DecisionIndex"], r["Key"]): r
              for r in report["ScoreTraces"] if r["Kind"] == "EstablishAsset"}
    rows = []
    for p in packets:
        if (p["BaseKind"], p["AltKind"]) != ("EstablishAsset", "EstablishAsset"):
            continue
        uid, alt = p["BaseArgs"][0], p["AltArgs"][0]
        # Decision index includes the same selected execution seat in the frozen report.
        decision = report["ActionDecisions"][p["Index"]]
        seat = decision["Seat"]
        b.require(decision["SelectedKey"] == key(uid), "decision/receipt mismatch")
        old = traces.get((seat, p["Index"], key(uid)), {})
        new = traces.get((seat, p["Index"], key(alt)), {})
        old_id, new_id = old.get("TemplateUid"), new.get("TemplateUid")
        a, z = cards.get(old_id, {}), cards.get(new_id, {})
        gap = old["Score"] - new["Score"] if old and new else None
        rules = []
        if old_id and new_id and old_id != new_id and gap is not None and 0 <= gap <= GAP and p["Turn"] <= TURNS:
            if a.get("CategoryFlag") == "Character" and z.get("CategoryFlag") != "Character" and z:
                if a.get("Cost", 99) <= 3:
                    rules.append(RULES[0])
                rules.append(RULES[1])
            rules.append(RULES[2])
        rows.append(dict(packet=p, oldId=old_id,newId=new_id,old=a.get("CardName",old_id),
                         new=z.get("CardName",new_id),gap=gap,rules=rules))
    return rows


def audit(groups):
    total = len(groups)
    counts, windows = Counter(), Counter()
    for rows in groups:
        if rows:
            counts["has-another-offered-asset"] += 1
        if any(r["oldId"] and r["newId"] and r["oldId"] != r["newId"] for r in rows):
            counts["has-different-template"] += 1
        if any(r["gap"] is None for r in rows):
            counts["missing-score-trace"] += 1
        counts.update(set(k for r in rows for k in r["rules"]))
        windows.update(k for r in rows for k in r["rules"])
    return dict(validStarts=total, matchedStarts=dict(counts), matchedWindows=dict(windows))


def stats(rows, total=None):
    ds = [r["gain"] for r in rows]
    ans = dict(n=len(ds),up=sum(x>0 for x in ds),down=sum(x<0 for x in ds),net=sum(ds))
    if total is not None and total > 1:
        full = ds + [0.] * (total-len(ds))
        m = mean(full)
        half = 1.96*stdev(full)/sqrt(total)
        ans.update(starts=total, scoreDelta=m, approx95=[m-half,m+half])
    return ans


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("out", type=Path)
    ap.add_argument("--workers",type=int,default=6)
    ap.add_argument("--train",type=int,default=120)
    ap.add_argument("--dev",type=int,default=100)
    a = ap.parse_args()
    out = a.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    cardpath=ROOT/"Cards/card_templates.json"
    cards = {x["UID"]: x for x in b.load(cardpath)["Templates"]}
    m = w.Match(out,b.engine_path())
    b.save(out/"manifest.json",dict(assembly=m.assembly,cards=m.cards,cardMetadata=b.sha(cardpath.read_bytes()),
          script=b.sha(Path(__file__).read_bytes()),trainSeed=TRAIN_SEED,devSeed=DEV_SEED,
          train=a.train,dev=a.dev,opponents=w.TRAIN,holdoutNotUsed=w.HELD,
          maxGap=GAP,maxTurn=TURNS,rules=RULES,oneChangePerMatch=True))

    sources = ROOT/"logs/bot-win-v1-attempt2"
    def historical():
        groups, errors = [], []
        for tag in ("train","dev"):
            for p in sorted((sources/tag).glob("*/base/receipt.json")):
                try:
                    rc = b.load(p)
                    report = b.load(Path(rc["path"]))
                    packets = b.load(p.with_name("control.json.result"))
                    groups.append(inspect(packets,report,cards))
                except (OSError,ValueError,KeyError,IndexError) as ex:
                    errors.append([str(p),str(ex)])
        result = {**audit(groups), "errors":errors}
        b.save(out/"historical.json",result)
        print("historical", {k:v for k,v in result.items() if k != "errors"},"errors",len(errors),flush=True)

    def load_rows(base):
        return inspect(base["packets"], b.load(Path(base["path"])), cards)
    def paired(path, job, seat, base, row, mode="alternate"):
        p = row["packet"]
        s = m.run(path,job,seat,mode,p)
        w.check(base,s,p,mode)
        one,two = [b.load(Path(x["path"]))["Result"] for x in (base,s)]
        return dict(seed=job["Seed"],seat=seat,turn=p["Turn"],index=p["Index"],
                    **{k:v for k,v in row.items() if k!="packet"},
                    oldWinner=base["winner"],altWinner=s["winner"],
                    gain=w.reward(s["winner"],seat)-w.reward(base["winner"],seat),
                    baseScores=[one["Score1"],one["Score2"]],altScores=[two["Score1"],two["Score2"]],
                    baseReport=base["path"],altReport=s["path"])
    historical()
    known=sources/"dev/0021"
    job=b.load(known/"base/input.json")
    target=b.load(known/"economy/control.json")["Target"]
    base=m.run("known/base",job,1,"collect")
    b.require("error" not in base,base.get("error"))
    anchor=next(r for r in load_rows(base) if r["packet"] == target)
    paired("known/same",job,1,base,anchor,"same")
    example=paired("known/alt",job,1,base,anchor)
    b.require(example["gain"]==1,"known branch no longer reproduces")
    b.save(out/"known.json",example)
    print("known",example["seed"],example["old"],"->",example["new"],example["baseScores"],example["altScores"],flush=True)

    def stage(tag,start,n,rule=None):
        cases=w.get_cases(start,n,w.TRAIN,"training" if tag=="search" else "evaluation")
        def case(c):
            i,seat,job=c
            path=f"{tag}/{i:04}"
            base=m.run(path+"/base",job,seat,"collect")
            if "error" in base:
                return dict(seed=job["Seed"],error=base["error"],stage="baseline")
            try:
                rows=load_rows(base)
            except (OSError,ValueError,KeyError,IndexError) as ex:
                return dict(seed=job["Seed"],error=str(ex),stage="baseline-trace")
            found=audit([rows])
            avail=[r for r in rows if (rule in r["rules"] if rule else r["rules"])]
            if not avail:
                return dict(seed=job["Seed"],coverage=found)
            # Search unbiased across suitable windows; validation commits to the first matching decision.
            pick=min(avail,key=lambda r:r["packet"]["Index"]) if rule else random.Random(job["Seed"]).choice(avail)
            try:
                return dict(seed=job["Seed"],coverage=found,pair=paired(path+"/alt",job,seat,base,pick))
            except (OSError,ValueError,KeyError,IndexError) as ex:
                return dict(seed=job["Seed"],coverage=found,error=str(ex),stage="branch")
        items=[]
        with ThreadPoolExecutor(a.workers) as pool:
            for row in pool.map(case,cases):
                items.append(row)
                if len(items)%20==0:
                    b.save(out/(tag+".json"),items)
                    print(tag,len(items),"pairs",sum("pair" in x for x in items),
                          "errors",sum("error" in x for x in items),flush=True)
        b.save(out/(tag+".json"),items)
        return items

    def summarize(items):
        matches,windows=Counter(),Counter()
        for x in items:
            if "coverage" in x:
                matches.update(x["coverage"]["matchedStarts"])
                windows.update(x["coverage"]["matchedWindows"])
        return dict(starts=len(items),traceVerified=sum("coverage" in x for x in items),
                    errors=dict(Counter(x["stage"] for x in items if "error" in x)),
                    matchedStarts=dict(matches),matchedWindows=dict(windows),
                    tested=stats([x["pair"] for x in items if "pair" in x]))
    search=stage("search",TRAIN_SEED,a.train)
    pairs=[x["pair"] for x in search if "pair" in x]
    explored={k:stats([x for x in pairs if k in x["rules"]]) for k in RULES}
    summary=dict(search=summarize(search),cells=explored,result="no-discovery-candidate")
    fitting=[k for k,s in explored.items() if s["n"] >= 12 and s["net"] >= 3 and s["net"]/s["n"] >= .06]
    if sum("error" in x for x in search) <= a.train*.1 and fitting:
        rule=max(fitting,key=lambda k:(explored[k]["net"],explored[k]["net"]/explored[k]["n"],-RULES.index(k)))
        summary.update(rule=rule,result="validating")
        b.save(out/"summary.json",summary)
        dev=stage("validation",DEV_SEED,a.dev,rule)
        valid=sum("error" not in x for x in dev)
        val=stats([x["pair"] for x in dev if "pair" in x],valid)
        ok=valid>=a.dev*.95 and val["n"]>=12 and val.get("scoreDelta",0)>=.02 and val["approx95"][0]>0
        summary.update(validation={**summarize(dev),"wholeMatch":val},
                       result="promising-needs-holdout" if ok else "not-validated")
    b.save(out/"summary.json",summary)
    print("summary",summary,flush=True)


if __name__ == "__main__":
    main()
