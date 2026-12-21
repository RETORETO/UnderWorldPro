"""Resumable player-PvP district pilot. Existing receipts are verified before reuse."""
from concurrent.futures import ThreadPoolExecutor, as_completed
from collections import Counter
from pathlib import Path
import argparse
import os
import shutil
import time

import bot_batch as b
import bot_timing_collect as collector
import bot_win_train as w
import bot_district_pivots as pivots
import bot_district_review as review
from bot_timing_study import baseline, ThreatBook


def checked(match, name, job, seat, mode, packet=None):
    folder=match.out/name
    control=dict(Mode=mode,Seat=seat,Target=packet,Weights=None)
    if (folder/"receipt.json").exists():
        b.require(b.load(folder/"control.json")==control,"replay config changed")
        result=baseline(folder,job)
        result["packets"]=b.load(folder/"control.json.result") if mode!="off" else []
        return result
    if folder.exists():
        # Preserve incomplete or rejected attempts for debugging.
        folder.rename(folder.with_name(folder.name+"-incomplete-"+str(time.time_ns())))
    result=match.run(name,job,seat,mode,packet,timing_trace=True)
    b.require("error" not in result,str(result.get("error")))
    return result


def collect_one(match,case,neutral):
    i,seat,job=case
    folder=f"{i:04}/"
    base=checked(match,folder+"base",job,seat,"timing-collect")
    if neutral and i<4:
        off=checked(match,folder+"off",job,seat,"off")
        b.require(all(base[k]==off[k] for k in ("winner","actionHash","decisionHash")),"neutral drift")
        if base["packets"]:
            target=base["packets"][0]
            same=checked(match,folder+"same",job,seat,"timing-same",target)
            w.check(base,same,target,"same")


def branch(match,x):
    i,seat,job,p=x["i"],x["seat"],x["job"],x["packet"]
    path=match.out/f"{i:04}/base"
    base=baseline(path,job)
    folder=f"pivots/{i:04}"
    alt=checked(match,folder,job,seat,"timing-alternate",p)
    w.check(base,alt,p,"alternate")
    row={k:v for k,v in x.items() if k not in ("job","packet")}
    row.update(seed=job["Seed"],opponent=job["Seats"][2-seat]["Id"],
               gain=w.reward(alt["winner"],seat)-w.reward(base["winner"],seat),
               original=pivots.follow(path,x),changed=pivots.follow(match.out/folder,x))
    return row


def summarize(rows,invalid,starts):
    by={}
    for k in sorted(set((r["family"],r["kind"]) for r in rows)):
        group=[r for r in rows if (r["family"],r["kind"])==k]
        by["/".join(k)]=dict(n=len(group),up=sum(r["gain"]>0 for r in group),
            down=sum(r["gain"]<0 for r in group),net=sum(r["gain"] for r in group),
            extraHand=sum(r["handDelta"] is not None and r["handDelta"]>0 for r in group),
            changedMarks=sum(r["marks"][0]!=r["marks"][1] for r in group))
    b.require(len({r["seed"] for r in rows})==len(rows),"duplicate seed")
    return dict(starts=starts,valid=len(rows),excluded=len(invalid),groups=by)


def run(root,seed,blocks,workers):
    root.mkdir(parents=True,exist_ok=True)
    os.environ["UW_TIMING_REPORT_DIR"]=str(root/"reports")
    cfgpath=root/"run.json"
    engine=b.engine_path()
    master=w.Match(root,engine)
    def freeze():
        return dict(**collector.freeze(master,seed,blocks*100),scripts={
            p.name:b.sha(p.read_bytes()) for p in [Path(__file__),Path(pivots.__file__),Path(review.__file__),
            Path(b.__file__),Path(__file__).with_name("bot_timing_study.py")]})
    cfg=freeze()
    def verify():
        b.require(b.encode(cfg)==b.encode(freeze()) and b.sha(b.DLL.read_bytes())==master.assembly
                  and b.card_data_sha()==master.cards and master.decks==w.Match(root,engine).decks,
                  "changed build, decks or code")
    if cfgpath.exists():
        b.require(b.encode(cfg)==b.encode(b.load(cfgpath)),"experiment drift")
    else:
        b.save(cfgpath,cfg)
    book=ThreatBook()
    rows=[]
    invalid=[]
    for number in range(blocks):
        folder=root/f"{number:02}"
        folder.mkdir(exist_ok=True)
        trial=folder/"pivots"
        if (folder/"complete.json").exists():
            rows.extend(b.load(trial/"review.json"))
            invalid.extend(b.load(trial/"excluded.json"))
            continue
        verify()
        b.require(shutil.disk_usage(root).free>3*1024**3,"low disk")
        m=w.Match(folder,engine)
        start=seed+100*number
        manifest=collector.freeze(m,start,100)
        if (folder/"manifest.json").exists():
            b.require(b.encode(b.load(folder/"manifest.json"))==b.encode(manifest),"block drift")
        else:
            b.save(folder/"manifest.json",manifest)
        cases=w.get_cases(start,100,w.TRAIN,"training")
        errors=[]
        good=set()
        with ThreadPoolExecutor(workers) as pool:
            jobs={pool.submit(collect_one,m,case,number==0):case for case in cases}
            for future in as_completed(jobs):
                i,seat,job=jobs[future]
                try:
                    future.result()
                    good.add(i)
                except ValueError as err:
                    if number==0 and i<4 or "drift" in str(err):
                        raise
                    errors.append(dict(seed=job["Seed"],stage="base",error=str(err)))
                done=len(good)+len(errors)
                if done%10==0:
                    print("bases",100*number+done,"block errors",len(errors),flush=True)
            verify()
            b.require(len(errors)<10,"systematic failure, review reports")
            selected=[]
            for i,seat,job in cases:
                if i not in good:
                    continue
                x=pivots.select(folder/f"{i:04}/base",seat,book)
                if x:
                    selected.append(dict(i=i,job=job,seat=seat,**x))
            if (trial/"selected.json").exists():
                b.require(b.load(trial/"selected.json")==selected,"selection drift")
            else:
                b.save(trial/"selected.json",selected)
            pairs=[]
            jobs={pool.submit(branch,m,x):x for x in selected}
            for future in as_completed(jobs):
                try:
                    pairs.append(future.result())
                except ValueError as err:
                    errors.append(dict(seed=jobs[future]["job"]["Seed"],stage="branch",error=str(err)))
        verify()
        b.save(trial/"pairs.json",sorted(pairs,key=lambda r:r["seed"]))
        b.save(trial/"excluded.json",errors)
        part=review.review(folder)
        rows.extend(part)
        invalid.extend(errors)
        b.save(folder/"complete.json",summarize(part,errors,100))
        summary=summarize(rows,invalid,(number+1)*100)
        b.save(root/"summary.json",summary)
        print(summary,flush=True)
    verify()
    b.save(root/"review.json",rows)
    b.save(root/"excluded.json",invalid)
    b.save(root/"summary.json",summarize(rows,invalid,blocks*100))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--workers",type=int,default=10)
    parser.add_argument("--seed",type=int,default=8910000)
    parser.add_argument("--blocks",type=int,default=24)
    args=parser.parse_args()
    run(args.root.resolve(),args.seed,args.blocks,args.workers)
