"""Fit a shared, offline-only action ranker and outcome head. No runtime or release writes."""
import argparse
import math
import os
from pathlib import Path
import time
import numpy as np
os.environ.setdefault('CUBLAS_WORKSPACE_CONFIG',':4096:8')
import torch
from torch import nn
import torch.nn.functional as F

from bot_nn_features import DECKS, KINDS, inspect, read_data
import bot_batch as b

WEIGHT = 2.0


class Ranker(nn.Module):
    def __init__(self, num_tokens, nx, na):
        super().__init__()
        self.symbol = nn.Embedding(num_tokens,12,padding_idx=0)
        self.deck = nn.Embedding(len(DECKS),8)
        self.context = nn.Sequential(nn.Linear(nx+44,96),nn.LayerNorm(96),nn.SiLU(),nn.Linear(96,64),nn.SiLU())
        self.action = nn.Sequential(nn.Linear(na+96,64),nn.SiLU())
        self.rank = nn.Sequential(nn.Linear(128,48),nn.SiLU(),nn.Linear(48,1))
        self.value = nn.Linear(64,1)

    def forward(self,s,st,deck,a,at,owners):
        z = self.symbol(st)
        hand = z[:,2:].sum(1)/st[:,2:].ne(0).sum(1,keepdim=True).clamp_min(1).sqrt()
        ctx = self.context(torch.cat([torch.asinh(s.float()),z[:,:2].flatten(1),hand,self.deck(deck)],1))
        action = self.action(torch.cat([torch.asinh(a.float()),self.symbol(at).flatten(1)],1))
        scores = self.rank(torch.cat([ctx.index_select(0,owners),action],1)).squeeze(1)
        return scores,self.value(ctx).squeeze(1)


def batches(data, order, size, device):
    s,st,deck,a,at,count,y,w = data
    start = count.cumsum()-count
    for pos in range(0,len(order),size):
        ix = order[pos:pos+size]
        lengths = count[ix].astype(np.int64)
        rows = np.repeat(np.arange(len(ix),dtype=np.int64),lengths)
        col = np.arange(len(rows),dtype=np.int64)-(lengths.cumsum()-lengths)[rows]
        refs = start[ix[rows]]+col
        def tensor(x):
            return torch.from_numpy(x).to(device=device,dtype=torch.long)
        inputs = tuple(map(tensor,(s[ix],st[ix],deck[ix],a[refs],at[refs],rows)))
        yield inputs,tensor(col),int(lengths.max()),tensor(y[ix]),tensor(w[ix]),ix


def step(net, batch, pass_id):
    inputs,col,width,y,w,ix = batch
    logits,value = net(*inputs)
    rows = inputs[-1]
    kinds = inputs[4][:,0]
    scores = logits.new_full((len(ix),width),-torch.inf)
    scores[rows,col] = logits
    ids = kinds.new_zeros(scores.shape)
    ids[rows,col] = kinds
    positive = ids!=pass_id
    # Training reweights non-pass examples. Undo the class prior shift at inference.
    corrected = scores-positive.float()*math.log(WEIGHT)
    return scores,corrected,ids,value


def metrics(kind, pred_kind, correct, loss, value_error, pass_id):
    active = kind!=pass_id
    predicted = pred_kind!=pass_id
    hit = int((active & predicted).sum())
    return dict(n=len(kind),nll=float(loss.mean()),top1=float(correct.mean()),
                alwaysPass=float((~active).mean()),nonPassExact=float(correct[active].mean()) if active.any() else None,
                playRecall=hit/max(1,int(active.sum())),playPrecision=hit/max(1,int(predicted.sum())),
                falsePlay=float((~active & predicted).sum()/max(1,(~active).sum())),
                valueBrier=float(value_error.mean()))


@torch.no_grad()
def evaluate(net, data, ids, device, batch_size):
    net.eval()
    results = []
    for batch in batches(data,np.arange(len(data[0])),batch_size,device):
        _,scores,kinds,v = step(net,batch,ids['Pass'])
        y,w = batch[3:5]
        pred = scores.argmax(1)
        rows = torch.arange(len(y),device=device)
        results.append(torch.stack((kinds[rows,y],kinds[rows,pred],y==pred,
                                    F.cross_entropy(scores,y,reduction='none'),
                                    (v.sigmoid()-(w+1)*.5).square()),1).cpu().numpy())
    z = np.concatenate(results)
    def report(use):
        return metrics(*z[use].T,ids['Pass'])
    m = report(slice(None))
    m['decks'] = {d:report(data[2]==i) for i,d in enumerate(DECKS) if (data[2]==i).any()}
    m['kinds'] = {k:dict(n=int((z[:,0]==v).sum()),exact=float(z[z[:,0]==v,2].mean()))
                  for k,v in ids.items() if (z[:,0]==v).any()}
    return m


