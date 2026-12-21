"""Bell plan trial. Reproduce both controls, then evaluate one continued plan per game."""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import os
from pathlib import Path
import bot_batch as b
import bot_win_train as w
import bot_eye_policy as policy
import bot_timing_collect as collector
from bot_district_batch import checked
from bot_district_summary import sign_p


def compare(rows,key):
    diff = [r["plan"]-r[key] for r in rows]
    up,down = sum(x>0 for x in diff),sum(x<0 for x in diff)
    return dict(n=len(rows),up=up,down=down,net=sum(diff),signP=sign_p(up,down))


def summary(rows):
    return dict(n=len(rows),wins={k:sum(r[k] for r in rows) for k in ("base","free","plan")},
                vsBase=compare(rows,"base"),vsFree=compare(rows,"free"),
                changed=sum(bool(r["steps"]) for r in rows),
                stages=dict(Counter(r["when"] for r in rows)))


def run(src,out,workers,last_card=None,flip_only=False):
    deck="red-black-bell"
    out.mkdir(parents=True,exist_ok=True)
    os.environ["UW_TIMING_REPORT_DIR"]=str(out/"reports")
    m=w.Match(out,b.engine_path())
    old=b.load(src/"run.json")
    b.require(old["cards"]==m.cards and old["decks"]==m.decks,"cards or decks changed")
    cases=[r for r in b.load(src/"labels.json") if r["deck"]==deck and r["family"]=="conceal"]
    b.require(len(cases)==len({r["seed"] for r in cases})==1296,"wrong cohort")
    mode="timing-reserve"
    if flip_only:
        mode="timing-flip-only"
        cases=[r for r in cases if r["later"]=="same-window"]
        b.require(len(cases)==459,"early reveal cohort")
    if last_card:
        mode="timing-last-card"
        seeds={r["seed"] for r in b.load(last_card/"before.json") if r["empty"]}
        cases=[r for r in cases if r["seed"] in seeds]
        b.require(len(cases)==124,"last card cohort")
    for r in cases:
        folder=src/deck/str(r["seed"])
        r["target"]=b.load(folder/"branch/control.json")["Target"]
        r["job"]=b.load(folder/"base/input.json")
        b.require(r["job"]==b.load(folder/"branch/input.json") and r["job"]["Seed"]==r["seed"]
                  and r["job"]["Purpose"]=="training" and r["opponent"] not in w.HELD,"bad source")
    manifest=out/"manifest.json"
    cfg=dict(mode=mode,cohort=b.sha(b.encode(cases)),build=collector.freeze(m,94020000,len(cases)),
             matchups=sorted({r["opponent"] for r in cases}),tool=b.sha(Path(__file__).read_bytes()))
    if not manifest.exists():
        b.save(manifest,cfg)
    def verify():
        b.require(b.encode(b.load(manifest))==b.encode(cfg) and b.sha(b.DLL.read_bytes())==m.assembly and
                  m.cards==b.card_data_sha() and m.decks==w.Match(out,m.engine).decks and
                  cfg["tool"]==b.sha(Path(__file__).read_bytes()),"changed build or experiment")
    verify()
    def one(r):
        name=str(r["seed"])
        seat,job,p=r["seat"],r["job"],r["target"]
        row={k:r[k] for k in ("seed","seat","first","opponent","card","phase","turn","mana","cost","later")}
        try:
            base=checked(m,name+"/base",job,seat,"off")
            free=checked(m,name+"/free",job,seat,"timing-alternate",p)
            w.check(base,free,p,"alternate")
            for result,sub in ((base,"base"),(free,"branch")):
                previous=b.load(src/deck/name/sub/"receipt.json")
                b.require(all(previous[k]==result[k] for k in ("winner","actionHash","decisionHash")),"old control drift")
            plan=checked(m,name+"/plan",job,seat,mode,p)
            policy.audit(plan,seat,base)
            b.require(plan["packets"] and plan["packets"][0]==dict(p,Selected=True),"start mismatch")
            steps=plan["packets"][1:]
            b.require(all(a["Turn"]==p["Turn"] and a["Index"]>p["Index"] and
                          a["Family"].startswith("reserve-") for a in steps),"plan scope")
            if steps:
                a=steps[0]
                first=next(((x,y) for x,y in zip(free["actions"],plan["actions"]) if x!=y),None)
                b.require(first and w.accepted(first[0],seat,a["BaseKind"],a["BaseArgs"]) and
                          w.accepted(first[1],seat,a["AltKind"],a["AltArgs"]),"continuation mismatch")
            else:
                b.require(all(plan[k]==free[k] for k in ("winner","actionHash","decisionHash")),"neutral drift")
            moves=b.load(Path(plan["path"]))["ActionDecisions"]
            flip=next((a for a in moves[p["Index"]+1:] if a["Seat"]==seat and a["Turn"]==p["Turn"] and
                       a["SelectedKind"]=="RevealCovert" and a["SelectedArguments"]==[p["AltArgs"][0]]),None)
            row.update(when="hidden" if not flip else "combat" if 5<=flip["Phase"]<=8 else "other",
                       steps=[a["Family"] for a in steps],
                       hashes=[a["reportSha"] for a in (base,free,plan)],
                       base=w.reward(base["winner"],seat),free=w.reward(free["winner"],seat),
                       plan=w.reward(plan["winner"],seat))
        except (ValueError,TypeError,KeyError,OSError,IndexError) as err:
            row["error"]=repr(err)
        return row
    rows=[]
    with ThreadPoolExecutor(workers) as pool:
        for n in range(0,len(cases),72):
            verify()
            part=list(pool.map(one,cases[n:n+72]))
            rows.extend(part)
            b.save(out/f"block-{n:04}.json",part)
            errors=Counter(r["error"] for r in part if "error" in r)
            print(n,len(part),errors,flush=True)
            b.require(sum(errors.values())<12,"too many invalid triples")
    verify()
    valid=[r for r in rows if "error" not in r]
    report=dict(all=summary(valid))
    for key in ("card","phase","first","opponent","later","when"):
        report[key]={str(v):summary([x for x in valid if x[key]==v]) for v in sorted({x[key] for x in valid})}
    b.save(out/"excluded.json",[r for r in rows if "error" in r])
    b.save(out/"triples.json",valid)
    b.save(out/"summary.json",report)
    print(report["all"])


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source",type=Path)
    parser.add_argument("output",type=Path)
    parser.add_argument("--workers",type=int,default=10)
    group=parser.add_mutually_exclusive_group()
    group.add_argument("--last-card",type=Path)
    group.add_argument("--flip-only",action="store_true")
    args=parser.parse_args()
    run(args.source.resolve(),args.output.resolve(),args.workers,args.last_card,args.flip_only)
