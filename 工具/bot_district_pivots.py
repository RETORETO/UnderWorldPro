"""One accepted change at a district deadline. Public forecasts, never outcome labels."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import json
import re
from bot_timing_study import frames, deadline, baseline, ThreatBook, code
import bot_win_train as w
import bot_batch as b
import bot_timing_collect as collector


def claim(mine, theirs, threshold, power, renown):
    # Power resolves before the single renown placement. No rescue after a claim.
    mine += max(power,0)
    theirs += max(-power,0)
    def winner():
        if max(mine,theirs) < threshold or mine==theirs:
            return 0
        return 1 if mine>theirs else -1
    immediate=winner()
    if immediate:
        return immediate
    mine += int(renown>0)
    theirs += int(renown<0)
    return winner()


def candidate(p,f,cards,book,activated):
    s=f["state"]
    args=p["AltArgs"]
    src=cards.get(args[0])
    if not src:
        return
    k=code(src)
    move=p["AltKind"]
    info=json.loads(p["Context"])
    cost=info["other"]
    if not cost or cost["complex"] or cost["cost"] is None or not 0<=cost["cost"]<=s[5]:
        return
    if move=="ActivateAbility" and k=="XQ029" and args[1].startswith("XQ029_1_"):
        kind="ability"
    elif move=="RevealCovert":
        kind="reveal"
    elif move=="PlayCard" and k=="JC078" and len(args)==3:
        kind="shield"
    else:
        return
    target=cards.get(args[2]) if kind=="shield" else src
    if not target or target["flags"][0]!=6 or target["flags"][2]!=1 or target["flags"][5]:
        return
    if bool(target["flags"][4])!=(kind=="reveal") or not target["stats"]:
        return
    area=target["loc"]
    region=cards.get(area)
    if not region or region["flags"][0]!=-1:
        return
    slot=int(region["loc"])
    skips=(info["skips"] or {}).get(area,0)
    now=[n for n in (6,7,8) if deadline(s,slot,n,skips)=="now"]
    if not now or kind=="shield" and 7 not in now:
        return
    bodies=[c for c in cards.values() if c["flags"][0]==6 and c["loc"]==area
            and not c["flags"][5] and c["flags"][2] in (-1,1)]
    def value(c,idx):
        if c["flags"][4] and not (c is target and kind=="reveal" and idx!=3):
            return int(idx==3)
        stats=c["stats"]
        if not stats:
            return 0
        t=book.cards.get(code(c),{})
        return stats[idx]+(t.get(("","FirstStrikeInvestigation","FirstStrikeStrength",
                "FirstStrikePower")[idx],0) if s[3]==c["flags"][2] else 0)
    def stat(idx):
        return sum(c["flags"][2]*value(c,idx) for c in bodies)
    def fame(c):
        if not c["stats"] or c["stats"][7] or c["flags"][4] and c is not target:
            return 0
        text=" ".join(book.cards.get(code(c),{}).get("Effects",[]))
        return int(bool(re.search(r"(?:^|\s)声望(?:（|\s|$)",text)) or c["id"] in activated)
    power=stat(3)
    renown=sum(c["flags"][2]*fame(c) for c in bodies if not c["flags"][4])
    eye=stat(1)
    extra=1 if kind=="ability" else value(target,1) if kind=="reveal" else 0
    if kind=="reveal":
        eye-=extra
    draw=6 in now and not s[17] and s[9]>1 and eye<=0<eye+extra
    prize,threshold,mine,theirs=region["stats"][8:12]
    if threshold<=0 or max(mine,theirs)>=threshold:
        return
    def forecast(gap,fameGap):
        return 0 if skips & 4 else claim(mine,theirs,threshold,gap,fameGap)
    before=forecast(power,renown)
    if kind=="shield":
        # Damage allocation, prevention and death triggers are hypotheses only.
        if stat(2)>=0 or -stat(2)<max(1,target["stats"][4]-target["stats"][5]):
            return
        clocks=sum(c["flags"][2] for c in bodies if code(c)=="JC045" and not c["flags"][4])
        before=forecast(power-value(target,3)+clocks,renown-fame(target))
        after=forecast(power,renown)
    elif kind=="ability":
        after=forecast(power,renown+1)
    else:
        after=forecast(power-1+target["stats"][3]+(book.cards.get(k,{}).get("FirstStrikePower",0)
                       if s[3]==1 else 0),renown+fame(target))
    swing=after>before and prize>0
    if not draw and not swing:
        return
    win=swing and after==1 and s[12]+prize>=s[13]
    block=swing and before==-1 and s[27]+prize>=s[28]
    family="finish" if win else "block" if block else "claim" if swing else "draw"
    return dict(family=family,kind=kind,card=code(target),slot=slot,area=area,prize=prize,
                before=before,after=after,draw=bool(draw),eye=eye,power=power,renown=renown,
                backs=sum(c["flags"][4] for c in bodies if c["flags"][2]==-1),
                cost=cost["cost"],turn=s[0],phase=s[1],index=p["Index"],packet=p)


def select(folder,seat,book):
    by=defaultdict(list)
    for p in b.load(folder/"control.json.result"):
        if p["BaseKind"]=="Pass" and p["AltArgs"] and 5<=p["Phase"]<=8:
            by[p["Index"]].append(p)
    options=[]
    for f in frames(folder,seat):
        if f["stack"] or not by.get(f["index"]):
            continue
        b.require(f["state"][4]==1,"priority")
        cards={c["id"]:c for c in f["cards"]}
        # A visible active eye on a face-up XQ029 is evidence, not proof of renown.
        activated={i for i,c in cards.items() if c["flags"][0]==6 and not c["flags"][4]
                   and code(c)=="XQ029" and c["stats"] and c["stats"][1]>0}
        for p in by[f["index"]]:
            b.require(f["state"][:3]==[p["Turn"],p["Phase"],p["Area"]],"trace alignment")
            x=candidate(p,f,cards,book,activated)
            if x:
                options.append(x)
    if options:
        return min(options,key=lambda x:(("finish","block","claim","draw").index(x["family"]),
                    -int(x["draw"]),-x["prize"],x["index"]))


def follow(folder,row):
    # First observable score-zone move, never later submitted information.
    seen=None
    result={}
    for f in frames(folder,row["seat"]):
        if f["index"]<row["index"]:
            continue
        s=f["state"]
        if s[0]>row["turn"]+1:
            break
        area=next((c for c in f["cards"] if c["id"]==row["area"]),None)
        if s[0]==row["turn"] and s[2]==row["slot"] and s[1]==6:
            result.setdefault("handAfter",s[8])
        if area and area["flags"][0]==5:
            result["claimTurn"]=s[0]
            result["owner"]=area["flags"][1]
            break
        if area and area["flags"][0]==-1 and s[0]==row["turn"]:
            seen=area["stats"][10:12]
    result["marks"]=seen
    return result


def run(root,workers):
    cfg=b.load(root/"manifest.json")
    m=w.Match(root,b.engine_path())
    def verify():
        b.require(b.encode(cfg)==b.encode(collector.freeze(m,cfg["seed"],cfg["starts"])) and
                  m.assembly==b.sha(b.DLL.read_bytes()) and m.cards==b.card_data_sha(),"build drift")
    verify()
    out=root/"pivots"
    out.mkdir(exist_ok=False)
    book=ThreatBook()
    selected=[]
    for i,seat,job in w.get_cases(cfg["seed"],cfg["starts"],w.TRAIN,"training"):
        x=select(root/f"{i:04}/base",seat,book)
        if x:
            selected.append(dict(i=i,job=job,seat=seat,**x))
    b.save(out/"selected.json",selected)
    b.save(out/"source.json",dict(tool=b.sha(Path(__file__).read_bytes()),
                                timing=b.sha(Path(__file__).with_name("bot_timing_study.py").read_bytes())))
    def play(x):
        i,seat,job,p=x["i"],x["seat"],x["job"],x["packet"]
        row={k:v for k,v in x.items() if k not in ("job","packet")}
        row.update(seed=job["Seed"],opponent=job["Seats"][2-seat]["Id"])
        try:
            path=root/f"{i:04}/base"
            base=baseline(path,job)
            alt=m.run(f"pivots/{i:04}",job,seat,"timing-alternate",p,timing_trace=True)
            w.check(base,alt,p,"alternate")
            row.update(gain=w.reward(alt["winner"],seat)-w.reward(base["winner"],seat),
                       original=follow(path,x),changed=follow(out/f"{i:04}",x))
        except (ValueError,KeyError,TypeError,OSError,StopIteration) as e:
            row["error"]=repr(e)
        return row
    with ThreadPoolExecutor(workers) as pool:
        results=list(pool.map(play,selected))
    verify()
    b.save(out/"pairs.json",results)
    print(Counter((r["family"],r["kind"],r.get("gain")) for r in results))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--workers",type=int,default=6)
    args=parser.parse_args()
    run(args.root.resolve(),args.workers)