def run(args):
    t = time.perf_counter()
    torch.set_num_threads(args.threads)
    torch.manual_seed(args.seed)
    torch.use_deterministic_algorithms(True)
    rng = np.random.default_rng(args.seed)
    root = args.root.resolve()
    accepted = b.load(root/'accepted.json')
    b.require(0<args.train<=len(accepted['train']) and 0<args.validation<=len(accepted['validation']),'insufficient shards')
    train = [root/'packed'/x for x in accepted['train'][:args.train]]
    valid = [root/'packed'/x for x in accepted['validation'][:args.validation]]
    names,vocab,runtime = inspect(train,valid)
    ids = {names[k]:v for k,v in vocab.items() if names[k] in KINDS}
    out = root/'models'/args.name
    b.require(out.parent==root/'models' and args.name not in ('.','..'),'invalid run name')
    out.mkdir(parents=True,exist_ok=False)
    meta = dict(version=1,torch=str(torch.__version__),device=args.device,threads=args.threads,
                train=[f.name for f in train],validation=[f.name for f in valid],runtime=runtime,
                manifests={f.name:b.sha((f/'manifest.json').read_bytes()) for f in train+valid},
                names=names,vocab=vocab,kinds=ids,decks=DECKS,seed=args.seed,epochs=args.epochs,
                batch=args.batch,nonPassWeight=WEIGHT,source={p.name:b.sha(p.read_bytes())
                for p in Path(__file__).parent.glob('bot_nn_*.py')})
    b.save(out/'run.json',meta)
    training,validation = read_data(train,'train',vocab),read_data(valid,'validation',vocab)
    shape = [len(vocab)+2,training[0].shape[1],training[3].shape[1]]
    net = Ranker(*shape).to(args.device)
    opt = torch.optim.AdamW(net.parameters(),lr=.002,weight_decay=.001)
    best,history = math.inf,[]
    print('loaded',len(training[0]),len(validation[0]),'seconds',round(time.perf_counter()-t,1),flush=True)
    for epoch in range(1,args.epochs+1):
        net.train()
        total = torch.zeros((),device=args.device)
        for batch in batches(training,rng.permutation(len(training[0])),args.batch,args.device):
            scores,_,kinds,value = step(net,batch,ids['Pass'])
            y,w = batch[3:5]
            picked = kinds.gather(1,y[:,None]).squeeze(1)
            weights = torch.where(picked==ids['Pass'],1.,WEIGHT)
            policy = (F.cross_entropy(scores,y,reduction='none')*weights).sum()/weights.sum()
            outcome = F.binary_cross_entropy_with_logits(value,(w+1)*.5)
            loss = policy+.25*outcome
            opt.zero_grad(set_to_none=True)
            loss.backward()
            nn.utils.clip_grad_norm_(net.parameters(),2.,error_if_nonfinite=True)
            opt.step()
            total += loss.detach()*len(y)
        m = evaluate(net,validation,ids,args.device,args.batch)
        m.update(epoch=epoch,trainLoss=float(total)/len(training[0]),seconds=round(time.perf_counter()-t,2))
        history.append(m)
        b.save(out/'history.json',history)
        print({k:round(v,4) for k,v in m.items() if isinstance(v,(float,int))},flush=True)
        if m['nll']<best:
            best = m['nll']
            chosen = m
            torch.save(dict(weights=net.state_dict(),shape=shape,epoch=epoch,run=b.sha(b.encode(meta))),out/'best.tmp')
            (out/'best.tmp').replace(out/'best.pt')
        if epoch-chosen['epoch']>=3:
            break
    checkpoint = torch.load(out/'best.pt',map_location=args.device,weights_only=True)
    b.require(checkpoint['run']==b.sha(b.encode(meta)), 'checkpoint mismatch')
    restored = Ranker(*checkpoint['shape']).to(args.device)
    restored.load_state_dict(checkpoint['weights'])
    replay = evaluate(restored,validation,ids,args.device,args.batch)
    b.require(all(v==chosen[k] for k,v in replay.items()),'validation replay differs')
    b.save(out/'result.json',dict(best=chosen,trainSamples=len(training[0]),validationSamples=len(validation[0]),
                                 checkpoint=b.sha((out/'best.pt').read_bytes()),reloadVerified=True,
                                 seconds=round(time.perf_counter()-t,2)))


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('name')
    ap.add_argument('--train',type=int,default=100,help='number of 24-game shards')
    ap.add_argument('--validation',type=int,default=5)
    ap.add_argument('--device',choices=['cpu','cuda'],default='cpu')
    ap.add_argument('--epochs',type=int,default=10)
    ap.add_argument('--batch',type=int,default=512)
    ap.add_argument('--threads',type=int,default=3)
    ap.add_argument('--seed',type=int,default=1729)
    run(ap.parse_args())

