"""Evaluate existing round-three weights on a common validation set. No model selection or updates."""
import argparse
from pathlib import Path
import torch
from bot_nn_train import batches, step, Ranker, inspect, evaluate, read_data, b, DECKS, WEIGHT


@torch.no_grad()
def per_deck(model,data,ids,device,batch_size):
    import numpy as np
    rows = []
    for batch in batches(data,np.arange(len(data[0])),batch_size,device):
        _,scores,kinds,_ = step(model,batch,ids['Pass'])
        y = batch[3]
        actual = kinds.gather(1,y[:,None]).squeeze(1)
        rows.append(torch.stack([actual,scores.argmax(1)==y],1).cpu().numpy())
    kinds,correct = np.concatenate(rows).T
    out = {}
    for i,deck in enumerate(DECKS):
        out[deck] = {}
        for name,token in ids.items():
            use = (data[2]==i)&(kinds==token)
            if use.any():
                out[deck][name] = dict(n=int(use.sum()),errors=int(use.sum()-correct[use].sum()),
                                       exact=float(correct[use].mean()))
    return out


def compare(root, names, device):
    torch.set_num_threads(3)
    torch.use_deterministic_algorithms(True)
    folders = [root/'packed'/s for s in b.load(root/'accepted.json')['validation']]
    b.require(len(folders)==5, 'need all validation shards')
    results = {}
    for name in names:
        path = root/'models'/name
        meta = b.load(path/'run.json')
        result = b.load(path/'result.json')
        for source in ['bot_nn_features.py','bot_nn_train.py','bot_nn_data.py']:
            b.require(b.sha(Path(__file__).with_name(source).read_bytes())==meta['source'][source],'encoder drift')
        train = [root/'packed'/s for s in meta['train']]
        for shard, digest in meta['manifests'].items():
            b.require(b.sha((root/'packed'/shard/'manifest.json').read_bytes())==digest,'manifest changed')
        _,vocab,runtime = inspect(train,folders)
        b.require(runtime==meta['runtime'] and {str(k):v for k,v in vocab.items()}==meta['vocab']
                  and meta['decks']==DECKS and meta['nonPassWeight']==WEIGHT,'incompatible model')
        b.require(b.sha((path/'best.pt').read_bytes())==result['checkpoint'],'corrupt weights')
        state = torch.load(path/'best.pt',map_location=device,weights_only=True)
        b.require(state['run']==b.sha((path/'run.json').read_bytes()),'wrong run')
        model = Ranker(*state['shape']).to(device)
        model.load_state_dict(state['weights'])
        validation = read_data(folders,'validation',vocab)
        m = evaluate(model,validation,meta['kinds'],device,meta['batch'])
        print(name, {k:round(v,5) for k,v in m.items() if isinstance(v,(float,int))},flush=True)
        m['breakdown'] = per_deck(model,validation,meta['kinds'],device,meta['batch'])
        results[name] = m
    b.save(root/'comparison.json',dict(device=device,validation=[x.name for x in folders],results=results))


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('names',nargs='+')
    ap.add_argument('--device',choices=['cpu','cuda'],default='cpu')
    args = ap.parse_args()
    compare(args.root,args.names,args.device)

