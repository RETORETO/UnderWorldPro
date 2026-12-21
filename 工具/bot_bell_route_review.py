"""Audit route outcomes at the target district. Never treat a missing log as a denied draw."""
from pathlib import Path
import sys
import re
from collections import Counter
import bot_batch as b
import bot_bell_timing_review as review
from bot_bell_route import compare


def run(old,out):
    prior={r["seed"]:r["right"] for r in b.load(old/"direct_review.json")}
    lost={r["seed"] for r in b.load(old/"fund_review.json") if r["reason"]=="reserve-fund" and
          "EstablishAsset" in r["free"] and "EstablishAsset" not in r["plan"]}
    rows=b.load(out/"training.json")
    for r in rows:
        f=out/"training"/str(r["seed"])
        p=b.load(f/"control.json")["Target"]
        r["turn"]=p["Turn"]
        before=prior[r["seed"]]
        after=review.inspect(f,r,p)
        r.update(beforeEye=before["eye"],afterEye=after["eye"],beforeClaim=before["claim"],
                 afterClaim=after["claim"],lost=r["seed"] in lost)
        text=(f/"runner.log").read_text("utf-8",errors="replace")
        section=text.split(f"=== 开始回合 {p['Turn']}，")[-1].split("=== 开始回合 ")[0]
        pattern=r"玩家"+str(3-r["seat"])+r" 使用先手破平特权[^\n]*\n\s*🏆 地区\d+\("+re.escape(p["AltArgs"][1])+r"\) 调查对抗"
        r["enemyBrokeTie"]=bool(re.search(pattern,section))
        r["targetDeny"]=any(z["Family"]=="route-deny" and z["AltArgs"]==[p["AltArgs"][0]]
                            for z in b.load(f/"control.json.result"))
    b.save(out/"review.json",rows)
    print("prior lost asset",len(lost))
    for label,subset in (("lost",[r for r in rows if r["lost"]]),
                         ("restored",[r for r in rows if r["lost"] and r["asset"]])):
        item=compare(subset,"prior")
        print(label,item["n"],item["up"],item["down"])
    print("eye",Counter((r["beforeEye"],r["afterEye"]) for r in rows))
    print("tie break",sum(r["enemyBrokeTie"] for r in rows))
    print("deny",[(r["seed"],r["beforeEye"],r["afterEye"],r["enemyBrokeTie"]) for r in rows if r["targetDeny"]])


if __name__=="__main__":
    run(Path(sys.argv[1]),Path(sys.argv[2]))
