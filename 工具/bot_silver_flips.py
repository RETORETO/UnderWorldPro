"""Post-game paired audit of Silver Key decisions. Never feed results into the live BOT."""
from collections import Counter, defaultdict
from pathlib import Path
import argparse
import csv
import json
import bot_batch as b
import bot_win_train as w
from bot_timing_study import frames,code,ThreatBook

KEY="XG001"
COVER={"JC078","JZ005","JC006","XQ004","WM008","BQ073"}


def load_line(folder,r,branch):
    meta=b.load(folder/"receipt.json")
    raw=Path(meta["path"]).read_bytes()
    b.require(b.sha(raw)==meta["reportSha"]==r["altHash" if branch else "baseHash"],"report hash")
    t=json.loads(raw)
    b.require(t["Seed"]==r["seed"] and t["Purpose"]=="training" and t["FairPlay"]
              and t["HardDeckReorders"]==[0,0] and t["Outcome"]=="terminal" and not t["Rejections"]
              and t["Difficulties"]==["Medium"]*2 and meta["winner"]==t["Result"]["Winner"]
              and t["ActionsSha256"]==meta["actionHash"],"invalid match")
    return dict(meta,actions=t["Actions"],packets=b.load(folder/"control.json.result")),t


def analyze(t,r,folder,uid,book,deep):
    turn,seat,index=r["turn"],r["seat"],r["index"]
    end=t["Result"]["Turn"]
    moves=t["ActionDecisions"]
    same=[(i,d) for i,d in enumerate(moves) if i>=index and d["Seat"]==seat and d["Turn"]==turn]
    flip=next(((i,d) for i,d in same if d["SelectedKind"]=="RevealCovert" and d["SelectedArguments"]==[uid]),None)
    events=[e for e in t["EngineEvents"] if e["SourceUid"]==uid and e["Controller"]==seat
            and e["Kind"]=="LeftStack" and e["EffectId"]=="XG001_1_DrawOnSorcery" and e["Turn"]>=turn]
    def count(end_turn):
        return sum(e["DrawnToHand"][seat-1] for e in events if e["Turn"]<=end_turn and e["DrawnToHand"])
    exits=[e for e in t["SilverTransitions"] if e["SilverUid"]==uid and e["Turn"]>=turn]
    loss=next((e for e in exits if e["Cause"]!="flicker"),None)
    samples=[p for p in t["PhaseSamples"] if p["ObservedAt"]=="PhaseEntry" and p["Turn"]>=turn]
    def active(p):
        return any(c["Uid"]==uid and not c["Hidden"] and c["Code"]==KEY for c in p["Players"][seat-1]["Field"])
    nxt=next((p for p in samples if p["Turn"]==turn+1 and p["Phase"]=="StartReset"),None)
    data=dict(flip=flip[1]["Phase"] if flip else None,slot=flip[1]["AreaSlot"] if flip else None,
              end=end,terminal=t["TerminalEvidence"],draw=count(turn),draw2=count(turn+1) if end>turn else None,
              spells=t["EvaluationMetrics"][seat-1]["SpellsByTurn"].get(str(turn),0),
              retained=active(nxt) if nxt else None,
              liveTurns=sum(active(p) for p in samples if p["Phase"]=="StartReset" and turn<p["Turn"]<=turn+3),
              exit=loss,flicker=sum(e["Cause"]=="flicker" for e in exits if e["Turn"]==turn),
              drawSources=[e["SubjectUid"] for e in events if e["Turn"]==turn and e["DrawnToHand"] and e["DrawnToHand"][seat-1]])
    if not deep:
        return data
    ops=defaultdict(list)
    for a in t["Opportunities"]:
        if a["Seat"]==seat and a["Kind"]=="PlayCard":
            ops[a["DecisionIndex"]].append(a["Args"])
    actions=[]
    windows=[]
    for f in frames(folder,seat):
        i=f["index"]
        if i<index:
            continue
        state=f["state"]
        if state[0]>turn+1:
            break
        d=moves[i]
        b.require(state[:3]==[d["Turn"],d["Phase"],d["AreaSlot"]] and state[4]==1,"trace alignment")
        cards={c["id"]:c for c in f["cards"]}
        def tag(u):
            return code(cards[u]) if u in cards else ""
        key=cards.get(uid)
        live=bool(key and key["flags"][0]==6 and key["flags"][2]==1 and not key["flags"][4])
        defends=sorted({tag(args[0]) for args in ops[i] if tag(args[0]) in COVER and
                        (uid in args[1:] or tag(args[0]) in ("XQ004","WM008","BQ073"))})
        incoming=[code(e) for e in f["stack"] if e["side"]==-1 and not e["hidden"] and
                  any(z["card"]==uid for z in e["targets"] or [])]
        args=d["SelectedArguments"] or []
        k=tag(args[0]) if args else ""
        kind=d["SelectedKind"]
        if i==index:
            b.require(key and tag(uid)==KEY and key["flags"][4] and state[5]==r["mana"],"wrong key")
            data.update(hand=state[8],deck=state[9],area=key["loc"],foeMana=state[20],
                        cover=sorted(code(c) for c in cards.values() if c["flags"][0]==0 and
                                     c["flags"][1]==1 and code(c) in COVER))
        if kind!="Pass" or incoming or i==index:
            actions.append(dict(i=i,t=state[0],phase=state[1],slot=state[2],mana=state[5],kind=kind,card=k,
                                spell=kind=="PlayCard" and "法术" in book.cards.get(k,{}).get("SubCategories",[]),
                                keyLive=live,target=uid in args[1:],source=args[0] if args else None,
                                incoming=incoming,offered=defends))
        if live and (incoming or state[1]==6 and not f["stack"]):
            windows.append([i,state[0],state[1],state[2],state[5],defends,incoming])
    data.update(actions=actions,windows=windows)
    return data


