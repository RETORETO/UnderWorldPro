"""Audit the completed district blocks without changing branch selection or weights."""
import argparse
import math
from collections import Counter
from pathlib import Path
import bot_batch as b
from bot_district_batch import summarize
import bot_win_train as w


def sign_p(up,down):
    n=up+down
    if not n:
        return None
    return min(1.,2*sum(math.comb(n,i) for i in range(min(up,down)+1))/2**n)


def breakdown(rows):
    up=sum(r["gain"]>0 for r in rows)
    down=sum(r["gain"]<0 for r in rows)
    return dict(n=len(rows),up=up,down=down,unchanged=len(rows)-up-down,
                net=sum(r["gain"] for r in rows),signP=sign_p(up,down),
                moreHand=sum((r["handDelta"] or 0)>0 for r in rows),
                handUnknown=sum(r["handDelta"] is None for r in rows),
                changedOwner=sum(r["owners"][0]!=r["owners"][1] for r in rows),
                survivedBoth=sum(all(obs.get("afterBattle")==6 for obs in r["observations"]) for r in rows))


def audit(root):
    cfg=b.load(root/"run.json")
    rows=[]
    errors=[]
    base=Counter()
    proposed=0
    finished=0
    for number in range(cfg["starts"]//100):
        folder=root/f"{number:02}"
        if not (folder/"complete.json").exists():
            break
        start=cfg["seed"]+number*100
        manifest=b.load(folder/"manifest.json")
        b.require(manifest["seed"]==start and manifest["starts"]==100 and
                  all(cfg[k]==v for k,v in manifest.items() if k not in ("seed","starts")),"manifest drift")
        trial=folder/"pivots"
        excluded=b.load(trial/"excluded.json")
        errors.extend(excluded)
        selected={x["job"]["Seed"]:x for x in b.load(trial/"selected.json")}
        proposed+=len(selected)
        pairs={r["seed"]:r for r in b.load(trial/"pairs.json")}
        reviews=b.load(trial/"review.json")
        b.require(set(selected)==set(pairs)|{r["seed"] for r in excluded if r["stage"]=="branch"}
                  and set(pairs)=={r["seed"] for r in reviews},"missing receipt")
        for i,seat,job in w.get_cases(start,100,w.TRAIN,"training"):
            if any(x["seed"]==job["Seed"] and x["stage"]=="base" for x in excluded):
                continue
            meta=b.load(folder/f"{i:04}/base/receipt.json")
            b.require(meta["seat"]==seat and b.load(folder/f"{i:04}/base/input.json")==job,"seat drift")
            base[("draw" if meta["winner"]==0 else "win" if meta["winner"]==seat else "loss")]+=1
        for row in reviews:
            seed=row["seed"]
            x=selected[seed]
            p=pairs[seed]
            seat=x["seat"]
            i=x["i"]
            a=b.load(folder/f"{i:04}/base/receipt.json")
            z=b.load(trial/f"{i:04}/receipt.json")
            for meta in (a,z):
                b.require(meta["reportSha"]==b.sha(Path(meta["path"]).read_bytes()),"edited report")
            b.require(seed==start+i and row["gain"]==p["gain"]==
                      w.reward(z["winner"],seat)-w.reward(a["winner"],seat),"reward mismatch")
            rows.append(dict(**row,opponent=p["opponent"],seat=seat,
                             order="first" if x["job"]["FirstPlayer"]==seat else "second",
                             card=p["card"],turn=p["turn"],slot=p["slot"],backs=p["backs"],
                             original=a["winner"],alternate=z["winner"]))
        finished+=100
    summary=summarize(rows,errors,finished)
    summary.update(baseline=dict(base),selected=proposed,total=breakdown(rows),
                   changes=[r["seed"] for r in rows if r["gain"]])
    for field in ("family","kind","opponent","order","seat","card"):
        summary[field]={str(k):breakdown([r for r in rows if r[field]==k]) for k in sorted({r[field] for r in rows})}
    b.save(root/"audit.json",summary)
    b.save(root/"audited-pairs.json",rows)
    return summary


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    s=audit(parser.parse_args().root.resolve())
    print(s["starts"],s["baseline"],s["total"],s["changes"])
