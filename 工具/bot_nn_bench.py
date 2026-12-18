"""Paired offline reranking trial. Never runs on live clients or produces training records."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import math
import os
from pathlib import Path
import time
import numpy as np
import torch
from bot_nn_collect import b, PLAN, schedule, validate_match
from bot_nn_pack import pack
from bot_nn_features import compile_game, DECKS
from bot_nn_train import Ranker, batches, step, WEIGHT


class Model:
    def __init__(self, folder):
        meta = b.load(folder/'run.json')
        path = folder/'best.pt'
        self.digest = b.sha(path.read_bytes())
        b.require(self.digest==b.load(folder/'result.json')['checkpoint'], 'corrupt weights')
        state = torch.load(path,map_location='cpu',weights_only=True)
        b.require(b.sha((folder/'run.json').read_bytes())==state['run'] and meta['decks']==DECKS
                  and WEIGHT==meta['nonPassWeight'], 'wrong model')
        for src in ('bot_nn_train.py','bot_nn_features.py','bot_nn_pack.py'):
            b.require(meta['source'][src]==b.sha(PLAN.with_name(src).read_bytes()),'encoder drift')
        self.net = Ranker(*state['shape'])
        self.net.load_state_dict(state['weights'])
        self.net.eval()
        self.vocab = {int(k):v for k,v in meta['vocab'].items()}
        self.pass_id = meta['kinds']['Pass']

    @torch.inference_mode()
    def score(self, packet, job, seat, selector=None):
        frame = json.loads(packet['frame'])
        options = packet['options']
        b.require(frame['seat']==seat and not frame['choice'] and len(options)>1,'wrong observation')
        # Use the same feature compiler. Dummy labels carry no information to the network.
        opts = [dict(o,Seat=seat,DecisionIndex=0,SacrificePrice=0,SacrificeUids=None,
                     CoreRenown=None) for o in options]
        first = opts[0]
        d = dict(Seat=seat,Turn=frame['state'][0],Phase=frame['state'][1],AreaSlot=frame['state'][2],
                 SelectedKind=first['Kind'],SelectedKey=first['Key'],SelectedArguments=first['Args'],
                 ActivationMaterials=None,VariableMana=None)
        shell = dict(Opportunities=opts,ScoreTraces=[],ActionDecisions=[d],ChoiceDecisions=[],Result=dict(Winner=0))
        g = pack(shell,[packet['frame']],{})
        if not g['label'][0,1] or len(g['action'])!=len(opts):
            return -1, dict(skip='ambiguous')
        # Only the observed seat contributes a deck embedding, including vs held-out decks.
        own = job['Input']['Seats'][seat-1]
        data = compile_game(g,dict(Input=dict(Seats=[own,own])),self.vocab)
        batch = next(batches(data,np.array([0]),1,'cpu'))
        _,scores,_,_ = step(self.net,batch,self.pass_id)
        scores = scores[0].numpy()
        b.require(np.isfinite(scores).all(),'invalid logits')
        # These four action kinds have no ability, material, or variable cost variants.
        refs = {c['id']:n for n,c in enumerate(frame['cards'],1)}
        by_ref = {tuple(refs.get(arg,0) for arg in (o['Args']+[None]*3)[:3]):i for i,o in enumerate(opts)}
        ordered = [by_ref[tuple(row[1:4])] for row in g['action']]
        b.require(len(set(ordered))==len(opts),'nonunique action')
        teacher = next(i for i,x in enumerate(ordered) if opts[x]['Key']==packet['original'])
        if selector is not None:
            return selector(data,ordered,teacher,scores)
        top = int(scores.argmax())
        margin = float(scores[top]-scores[teacher])
        change = margin>=math.log(2) and not (data[4][[top,teacher]]==1).any()
        return (ordered[top] if change else -1), dict(kind=first['Kind'],turn=d['Turn'],n=len(opts),
            original=packet['original'],predicted=opts[ordered[top]]['Key'],margin=margin,change=bool(change))


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('out',type=Path)
    ap.add_argument('--model',type=Path,default=b.ROOT/'logs/botnn/round3/models/shared-2400-cuda')
    ap.add_argument('--start',type=int,default=10000)
    ap.add_argument('--count',type=int,default=48)
    ap.add_argument('--mode',choices=['shadow','mixed'],default='mixed')
    args = ap.parse_args()
    torch.set_num_threads(1)
    model = Model(args.model)
    root = args.out.resolve()
    root.mkdir(parents=True,exist_ok=False)
    plan = b.load(PLAN)
    jobs = list(schedule(plan,'smoke',args.start,args.count))
    runtime = b.fingerprint(jobs,dict(Purpose='regression'))
    engine = b.engine_path()
    os.environ.pop('UW_NN_TRACE_DIR',None)
    os.environ.pop('UW_BOT_LONG_REGRESSION',None)
    b.save(root/'bench.json',dict(mode=args.mode,model=model.digest,jobs=jobs,runtime=runtime,plan=plan))
    rows = {}
    def launch(job,leg):
        uid = job['Id']
        dest = root/leg/uid
        entry = dest/'input.json'
        b.save(entry,job['Input'])
        _,log,ok = b.run_suite(engine,dest/'runner',['--only=BotBugScreenTests',f'--bot-experiment={entry}'],320)
        paths = b.match_paths(log)
        b.require(ok and len(paths)==1,'match failed '+uid)
        report = b.load(Path(paths[0]))
        validate_match(plan,job,runtime,report)
        b.verify_payment_log(log.read_bytes())
        return dict(winner=report['Result']['Winner'],turn=report['Result']['Turn'],
                    actions=report['ActionsSha256'],decisions=report['DecisionsSha256'],report=paths[0])

    for leg in ('base',args.mode):
        folder = root/leg
        os.environ['UW_NN_COMPARE_DIR']=str(folder)
        with ThreadPoolExecutor(3) as pool:
            pending = {}
            for i,job in enumerate(jobs):
                uid = job['Id']
                seat = 1+(i//24)%2
                dest = folder/uid
                dest.mkdir(parents=True)
                if leg!='base':
                    (dest/f'seat-{seat}').touch()
                rows.setdefault(uid,dict(seed=job['Input']['Seed'],seat=seat,
                                         deck=job['Input']['Seats'][seat-1]['Id'],events=[]))
                pending[uid] = (job,seat,dest,pool.submit(launch,job,leg))
            while pending:
                for uid,(job,seat,dest,future) in list(pending.items()):
                    r = rows[uid]
                    if future.done():
                        try:
                            r[leg] = future.result()
                        except Exception:
                            for _,_,_,queued in pending.values():
                                queued.cancel()
                            raise
                        del pending[uid]
                        b.save(dest/'receipt.json',r)
                        print(leg,r['seed'],r[leg]['winner'],len(r['events']),flush=True)
                    elif leg!='base':
                        serial = len(r['events'])+1
                        request = dest/f'{serial}.request'
                        if request.exists():
                            t = time.perf_counter()
                            try:
                                packet = b.load(request)
                            except PermissionError:
                                continue  # Windows may briefly lock the rename
                            idx,event = model.score(packet,job,seat)
                            event['ms'] = round((time.perf_counter()-t)*1000,3)
                            r['events'].append(event)
                            b.save(dest/f'{serial}.reply',idx if leg=='mixed' else -1)
                time.sleep(.001)
    b.require(runtime==b.fingerprint(jobs,dict(Purpose='regression')),'runtime drift')
    for r in rows.values():
        if args.mode=='shadow' or not any(e.get('change') for e in r['events']):
            b.require(all(r['base'][k]==r[args.mode][k] for k in ('winner','actions','decisions')),'unexpected drift')
    b.require(any(r['events'] for r in rows.values()),'rank hook inactive')
    b.save(root/'results.json',rows)


if __name__=='__main__':
    main()

