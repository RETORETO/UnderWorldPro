"""Frozen Bell comparison: formal, route, chain. Unselected veto receipts are diagnostic only."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
import os
from pathlib import Path
import bot_batch as b
import bot_win_train as w
import bot_timing_collect as collector
from bot_bell_route import schedule, compare
from bot_district_batch import checked
from bot_eye_policy import audit
from bot_pivot_results import interval


def case(slot,retry,start):
    seat,job=schedule(slot,retry)
    job["Seed"]=start+800*retry+slot
    return seat,job


def one(m,i,start):
    failures=[]
    for retry in range(3):
        seat,job=case(i,retry,start)
        name=str(job["Seed"])
        try:
            base=checked(m,name+"/base",job,seat,"off")
            route=audit(checked(m,name+"/route",job,seat,"timing-route"),seat,base)
            chain=checked(m,name+"/chain",job,seat,"timing-chain")
            blocked=[x for x in chain["packets"] if not x["Selected"]]
            chain["packets"]=[x for x in chain["packets"] if x["Selected"]]
            audit(chain,seat,base)
            decisions=b.load(Path(chain["path"]))["ActionDecisions"]
            for x in blocked:
                d=decisions[x["Index"]]
                b.require(x["Family"].startswith("chain-") and d["Seat"]==seat and
                          x["BaseKind"]==d["SelectedKind"]=="PlayCard" and
                          x["BaseArgs"]==d["SelectedArguments"]==x["AltArgs"] and
                          x["AltKind"]=="DeployCovert","veto receipt mismatch")
            if blocked:
                x=blocked[0]
                previous=next((z for z in route["packets"] if z["Index"]==x["Index"]),None)
                b.require(previous and all(previous[k]==x[k] for k in
                          ("State","CandidateSet","Original","Pick","Turn","Phase","Area")),"checkpoint mismatch")
                first=next(((a,c) for a,c in zip(route["actions"],chain["actions"]) if a!=c),None)
                b.require(first and w.accepted(first[0],seat,x["AltKind"],x["AltArgs"]) and
                          w.accepted(first[1],seat,x["BaseKind"],x["BaseArgs"]),"veto prefix mismatch")
            else:
                b.require(all(chain[k]==route[k] for k in ("winner","actionHash","decisionHash")),"neutral drift")
            return dict(slot=i,seed=job["Seed"],held=i>=600,seat=seat,first=seat==job["FirstPlayer"],
                        opponent=job["Seats"][2-seat]["Id"],invalid=failures,
                        base=w.reward(base["winner"],seat),route=w.reward(route["winner"],seat),
                        candidate=w.reward(chain["winner"],seat),interventions=[x["Family"] for x in blocked],
                        active=[x["Family"] for x in chain["packets"]],
                        hashes=[z["reportSha"] for z in (base,route,chain)])
        except (ValueError,IndexError,KeyError,TypeError,OSError) as e:
            failures.append(dict(seed=job["Seed"],error=repr(e)))
            if "mismatch" in str(e) or "drift" in str(e):
                raise
    raise ValueError(failures)


def stats(rows):
    return dict(formal=compare([dict(x,interventions=x["active"]) for x in rows]),
                prior=compare(rows,"route"),firstVeto={k:compare([x for x in rows if x["interventions"][:1]==[k]],"route")
                for k in sorted({x["interventions"][0] for x in rows if x["interventions"]})})


def run(root,workers,start):
    root.mkdir(exist_ok=True,parents=True)
    os.environ["UW_TIMING_REPORT_DIR"]=str(root/"reports")
    m=w.Match(root,b.engine_path())
    def freeze():
        cfg=collector.freeze(w.Match(root,m.engine),start,800)
        cfg.update(opponents=sorted({case(i,0,start)[1]["Seats"][2-case(i,0,start)[0]]["Id"] for i in range(20)}),
                   held=w.HELD,unused=[],script=b.sha(Path(__file__).read_bytes()),
                   jobs=[[case(i,j,start) for j in range(3)] for i in range(800)])
        return cfg
    file=root/"manifest.json"
    if not file.exists():
        b.save(file,freeze())
    def verify():
        b.require(b.encode(freeze())==b.encode(b.load(file)),"batch drift")
    verify()
    rows=[]
    with ThreadPoolExecutor(workers) as pool:
        for n in range(0,800,50):
            rows.extend(pool.map(lambda i:one(m,i,start),range(n,n+50)))
            verify()
            b.save(root/"progress.json",rows)
            print(len(rows),sum(len(x["invalid"]) for x in rows),flush=True)
    b.require(len({x["seed"] for x in rows})==800,"duplicate")
    b.save(root/"triples.json",rows)
    result=dict(full=stats(rows),formalInterval=interval(rows),
                priorInterval=interval([dict(x,base=x["route"]) for x in rows]))
    for key in ("held","opponent","first","seat"):
        result[key]={str(k):stats([r for r in rows if r[key]==k]) for k in sorted({x[key] for x in rows})}
    b.save(root/"summary.json",result)
    print(result["full"])


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out",type=Path)
    parser.add_argument("--workers",type=int,default=10)
    parser.add_argument("--seed",type=int,default=97060000)
    args=parser.parse_args()
    run(args.out.resolve(),args.workers,args.seed)
