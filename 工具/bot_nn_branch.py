"""One controlled deviation per paired training match, never a validation or evaluation source."""
import argparse
import json
from pathlib import Path
import time
import torch
import numpy as np
from bot_nn_trials import PLAN, Model, schedule, validate_match, receipt, b, run


class Branch:
    def __init__(self, folder, index, plan):
        self.folder = folder
        self.index = index
        self.plan = plan
        self.meta = b.load(folder/'batch.json')
        result = b.load(folder/'result.json')
        jobs = self.meta['jobs']
        b.require(self.meta['plan']==plan and self.meta['split']=='train' and not self.meta['control']
                  and b.sha(b.encode(self.meta))==result['batch'] and
                  jobs==list(schedule(plan,'train',self.meta['jobs'][0]['Input']['Seed']-plan['seeds']['train'],24)),
                  'unverified teacher shard')
        self.rows = {r['id']:r for r in result['rows']}
        b.require(len(self.rows)==24 and all(r['ok'] for r in self.rows.values()),'bad teacher batch')

    def seat(self,i,job):
        return self.index%2+1

    def baseline(self,job):
        uid = job['Id']
        path = self.folder/'stage'/(uid+'.report.json')
        raw = path.read_bytes()
        b.require(b.sha(raw)==self.rows[uid]['reportSha'],'teacher changed')
        report = json.loads(raw)
        validate_match(self.plan,job,self.meta['runtime'],report)
        return receipt(report,path,raw)

    def select(self,leg,model,packet,job,r,events):
        # Sample a window without looking ahead. No opponent strategy, cards or outcomes
        # are passed to the selector. Skip visually equivalent copies of the same card.
        kind = packet['options'][0]['Kind']
        target = int(b.sha(str(job['Input']['Seed']).encode())[:8],16)%7  # experimental timing only
        if len(events)<target or any(e['change'] for e in events):
            return -1,dict(kind=kind)

        def alternative(data,ordered,teacher,scores):
            for j in np.argsort(-scores,kind='stable'):
                if j==teacher or (data[4][[j,teacher]]==1).any():
                    continue
                if all(np.array_equal(x[j],x[teacher]) for x in data[3:5]):
                    continue
                return ordered[j],dict(kind=kind,margin=float(scores[j]-scores[teacher]))
            return -1,dict(kind=kind)
        return model.score(packet,job,r['seat'],alternative)


def verify_pair(r):
    changes = [e for e in r['branch']['events'] if e['change']]
    if not changes:
        return None
    b.require(len(changes)==1,'multiple interventions')
    event = changes[0]
    reports = []
    for leg in ['base','branch']:
        raw = Path(r[leg]['report']).read_bytes()
        b.require(b.sha(raw)==r[leg]['sha'],'changed match')
        reports.append(json.loads(raw))
    # Compare the action prefix including choice answers, then the first distinct decision.
    a,c = reports
    first = next((i for i,(x,y) in enumerate(zip(a['Actions'],c['Actions'])) if x!=y),None)
    b.require(first is not None,'identical executed path')
    pair = next(((x,y) for x,y in zip(a['ActionDecisions'],c['ActionDecisions'])
                 if x['SelectedKey']!=y['SelectedKey']),None)
    b.require(pair and pair[0]['SelectedKey']==event['original'] and pair[1]['SelectedKey']==event['picked']
              and all(x['Seat']==r['seat'] and x['SelectedKind']==event['kind'] for x in pair),
              'intervention mismatch')
    for report,d in zip(reports,pair):
        prefix = f"P{r['seat']} {event['kind']} "+b.encode(d['SelectedArguments']).decode()
        b.require(report['Actions'][first].startswith(prefix),'action prefix mismatch')
    return event


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('source',type=Path)
    ap.add_argument('output',type=Path)
    ap.add_argument('--shards',type=int,default=50)
    ap.add_argument('--workers',type=int,default=2)
    ap.add_argument('--proposal',type=Path,default=b.ROOT/'logs/botnn/round3/models/shared-2400-cuda')
    args = ap.parse_args()
    torch.set_num_threads(1)
    model = Model(args.proposal)
    plan = b.load(PLAN)
    for i in range(args.shards):
        while True:
            marker = args.source/'accepted.json'
            shards = b.load(marker)['train']
            if len(shards)>i:
                break
            b.require(time.time()-marker.stat().st_mtime<1200,'collection stalled')
            time.sleep(15)
        name = shards[i]
        branch = Branch(args.source.resolve()/'raw'/name,i,plan)
        dest = args.output/name
        jobs = branch.meta['jobs']
        if not (dest/'results.json').exists():
            run(dest,jobs,['branch'],model,branch,args.workers,
                dict(split='train',kind='one-change',source=name,ordinal=i))
        cfg = b.load(dest/'config.json')
        results = b.load(dest/'results.json')
        b.require(cfg['runtime']==branch.meta['runtime'] and cfg['model']==model.digest and
                  cfg['jobs']==jobs and b.sha(b.encode(cfg))==results['config'],'different source runtime')
        n = flips = 0
        for r in results['rows'].values():
            if 'error' in r:
                continue
            event = verify_pair(r)
            if event:
                n += 1
                flips += r['base']['winner']!=r['branch']['winner']
        print('branch',name,n,flips,flush=True)


if __name__=='__main__':
    main()

