"""Realized plan timing and competing actions. Post-game use only."""
from collections import Counter
from pathlib import Path
import sys
import bot_batch as b
from bot_timing_study import frames, code
from bot_bell_reserve import summary


def observe(out,row):
    folder=out/str(row["seed"])/"plan"
    p=b.load(folder/"control.json")["Target"]
    uid=p["AltArgs"][0]
    decisions=b.load(Path(b.load(folder/"receipt.json")["path"]))["ActionDecisions"]
    seen=[]
    prior=None
    for f in frames(folder,row["seat"]):
        i=f["index"]
        if i<=p["Index"]:
            continue
        s=f["state"]
        if s[0]!=p["Turn"]:
            break
        cards={c["id"]:c for c in f["cards"]}
        if uid not in cards or not cards[uid]["flags"][4]:
            break
        decision=decisions[i]
        kind=decision["SelectedKind"]
        args=decision["SelectedArguments"] or []
        stack=f["stack"]
        category="empty" if not stack else "own" if all(z["side"]==1 for z in stack) else "response"
        if kind=="RevealCovert" and args==[uid]:
            return dict(window=s[1],stack=category,
                        sources=[code(z) for z in stack],key=row["when"]+"-"+category)
        if s[5]<row["cost"] and prior and not seen:
            seen.append(prior)
        prior=[kind,code(cards[args[0]]) if args and args[0] in cards else "",s[5],s[1],category]
    return dict(key="hidden",below=seen)


def run(out):
    rows=b.load(out/"triples.json")
    for row in rows:
        row.update(observe(out,row))
        b.require((row["key"]=="hidden")==(row["when"]=="hidden"),"trace drift")
    b.save(out/"follow.json",rows)
    for k in sorted({r["key"] for r in rows}):
        group=[r for r in rows if r["key"]==k]
        print(k,len(group),summary(group)["vsFree"]["net"],
              Counter(z for r in group for z in r.get("sources",[])).most_common(5))
    print(Counter(r["below"][0][1] for r in rows if r.get("below")).most_common(8))


if __name__=="__main__":
    run(Path(sys.argv[1]))
