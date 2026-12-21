"""Check what followed each decision to keep the original face-up play. Diagnostic only."""
from pathlib import Path
from collections import Counter
import sys

import bot_batch as b
from bot_timing_study import frames,code,ThreatBook


def review(root):
    results=[]
    book=ThreatBook()
    for r in b.load(root/"triples.json"):
        if not r["interventions"]:
            continue
        folder=root/str(r["seed"])/"chain"
        meta=b.load(folder/"receipt.json")
        report=Path(meta["path"])
        b.require(b.sha(report.read_bytes())==r["hashes"][2],"changed report")
        moves=b.load(report)["ActionDecisions"]
        points={x["Index"]:x for x in b.load(folder/"control.json.result") if not x["Selected"]}
        for f in frames(folder,r["seat"]):
            p=points.get(f["index"])
            if not p:
                continue
            uid=p["BaseArgs"][0]
            cards={x["id"]:code(x) for x in f["cards"] if x["code"]}
            curb=False
            asset=None
            second=[]
            covert=[]
            for a in moves[p["Index"]+1:]:
                if a["Turn"]!=p["Turn"]:
                    break
                if a["Seat"]!=r["seat"]:
                    continue
                args=a["SelectedArguments"] or []
                kind=a["SelectedKind"]
                if kind=="ActivateAbility" and args[:2]==[uid,"JC044_B_RemoveTimeMarkerToCurb"]:
                    curb=True
                if kind=="EstablishAsset":
                    asset=args[0]
                if not args or args[0]==uid:
                    continue
                k=cards.get(args[0])
                if "Character" not in book.cards.get(k,{}).get("CategoryFlag",""):
                    continue
                if kind=="PlayCard" and asset and args[0]!=asset:
                    second.append(k)
                if kind=="DeployCovert":
                    covert.append(k)
            results.append(dict(seed=r["seed"],turn=p["Turn"],family=p["Family"],source=cards[uid],
                                asset=cards.get(asset),curb=curb,second=second,covert=covert))
    b.require(len(results)==sum(len(x["interventions"]) for x in b.load(root/"triples.json")),"missing frames")
    b.save(root/"follow.json",results)
    for family in sorted({x["family"] for x in results}):
        rows=[x for x in results if x["family"]==family]
        print(family,len(rows),Counter((x["curb"],bool(x["second"]),bool(x["covert"])) for x in rows))


if __name__=="__main__":
    review(Path(sys.argv[1]))
