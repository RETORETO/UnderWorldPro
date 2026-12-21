"""Post-match diagnostics only. Never import this from the selection policy."""
from collections import Counter
from pathlib import Path
import argparse
import json

import bot_batch as b


def search_followup(path, row, packet):
    # The first observation after this ability leaves the stack is the only
    # retrieval check. A later natural draw cannot rescue a failed search.
    from bot_timing_study import frames, code
    uid, effect = packet["AltArgs"][:2]
    before = None
    seen = False
    found = None
    angel = False
    discount = False
    for f in frames(path, row["seat"]):
        if f["index"] < row["index"]:
            continue
        hand = {c["id"]:code(c) for c in f["cards"] if c["flags"][0]==0 and c["flags"][1]==1}
        shields = {i for i,k in hand.items() if k=="JC078"}
        if f["index"] == row["index"]:
            before = shields
            continue
        if found is None:
            if any(s["src"]==uid and s["effect"]==effect for s in f["stack"]):
                seen = True
                continue
            if not seen or before is None or f["state"][0]!=row["turn"]:
                break
            found = shields-before
            angel = "JC081" in hand.values()
            # Printed 7, all 50 cards qualify in this list. Only a theoretical
            # marginal reduction: loyalty and an existing angel can prevent play.
            discount = angel and bool(found) and len(hand)-2 < 7
    result = dict(observed=found is not None, shieldAdded=bool(found), angelPresent=angel,
                  potentialDiscount=discount)
    if found:
        receipt = b.load(path/"receipt.json")
        report = Path(receipt["path"])
        b.require(receipt["reportSha"] == b.sha(report.read_bytes()), "alternate changed")
        later = b.load(report)["ActionDecisions"][row["index"]+1:]
        result["use"] = next((a["SelectedKind"] for a in later if a["Seat"]==row["seat"]
                              and (a["SelectedArguments"] or [None])[0] in found), None)
    return result


def payment_followup(path, row, actions, src):
    from bot_timing_study import frames, code
    i = row["index"]
    first = None
    shields = set()
    for f in frames(path,row["seat"]):
        if f["index"] < i:
            continue
        if f["state"][0] != row["turn"]:
            break
        if f["index"] == i:
            shields = {c["id"] for c in f["cards"] if c["flags"][0]==0 and code(c)=="JC078"}
            continue
        a = actions[f["index"]]
        b.require(a["Seat"] == row["seat"] and a["Turn"] == row["turn"], "observer drift")
        if a["SelectedKind"]=="Pass":
            continue
        arg = (a["SelectedArguments"] or [None])[0]
        if first is None:
            first = dict(kind=a["SelectedKind"],sameSource=arg==src,mana=f["state"][5],
                         phase=a["Phase"],card=next((code(c) for c in f["cards"] if c["id"]==arg),None))
        if arg in shields and a["SelectedKind"]=="PlayCard":
            return dict(first=first,heldShieldPlayed=True)
    return dict(first=first,heldShieldPlayed=False)


def review(root):
    folder = root/"timing"
    selected = {x["i"]:x for x in b.load(folder/"selected.json")}
    rows = []
    for r in b.load(folder/"pairs.json"):
        if "error" in r:
            continue
        p = selected[r["i"]]["packet"]
        original_wait = p["BaseKind"] == "Pass"
        path = (root if original_wait else folder)/f'{r["i"]:04}'
        receipt = b.load((path/"base" if original_wait else path)/"receipt.json")
        report = Path(receipt["path"])
        b.require(receipt["reportSha"] == b.sha(report.read_bytes()), "report changed")
        actions = b.load(report)["ActionDecisions"]
        kind = p["AltKind"] if original_wait else p["BaseKind"]
        args = p["AltArgs"] if original_wait else p["BaseArgs"]
        deploy = None
        if r["family"] == "conceal":
            kind, args = "RevealCovert", args[:1]
            deploy = json.loads(p["Context"])["other"]["cost"]
        intervening = Counter()
        status = "unused"
        exact = None
        for a in actions[r["index"]+1:]:
            if a["Turn"] != r["turn"]:
                break
            if a["SelectedKind"] == "Pass":
                continue
            own = a["Seat"] == r["seat"]
            if own and a["SelectedKind"] == kind and (a["SelectedArguments"] or [])[:1] == args[:1]:
                exact = args == a["SelectedArguments"]
                status = "same" if (a["Phase"],a["AreaSlot"]) == (p["Phase"],p["Area"]) else "later"
                break
            intervening["own" if own else "enemy"] += 1
        search = None
        if r["family"] in ("last-use","end-use") and r["card"]=="XG022":
            search = search_followup(folder/f'{r["i"]:04}',r,p)
        payment = None
        if r["family"].startswith("wait-") and r["cost"]>0:
            payment = payment_followup(path,r,actions,args[0])
        rows.append(dict(search=search,payment=payment,seed=r["seed"],family=r["family"],card=r["card"],gain=r["gain"],
                         status=status,exact=exact,deployQuote=deploy,intervening=dict(intervening),
                         backAge=r["age"],threat=r["threat"]))
    b.save(folder/"review.json",rows)
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    rows = review(parser.parse_args().root)
    print(Counter((x["family"],x["status"]) for x in rows))

