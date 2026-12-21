"""Offline comparison of observable consequences, never used to select a branch."""
from pathlib import Path
import argparse
from collections import Counter
from bot_district_pivots import b, frames


def inspect(path, row, uid):
    facts={}
    for f in frames(path,row["seat"]):
        s=f["state"]
        if f["index"]<=row["index"]:
            continue
        if s[0]!=row["turn"]:
            break
        if s[2]!=row["slot"]:
            continue
        if s[1]==6:
            facts.setdefault("hand",s[8])
        if s[1]==7:
            body=next((c for c in f["cards"] if c["id"]==uid),None)
            facts.setdefault("afterBattle",body["flags"][0] if body else -1)
        if s[1]==8:
            facts["score"]=[s[12],s[27]]
    return facts


def review(root):
    trial=root/"pivots"
    selected={x["i"]:x["packet"] for x in b.load(trial/"selected.json")}
    rows=[]
    for x in b.load(trial/"pairs.json"):
        if "error" in x:
            continue
        n=f'{x["i"]:04}'
        args=selected[x["i"]]["AltArgs"]
        target=args[2] if x["kind"]=="shield" else args[0]
        observations=[]
        for folder in (root/n/"base",trial/n):
            receipt=b.load(folder/"receipt.json")
            b.require(receipt["reportSha"]==b.sha(Path(receipt["path"]).read_bytes()),"report drift")
            observations.append(inspect(folder,x,target))
        old,new=observations
        delta=new["hand"]-old["hand"] if "hand" in new and "hand" in old else None
        rows.append(dict(seed=x["seed"],kind=x["kind"],family=x["family"],gain=x["gain"],
                         draw=x["draw"],handDelta=delta,observations=observations,
                         marks=[x[k]["marks"] for k in ("original","changed")],
                         owners=[x[k].get("owner") for k in ("original","changed")]))
    b.save(trial/"review.json",rows)
    return rows


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("roots",nargs="+",type=Path)
    rows=[row for path in parser.parse_args().roots for row in review(path)]
    b.require(len(set(r["seed"] for r in rows))==len(rows),"duplicate seed")
    print(Counter((r["family"],r["kind"],r["gain"]) for r in rows))

