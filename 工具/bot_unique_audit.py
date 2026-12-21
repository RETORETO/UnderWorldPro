"""Offline replay audit, using only acting-seat frames for card identity and control."""
import argparse
from collections import Counter
import gzip
import json
from pathlib import Path
import re
import bot_batch as b
from bot_timing_study import code, ThreatBook

HEADER=re.compile(rb'^\{"seat":([12]),"index":(\d+),"choice":false,')


def inspect(folder,identities):
    receipt=b.load(folder/"receipt.json")
    seat=receipt["seat"]
    report=Path(receipt["path"]).read_bytes()
    b.require(b.sha(report)==receipt["reportSha"],"report changed")
    decisions=json.loads(report)["ActionDecisions"]
    wanted={n:d for n,d in enumerate(decisions) if d["Seat"]==seat and
            d["SelectedKind"] in ("PlayCard","RevealCovert")}
    counts=Counter()
    cases=[]
    with gzip.open(next(folder.glob("*.jsonl.gz"))) as stream:
        for line in stream:
            m=HEADER.match(line)
            if not m or int(m[1])!=seat or int(m[2]) not in wanted:
                continue
            n=int(m[2])
            f=json.loads(line)
            d=wanted.pop(n)
            uid=d["SelectedArguments"][0]
            card=next((c for c in f["cards"] if c["id"]==uid),None)
            if not card or not code(card):
                counts["unavailable"]+=1
                continue
            identity=identities.get(code(card))
            if not identity:
                continue
            counts["unique"]+=1
            if code(card)=="JC081":
                counts[d["SelectedKind"]]+=1
            for z in f["cards"]:
                zone,_,side,hidden,back,_=z["flags"]
                if z["id"]==uid or zone not in (6,8) or hidden or back:
                    continue
                if identities.get(code(z))==identity:
                    cases.append(dict(index=n,turn=d["Turn"],action=d["SelectedKind"],
                                      card=code(card),uid=uid,other=z["id"],side=side))
    b.require(not wanted,"missing decision frame")
    return counts,cases


def run(root,out):
    book=ThreatBook()
    ids={k:v["UniqueField"] for k,v in book.cards.items() if v.get("UniqueField")}
    b.require("JC081" in ids,"missing unique identity")
    cfg=b.load(root/"run.json")
    counts=Counter()
    cases=[]
    for folder in sorted(root.glob("[0-9][0-9]/[0-9][0-9][0-9][0-9]/base/receipt.json"))+sorted(
            root.glob("supplement/*/base/receipt.json")):
        seed=b.load(folder.parent/"input.json")["Seed"]
        total,found=inspect(folder.parent,ids)
        counts.update(total)
        counts["matches"]+=1
        cases.extend(dict(seed=seed,**x) for x in found)
    b.require(counts["matches"]==cfg["starts"],"incomplete baselines")
    b.save(out,dict(totals=dict(counts),cases=cases))
    print(counts,Counter((x["card"],x["side"]) for x in cases))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("out",type=Path)
    args=parser.parse_args()
    run(args.root,args.out)
