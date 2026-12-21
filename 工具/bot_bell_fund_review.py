"""Partition the original Bell plan by its first intervention versus free play."""
from collections import Counter
from pathlib import Path
import sys
import bot_batch as b


def run(out):
    data = []
    for x in b.load(out/"triples.json"):
        if not x["steps"]:
            continue
        folder = out/str(x["seed"])
        point = b.load(folder/"plan/control.json.result")[1]
        row = dict(seed=x["seed"], reason=point["Family"], gain=x["plan"]-x["free"],
                   kind=point["BaseKind"], phase=point["Phase"])
        for k in ("plan","free"):
            receipt = b.load(folder/k/"receipt.json")
            moves = b.load(Path(receipt["path"]))["ActionDecisions"]
            subset = [z for z in moves[point["Index"]:] if z["Seat"]==x["seat"] and z["Turn"]==x["turn"]]
            row[k] = [z["SelectedKind"] for z in subset if z["SelectedKind"]!="Pass"]
            if k=="free":
                row["assetOffered"] = any(z["Kind"]=="EstablishAsset" for z in subset[0]["Candidates"])
        data.append(row)
    b.save(out/"fund_review.json",data)
    for tag in sorted(set(x["reason"] for x in data)):
        group = [x for x in data if x["reason"]==tag]
        print(tag,len(group),Counter(x["gain"] for x in group))
    lost = [x for x in data if "EstablishAsset" in x["free"] and "EstablishAsset" not in x["plan"]]
    print("asset",len(lost),Counter((r["reason"],r["gain"]) for r in lost),sum(r["assetOffered"] for r in lost))


if __name__=="__main__":
    run(Path(sys.argv[1]))
