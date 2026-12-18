"""Validate a recorded smoke batch against a recorder-off run, including isolation checks."""
import argparse
from pathlib import Path
import tempfile
import numpy as np
import bot_batch as b
from bot_nn_data import games
from bot_nn_collect import PLAN, schedule


def reject(fn):
    try:
        fn()
    except ValueError:
        return
    raise AssertionError('invalid input accepted')


def verify(folder, control, packed):
    runs = []
    for src, expected in ((folder,False),(control,True)):
        meta, result = (b.load(src/f) for f in ('batch.json','result.json'))
        b.require(meta['control']==expected and meta['split']=='smoke' and
                  result['batch']==b.sha(b.encode(meta)), 'not a paired smoke test')
        runs.append((meta,result))
    (m,a),(n,c) = runs
    b.require(dict(m,control=True)==n,'different runtime or seating')
    manifest = b.load(packed/'manifest.json')
    b.require(manifest['meta']==m,'different packed batch')
    reject(lambda:next(games(packed)))
    plan = b.load(PLAN)
    reject(lambda:list(schedule(plan,'train',99999,2)))
    reject(lambda:list(schedule(dict(plan,holdout=plan['subjects'][:2]),'evaluation',0,1)))
    reject(lambda:list(schedule(dict(plan,seeds=dict(plan['seeds'],train=plan['seeds']['smoke'])),'train',0,1)))
    with tempfile.TemporaryDirectory() as temp:
        root = Path(temp)
        b.save(root/'manifest.json',manifest)
        (root/(manifest['rows'][0]['id']+'.npz')).write_bytes(b'bad')
        reject(lambda:next(games(root,'smoke')))
    for x,y,g,row in zip(a['rows'],c['rows'],games(packed,'smoke'),manifest['rows'],strict=True):
        b.require(x['ok'] and y['ok'] and row['id']==x['id'] and
                  all(x[k]==y[k] for k in ('id','actions','decisions','turns','winner')), 'behavior drift')
        frames = len(g['state'])
        for k,p in g.items():
            if k.endswith('_ptr'):
                b.require(len(p)==frames+1 and p[0]==0 and p[-1]==len(g[k[:-4]]) and
                          (np.diff(p)>=0).all(),'broken offsets')
        labels = g['label']
        count = np.diff(g['action_ptr'])
        ix = labels[:,1].astype(bool)
        b.require(((labels[:,0]>=0)&(labels[:,0]<count)|(count==0)).all(),'unmatched action')
        b.require((count[ix]>1).all() and not labels[ix,3].any(),'trivial or choice samples')
        b.require(not (g['entity'][:,3]==1).any(),'deck included')
        hidden = g['entity'][:,6].astype(bool)
        b.require(not g['entity'][hidden,0].any() and not g['entity'][hidden,9:].any(),'hidden data')
    print(len(a['rows']),'identical pairs, isolation and integrity passed',a['seconds'],c['seconds'])


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    for name in ('folder','control','packed'):
        ap.add_argument(name,type=Path)
    args = ap.parse_args()
    verify(args.folder,args.control,args.packed)

