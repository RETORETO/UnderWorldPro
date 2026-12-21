"""Compare realized Bell lines. Retrospective only. Never used to pick a move."""
from pathlib import Path
import argparse
from collections import Counter
import re
import bot_batch as b


def inspect(directory, row, target):
    uid, area = target["AltArgs"]
    turn, seat = row["turn"],row["seat"]
    text = (directory/"runner.log").read_text("utf-8",errors="replace")
    marker = f"=== 开始回合 {turn}，" if turn>1 else "=== 游戏开始，回合 1，"
    b.require(marker in text,"missing turn")
    text = text.split(marker,1)[1].split(f"=== 开始回合 {turn+1}，",1)[0]
    events = re.findall(r"地区\d+\((\w+)\) (调查|战斗|势力)对抗 结算结果（网络化）— 获胜方: 玩家(\d)，获胜点数: (\d+)",text)
    b.require(len(events)==text.count("对抗 结算结果（网络化）"),"unrecognized contest")
    prizes = re.findall(r"结算赢取地区: (\w+) \(赢取者 P(\d)",text)
    winners = {a:k for a,k in prizes}
    def side(p):
        return 0 if not p else 1 if int(p)==seat else -1
    net={k:sum(side(p) for a,name,p,v in events if name==k) for k in ("调查","战斗","势力")}
    local={name:side(p) for a,name,p,v in events if a==area}
    death=re.search(r"卡牌死亡\((\w+)\): .*?\(UID: "+uid+r"\)",text)
    report=b.load(Path(b.load(directory/"receipt.json")["path"]))
    own,enemy=[],[]
    flip=None
    for i,a in enumerate(report["ActionDecisions"]):
        if i<=target["Index"] or a["Turn"]!=turn or a["SelectedKind"]=="Pass":
            continue
        args=a["SelectedArguments"] or []
        if a["Seat"]==seat and a["SelectedKind"]=="RevealCovert" and args==[uid]:
            flip=[a["Phase"],a["AreaSlot"]]
            continue
        (own if a["Seat"]==seat else enemy).append([a["SelectedKind"],args])
    paid = re.findall(rf"玩家{seat} 支付暗藏者现身费用 (\d+)[^\n]*",text)
    activated = re.findall(rf"玩家{seat} 成功发动暗藏者现身 UID=(\w+),",text)
    cost = int(paid[activated.index(uid)]) if uid in activated and len(paid)==len(activated) else None
    return dict(net=net,eye=local.get("调查",0),blade=local.get("战斗",0),
                power=local.get("势力",0),claim=side(winners.get(area)),
                prizes=sum(side(p) for a,p in prizes),death=death[1] if death else "",
                own=own,enemy=enemy,flip=flip,cost=cost)


def run(root,prior):
    rows=b.load(root/"triples.json")
    results=[]
    for r in rows:
        folder=root/str(r["seed"])
        target=b.load(folder/"plan/control.json")["Target"]
        names=("base","plan") if prior else ("free","plan")
        left,right=[inspect(folder/n,r,target) for n in names]
        results.append(dict(seed=r["seed"],card=r["card"],turn=r["turn"],phase=r["phase"],
            opponent=r["opponent"],seat=r["seat"],left=left,right=right,
            steps=r["steps"],gain=r["plan"]-r[names[0]],when=r["when"]))
    b.save(root/("direct_review.json" if prior else "timing_review.json"),results)
    print(len(results),Counter(x["gain"] for x in results))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("root",type=Path)
    p.add_argument("--direct",action="store_true")
    a=p.parse_args()
    run(a.root,a.direct)
