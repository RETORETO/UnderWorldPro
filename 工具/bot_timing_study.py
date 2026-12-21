"""Select timing branches using only the acting player's current and past observations."""
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import gzip
import json

import bot_timing_collect as collector
import bot_win_train as w
import bot_batch as b
from bot_covert_threat import ThreatBook, code


def frames(folder, seat):
    with gzip.open(next(folder.glob("*.jsonl.gz"))) as stream:
        for line in stream:
            f = json.loads(line)
            if f["seat"] == seat and not f["choice"]:
                yield f


def deadline(state, slot, contest, skips):
    # Phases 6,7,8 describe *completed* contests. A skipped earlier
    # contest must not be counted as another chance to act.
    phase, here = state[1:3]
    if skips & (1 << (contest-6)) or phase > 8:
        return "closed"
    if phase < 5 or not slot:
        return "later"
    if phase >= 6 and (here > slot or here == slot and phase >= contest):
        return "closed"
    for i in range(contest-1, 5, -1):
        if not skips & (1 << (i-6)):
            return "now" if here == slot and phase == i else "later"
    return "now" if (slot == 1 and phase == 5 or here == slot-1 and phase == 8) else "later"


def classify(p, frame, cards, threats, book):
    state = frame["state"]
    t, phase = state[:2]
    a, z = p["BaseKind"], p["AltKind"]
    early = a == "Pass"
    meta = json.loads(p["Context"])
    action = meta["other" if early else "original"]
    args = p["AltArgs" if early else "BaseArgs"]
    src = cards.get(args[0])
    if not src or not action or action["cost"] is None or action["cost"] < 0 or action["complex"]:
        return
    k = code(src)
    data = book.cards.get(k)
    if not data:
        return
    area = action["area"]
    region = cards.get(area)
    slot = int(region["loc"]) if region and region["flags"][0] == -1 else 0
    skipped = (meta["skips"] or {}).get(area, 0)
    local = threats.get(area, {})
    threat = local.get("possible", [])
    cost = action["cost"]
    permanent = state[5]-state[6]
    kind = z if early else a
    immediate = action["targeted"] or bool(frame["stack"])
    risk = 2*bool(local) + int(local.get("age",0)>0) + 2*("地区清场" in threat)
    family = None
    if z == "DeployCovert":
        # A forecast only. Server must quote the actual reveal later.
        deploy = meta["other"]["cost"]
        if deploy is None or cost != data["Cost"] or state[5]-deploy < cost or immediate:
            return
        if permanent-max(0,deploy-state[6]) < cost:
            return
        if state[3] == 1 and state[14] > 0 and state[5]-deploy-cost < 1:
            return
        family = "conceal"
    elif a == "RevealCovert" and z == "PlayCard":
        answer = meta["other"]
        spell = cards.get(p["AltArgs"][0])
        # Restrict the experiment to actual spot removal. Legal enemy targets
        # also include protection spells. Action-only removal is useful now.
        if (immediate or not spell or answer["complex"] or answer["cost"] is None
                or not 0 <= answer["cost"] <= state[5] or len(p["AltArgs"]) != 3):
            return
        text = "".join(book.cards.get(code(spell), {}).get("Effects", []))
        if not any(word in text for word in ("消灭目标角色", "目标角色洗入", "目标角色移回")):
            return
        target = cards.get(p["AltArgs"][-1])
        if not target or target["loc"] != area or target["flags"][2] != -1:
            return
        family = "answer-over-reveal"
    elif not action["fast"]:
        return
    elif early:
        if k == "XG022" and (state[9] == 0 or sum(code(c) == "JC078" and c["flags"][1] == 1
                                                        for c in cards.values()) >= 3):
            return
        if action["last"]:
            family = "last-use"
        elif immediate or action["targeted"]:
            return
        elif phase == 9 and k == "LC013" and state[8] < state[11] and state[9] > 2 and not state[17]:
            family = "end-draw"
        elif phase == 9 and kind == "ActivateAbility" and k == "XG022" and state[8] < state[11]:
            family = "end-use"
        elif kind == "RevealCovert" and phase in (3,4) and local:
            family = "early-reveal"
        elif kind == "PlayCard" and phase in (3,4) and len(args)==3 and "防止" in str(data["Effects"]):
            target = cards.get(args[2])
            if not target or target["flags"][2] != 1 or not slot:
                return
            family = "early-shield"
    elif not immediate and not action["last"] and phase <= 8 and permanent >= cost:
        contest = 7 if kind == "PlayCard" and "防止" in str(data["Effects"]) else 6
        if deadline(state,slot,contest,skipped) != "later":
            return
        if kind == "RevealCovert":
            family = "wait-reveal"
        elif kind == "ActivateAbility":
            family = "wait-ability"
        elif kind == "PlayCard":
            family = "wait-spell"
    if not family:
        return
    return dict(family=family, card=k, cost=cost, mana=state[5], temporary=state[6],
                risk=risk, age=local.get("age"), threat=threat, priority=state[3],
                phase=phase, turn=t, index=p["Index"], packet=p)


