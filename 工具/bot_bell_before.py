"""Stratify training triples on the pre-deployment observer frame. No outcome-based selection."""
from pathlib import Path
import sys
from bot_timing_study import frames,code
from bot_bell_reserve import summary,b


def run(out):
    rows=b.load(out/"triples.json")
    for r in rows:
        folder=out/str(r["seed"])
        p=b.load(folder/"plan/control.json")["Target"]
        f=next(a for a in frames(folder/"base",r["seat"]) if a["index"]==p["Index"])
        s=f["state"]
        uid,area=p["AltArgs"]
        bodies=[c for c in f["cards"] if c["loc"]==area and c["flags"][0]==6]
        r.update(hand=s[8],empty=s[8]==1,enemy=any(c["flags"][2]==-1 for c in bodies),
                 spare=s[5]-r["cost"],backs=any(c["flags"][2]==-1 and c["flags"][4] for c in bodies))
        b.require(s[0]==r["turn"] and s[5]==r["mana"] and s[4]==1,"trace mismatch")
    b.save(out/"before.json",rows)
    for label,fn in [("hand",lambda r:min(r["hand"],5)),("enemy",lambda r:r["enemy"]),
                     ("backs",lambda r:r["backs"]),("spare",lambda r:min(r["spare"],4)),
                     ("only",lambda r:(r["card"],r["first"]) if r["empty"] else None)]:
        for v in sorted({fn(r) for r in rows if fn(r)!=None}):
            x=summary([r for r in rows if fn(r)==v])
            print(label,v,x["n"],x["wins"],x["stages"]["combat"] if "combat" in x["stages"] else 0)


if __name__=="__main__":
    run(Path(sys.argv[1]))
