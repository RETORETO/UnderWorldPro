"""Count realized same-instance flips on evaluation games. No post-match features enter decisions."""
from pathlib import Path
import sys
from collections import Counter
import bot_batch as b
from bot_timing_study import frames,code


def run(root):
    result=[]
    for row in b.load(root/"pairs.json"):
        if not row["interventions"]:
            continue
        folder=root/"gate"/str(row["seed"])/"candidate"
        trace=b.load(folder/"control.json.result")
        moves=b.load(Path(b.load(folder/"receipt.json")["path"]))["ActionDecisions"]
        by={a["Index"]:a for a in trace if a["Family"]=="route-deploy"}
        for frame in frames(folder,row["seat"]):
            p=by.get(frame["index"])
            if not p:
                continue
            uid=p["AltArgs"][0]
            card=next(code(c) for c in frame["cards"] if c["id"]==uid)
            later=[a for a in moves[p["Index"]+1:] if a["Turn"]==p["Turn"] and a["Seat"]==row["seat"]]
            reveal=next((a for a in later if a["SelectedKind"]=="RevealCovert" and a["SelectedArguments"]==[uid]),None)
            result.append(dict(seed=row["seed"],turn=p["Turn"],card=card,phase=p["Phase"],mana=frame["state"][5],
                               hand=frame["state"][8],uid=uid,area=p["AltArgs"][1],
                               when="hidden" if not reveal else "combat" if 5<=reveal["Phase"]<=8 else "other",
                               asset=any(a["SelectedKind"]=="EstablishAsset" for a in later)))
    b.require(len(result)==sum(r["interventions"].count("route-deploy") for r in b.load(root/"pairs.json")),
              "trace mismatch")
    b.save(root/"gate_follow.json",result)
    print(len(result),Counter((r["card"],r["when"]) for r in result))


if __name__=="__main__":
    run(Path(sys.argv[1]))
