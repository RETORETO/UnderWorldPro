"""Exercise the pack-to-model boundary against two real, disjoint shards."""
import argparse
from pathlib import Path
import numpy as np
import torch
from bot_nn_train import b, Ranker, batches, step, inspect
from bot_nn_features import compile_game
from bot_nn_data import games


def main(root):
    which = b.load(root/'accepted.json')
    train, val = [root/'packed'/which[k][0] for k in ('train','validation')]
    for bad in ([train,train],[val]):
        try:
            inspect(bad,[val])
        except ValueError:
            continue
        raise AssertionError('accepted duplicate or validation')
    names,vocab,_ = inspect([train],[val])
    pass_id = next(vocab[k] for k,v in names.items() if v=='Pass')
    first = b.load(train/'manifest.json')['meta']['jobs'][0]
    g = next(games(train))
    data = compile_game(g,first,vocab)
    changed = {k:x.copy() for k,x in g.items()}
    active = g['label'][:,1]>0
    changed['label'][active,0] = (g['label'][active,0]+1)%np.diff(g['action_ptr'])[active]
    changed['label'][:,2] *= -1
    changed['origin'].fill(0)
    changed['reply'].fill(0)
    altered = compile_game(changed,first,vocab)
    assert all(np.array_equal(x,y) for x,y in zip(data[:6],altered[:6]))
    assert not np.array_equal(data[6],altered[6])
    torch.manual_seed(3)
    torch.set_num_threads(2)
    net = Ranker(len(vocab)+2,data[0].shape[1],data[3].shape[1]).eval()
    sample = next(batches(data,np.arange(len(data[0])),64,'cpu'))
    inputs,cols,width,y,w,indices = sample
    with torch.no_grad():
        _,scores,kinds,value = step(net,sample,pass_id)
        valid = torch.arange(width)[None,:] < torch.from_numpy(data[5][indices])[:,None]
        assert torch.isfinite(scores).equal(valid)
        assert torch.isfinite(value).all() and (kinds[valid]!=0).all()
        perm = torch.randperm(len(cols))
        shuffled = (*inputs[:3],*(x[perm] for x in inputs[3:]))
        _,other,_,v = step(net,(shuffled,cols[perm],width,y,w,indices),pass_id)
        torch.testing.assert_close(other,scores)
        torch.testing.assert_close(v,value)
        swapped = (inputs[0],torch.cat((inputs[1][:,:2],inputs[1][:,2:].flip(1)),1),*inputs[2:])
        _,other,_,v = step(net,(swapped,cols,width,y,w,indices),pass_id)
        torch.testing.assert_close(other,scores)
        torch.testing.assert_close(v,value)
    print('Passed split, duplicate, label leakage, masking, candidate order and hand order checks.')


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    main(ap.parse_args().root)

