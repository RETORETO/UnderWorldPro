"""Learn whether to accept one alternative from paired full matches. No engine or model writes."""
import argparse
import json
from pathlib import Path
import numpy as np
import torch

from bot_nn_trials import b, PLAN, Model, CATEGORIES, schedule
from bot_nn_branch import verify_pair

ACTIONS = CATEGORIES+['RevealCovert']
RIDGE = 500.
MIN_GAIN = .04


def proposal(model,packet,job,seat):
    """Contrast the teacher with the best *different* scored alternative. No outcomes here."""
    kind = packet['options'][0]['Kind']
    def choose(data,ordered,teacher,scores):
        s,_,deck,a,at = data[:5]
        for j in np.argsort(-scores,kind='stable'):
            if j==teacher or (at[[j,teacher]]==1).any():
                continue
            if np.array_equal(a[j],a[teacher]) and np.array_equal(at[j],at[teacher]):
                continue
            # Public state and changes in cost, body, destination, duplicates and affordability.
            # Never feed raw instance references, training outcomes, or template hashes.
            delta = a[j].astype(float)-a[teacher]
            logit = float(scores[j]-scores[teacher])
            features = np.r_[np.eye(4)[deck[0]],np.eye(4)[ACTIONS.index(kind)],
                s[0,[0,1,3,5,6,10,18,20,21,25]],logit,at[j,1]==at[teacher,1],
                delta[10:15],delta[29:33],delta[42:46],delta[64:67],delta[77:79]]
            return ordered[j],features
        return -1,None
    idx,x = model.score(packet,job,seat,choose)
    return (idx,x) if idx>=0 else (-1,None)


def reward(winner,seat):
    return 0.5 if winner==0 else float(winner==seat)


def fit(x,y):
    center = x.mean(0)
    scale = x.std(0).clip(.2)
    z = ((x-center)/scale).clip(-3,3)
    coeff = np.linalg.solve(z.T@z+RIDGE*np.eye(z.shape[1]),z.T@(y-y.mean()))
    return dict(center=center.tolist(),scale=scale.tolist(),weights=coeff.tolist(),bias=float(y.mean()))


def predict(fitted,x):
    z = ((x-np.array(fitted['center']))/np.array(fitted['scale'])).clip(-3,3)
    return z@np.array(fitted['weights'])+fitted['bias']


def read_pairs(root,reference,model,shards):
    plan = b.load(PLAN)
    names = b.load(reference/'accepted.json')['train'][:shards]
    b.require(len(names)==shards,'incomplete comparison')
    seen = set()
    runtime = None
    rows, sources, rejected = [],{},[]
    for ordinal,name in enumerate(names):
        path = root/name
        cfg,results = [b.load(path/f) for f in ('config.json','results.json')]
        base = b.load(reference/'packed'/name/'manifest.json')
        if runtime is None:
            runtime = cfg['runtime']
        jobs = cfg['jobs']
        start = jobs[0]['Input']['Seed']-plan['seeds']['train']
        b.require(cfg['info']==dict(split='train',kind='one-change',source=name,ordinal=ordinal)
                  and cfg['plan']==plan and cfg['model']==model.digest and cfg['legs']==['branch']
                  and cfg['runtime']==runtime==base['meta']['runtime'] and base['meta']['split']=='train'
                  and jobs==base['meta']['jobs']==list(schedule(plan,'train',start,24))
                  and results['config']==b.sha(b.encode(cfg)), 'training provenance')
        sources[name] = b.sha((path/'results.json').read_bytes())
        for job in jobs:
            uid = job['Id']
            r = results['rows'][uid]
            seat = r['seat']
            b.require(r['seed']==job['Input']['Seed'] and seat==1+ordinal%2 and r['seed'] not in seen,
                      'seat or seed mismatch')
            seen.add(r['seed'])
            if 'error' in r:
                rejected.append(r['seed'])
                continue
            event = verify_pair(r)
            if not event:
                continue
            raw = (path/'branch'/uid/(str(event['serial'])+'.request')).read_bytes()
            b.require(b.sha(raw)==event['sha'],'decision packet changed')
            packet = json.loads(raw)
            idx,x = proposal(model,packet,job,seat)
            b.require(idx>=0 and packet['options'][idx]['Key']==event['picked'] and
                      packet['original']==event['original'],'proposal mismatch')
            delta = reward(r['branch']['winner'],seat)-reward(r['base']['winner'],seat)
            rows.append(dict(features=x.tolist(),gain=delta,seed=r['seed'],block=ordinal,
                             deck=r['deck'],kind=event['kind']))
    return rows,sources,runtime,rejected


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('reference',type=Path)
    ap.add_argument('out',type=Path)
    ap.add_argument('--shards',type=int,default=50)
    ap.add_argument('--proposal',type=Path,default=b.ROOT/'logs/botnn/round3/models/shared-2400-cuda')
    args = ap.parse_args()
    torch.set_num_threads(1)
    model = Model(args.proposal)
    rows,sources,runtime,rejected = read_pairs(args.root,args.reference,model,args.shards)
    x = np.array([r['features'] for r in rows])
    y = np.array([r['gain'] for r in rows])
    groups = np.array([r['block']%5 for r in rows])
    b.require(len(rows)>=300 and np.count_nonzero(y)>=40,'too few outcomes')
    oof = np.zeros(len(y))
    for group in range(5):
        use = groups!=group
        oof[~use] = predict(fit(x[use],y[use]),x[~use])
    for row,p in zip(rows,oof):
        row['outOfFold'] = float(p)
    args.out.mkdir(parents=True,exist_ok=False)
    b.save(args.out/'pairs.json',rows)
    use = oof>=MIN_GAIN
    stats = dict(samples=len(rows),up=int((y>0).sum()),down=int((y<0).sum()),rejected=rejected,
                 oofSelected=int(use.sum()),oofNet=float(y[use].sum()),oofMse=float(((oof-y)**2).mean()),
                 zeroMse=float((y*y).mean()))
    b.save(args.out/'gate.json',dict(model=model.digest,ridge=RIDGE,threshold=MIN_GAIN,runtime=runtime,
                                    sources=sources,stats=stats,regressor=fit(x,y),
                                    source=b.sha(Path(__file__).read_bytes())))
    print(stats,flush=True)


if __name__=='__main__':
    main()

