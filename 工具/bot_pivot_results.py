"""Analyze a completed frozen whole-game evaluation, clustered by distinct paired seed."""
import argparse
from collections import Counter
import csv
from pathlib import Path
import random
import bot_batch as b
from bot_district_summary import sign_p
from bot_win_train import reward


def summarize(rows):
    def record(k):
        counts=Counter(x[k] for x in rows)
        return [counts[1],counts[.5],counts[0]]
    deltas=[x["candidate"]-x["base"] for x in rows]
    up=sum(d>0 for d in deltas)
    down=sum(d<0 for d in deltas)
    return dict(n=len(rows),base=record("base"),candidate=record("candidate"),
                changed=sum(bool(r["interventions"]) for r in rows),
                up=up,down=down,delta=sum(deltas)/len(rows) if rows else None,
                signP=sign_p(up,down),actions=dict(Counter(a for r in rows for a in r["interventions"])))


def interval(rows,draws=20000):
    b.require(len({r["seed"] for r in rows})==len(rows) and bool(rows),"missing or duplicate seed")
    rng=random.Random(93517000)
    deltas=[r["candidate"]-r["base"] for r in rows]
    samples=sorted(sum(rng.choices(deltas,k=len(deltas)))/len(deltas) for _ in range(draws))
    return [samples[int(.025*draws)],samples[int(.975*draws)-1]]


def run(root,out):
    rows=b.load(root/"pairs.json")
    cfg=b.load(root/"manifest.json")
    errors=b.load(root/"excluded.json")
    b.require(len(set(r["slot"] for r in rows))==len(rows),"duplicate slot")
    for r in rows:
        case=cfg["games"][r["slot"]]
        if r["seed"]!=case[2]["Seed"]:
            b.require(any(e["seed"]==case[2]["Seed"] for e in errors),"undeclared replacement")
            case=cfg["reserve"][r["slot"]]
        i,seat,job=case
        b.require(job["Seed"]==r["seed"] and r["seat"]==seat and r["held"]==(i>=600)
                  and r["first"]==(seat==job["FirstPlayer"]) and r["opponent"]==job["Seats"][2-seat]["Id"],
                  "pair assignment changed")
        for n,key in enumerate(("base","candidate")):
            p=root/str(r["seed"])/key
            meta=b.load(p/"receipt.json")
            b.require(b.load(p/"input.json")==job and reward(meta["winner"],seat)==r[key] and
                      meta["reportSha"]==r["hashes"][n]==b.sha(Path(meta["path"]).read_bytes()),"report mismatch")
    report=dict(full=summarize(rows),interval=interval(rows),excluded=errors,planned=cfg["starts"])
    for key in ("opponent","seat","first","held"):
        report[key]={str(v):summarize([r for r in rows if r[key]==v]) for v in sorted({r[key] for r in rows})}
    report["flips"]=[r for r in rows if r["base"]!=r["candidate"]]
    b.save(out/"summary.json",report)
    with (out/"pairs.csv").open("w",encoding="utf-8-sig",newline="") as stream:
        writer=csv.DictWriter(stream,fieldnames=["seed","seat","first","opponent","held","base","candidate","interventions"],extrasaction="ignore")
        writer.writeheader()
        for r in rows:
            writer.writerow(dict(r,interventions="|".join(r["interventions"])))
    print(report["full"],report["interval"],len(errors))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("out",type=Path)
    args=parser.parse_args()
    run(args.root,args.out)
