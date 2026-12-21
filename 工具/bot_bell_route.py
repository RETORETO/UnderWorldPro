"""Bell decision replay on the old training cohort and independent whole-game policy gate."""
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import os
import bot_batch as b
import bot_win_train as w
import bot_timing_collect as collector
from bot_cross_starts import game
from bot_district_batch import checked
from bot_eye_policy import audit
from bot_timing_study import baseline
from bot_district_summary import sign_p
from bot_pivot_results import interval

DECK = "red-black-bell"


def schedule(slot,retry):
    seat,job=game(DECK,slot,evaluate=True)
    job["Seed"]=96040000+800*retry+slot
    return seat,job


def replay(m,old,r):
    seed,seat=r["seed"],r["seat"]
    folder=old/str(seed)
    job=b.load(folder/"base/input.json")
    p=b.load(folder/"plan/control.json")["Target"]
    row=dict(seed=seed,card=r["card"],phase=r["phase"],seat=seat)
    try:
        base=baseline(folder/"base",job)
        free=baseline(folder/"free",job)
        b.require([base["reportSha"],free["reportSha"]]==r["hashes"][:2] and
                  job["Seed"]==seed and job["Purpose"]=="training","source drift")
        trial=audit(checked(m,"training/"+str(seed),job,seat,"timing-route-replay",p),seat,base)
        b.require(trial["packets"][0]==dict(p,Selected=True),"checkpoint drift")
        steps=trial["packets"][1:]
        b.require(all(x["Turn"]==p["Turn"] and x["Index"]>p["Index"] for x in steps),"plan overrun")
        if steps:
            first=next(((x,y) for x,y in zip(free["actions"],trial["actions"]) if x!=y),None)
            z=steps[0]
            b.require(first and w.accepted(first[0],seat,z["BaseKind"],z["BaseArgs"]) and
                      w.accepted(first[1],seat,z["AltKind"],z["AltArgs"]),"continuation drift")
        else:
            b.require(all(trial[k]==free[k] for k in ("winner","actionHash","decisionHash")),"control drift")
        moves=b.load(Path(trial["path"]))["ActionDecisions"][p["Index"]+1:]
        moves=[a for a in moves if a["Seat"]==seat and a["Turn"]==r["turn"]]
        flip=next((a for a in moves if a["SelectedKind"]=="RevealCovert" and
                   a["SelectedArguments"]==[p["AltArgs"][0]]),None)
        row.update(base=r["base"],free=r["free"],prior=r["plan"],candidate=w.reward(trial["winner"],seat),
                   when="hidden" if not flip else "combat" if 5<=flip["Phase"]<=8 else "other",
                   asset=any(a["SelectedKind"]=="EstablishAsset" for a in moves),
                   interventions=[a["Family"] for a in steps],report=trial["reportSha"])
    except (ValueError,IndexError,TypeError,OSError,KeyError) as e:
        row["error"]=repr(e)
    return row


def pair(m,i):
    invalid=[]
    for retry in range(3):
        seat,job=schedule(i,retry)
        name="gate/"+str(job["Seed"])
        try:
            base=checked(m,name+"/base",job,seat,"off")
            alt=audit(checked(m,name+"/candidate",job,seat,"timing-route"),seat,base)
            return dict(slot=i,seed=job["Seed"],held=i>=600,seat=seat,first=job["FirstPlayer"]==seat,
                        opponent=job["Seats"][2-seat]["Id"],base=w.reward(base["winner"],seat),
                        candidate=w.reward(alt["winner"],seat),invalid=invalid,
                        interventions=[p["Family"] for p in alt["packets"]],
                        hashes=[base["reportSha"],alt["reportSha"]])
        except (ValueError,IndexError,TypeError,OSError,KeyError) as e:
            invalid.append(dict(seed=job["Seed"],error=repr(e)))
    raise ValueError(invalid)


def compare(rows,key="base"):
    up=sum(r["candidate"]>r[key] for r in rows)
    down=sum(r["candidate"]<r[key] for r in rows)
    return dict(n=len(rows),base=sum(r[key] for r in rows),new=sum(r["candidate"] for r in rows),
                changed=sum(bool(r["interventions"]) for r in rows),up=up,down=down,p=sign_p(up,down),
                actions=dict(Counter(k for r in rows for k in set(r["interventions"]))))


def run(old,out,workers):
    out.mkdir(parents=True,exist_ok=True)
    os.environ["UW_TIMING_REPORT_DIR"]=str(out/"reports")
    m=w.Match(out,b.engine_path())
    source=b.load(old/"triples.json")
    prev=b.load(old/"manifest.json")["build"]
    b.require(len({r["seed"] for r in source})==len(source)==1295 and prev["decks"]==m.decks
              and prev["cards"]==m.cards,"source mismatch")
    frozen=out/"manifest.json"
    def freeze():
        config=collector.freeze(w.Match(out,m.engine),96040000,800)
        config.update(opponents=sorted({schedule(i,0)[1]["Seats"][2-schedule(i,0)[0]]["Id"] for i in range(600)}),
                      held=w.HELD,unused=[],cohort=b.sha(b.encode(source)),tool=b.sha(Path(__file__).read_bytes()),
                      jobs=[[schedule(i,j) for j in range(3)] for i in range(800)])
        return config
    if not frozen.exists():
        b.save(frozen,freeze())
    def verify():
        b.require(b.encode(b.load(frozen))==b.encode(freeze()),"experiment drift")
    verify()

    with ThreadPoolExecutor(workers) as pool:
        training=[]
        for i in range(0,len(source),100):
            rows=list(pool.map(lambda r:replay(m,old,r),source[i:i+100]))
            verify()
            training.extend(rows)
            errors=Counter(x["error"] for x in rows if "error" in x)
            print("training",len(training),errors,flush=True)
            b.require(sum(errors.values())<8,"replay errors")
        b.save(out/"excluded.json",[x for x in training if "error" in x])
        valid=[r for r in training if "error" not in r]
        b.save(out/"training.json",valid)
        b.save(out/"diagnostic.json",{k:compare(valid,k) for k in ("base","free","prior")})
        pairs=[]
        for i in range(0,800,50):
            pairs.extend(pool.map(lambda slot:pair(m,slot),range(i,i+50)))
            verify()
            b.save(out/"progress.json",pairs)
            print("gate",len(pairs),sum(len(r["invalid"]) for r in pairs),flush=True)
    b.require(len({r["seed"] for r in pairs})==800,"seed collision")
    b.save(out/"pairs.json",pairs)
    report=dict(full=compare(pairs),interval=interval(pairs))
    for k in ("held","opponent","first","seat"):
        report[k]={str(t):compare([x for x in pairs if x[k]==t]) for t in sorted({x[k] for x in pairs})}
    b.save(out/"summary.json",report)
    print(report["full"])


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("old",type=Path)
    p.add_argument("out",type=Path)
    p.add_argument("--workers",type=int,default=10)
    a=p.parse_args()
    run(a.old.resolve(),a.out.resolve(),a.workers)