def opportunities(folder, seat, book, focused=False):
    by_index = defaultdict(list)
    for p in b.load(folder/"control.json.result"):
        by_index[p["Index"]].append(p)
    previous = {}
    history = []
    held = set()
    deployed = {}
    for f in frames(folder,seat):
        state = f["state"]
        cards = {c["id"]:c for c in f["cards"]}
        backs = {i:previous.get(i,state[0]) for i,c in cards.items()
                 if c["flags"][0]==6 and c["flags"][2]==-1 and c["flags"][4]}
        for i in previous.keys()-backs.keys():
            c = cards.get(i)
            if c and c["flags"][0] in (6,7) and c["flags"][2]==-1 and not any(c["flags"][3:5]):
                history.append(code(c))
        previous = backs
        if focused:
            for uid in held:
                if uid in cards and cards[uid]["flags"][0] == 6 and cards[uid]["flags"][4]:
                    deployed[uid] = state[0]
            held = {uid for uid,c in cards.items() if c["flags"][0] == 0 and c["flags"][1] == 1}
        if not by_index.get(f["index"]):
            continue
        b.require(state[4] == 1, "out of priority")
        threats = {}
        for i,turn in backs.items():
            area = cards[i]["loc"]
            if area not in threats:
                threats[area] = book.forecast(f,area,history)
            threats[area]["age"] = max(threats[area].get("age",0),state[0]-turn)
        for p in by_index[f["index"]]:
            b.require([p["Turn"],p["Phase"],p["Area"]] == state[:3], "trace misalignment")
            item = classify(p,f,cards,threats,book)
            if item and focused:
                uid = (p["BaseArgs"] or p["AltArgs"])[0]
                item.update(fresh=deployed.get(uid)==state[0], enemyPassed=bool(state[34]),
                            enemyMana=state[20], shieldHeld=any(code(cards[i])=="JC078" for i in held),
                            angelHeld=any(code(cards[i])=="JC081" for i in held),
                            hand=state[8], handLimit=state[11])
                if not focus(item):
                    continue
            if item:
                yield item


def focus(x):
    # Priorities fixed before outcome review. Never deliberately spend mana
    # on a post-investigation eye whose optional graveyard target is unknown.
    family = x["family"]
    if family in ("last-use", "end-use"):
        return x["card"] == "XG022" and x["hand"] < x["handLimit"]
    if family in ("answer-over-reveal", "end-draw"):
        return True
    if family == "wait-reveal":
        return x["fresh"] or x["phase"] in (3,4,5) or x["age"] is not None
    if family in ("wait-ability","wait-spell"):
        return x["cost"] > 0 and x["card"] in ("XQ029","JC078","LC013") and 3 <= x["phase"] <= 8
    return False


def focus_rank(x):
    family = x["family"]
    if family in ("last-use","end-use","end-draw","answer-over-reveal"):
        tier = 0
    elif family == "wait-reveal" and (x["fresh"] or x["phase"] in (3,4)):
        tier = 1
    elif x["card"] == "JC078" or (x["shieldHeld"] and x["mana"] == x["cost"]):
        tier = 2
    else:
        tier = 3
    return (tier, x["enemyPassed"], -x["risk"], -int(x["enemyMana"]>0), x["index"])

def choose(cases, out, book, focused=False):
    # Commit the selection before opening any outcome. One change per independent seed.
    counts = Counter()
    rows = []
    for i,seat,job in cases:
        options = list(opportunities(out/f"{i:04}/base",seat,book,focused))
        if not options:
            continue
        def rank(x):
            return counts[x["family"]], -x["risk"], abs(x["phase"]-4), x["index"]
        row = min(options,key=focus_rank if focused else rank)
        counts[row["family"]] += 1
        rows.append(dict(i=i,seat=seat,job=job,**row))
    return rows


