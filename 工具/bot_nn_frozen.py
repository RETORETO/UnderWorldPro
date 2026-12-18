"""Final frozen comparisons. Fit nothing from these seeds or opponents."""
import argparse
from pathlib import Path
import torch
from bot_nn_trials import Model, PLAN, b, run, schedule
from bot_nn_outcome import predict, proposal
import bot_nn_outcome


class Frozen:
    def __init__(self, gate, prior, held):
        self.gate,self.prior,self.held = gate,prior,held

    def seat(self,i,job):
        if not self.held:
            return 1+(i//24)%2
        return next(k+1 for k,s in enumerate(job['Input']['Seats']) if s['Id'] in self.subjects)

    def select(self,leg,model,packet,job,row,events):
        if leg=='clean':
            return model.score(packet,job,row['seat'])
        # At most one proposal. Fixed experimental timing; no result or opponent IDs
        # enter the decision. Record the veto before continuing the game.
        kind = packet['options'][0]['Kind']
        timing = int(b.sha(str(job['Input']['Seed']).encode())[:8],16)%7
        if len(events)<timing or any('gain' in e for e in events):
            return -1,dict(kind=kind)
        idx,x = proposal(self.prior,packet,job,row['seat'])
        if idx<0:
            return -1,dict(kind=kind)
        gain = float(predict(self.gate['regressor'],x))
        return (idx if gain>=self.gate['threshold'] else -1),dict(kind=kind,gain=gain)


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('model',type=Path)
    ap.add_argument('gate',type=Path)
    ap.add_argument('--prior',type=Path,default=b.ROOT/'logs/botnn/round3/models/shared-2400-cuda')
    ap.add_argument('--workers',type=int,default=3)
    ap.add_argument('--split',choices=['validation','evaluation'],required=True)
    ap.add_argument('--start',type=int,default=24000)
    ap.add_argument('--count',type=int,required=True)
    args = ap.parse_args()
    torch.set_num_threads(1)
    plan = b.load(PLAN)
    held = args.split=='evaluation'
    block = 32 if held else 48
    b.require(args.start>=24000 and args.start%block==0 and args.count%block==0,'unbalanced schedule')
    jobs = list(schedule(plan,args.split,args.start,args.count))
    clean,prior,gate = Model(args.model),Model(args.prior),b.load(args.gate)
    runtime = b.fingerprint(jobs,dict(Purpose='regression'))
    b.require(gate['model']==prior.digest and gate['source']==b.sha(Path(bot_nn_outcome.__file__).read_bytes())
              and gate['runtime']==runtime==b.load(args.model/'run.json')['runtime'],'model mismatch')
    policy = Frozen(gate,prior,held)
    policy.subjects = plan['subjects']
    run(args.root,jobs,['base','clean','gate'],clean,policy,args.workers,
        dict(split=args.split,kind='frozen',gate=b.sha(args.gate.read_bytes()),prior=prior.digest))


if __name__=='__main__':
    main()

