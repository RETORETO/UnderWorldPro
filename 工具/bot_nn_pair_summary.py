"""Summarize paired trials by the seat assigned to the shared model."""
import argparse
from collections import Counter
import math
from pathlib import Path
import statistics
from bot_nn_collect import b


def summarize(root):
    config, rows = [b.load(root/f) for f in ('bench.json','results.json')]
    mode = config['mode']
    b.require(mode in ('mixed','shadow') and len(rows)==len(config['jobs']), 'incomplete test')
    for job in config['jobs']:
        row = rows[job['Id']]
        b.require(row['seed']==job['Input']['Seed'] and row['seat'] in (1,2)
                  and row['deck']==job['Input']['Seats'][row['seat']-1]['Id'],'seat mismatch')

    def group(target):
        counts = Counter()
        latencies = []
        kinds = Counter()
        for r in rows.values():
            if target and r['deck']!=target:
                continue
            def result(leg):
                w = r[leg]['winner']
                return 0 if w==0 else 1 if w==r['seat'] else -1
            original, trial = result('base'),result(mode)
            counts['pairs'] += 1
            counts['baseWins'] += original>0
            counts['testWins'] += trial>0
            counts['baseDraws'] += original==0
            counts['testDraws'] += trial==0
            counts['improved'] += trial>original
            counts['worse'] += trial<original
            counts['differentGames'] += r['base']['actions']!=r[mode]['actions']
            for e in r['events']:
                latencies.append(e['ms'])
                counts['skipped'] += 'skip' in e
                counts['disagree'] += e.get('predicted')!=e.get('original')
                if e.get('change'):
                    kinds[e['kind']] += 1
        n = counts['improved']+counts['worse']
        lo = min(counts['improved'],counts['worse'])
        p = min(1.,2*sum(math.comb(n,i) for i in range(lo+1))/2**n)
        return dict(counts,events=len(latencies),proposals=dict(kinds),signP=p,
                    medianMs=statistics.median(latencies) if latencies else None,
                    p95Ms=sorted(latencies)[math.ceil(.95*len(latencies))-1] if latencies else None)
    return {k or 'overall':group(k) for k in [None]+config['plan']['subjects'] if not k or
            any(row['deck']==k for row in rows.values())}


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    args = ap.parse_args()
    stats = summarize(args.root)
    b.save(args.root/'summary.json',stats)
    for k,v in stats.items():
        print(k,v)

