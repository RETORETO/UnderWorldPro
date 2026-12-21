"""Post-game, acting-seat-only evidence for the Anglican eye experiment."""
from collections import Counter
from pathlib import Path
import argparse
import bot_batch as b
from bot_timing_study import code, frames


def events(path, seat):
    receipt=b.load(path/"receipt.json")
    report=Path(receipt["path"])
    b.require(b.sha(report.read_bytes())==receipt["reportSha"], "report changed")
    actions=b.load(report)["ActionDecisions"]
    rows=[]
    for f in frames(path,seat):
        a=actions[f["index"]]
        s=f["state"]
        b.require(a["Seat"]==seat and [a["Turn"],a["Phase"],a["AreaSlot"]]==s[:3], "trace alignment")
        args=a["SelectedArguments"]
        if not args or a["SelectedKind"] not in ("PlayCard","ActivateAbility"):
            continue
        cards={c["id"]:c for c in f["cards"]}
        k=code(cards[args[0]])
        if k=="XQ029" and a["SelectedKind"]=="ActivateAbility":
            body=cards[args[0]]
        elif k=="JC078" and len(args)==3:
            body=cards[args[-1]]
        else:
            continue
        area=cards.get(body["loc"])
        slot=int(area["loc"]) if area and area["flags"][0]==-1 else None
        due=(slot==1 and s[1]==5 or slot and s[1]==8 and s[2]==slot-1)
        rows.append(dict(turn=s[0],phase=s[1],slot=slot,card=k,body=code(body),index=f["index"],
                         mana=s[5],hand=s[8],stack=bool(f["stack"]),due=bool(due)))
    return rows


def review(root):
    trial=root/"eye"
    rows=[]
    for i,r in enumerate(b.load(trial/"games.json")):
        if "error" in r:
            continue
        for mode in ("base","eye","cover"):
            folder=(root if mode=="base" else trial)/f"{i:04}"/mode
            rows.extend(dict(seed=r["seed"],mode=mode,**x) for x in events(folder,r["seat"]))
    b.save(trial/"events.json",rows)
    for mode in ("base","eye","cover"):
        mine=[x for x in rows if x["mode"]==mode]
        print(mode,Counter(x["phase"] for x in mine if x["card"]=="XQ029"),
              "due",sum(x["due"] for x in mine if x["card"]=="XQ029"),
              "shield",Counter(x["body"] for x in mine if x["card"]=="JC078"))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    review(parser.parse_args().root)