def baseline(folder, job):
    meta = b.load(folder/"receipt.json")
    path = Path(meta["path"])
    b.require(meta["reportSha"] == b.sha(path.read_bytes()) and b.load(folder/"input.json")==job, "baseline drift")
    return dict(**meta,actions=b.load(path)["Actions"])


def after(row, root, result):
    p = row["packet"]
    # If base passes, observe what that original wait led to; otherwise the alternate waits.
    src = (p["BaseArgs"] or p["AltArgs"])[0]
    focus = "RevealCovert" if row["family"] == "conceal" else (
        p["AltKind"] if p["BaseKind"] == "Pass" else p["BaseKind"])
    report = b.load(Path(result["path"]))
    later = [(n,a) for n,a in enumerate(report["ActionDecisions"])
             if n>row["index"] and a["Seat"]==row["seat"] and a["Turn"]==row["turn"]]
    same = next(((i,a) for i,a in later if a["SelectedKind"]==focus and
                 a["SelectedArguments"] and a["SelectedArguments"][0]==src),None)
    if same:
        return "later-window" if (same[1]["Phase"],same[1]["AreaSlot"])!=(p["Phase"],p["Area"]) else "same-window"
    if not later:
        return "no-more-window"
    if focus in ("ActivateAbility","RevealCovert"):
        for f in frames(root,row["seat"]):
            if f["index"]<=row["index"] or f["state"][0]!=row["turn"]:
                continue
            if not any(c["id"]==src and c["flags"][0] in (6,8,3) for c in f["cards"]):
                return "left-field"
    return "not-used"


def run(out, workers, focused=False):
    cfg = b.load(out/"manifest.json")
    m = w.Match(out,b.engine_path())
    def verify():
        b.require(b.encode(cfg)==b.encode(collector.freeze(m,cfg["seed"],cfg["starts"])) and
                  b.sha(b.DLL.read_bytes())==m.assembly and b.card_data_sha()==m.cards,"changed build")
    verify()
    cases = w.get_cases(cfg["seed"],cfg["starts"],w.TRAIN,"training")
    selected = choose(cases,out,ThreatBook(),focused)
    trial = out/"timing"
    trial.mkdir(exist_ok=False)
    b.save(trial/"selected.json",selected)
    b.save(trial/"source.json",dict(tool=b.sha(Path(__file__).read_bytes()),focused=focused))
    def one(x):
        i,seat,job,p = x["i"],x["seat"],x["job"],x["packet"]
        root = out/f"{i:04}/base"
        item = {k:v for k,v in x.items() if k not in ("job","packet")}
        item.update(seed=job["Seed"],opponent=job["Seats"][2-seat]["Id"])
        try:
            base = baseline(root,job)
            folder=f"timing/{i:04}"
            alt = m.run(folder,job,seat,"timing-alternate",p,timing_trace=True)
            w.check(base,alt,p,"alternate")
            first=next(n for n,(a,z) in enumerate(zip(base["actions"],alt["actions"])) if a!=z)
            later = after(x,root,base) if p["BaseKind"]=="Pass" else after(x,out/folder,alt)
            gain=w.reward(alt["winner"],seat)-w.reward(base["winner"],seat)
            return dict(**item,later=later,gain=gain,base=base["winner"],alt=alt["winner"],
                        prefix=b.sha(b.encode(base["actions"][:first])),first=first,
                        waitGain=(-gain if x["family"].startswith("early-") else gain
                                  if x["family"].startswith("wait-") or x["family"]=="conceal" else None))
        except (ValueError,KeyError,TypeError,OSError,StopIteration) as e:
            return dict(**item,error=str(e))
    results=[]
    with ThreadPoolExecutor(workers) as pool:
        for r in pool.map(one,selected):
            results.append(r)
            print(r["seed"],r["family"],r.get("error","verified"),flush=True)
    verify()
    b.save(trial/"pairs.json",results)
    valid=[r for r in results if "error" not in r]
    summary={k:{**w.summarize([r for r in valid if r["family"]==k]),
                "later":dict(Counter(r["later"] for r in valid if r["family"]==k))}
             for k in sorted({r["family"] for r in results})}
    b.save(trial/"summary.json",dict(valid=len(valid),invalid=len(results)-len(valid),groups=summary))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out",type=Path)
    parser.add_argument("--workers",type=int,default=5)
    parser.add_argument("--focused", action="store_true")
    args=parser.parse_args()
    run(args.out.resolve(),args.workers,args.focused)

