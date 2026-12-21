"""Verify the three timing cohorts, separating no intervention, failed attempts and paired labels."""
import argparse
from collections import Counter
from pathlib import Path
import bot_batch as b
import bot_cross_starts as starts
from bot_district_summary import sign_p
import bot_win_train as w


def stats(rows):
    up = sum(x["gain"]>0 for x in rows)
    down = sum(x["gain"]<0 for x in rows)
    return dict(n=len(rows), up=up, down=down, net=sum(x["gain"] for x in rows),
                base=sum(x["base"] for x in rows), signP=sign_p(up,down),
                follow=dict(Counter(x["later"] for x in rows if "later" in x)))


def by(rows,key):
    return {k:stats([r for r in rows if r[key]==k]) for k in sorted({r[key] for r in rows})}


def summarize(rows):
    paired = [x for x in rows if "gain" in x]
    return dict(starts=len(rows),base=sum(r["base"] for r in rows),
                draws=sum(r["base"]==.5 for r in rows), paired=stats(paired),
                skipped=sum("family" not in x for x in rows),
                invalid=sum("error" in x for x in rows),
                family=by(paired,"family"),opponent=by(paired,"opponent"),
                details={name:by([r for r in paired if r["family"]==name],"opponent")
                         for name in sorted({r["family"] for r in paired})})


def audit(root):
    cfg = b.load(root/"selection.json")
    for name,h in cfg.items():
        src = root/name if name=="run.json" else Path(__file__).with_name(name)
        b.require(b.sha(src.read_bytes())==h,"pipeline drift")
    seen = set()
    totals, failures = [], []
    for n in range(24):
        selected = b.load(root/f"selected-{n:02}.json")
        original = b.load(root/f"starts-{n:02}.json")
        results = b.load(root/f"results-{n:02}.json")
        b.require(len(results)==len(selected)==len(original)==300,"missing start")
        for i,(src,x,r) in enumerate(zip(original,selected,results)):
            deck, slot = starts.SUBJECTS[i%3], 100*n+i//3
            seat,job = starts.game(deck,slot,len(src["excluded"]))
            seed = job["Seed"]
            b.require(src=={k:v for k,v in x.items() if k!="option"} and
                      src["job"]==job and src["seat"]==seat and src["i"]==slot and
                      deck==x["deck"]==r["deck"] and r["seat"]==seat and
                      r["opponent"]==job["Seats"][2-seat]["Id"] and seed==r["seed"] and
                      r["first"]==(seat==job["FirstPlayer"]) and seed not in seen,"allocation drift")
            seen.add(seed)
            for j,(bad,error) in enumerate(src["excluded"]):
                b.require(bad==starts.game(deck,slot,j)[1]["Seed"],"untracked seed")
                failures.append(dict(seed=bad,deck=deck,mode="base",error=error))
            def receipt(name,key):
                folder = root/deck/str(seed)/name
                receipt = b.load(folder/"receipt.json")
                b.require(b.load(folder/"input.json")==job and r[key]==receipt["reportSha"]==
                          b.sha(Path(receipt["path"]).read_bytes()),"receipt drift")
                return w.reward(receipt["winner"],seat)
            b.require(receipt("base","baseHash")==r["base"],"base label")
            if x["option"]:
                b.require(x["option"]["family"]==r["family"],"family drift")
                if "error" in r:
                    b.require("gain" not in r,"contaminated branch")
                    failures.append(dict(seed=seed,deck=deck,mode="branch",error=r["error"]))
                else:
                    b.require(receipt("branch","altHash")-r["base"]==r["gain"],"branch label")
            else:
                b.require("gain" not in r and "family" not in r,"phantom pair")
            totals.append(r)
    report = {d:summarize([r for r in totals if r["deck"]==d]) for d in starts.SUBJECTS}
    b.save(root/"summary.json",report)
    b.save(root/"excluded.json",failures)
    b.save(root/"labels.json",[r for r in totals if "gain" in r])
    return report


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    args = parser.parse_args()
    for deck,report in audit(args.root.resolve()).items():
        print(deck,report["starts"],report["paired"])
