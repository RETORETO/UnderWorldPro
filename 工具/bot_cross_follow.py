"""Post-game observations only. A missing scored candidate does not imply an illegal action."""
from collections import Counter
from pathlib import Path
import sys
import bot_batch as b
from bot_timing_study import frames


def inspect(root,r):
    folder = root/r["deck"]/str(r["seed"])/"branch"
    uid = b.load(folder/"control.json")["Target"]["AltArgs"][0]
    report = b.load(Path(b.load(folder/"receipt.json")["path"]))
    paid = []
    shown = set()
    spent = False
    for f in frames(folder,r["seat"]):
        if f["index"]<=r["index"]:
            continue
        s = f["state"]
        if s[0]!=r["turn"]:
            break
        d = report["ActionDecisions"][f["index"]]
        if d["SelectedKind"]=="RevealCovert" and (d["SelectedArguments"] or [])[:1]==[uid]:
            return "revealed"
        if not any(c["id"]==uid and c["flags"][0]==6 and c["flags"][4] for c in f["cards"]):
            continue
        if any(c["Kind"]=="RevealCovert" and c.get("Arguments")==[uid] for c in d["Candidates"]):
            shown.add(s[1])
        if s[1]<=4 and d["SelectedKind"] not in ("Pass","EstablishAsset"):
            spent = True
        if 5<=s[1]<=8:
            paid.append(s[5])
    if not paid:
        return "no-combat-observation"
    if max(paid)<r["cost"]:
        return "below-price-after-action" if spent else "below-price"
    if any(5<=p<=8 for p in shown):
        return "scored-in-combat"
    return "price-met-no-score"


if __name__=="__main__":
    root = Path(sys.argv[1])
    rows = [dict(deck=r["deck"],seed=r["seed"],later=r["later"],status=inspect(root,r),gain=r["gain"])
            for r in b.load(root/"labels.json") if r["family"]=="conceal"]
    b.save(root/"follow.json",rows)
    for d in sorted({r["deck"] for r in rows}):
        print(d,Counter(r["status"] for r in rows if r["deck"]==d))