def export(root,out,rows):
    phase={3:"先手行动",4:"后手行动",5:"对抗前",6:"调查",7:"战斗",8:"势力",9:"结束",None:"未现身"}
    names=dict(BQ009="精神锚点",WM090="茶叶占卜法",BQ010="读心术",JC006="逆转异界之门",
               JC078="光能盾",BQ073="安宁",JZ005="闪烁",JC005="裂解术")
    opponents={"red-black-bell":"鸣钟","white-anglican":"圣公会","red-monastery":"红隐修会",
               "black-purple-criminals":"黑紫罪犯","green-black-renown":"绿黑速攻"}
    head=["种子","席位","对手","回合","决策序号","银钥UID","现身前费用","延后结果"]
    keys=["现身","分歧后法术（括号为用前费用）","银钥抓牌","两回合抓牌","下轮正面在场","原地区被赢取者",
          "当回合首次转移（不含闪烁）","转移时余费","可现身对抗阶段","闪烁次数"]
    def describe(r,k):
        d=r[k]
        src=root/"yellow-white-spells"/str(r["seed"])/k
        t=b.load(Path(b.load(src/"receipt.json")["path"]))
        moves=t["ActionDecisions"]
        stages=sorted({moves[i]["Phase"] for x in t["Opportunities"] if x["Seat"]==r["seat"]
                       and x["Kind"]=="RevealCovert" and x["Args"]==[r["uid"]]
                       and (i:=x["DecisionIndex"])>=r["index"] and moves[i]["Turn"]==r["turn"]
                       and 5<=moves[i]["Phase"]<=8})
        log=(src/"runner.log").read_text("utf8",errors="replace")
        log=log.split(f"=== 开始回合 {r['turn']}，")[1].split("=== 开始回合 ")[0]
        mark=f"结算赢取地区: {d['area']} (赢取者 P"
        owner="无" if mark not in log else ("己方" if log.split(mark)[1][0]==str(r["seat"]) else "对手")
        spells=[phase[x["phase"]]+names.get(x["card"],x["card"])+f"({x['mana']})"+
                ("→银钥" if x["target"] else "") for x in d["actions"] if x["t"]==r["turn"] and x["spell"]]
        e=d["exit"]
        if e and e["Turn"]!=r["turn"]:
            e=None
        return [phase[d["flip"]],"、".join(spells) or "无",d["draw"],d["draw2"],"是" if d["retained"] else "否",
                owner,e["Phase"]+"/"+e["Cause"] if e else "无",e["Mana"] if e else "",
                "、".join(phase[i] for i in stages) or "无",d["flicker"]]
    with (out/"flips.csv").open("w",encoding="utf-8-sig",newline="") as f:
        writer=csv.writer(f)
        writer.writerow(head+["原"+s for s in keys]+["延后"+s for s in keys])
        for r in sorted(rows,key=lambda x:x["seed"]):
            writer.writerow([r["seed"],r["seat"],opponents[r["opponent"]],r["turn"],r["index"],r["uid"],
                             r["mana"],"转胜" if r["gain"]>0 else "转负"]+describe(r,"base")+describe(r,"branch"))




def pair(root,r,book):
    src=root/r["deck"]/str(r["seed"])
    base,t=load_line(src/"base",r,False)
    alt,u=load_line(src/"branch",r,True)
    p=b.load(src/"branch/control.json")["Target"]
    b.require(p in base["packets"] and p["Index"]==r["index"] and p["BaseKind"]=="RevealCovert" and
              p["AltKind"]=="Pass" and t["AssemblySha256"]==u["AssemblySha256"] and
              t["ExperimentSha256"]==u["ExperimentSha256"] and
              b.load(src/"base/input.json")==b.load(src/"branch/input.json"),"pair identity")
    w.check(base,alt,p,"alternate")
    b.require(w.reward(alt["winner"],r["seat"])-w.reward(base["winner"],r["seat"])==r["gain"],"label")
    uid=p["BaseArgs"][0]
    d={k:r[k] for k in ("seed","seat","opponent","index","turn","gain","phase","mana","reserve","later")}
    d["uid"]=uid
    for k,report in (("base",t),("branch",u)):
        d[k]=analyze(report,r,src/k,uid,book,bool(r["gain"]))
    return d


def run(root,out):
    out.mkdir(exist_ok=True,parents=True)
    rows=[r for r in b.load(root/"labels.json") if r["deck"]=="yellow-white-spells" and
          r["family"]=="wait-reveal" and r["card"]==KEY]
    b.require(len(rows)==len({r["seed"] for r in rows})==417,"wrong sample")
    book=ThreatBook()
    results=[]
    for i,r in enumerate(sorted(rows,key=lambda x:not x["gain"])):
        results.append(pair(root,r,book))
        if i==64:
            b.require(all(x["gain"] for x in results),"wrong flips")
            b.save(out/"flips.json",results)
        if (i+1)%50==0:
            print(i+1,flush=True)
    b.save(out/"pairs.json",results)
    b.require(sum(bool(x["gain"]) for x in results)==65,"flip count")
    export(root,out,results[:65])
    print(Counter(x["gain"] for x in results))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("out",type=Path)
    args=parser.parse_args()
    run(args.root.resolve(),args.out.resolve())
