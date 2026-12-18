"""Offline comparisons. Original rules, one observed seat. No training-record capture."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import time
import numpy as np
import torch
from bot_nn_bench import Model
from bot_nn_collect import b, PLAN, schedule, validate_match

CATEGORIES = ['EstablishAsset','PlayCard','DeployCovert']


def match(engine, dest, job, plan, runtime):
    entry = dest/'input.json'
    b.save(entry,job['Input'])
    _,log,ok = b.run_suite(engine,dest/'runner',['--only=BotBugScreenTests',f'--bot-experiment={entry}'],320)
    paths = b.match_paths(log)
    b.require(ok and len(paths)==1,'game failed: '+str(log))
    raw = Path(paths[0]).read_bytes()
    report = json.loads(raw)
    validate_match(plan,job,runtime,report)
    b.verify_payment_log(log.read_bytes())
    return receipt(report,paths[0],raw)


def receipt(r,path,raw):
    return dict(winner=r['Result']['Winner'],turn=r['Result']['Turn'],actions=r['ActionsSha256'],
                decisions=r['DecisionsSha256'],report=str(path),sha=b.sha(raw))


def play(root,jobs,legs,model,policy,plan,runtime,workers):
    engine = b.engine_path()
    os.environ.pop('UW_NN_TRACE_DIR',None)
    os.environ.pop('UW_BOT_LONG_REGRESSION',None)
    os.environ['UW_NN_COMPARE_DIR'] = str(root)
    # Every worker receives a separate input digest directory. A group is accepted only
    # if all its legs are healthy. Preserve failures and do not reuse them as labels.
    rows = {}
    for i,job in enumerate(jobs):
        uid = job['Id']
        seat = policy.seat(i,job)
        row = dict(seed=job['Input']['Seed'],seat=seat,deck=job['Input']['Seats'][seat-1]['Id'])
        rows[uid] = row
        if hasattr(policy,'baseline'):
            row['base'] = policy.baseline(job)
    for leg in legs:
        folder = root/leg
        os.environ['UW_NN_COMPARE_DIR'] = str(folder)
        with ThreadPoolExecutor(workers) as pool:
            pending = {}
            for uid,job in zip(rows,jobs):
                r = rows[uid]
                if 'error' in r:
                    continue
                dest = folder/uid
                dest.mkdir(parents=True)
                if leg!='base':
                    (dest/f"seat-{r['seat']}").touch()
                pending[uid] = (job,dest,[],pool.submit(match,engine,dest,job,plan,runtime))
            while pending:
                for uid,(job,dest,events,future) in list(pending.items()):
                    r = rows[uid]
                    if future.done():
                        del pending[uid]
                        try:
                            result = future.result()
                            result['events'] = events
                            if leg!='base' and not any(e['change'] for e in events):
                                b.require(all(r['base'][k]==result[k] for k in ('actions','decisions','winner')),
                                          'drift without override')
                            r[leg] = result
                        except Exception as exc:
                            r['error'] = str(exc)
                            print('quarantine',r['seed'],r['error'],flush=True)
                        b.save(dest/'trial.json',r)
                        print(leg,r['seed'],r.get(leg,{}).get('winner'),sum(e['change'] for e in events),flush=True)
                        continue
                    if leg=='base':
                        continue
                    serial = len(events)+1
                    req = dest/f'{serial}.request'
                    if not req.exists():
                        continue
                    try:
                        raw = req.read_bytes()
                    except PermissionError:
                        continue
                    packet = json.loads(raw)
                    index,event = policy.select(leg,model,packet,job,r,events)
                    event.update(change=index>=0,serial=serial,sha=b.sha(raw))
                    if index>=0:
                        event.update(picked=packet['options'][index]['Key'],original=packet['original'])
                    events.append(event)
                    b.save(dest/f'{serial}.reply',index)
                time.sleep(.001)
    return rows


class Ablate:
    def seat(self,i,job):
        return 1+(i//24)%2

    def select(self,leg,model,packet,job,r,events):
        kind = packet['options'][0]['Kind']
        if kind!=leg:
            return -1,dict(kind=kind)
        return model.score(packet,job,r['seat'])


def run(root,jobs,legs,model,policy,workers,info):
    plan = b.load(PLAN)
    root = root.resolve()
    root.mkdir(parents=True,exist_ok=False)
    rt = b.fingerprint(jobs,dict(Purpose='regression'))
    config = dict(info=info,runtime=rt,plan=plan,model=model.digest,jobs=jobs,legs=legs)
    b.save(root/'config.json',config)
    rows = play(root,jobs,legs,model,policy,plan,rt,workers)
    b.require(rt==b.fingerprint(jobs,dict(Purpose='regression')), 'runtime drift')
    b.save(root/'results.json',dict(config=b.sha(b.encode(config)),rows=rows))
    print('complete',sum('error' not in r for r in rows.values()),'of',len(rows),flush=True)


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('--workers',type=int,default=1)
    args = ap.parse_args()
    torch.set_num_threads(1)
    jobs = list(schedule(b.load(PLAN),'smoke',10000,48))
    run(args.root,jobs,['base']+CATEGORIES,Model(b.ROOT/'logs/botnn/round3/models/shared-2400-cuda'),
        Ablate(),args.workers,dict(split='smoke',kind='ablation'))

