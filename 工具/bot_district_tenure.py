"""Post-hoc only: report own visible resources still on a district before it scores."""
from pathlib import Path
from collections import Counter
import argparse
import bot_batch as b
from bot_timing_study import frames, code, ThreatBook
from bot_district_summary import breakdown


def sources(f,area,seat_uid,book,hidden=False):
    team=[c for c in f["cards"] if c["loc"]==area and c["flags"][0]==6 and
          c["flags"][2]==1 and bool(c["flags"][4])==hidden and c["stats"]]
    def engine(c):
        return c["stats"][1]>0 or book.cards.get(code(c),{}).get("FirstStrikeInvestigation",0)>0 or (
            not c["stats"][7] and code(c) in ("XQ029","XG022"))
    return [code(c) for c in team if c["id"]!=seat_uid and engine(c)]


def examine(root):
    book=ThreatBook()
    cfg=b.load(root/"run.json")
    output=[]
    for row in b.load(root/"audited-pairs.json"):
        n=row["seed"]-cfg["seed"]
        folder=root/f"{n//100:02}"/"pivots"
        x=next(x for x in b.load(folder/"selected.json") if x["i"]==n%100)
        args=x["packet"]["AltArgs"]
        own=args[2] if row["kind"]=="shield" else args[0]
        pair=next(q for q in b.load(folder/"pairs.json") if q["seed"]==row["seed"])
        def scored(side):
            return pair[side].get("claimTurn")==x["turn"] and pair[side].get("owner")==1
        # A confirmed win in the alternate and a still-visible unclaimed district in
        # the control avoid equating absent observations at game end with no claim.
        original_held=False
        for f in frames(folder.parent/f"{x['i']:04}"/"base",x["seat"]):
            if f["state"][0]>x["turn"]:
                original_held=any(c["id"]==x["area"] and c["flags"][0]==-1 for c in f["cards"])
                break
        initial=last=backs=None
        for f in frames(folder/f"{x['i']:04}",x["seat"]):
            if f["index"]<x["index"]:
                continue
            if f["state"][0]!=x["turn"] or not any(
                    c["id"]==x["area"] and c["flags"][0]==-1 for c in f["cards"]):
                break
            last=sources(f,x["area"],own,book)
            backs=sources(f,x["area"],own,book,True)
            if initial is None:
                initial=last
        output.append(dict(**row,initialEngines=initial,otherEngines=last,covertEngines=backs,prize=x["prize"],
                           earlier=scored("changed") and not scored("original") and original_held))
    b.save(root/"tenure.json",output)
    for present in (False,True):
        rows=[r for r in output if r["earlier"] and bool(r["otherEngines"])==present]
        print(present,breakdown(rows),[r["seed"] for r in rows if r["gain"]])


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    examine(parser.parse_args().root.resolve())
