"""Compare immutable teacher-imitation models against the same corrected validation decisions."""
import argparse
from pathlib import Path
import torch
from bot_nn_bench import Model, b
from bot_nn_features import read_data, inspect
from bot_nn_train import evaluate


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('models',type=Path,nargs='+')
    args = ap.parse_args()
    torch.set_num_threads(3)
    accepted = b.load(args.root/'accepted.json')
    train,valid = [[args.root/'packed'/name for name in accepted[split]] for split in ('train','validation')]
    _,_,runtime = inspect(train,valid)
    report = {}
    for path in args.models:
        model = Model(path)
        meta = b.load(path/'run.json')
        # Replaying an older checkpoint is allowed here. Never merge matches across assemblies.
        for key in ('Decks','CardDataSha256','Compositions'):
            b.require(meta['runtime'][key]==runtime[key],'cards or decks changed')
        data = read_data(valid,'validation',model.vocab)
        metrics = evaluate(model.net,data,meta['kinds'],'cpu',512)
        report[path.name] = dict(checkpoint=model.digest,metrics=metrics)
        print(path.name,metrics['nonPassExact'],metrics['falsePlay'],metrics['valueBrier'])
    b.save(args.root/'corrected-validation.json',dict(runtime=runtime,validation=accepted['validation'],models=report))


if __name__=='__main__':
    main()

