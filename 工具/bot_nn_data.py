"""Read a single split. Compile a tiny disposable graph to check wiring, never save weights."""
import argparse
from io import BytesIO
from pathlib import Path
import numpy as np

import bot_batch as b
from bot_nn_collect import PLAN, schedule


def games(folder, split='train'):
    manifest = b.load(folder/'manifest.json')
    meta = manifest['meta']
    plan = b.load(PLAN)
    b.require(manifest['format']==1 and meta['split']==split and not meta['control'] and
              meta['plan']==plan and b.sha(b.encode(meta))==manifest['batch'], 'wrong split or format')
    jobs = meta['jobs']
    start = jobs[0]['Input']['Seed']-plan['seeds'][split]
    expected = schedule(plan,split,start,len(jobs))
    for job, original, row in zip(jobs,expected,manifest['rows'],strict=True):
        b.require(job == original and row['id']==job['Id'], 'schedule drift')
        raw = (folder/(row['id']+'.npz')).read_bytes()
        b.require(b.sha(raw)==row['sha'],'corrupt sample')
        with np.load(BytesIO(raw),allow_pickle=False) as archive:
            yield dict(archive)


def training_games(folders):
    """Validate all shard headers before yielding a single game."""
    folders = list(folders)
    b.require(folders, 'no train data')
    runtime, seeds, vocab = None, set(), {}
    for folder in folders:
        m = b.load(folder/'manifest.json')
        meta = m['meta']
        b.require(meta['split']=='train' and not meta['control'] and meta['plan']==b.load(PLAN)
                  and b.sha(b.encode(meta))==m['batch'], 'mixed splits')
        if runtime is None:
            runtime = meta['runtime']
        b.require(runtime == meta['runtime'], 'mixed runtime')
        for job in meta['jobs']:
            seed = job['Input']['Seed']
            b.require(seed not in seeds, 'duplicate seed')
            seeds.add(seed)
        for key, value in m['vocab'].items():
            b.require(vocab.setdefault(key,value)==value, 'mixed vocab')
    for folder in folders:
        yield from games(folder)


def policy_batch(game, indices):
    import torch
    labels = game['label'][indices]
    b.require(len(indices)>0 and (labels[:,1]==1).all(), 'not policy windows')
    ents, acts = [], []
    for ix in indices:
        for key, rows in [('entity',ents),('action',acts)]:
            lo,hi = game[key+'_ptr'][ix:ix+2]
            rows.append(torch.from_numpy(game[key][lo:hi]).long())
    def pad(rows):
        padded = torch.nn.utils.rnn.pad_sequence(rows,batch_first=True)
        mask = torch.arange(padded.size(1))[None,:] < torch.tensor(list(map(len,rows)))[:,None]
        return padded,mask
    entity, entity_mask = pad(ents)
    action, action_mask = pad(acts)
    y = torch.from_numpy(labels[:,0]).long()
    b.require((y>=0).all() and action_mask[torch.arange(len(y)),y].all(), 'invalid target')
    # Do not return provenance, teacher scores, replies or outcomes in features.
    x = dict(state=torch.from_numpy(game['state'][indices]),entity=entity,entity_mask=entity_mask,
             action=action,action_mask=action_mask)
    return x,y,torch.from_numpy(labels[:,2]).float()


def check(folder, device):
    import torch
    torch.manual_seed(17)
    torch.set_num_threads(2)
    game = next(games(folder))
    ix = np.flatnonzero(game['label'][:,1])[:64]
    x,y,value = policy_batch(game,ix)
    # Connectivity check only. Deliberately ignore token IDs and numeric pointer values.
    entities = x['entity'][:,:,9:].float()
    source = torch.nn.functional.pad(entities,(0,0,1,0))[torch.arange(len(ix))[:,None],x['action'][:,:,1]]
    actions = torch.cat((source,x['action'][:,:,6:].float()),dim=-1).to(device)
    head = torch.nn.Linear(actions.size(-1),1).to(device)
    logits = head(actions).squeeze(-1).masked_fill(~x['action_mask'].to(device),-torch.inf)
    v = torch.nn.Linear(x['state'].size(-1),1).to(device)
    predicted = v(x['state'].float().to(device)).squeeze(-1).tanh()
    loss = torch.nn.functional.cross_entropy(logits,y.to(device))+(predicted-value.to(device)).square().mean()
    loss.backward()
    b.require(torch.isfinite(loss) and all(torch.isfinite(p.grad).all()
              for model in (v,head) for p in model.parameters()),'nonfinite output')
    print(torch.__version__,device,torch.cuda.get_device_name() if device=='cuda' else '',len(ix),'finite gradients')


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('train',type=Path)
    ap.add_argument('--device',choices=['cpu','cuda'],default='cpu')
    args = ap.parse_args()
    check(args.train,args.device)

