"""Single preregistered holdout replication for the frozen round-five network."""
from pathlib import Path
import argparse
import torch
from bot_nn_frozen import Frozen
from bot_nn_trials import b, PLAN, schedule, run, Model


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('out',type=Path)
    ap.add_argument('--model',type=Path,default=b.ROOT/'logs/botnn/round5/models/clean-2400')
    args = ap.parse_args()
    torch.set_num_threads(1)
    plan = b.load(PLAN)
    model = Model(args.model)
    jobs = list(schedule(plan,'evaluation',32000,256))
    b.require(b.fingerprint(jobs,dict(Purpose='regression'))==b.load(args.model/'run.json')['runtime'],
              'changed rules or decks')
    policy = Frozen(None,None,True)
    policy.subjects = plan['subjects']
    run(args.out,jobs,['base','clean'],model,policy,3,
        dict(split='evaluation',kind='confirmation',primary='paired win difference on all complete pairs',
             test='two-sided paired sign test',fixedCount=256))


if __name__=='__main__':
    main()

