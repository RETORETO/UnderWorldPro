"""Collect balanced 24-game shards. Failed shards are kept intact outside the accepted list."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import bot_batch as b
from bot_nn_collect import PLAN, schedule


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('--jobs',type=int,default=3,choices=range(1,9))
    ap.add_argument('--offset',type=int,default=0,help='offset in 24-game blocks, applied to both splits')
    args = ap.parse_args()
    b.require(0<=args.offset<=4045,'unsafe offset')
    root = args.root.resolve()
    root.mkdir(parents=True,exist_ok=True)
    plan = b.load(PLAN)
    accepted = dict(train=[],validation=[])
    runtime = None
    for i in range(1,121):
        for split,limit in [('validation',5),('train',100)]:
            if len(accepted[split])>=limit or (split=='validation' and i>1 and i%10!=1):
                continue
            index = args.offset+i
            name = f'{split}-{index:03}'
            raw, packed = root/'raw'/name,root/'packed'/name
            b.require(shutil.disk_usage(root).free>10*1024**3,'less than 10 GiB free')
            cmd = [sys.executable,'-X','utf8']
            if not raw.exists():
                rc = subprocess.call(cmd+[str(PLAN.with_name('bot_nn_collect.py')),'--out',str(raw),
                                     '--split',split,'--start',str(index*24),'--jobs',str(args.jobs)])
                b.require((raw/'result.json').exists(),'interrupted collection or runtime change')
            if not (raw/'result.json').exists():
                print('incomplete shard',name,flush=True)
                continue
            rows = b.load(raw/'result.json')['rows']
            if not all(r['ok'] for r in rows):
                b.require(sum(r['ok'] for r in rows)>=20,'too many failures')
                print('quarantined',name,flush=True)
                continue
            if not (packed/'manifest.json').exists():
                subprocess.run(cmd+[str(PLAN.with_name('bot_nn_pack.py')),str(raw),str(packed)],check=True)
            m = b.load(packed/'manifest.json')
            meta = m['meta']
            if runtime is None:
                runtime = meta['runtime']
            b.require(meta['runtime']==runtime and meta['plan']==plan and meta['split']==split
                      and meta['jobs']==list(schedule(plan,split,index*24,24)), 'incompatible shard')
            accepted[split].append(name)
            b.save(root/'accepted.json',accepted)
            print('accepted',name,len(accepted['train'])*24,len(accepted['validation'])*24,flush=True)
        if len(accepted['train'])==100 and len(accepted['validation'])==5:
            return
    raise RuntimeError('insufficient valid games')


if __name__=='__main__':
    main()

