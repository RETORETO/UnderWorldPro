"""Pre-outcome selection. One legal deviation at most per start, from the acting seat's observations."""
from collections import defaultdict
import json

import bot_batch as b
from bot_covert_threat import code
from bot_district_pivots import candidate, claim
from bot_timing_study import frames, deadline, classify


def option(p, f, cards, book, threats):
    s = f["state"]
    a, z = p["BaseKind"], p["AltKind"]
    if z == "DeployCovert":
        # Do not spend an extra mana without a useful investigation or battle body.
        x = classify(p, f, cards, threats, book)
        if x and not s[34] and x["card"] in ("JC044","JC045","WM015","LC011"):
            return x
        return
    if "Pass" not in (a,z):
        return
    wait = z == "Pass"
    args = p["BaseArgs"] if wait else p["AltArgs"]
    move = a if wait else z
    src = cards.get(args[0])
    if not src:
        return
    k = code(src)
    meta = json.loads(p["Context"])
    info = meta["original" if wait else "other"]
    if not info or info["complex"] or info["targeted"] or not info["fast"]:
        return
    cost = info["cost"]
    if cost is None or not 0 <= cost <= s[5]:
        return
    target = cards.get(args[2]) if len(args)==3 and (move=="PlayCard" or k=="BQ005") else src
    if not target or not target["stats"] or target["flags"][0]!=6:
        return
    area = target["loc"]
    region = cards.get(area)
    if not region or region["flags"][0]!=-1:
        return
    slot = int(region["loc"])
    skips = (meta["skips"] or {}).get(area,0)
    eye, battle, power = [deadline(s,slot,i,skips) for i in (6,7,8)]
    local = threats.get(area,{})
    def tag(name):
        return dict(family=name,card=k,target=code(target),turn=s[0],phase=s[1],slot=slot,
                    mana=s[5],cost=cost,reserve=s[5]-cost,temporary=s[6],
                    threat=local.get("possible",[]),enemyPassed=bool(s[34]),index=p["Index"],packet=p)
    if wait:
        if info["last"] or cost>s[5]-s[6] or s[1] in (3,4) and s[34]:
            return
        if move=="RevealCovert" and eye=="later" and s[1]>=3 and k in ("JC044","JC045","WM015","BH011","LC011","XG001"):
            return tag("wait-reveal")
        if k=="JC006" and eye=="later" and target["flags"][2]==-1 and not target["flags"][5]:
            return tag("wait-bounce")
        if k=="JC078" and battle=="later" and target["flags"][2]==1:
            return tag("wait-shield")
        if k=="BH007" and battle=="later" and move=="ActivateAbility":
            return tag("wait-blade")
        if k=="JZ055" and eye=="later" and s[1]>=5 and target["flags"][2]==-1:
            return tag("wait-unique")
        return
    if s[1]<5 or "now" not in (eye,battle,power):
        return
    if move=="RevealCovert" or k=="JC078":
        pivot = candidate(p,f,cards,book,set())
        if pivot:
            return tag(pivot["family"]+"-"+pivot["kind"])
    if target["flags"][5] or target["flags"][4]:
        return
    if k not in ("BH007","JC006","JC078","JZ055","BQ005"):
        return
    bodies = [c for c in cards.values() if c["loc"]==area and c["flags"][0]==6
              and c["flags"][2] in (1,-1) and not c["flags"][5]]
    def stat(c,i):
        if c["flags"][4] or not c["stats"]:
            return int(i==3)
        bonus = ("","FirstStrikeInvestigation","FirstStrikeStrength","FirstStrikePower")[i]
        return c["stats"][i]+(book.cards.get(code(c),{}).get(bonus,0) if s[3]==c["flags"][2] else 0)
    def gap(i):
        return sum(c["flags"][2]*stat(c,i) for c in bodies)
    if k=="BH007" and move=="ActivateAbility" and battle=="now":
        if gap(2)==-1:
            return tag("save-blade")
        if gap(2)==0 and any(c["flags"][2]==-1 and not c["flags"][4] and c["stats"] and
                             c["stats"][4]-c["stats"][5]==1 for c in bodies):
            return tag("kill-blade")
    if target["flags"][2]==1 and battle=="now" and k in ("JC006","JC078"):
        if -gap(2)>=max(1,target["stats"][4]-target["stats"][5]) and code(target)=="XG001":
            return tag("save-key-"+k)
    if target["flags"][2]!=-1 or k not in ("JC006","JZ055","BQ005"):
        return
    if k=="BQ005" and (move!="ActivateAbility" or len(args)<3):
        return
    prize, threshold, mine, theirs = region["stats"][8:12]
    if power=="now" and threshold>0 and prize>0 and max(mine,theirs)<threshold:
        before = claim(mine,theirs,threshold,gap(3),0)
        after = claim(mine,theirs,threshold,gap(3)+stat(target,3),0)
        if after>before:
            if after==1 and s[12]+prize>=s[13]:
                return tag("finish-answer")
            if before==-1 and s[27]+prize>=s[28]:
                return tag("block-answer")
            return tag("claim-answer")
    if eye=="now" and stat(target,1)>0 and gap(1)<=0<=gap(1)+stat(target,1):
        return tag("eye-answer")
    if battle=="now" and gap(2)<0<=gap(2)+stat(target,2):
        if any(c["flags"][2]==1 and (code(c)=="XG001" or stat(c,1)>0)
               and not c["flags"][4] and c["stats"] and c["stats"][4]-c["stats"][5]<=-gap(2)
               for c in bodies):
            return tag("battle-answer")


def choose(folder, seat, book):
    by = defaultdict(list)
    for p in b.load(folder/"control.json.result"):
        if p["Phase"]<=8 and (p["AltKind"] in ("Pass","DeployCovert") or
                               p["BaseKind"]=="Pass" and p["Phase"]>=5):
            by[p["Index"]].append(p)
    choices = []
    for f in frames(folder,seat):
        if f["stack"] or not by.get(f["index"]):
            continue
        s = f["state"]
        b.require(s[4]==1, "priority")
        cards = {c["id"]:c for c in f["cards"]}
        threats = {}
        for p in by[f["index"]]:
            b.require(s[:3]==[p["Turn"],p["Phase"],p["Area"]], "alignment")
            x = option(p,f,cards,book,threats)
            if not x:
                continue
            meta = json.loads(p["Context"])
            area = (meta["other"] or meta["original"])["area"]
            if any(c["loc"]==area and c["flags"][0]==6 and c["flags"][2]==-1 and
                   c["flags"][4] for c in cards.values()):
                if area not in threats:
                    threats[area] = book.forecast(f,area)
                x["threat"] = threats[area]["possible"]
            choices.append(x)
    def rank(x):
        name = x["family"]
        tier = (0 if name.startswith(("finish-","block-")) else
                1 if name.startswith("save-key") else
                2 if name.startswith(("claim-","draw-","eye-","battle-")) else
                3 if name in ("kill-blade","save-blade") else
                4 if name.startswith("wait-") else 5)
        return tier, -int(bool(x.get("threat"))), x["index"], x["cost"]
    if choices:
        best = min(choices,key=rank)
        best["available"] = sorted({x["family"] for x in choices})
        return best
