"""Local CPU simulation benchmark. Run from project root. No model API calls."""
import argparse
import itertools
import os
from pathlib import Path
import subprocess
import time
import shutil
import threading
from concurrent.futures import ThreadPoolExecutor
import psutil
import bot_batch as b

DECKS = [('white-anglican','angel-pivot'), ('green-black-renown','renown-victory'),
         ('red-black-bell','curve-patient-eye'), ('yellow-white-spells','spell-force-window')]

def job(index, seed):
    pair = list(itertools.combinations(DECKS, 2))[index % 6]
    if index // 6 % 2:
        pair = pair[::-1]
    return dict(Seed=seed+index, Purpose='training', Full=True, FirstPlayer=1+(index+index//12)%2,
                Seats=[dict(Id=d, Difficulty='Medium', StrategyVersion=s) for d,s in pair])

def launch(folder, manifest):
    engine = b.engine_path()
    env = dict(os.environ, TEST_BUFFER_LOG='1', UW_TIMING_REPORT_DIR=str(folder))
    for key in ('UW_NN_TRACE_DIR','UW_NN_COMPARE_DIR','UW_WIN_BRANCH'):
        env.pop(key, None)
    cmd = [str(engine),'--headless','--path',str(b.ROOT),'res://Scenes/TestsRunner.tscn','--',
           '--only=BotBugScreenTests',f'--bot-experiment={manifest}',f'--report={folder/"suite.json"}']
    if os.environ.get('UW_BENCH_FILE_LOG')=='1':
        with (folder/'runner.log').open('wb') as log:
            return subprocess.Popen(cmd,cwd=b.ROOT,env=env,stdout=log,stderr=subprocess.STDOUT)
    # Drain during interactive branch submission as well. Direct writes from
    # Godot to a Windows file can block on every line.
    proc=subprocess.Popen(cmd,cwd=b.ROOT,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    def drain():
        try:
            with proc.stdout, (folder/'runner.log').open('wb') as log:
                shutil.copyfileobj(proc.stdout,log,65536)
        except OSError as exc:
            proc.log_error=exc
    proc.reader=threading.Thread(target=drain)
    proc.reader.start()
    return proc

def finish(folder, proc):
    if hasattr(proc,'reader'):
        proc.reader.join()
        if hasattr(proc,'log_error'):
            raise proc.log_error
    log = folder/'runner.log'
    b.require(proc.returncode==0 and b.load(folder/'suite.json')['ok'], f'engine failed: {log}')
    b.verify_payment_log(log.read_bytes())
    return b.match_paths(log)

def check(row, game, assembly):
    b.require(row['Outcome']=='terminal' and row['FairPlay'] and not row['Rejections']
              and not row['AcknowledgedNoOps'] and not any(row['HardDeckReorders'])
              and row['FirstPlayer']==game['FirstPlayer'] and row['AssemblySha256']==assembly
              and row['Result']['Winner'] in [1,2], 'invalid match')
    return [row[key] for key in ('DeckSha256','ActionsSha256','DecisionsSha256','Result')]

def play(folder, games, mode, assembly):
    cold = mode=='cold'
    if cold:
        entry = folder/'input.json'
        b.save(entry,games[0])
    else:
        entry = folder/'bench.sim.json'
        evaluation = games[0]['Purpose']=='evaluation'
        b.require(all(g['Purpose']==games[0]['Purpose'] for g in games),'mixed simulator partitions')
        b.save(entry,dict(Count=len(games),Compact=mode!='full',Probe=mode=='probe',IdleMs=1000,Direct=mode=='direct',Evaluation=evaluation))
        for j,game in enumerate(games):
            b.save(folder/f'{j:03}'/'input.json',game)
    p=launch(folder,entry)
    try:
        p.wait(timeout=260*len(games))
    except subprocess.TimeoutExpired:
        p.kill()
        p.wait()
        raise
    paths=finish(folder,p)
    result=[]
    for j,g in enumerate(games):
        if cold:
            b.require(len(paths)==1,'expected one report')
            r=b.load(Path(paths[0]))
            b.require(r['Seed']==g['Seed'] and r['ExperimentSha256']==b.sha(entry.read_bytes()),'input mismatch')
            row=dict(Seed=r['Seed'],Summary={k:r[k] for k in ['DeckSha256','AssemblySha256','ActionsSha256',
                'DecisionsSha256','Outcome','Result','FairPlay','Rejections','AcknowledgedNoOps','HardDeckReorders','FirstPlayer','ElapsedMs']})
            row['Summary'].update(actions=len(r['Actions']),decisions=len(r['ActionDecisions']),choices=len(r['ChoiceDecisions']),
                candidates=sum(len(a['Candidates'] or [])>1 for a in r['ActionDecisions']),
                thinkMs=sum(t['TotalMs'] for t in r['DecisionTiming']))
        else:
            sub=folder/f'{j:03}'
            row=b.load(sub/'receipt.json')
            b.require(row['Seed']==g['Seed'] and row['SourceSha256']==b.sha((sub/'input.json').read_bytes()),'input mismatch')
        row['fingerprint']=check(row['Summary'],g,assembly)
        result.append(row)
    return result

def measure(root, games, mode, workers, assembly):
    folder=root/f'{mode}-{workers}'
    folder.mkdir(parents=True)
    groups=[[g] for g in games] if mode=='cold' else [games[i::workers] for i in range(workers)]
    start=time.monotonic()
    peak=0
    low=psutil.virtual_memory().available
    current=psutil.Process()
    with ThreadPoolExecutor(workers) as pool:
        futures=[pool.submit(play,folder/str(i),g,mode,assembly) for i,g in enumerate(groups)]
        while not all(f.done() for f in futures):
            rss=0
            for proc in current.children(recursive=True):
                try:
                    rss+=proc.memory_info().rss
                except psutil.Error:
                    continue
            peak=max(peak,rss)
            low=min(low,psutil.virtual_memory().available)
            time.sleep(.1)
        rows=sorted([r for f in futures for r in f.result()],key=lambda r:r['Seed'])
    secs=time.monotonic()-start
    stats=dict(mode=mode,log='file' if os.environ.get('UW_BENCH_FILE_LOG')=='1' else 'pipe',workers=workers,games=len(rows),seconds=round(secs,3),
        hourly=round(len(rows)*3600/secs),peakMiB=round(peak/2**20),minFreeMiB=round(low/2**20),
        bytes=sum(f.stat().st_size for f in folder.rglob('*') if f.is_file()))
    print(stats,flush=True)
    b.save(folder/'metrics.json',dict(stats=stats,rows=rows))
    return rows

def branch_test(folder, game, seat, assembly):
    """Feed a live worker a baseline, a same-action replay and one legal alternative."""
    entry=folder/'driver.sim.json'
    b.save(entry,dict(Count=3,Compact=False,Probe=False,IdleMs=30000,Direct=True))
    start=time.monotonic()
    proc=launch(folder,entry)
    output=[]
    target=None
    try:
        for i,mode in enumerate(('collect','same','alternate')):
            sub=folder/f'{i:03}'
            b.save(sub/'branch.json',dict(Mode=mode,Seat=seat,Target=target,Weights=None))
            b.save(sub/'input.json',game)
            deadline=time.monotonic()+260
            while not (sub/'receipt.json').exists():
                if proc.poll() is not None or time.monotonic()>deadline:
                    raise RuntimeError(f'worker stopped before receipt, see {folder}')
                time.sleep(.02)
            receipt=b.load(sub/'receipt.json')
            check(receipt['Summary'],game,assembly)
            report=b.load(sub/'match.json')
            packets=b.load(sub/'branch.json.result')
            result=dict(packets=packets,seat=seat,actions=report['Actions'],decks=report['DeckSha256'],
                        winner=report['Result']['Winner'],actionHash=report['ActionsSha256'],
                        decisionHash=report['DecisionsSha256'])
            if not i:
                b.require(packets,'no alternate actions')
                target=min(packets,key=lambda x:abs(x['Index']-len(report['ActionDecisions'])//2))
                base=result
            else:
                import bot_win_train
                bot_win_train.check(base,result,target,mode)
            output.append([mode,receipt['elapsedMs'],result['winner'],len(result['actions'])])
        proc.wait(timeout=30)
        finish(folder,proc)
    finally:
        if proc.poll() is None:
            proc.kill()
            proc.wait()
    info=dict(seed=game['Seed'],target=target,seconds=time.monotonic()-start,results=output)
    b.save(folder/'verified.json',info)
    print(game['Seed'],target['Turn'],target['Index'],target['BaseKind'],target['AltKind'],output,flush=True)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('-o',type=Path,required=True)
    parser.add_argument('--count',type=int,default=12)
    parser.add_argument('--seed',type=int)
    parser.add_argument('--branches',type=int,default=0,help='number of same/alternate branch triplets')
    parser.add_argument('--runs',default='cold:1,full:1,compact:1,direct:1,direct:4,direct:8,probe:1')
    parser.add_argument('--soak-workers',type=int,default=0,
                        help='each extra worker repeats the whole seed set in rotated order')
    parser.add_argument('--pool',choices=('legacy','players','evaluation'),default='legacy')
    parser.add_argument('--offset',type=int,default=0,help='global offset in the player schedule')
    args=parser.parse_args()
    if args.seed is None:
        args.seed={'legacy':98101000,'players':98300000,'evaluation':98500000}[args.pool]
    b.require(args.offset>=0 and (not args.offset or args.pool!='legacy'), 'invalid offset')
    b.require(args.pool!='evaluation' or not args.branches, 'no training branches during evaluation')
    b.require(args.count>0 and 0<=args.soak_workers<=32 and
              (not args.soak_workers or args.count<=128), 'invalid soak or game count')
    root=args.o.resolve()
    root.mkdir(parents=True,exist_ok=False)
    assembly=b.sha(b.DLL.read_bytes())
    if args.pool == 'legacy':
        games=[job(i,args.seed) for i in range(args.count)]
        seats=[1+i%2 for i in range(args.count)]
    else:
        import bot_player_pool
        seats,games=zip(*bot_player_pool.schedule(args.count,args.seed,evaluation=args.pool=='evaluation',start=args.offset))
        b.save(root/'schedule.json',dict(pool=args.pool,assembly=assembly,subjectSeats=seats,games=games))
    baseline=None
    for run in filter(None,args.runs.split(',')):
        mode,w=run.split(':')
        b.require(mode in ['cold','full','compact','probe','direct'] and 1<=int(w)<=len(games) and (mode=='cold' or len(games)<=128*int(w)), 'invalid batch size or mode')
        rows=measure(root,games,mode,int(w),assembly)
        if baseline is None:
            baseline=rows
        mismatches=[x['Seed'] for x,y in zip(rows,baseline) if x['fingerprint']!=y['fingerprint']]
        b.require(not mismatches,f'non-reproducible seeds {mismatches}')
    if args.soak_workers:
        workers=args.soak_workers
        rotated=[games[(t+w)%len(games)] for t in range(len(games)) for w in range(workers)]
        rows=measure(root/'soak',rotated,'direct',workers,assembly)
        seen={r['Seed']:r['fingerprint'] for r in baseline or []}
        for row in rows:
            key=row['Seed']
            b.require(seen.setdefault(key,row['fingerprint'])==row['fingerprint'],
                      f'worker state leaked or replay diverged at seed {key}')
    b.require(0<=args.branches<=len(games),'invalid branch count')
    for i in range(args.branches):
        branch_test(root/f'branch-{i}',games[i],seats[i],assembly)
    b.require(assembly==b.sha(b.DLL.read_bytes()),'assembly changed')
    print('Simulation checks complete.',flush=True)

if __name__=='__main__':
    main()
