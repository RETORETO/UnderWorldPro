"""Paired outcomes and intervention counts, with per-seat deck and quarantine details."""
import argparse
import math
from pathlib import Path
from collections import Counter
from bot_nn_trials import b, PLAN, schedule
from bot_nn_outcome import reward


def stats(rows,leg):
    cnt = Counter()
    different,changed = [],Counter()
    for r in rows:
        n = r['seat']
        base,test = reward(r['base']['winner'],n),reward(r[leg]['winner'],n)
        cnt['pairs'] += 1
        cnt['base'] += base
        cnt['trial'] += test
        cnt['draws'] += test==.5
        cnt['baseDraws'] += base==.5
        cnt['up'] += test>base
        cnt['down'] += test<base
        cnt['changed'] += r['base']['actions']!=r[leg]['actions']
        events = [e for e in r[leg]['events'] if e['change']]
        cnt['interventions'] += len(events)
        changed.update(e['kind'] for e in events)
        if test!=base:
            b.require(events,'outcome drift')
            different.append(dict(seed=r['seed'],deck=r['deck'],delta=test-base,turns=[r[k]['turn'] for k in ('base',leg)],
                                  first=events[0],changes=len(events)))
    n = cnt['up']+cnt['down']
    lo = min(cnt['up'],cnt['down'])
    p = min(1.,2*sum(math.comb(n,i) for i in range(lo+1))/2**n)
    return dict(cnt,signP=p,actions=dict(changed),flips=different)


def summarize(root):
    cfg,res = [b.load(root/f) for f in ('config.json','results.json')]
    b.require(res['config']==b.sha(b.encode(cfg)) and cfg['plan']==b.load(PLAN),'changed inputs')
    jobs = cfg['jobs']
    split = cfg['info']['split']
    start = jobs[0]['Input']['Seed']-cfg['plan']['seeds'][split]
    b.require(jobs==list(schedule(cfg['plan'],split,start,len(jobs))),'invalid schedule')
    valid,failed = [],[]
    for j in jobs:
        row = res['rows'][j['Id']]
        b.require(row['seed']==j['Input']['Seed'] and row['deck']==j['Input']['Seats'][row['seat']-1]['Id']
                  and row['deck'] in cfg['plan']['subjects'],'bad perspective')
        if 'error' in row:
            failed.append(row['seed'])
            continue
        for leg in cfg['legs']:
            b.require(b.sha(Path(row[leg]['report']).read_bytes())==row[leg]['sha'],'changed report')
        valid.append(row)
    out = dict(quarantined=failed)
    for leg in cfg['legs'][1:]:
        out[leg] = {'all':stats(valid,leg)}
        for deck in cfg['plan']['subjects']:
            out[leg][deck] = stats([r for r in valid if r['deck']==deck],leg)
    return out


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    args = ap.parse_args()
    report = summarize(args.root)
    b.save(args.root/'summary.json',report)
    for leg,d in report.items():
        print(leg,d if type(d)==list else {k:v for k,v in d['all'].items() if k!='flips'})

