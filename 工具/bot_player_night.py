"""Low-disk paired player training. Fresh and resumed runs use the same command."""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor, as_completed
import gzip
import json
import math
import os
from pathlib import Path
import random
import shutil
import tempfile
import time
import traceback
import psutil
import bot_batch as b
import bot_player_pool as roster
import bot_sim_bench as sim
import bot_win_train as w
import bot_isolated_fit as isolated
ISOLATED=False
SEQUENCE=False

PLAN = dict(train=(1224,98300000), dev=(224,98400000), evaluation=(328,98500000))
NAMES = dict(zip(roster.BUILTINS, ("圣公会 BOT", "绿黑速攻 BOT", "黄白法术 BOT")))
CHUNK = 4


def frozen(profiles=None):
    profiles = profiles or roster.profiles()
    b.require(len(profiles)==8 and set(profiles)==set(roster.OPPONENTS), "wrong roster")
    for name, profile in profiles.items():
        if "DeckJson" in profile:
            continue
        path = profile.pop("DeckPath", None)
        f = b.ROOT/path[6:] if path else b.ROOT/"Decks"/(NAMES[name]+".json")
        profile["DeckJson"] = f.read_text(encoding="utf-8-sig")
    return dict(schema=3 if SEQUENCE else 2 if ISOLATED else 1, profiles=profiles, assembly=b.sha(b.DLL.read_bytes()), cards=b.card_data_sha(),
                tools={Path(m.__file__).name:b.sha(Path(m.__file__).read_bytes()) for m in ([b,roster,sim,w,isolated] if ISOLATED else [b,roster,sim,w])},
                runner=b.sha(Path(__file__).read_bytes()),engine=b.sha(b.engine_path().read_bytes()))


def save_zip(path,data):
    b.save(path,gzip.compress(b.encode(data),compresslevel=3,mtime=0))


def read_zip(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def build_cases(plan, manifest):
    result={}
    for tag,(n,seed) in plan.items():
        entries=list(roster.schedule(n,seed,evaluation=tag in ("evaluation", "benchmark"), frozen=manifest["profiles"]))
        for seat,g in entries:
            g["Seats"]=[manifest["profiles"][c["Id"]] for c in g["Seats"]]
        result[tag]=entries
    b.require(len({g['Seed'] for group in result.values() for _,g in group})==sum(map(len,result.values())), 'seed overlap')
    return result


def select(packets, seed):
    # One intervention only. Stratify by family and choice kind, without using outcomes.
    choices=list(w.sample(packets,seed))
    return random.Random(seed+413).choice(choices) if choices else None


def identical(a,b1):
    b.require(all(a[k]==b1[k] for k in ("decks","actionHash","decisionHash","winner")), "unexplained change")


def verify_pair(base, other, target, evaluation):
    if evaluation:
        b.require(not base["packets"] and len(other["packets"])<=1,"unexpected policy intervention")
        if not other["packets"]:
            identical(base,other)
            return None
        target=other["packets"][0]
        b.require(target["Selected"],"unselected policy")
    if target is not None:
        w.check(base,other,target,"alternate")
    return target


def play_chunk(root, tag, cases, manifest, gate, block, part):
    evaluation=tag in ('evaluation','benchmark')
    league='layers' in manifest
    entry=root/'worker.sim.json'
    b.save(entry,dict(Count=len(cases)*(2 if evaluation else 3),Compact=True,Probe=False,
                      IdleMs=60000,Direct=True,Evaluation=evaluation))
    proc=sim.launch(root,entry)
    index=0
    def game(job,seat,mode,packet=None,weights=None,reference=False):
        nonlocal index
        sub=root/f"{index:03}"
        index+=1
        control=dict(Seat=seat,Mode=mode,Target=packet,Weights=weights,**window)
        if league:
            control['Frozen']=[] if reference else parents
        b.save(sub/'branch.json',control)
        source=sub/'input.json'
        b.save(source,job)
        end=time.monotonic()+260
        while not (sub/'receipt.json').exists():
            if proc.poll() is not None or time.monotonic()>end:
                raise RuntimeError(f"worker stopped at {job['Seed']} {mode}")
            time.sleep(.035)
        rr=b.load(sub/'receipt.json')
        b.require(rr["Seed"]==job["Seed"] and rr["SourceSha256"]==b.sha(source.read_bytes()),"input mismatch")
        r=rr["Summary"]
        sim.check(r,job,manifest["assembly"])
        b.require(r["DeckSha256"]==[b.sha(d["DeckJson"].encode()) for d in job["Seats"]],"deck changed")
        applied=b.load(sub/'branch.json.frozen') if control.get('Frozen') else []
        b.require([p['Seat'] for p in applied]==sorted((p['Seat'] for p in control.get('Frozen',[])),
                  key=lambda p:p!=seat),'frozen policy missing')
        return dict(applied=applied,steps=b.load(sub/'branch.json.steps') if SEQUENCE else [],packets=b.load(sub/'branch.json.result'),seat=seat,actions=r["branchActions"],
                    decks=r["DeckSha256"],winner=r["Result"]["Winner"],actionHash=r["ActionsSha256"],
                    decisionHash=r["DecisionsSha256"],result=r["Result"])
    rows=[]
    try:
        if os.name=="nt":
            psutil.Process(proc.pid).nice(psutil.BELOW_NORMAL_PRIORITY_CLASS)
        for seat,g in cases:
            seed=g["Seed"]
            subject=g["Seats"][seat-1]["Id"]
            window=isolated.sequence_window(seed,subject) if SEQUENCE else isolated.window(seed) if ISOLATED else {}
            if league:
                parents=[]
                for side,profile in enumerate(g['Seats'],1):
                    if tag=='benchmark' and side!=seat:
                        continue
                    for layer in manifest['layers'][profile['Id']]:
                        parents.append(dict(Seat=side,Weights=layer['weights'],
                            **isolated.sequence_window(seed+layer['salt'],profile['Id'])))
                window=isolated.sequence_window(seed+manifest['salt'],subject)
            row=dict(seed=seed,seat=seat,first=g['FirstPlayer'],subject=subject,opponent=g["Seats"][2-seat]["Id"])
            if tag=='benchmark':
                a=game(g,seat,"policy",weights={},reference=True)
                c=game(g,seat,"policy",weights={})
                p=None
                if not any(x['Fired'] for x in c['applied']):
                    identical(a,c)
            elif evaluation:
                policy=gate[subject] if league else gate
                a=game(g,seat,"policy",weights={})
                c=game(g,seat,"policy",weights=policy)
                p=isolated.verify(a,c,policy,identical) if ISOLATED else verify_pair(a,c,None,True)
                if p and not ISOLATED:
                    b.require(gate.get(p["Context"],0)>0,"policy not frozen")
            else:
                a=game(g,seat,"collect")
                p=isolated.proposal(a['packets']) if ISOLATED else select(a['packets'],seed)
                if p:
                    same=game(g,seat,"same",p)
                    w.check(a,same,p,"same")
                    c=game(g,seat,"alternate",p)
                    verify_pair(a,c,p,False)
                else:
                    # No decision with two legal offers. Keep deterministic controls out of the fit.
                    same=game(g,seat,"collect")
                    c=game(g,seat,"collect")
                    identical(a,same)
                    identical(a,c)
                row["controlHash"]=same["actionHash"]
            if ISOLATED:
                row.update(window=window,steps=c['steps'],proposal=a['packets'][0] if a['packets'] else None,
                           later=isolated.followup(a,c,p))
            if league:
                row.update(frozenBase=a['applied'],frozenAlt=c['applied'])
            row.update(base=a["winner"],alt=c["winner"],gain=w.reward(c["winner"],seat)-w.reward(a["winner"],seat),
                       target=p,changed=bool(p),family=p["Family"] if p else "none",context=p["Context"] if p else "",
                       baseHash=a["actionHash"],altHash=c["actionHash"],baseDecision=a["decisionHash"],
                       altDecision=c["decisionHash"],results=[a["result"],c["result"]])
            if SEQUENCE:
                b.require(not a['steps'] and (evaluation or not same['steps']),"non-baseline control")
                b.require(not c['steps'] or p and p['Family'] in isolated.ROUTES,"unexpected continuation")
            rows.append(row)
            if block==0 and part==0 and len(rows)==1:
                save_zip(root/'sample.gz',[a,c])
        proc.wait(timeout=45)
        sim.finish(root,proc)
        return rows
    finally:
        if proc.poll() is None:
            proc.kill()
            proc.wait()


def freeze_file(path, data):
    if path.exists():
        b.require(b.encode(b.load(path))==b.encode(data),f"snapshot changed: {path}")
    else:
        b.save(path,data)


def block_job(root,tag,i,cases,manifest,gate):
    path=root/'chunks'/tag/f'{i:04}.gz'
    sig=b.sha(b.encode([b.sha(b.encode(manifest)),tag,i,cases,gate]))
    if path.exists():
        x=read_zip(path)
        b.require(x['signature']==sig and b.sha(b.encode(x['rows']))==x['digest']
                  and [r['seed'] for r in x['rows']]==[g['Seed'] for _,g in cases],"damaged or stale checkpoint")
        return x
    scratch=root/'scratch'
    start=time.monotonic()
    b.require(shutil.disk_usage(root).free>2*1024**3,"disk space low")
    def attempt(group,part):
        tmp=Path(tempfile.mkdtemp(dir=scratch,prefix=f'{tag}-{i}-'))
        try:
            rows=play_chunk(tmp,tag,group,manifest,gate,i,part)
            if (tmp/'sample.gz').exists():
                b.save(root/'samples'/f'{tag}.gz',(tmp/'sample.gz').read_bytes())
            return rows
        except Exception:
            log=tmp/'runner.log'
            save_zip(root/'errors'/tag/f'{i:04}-{part}.gz',
                     dict(seeds=[g['Seed'] for _,g in group],trace=traceback.format_exc(),
                          tail=log.read_bytes()[-12000:].decode(errors='replace') if log.exists() else ''))
            raise
        finally:
            if tmp.resolve().parent==scratch.resolve():
                shutil.rmtree(tmp,ignore_errors=True)
    b.require(b.sha(b.DLL.read_bytes())==manifest['assembly'],'assembly changed')
    try:
        rows=attempt(cases,0)
        split=False
    except Exception:
        split=True
        rows=[]
        for part,(seat,g) in enumerate(cases,1):
            try:
                rows.extend(attempt([(seat,g)],part))
            except Exception as e:
                rows.append(dict(seed=g['Seed'],subject=g['Seats'][seat-1]['Id'],
                                 opponent=g['Seats'][2-seat]['Id'],seat=seat,invalid=str(e)[:400]))
    b.require(b.sha(b.DLL.read_bytes())==manifest['assembly'],'assembly changed')
    out=dict(signature=sig,rows=rows,digest=b.sha(b.encode(rows)),split=split,seconds=time.monotonic()-start)
    save_zip(path,out)
    return out


def model_for(groups):
    train,dev=([r for r in groups[t] if r.get('changed')] for t in ('train','dev'))
    weights,probes,best=w.choose_policy(train,dev)
    cut=best['cut'] if best else .05
    return dict(supported=bool(best),cut=cut,probes=probes,
                weights={k:v for k,v in weights.items() if v>=cut},
                inputs=b.sha(b.encode([train,dev])))


def metrics(rows):
    valid=[r for r in rows if 'invalid' not in r]
    m=w.summarize(valid)
    m.update(invalid=len(rows)-len(valid),changed=sum(r['changed'] for r in valid),
             base=sum(r['base']==r['seat'] for r in valid),alt=sum(r['alt']==r['seat'] for r in valid))
    return m


def report(root,groups,stage,workers,model,splits,seconds):
    totals={t:metrics(rows) for t,rows in groups.items()}
    count=sum(len(rows)*(2 if t=='evaluation' else 3) for t,rows in groups.items())
    valid=sum(m['n']*(2 if t=='evaluation' else 3) for t,m in totals.items())
    ev=groups['evaluation']
    by={s:metrics([r for r in ev if r['subject']==s]) for s in roster.SUBJECTS}
    now=time.strftime('%Y-%m-%d %H:%M:%S')
    data=dict(updated=now,pid=os.getpid(),stage=stage,workers=workers,processed=count,valid=valid,
              splits=splits,workerSeconds=round(seconds,2),totals=totals,subjects=by)
    lines=['# 八套 BOT 夜间训练',f'{now}　{stage}　已处理 {count} / 5000 局，合格 {valid} 局。',
           f'并发上限 {workers}，异常拆分重跑 {splits} 块。重试不重复计数，异常组整组剔除。',
           '','|阶段|合格组|排除组|实际改动|结果改善|结果变差|','|---|---:|---:|---:|---:|---:|']
    for t,label in zip(PLAN,['训练','开发验证','独立评测']):
        m=totals[t]
        lines.append(f"|{label}|{m['n']}|{m['invalid']}|{m['changed']}|{m['up']}|{m['down']}|")
    lines+=['','训练和开发阶段每组包含基线、原动作复现和备选动作。随机尝试的结果不能当作策略胜率。',
            '独立评测每组两局，每局至多选择一项实验方案。计入未触发的对局，平局计半分。','']
    if model is not None:
        label='通过开发筛选' if model['supported'] else '未通过开发筛选，仅作探索性评测'
        lines+=[f"模型{label}，阈值 {model['cut']}，保留 {len(model['weights'])} 项。正式 BOT 保持原样。"]
        if not model['weights']:
            lines+=['无可用权重，本阶段仅验证基线复现。']
        if ISOLATED:
            lines.append("参与评测的决策类别 "+", ".join(model["axes"]))
    if ISOLATED:
        data['breakdown']={}
        for t,rows in groups.items():
            usable=[r for r in rows if r.get('proposal')]
            data['breakdown'][t]=dict(proposed=len(usable),periods=dict(Counter(r['proposal']['Context'].split('|')[1] for r in usable)),
                followups=dict(Counter('executed' if r['later'] else 'missing' for r in usable if r['later'] is not None)))
        lines+=['','各阶段可比较的提案数及发生时段']
        for tag,info in data['breakdown'].items():
            lines.append(f"- {tag} 共 {info['proposed']} 组，{info['periods']}，后续同卡执行 {info['followups']}")
    if SEQUENCE:
        data['routes']={}
        lines+=['','|阶段|方案|改动|改善|变差|当回合对抗现身|行动阶段现身|跨回合现身|未现身|',
                '|---|---|---:|---:|---:|---:|---:|---:|---:|']
        for t,rows in groups.items():
            data['routes'][t]={}
            for axis in (*isolated.ROUTES,'greenArea','waitAbility','waitSpell'):
                subset=[r for r in rows if r.get('family')==axis]
                if not subset: continue
                x=w.summarize(subset)
                times=Counter('missing' if not r['later'] else 'next' if not r['later']['current'] else
                              'combat' if r['later']['phase'].startswith(('PreCombat','Combat')) else
                              'main' if r['later']['phase'].startswith('Action') else 'other'
                              for r in subset if axis in isolated.ROUTES)
                data['routes'][t][axis]=dict(x,timing=dict(times))
                lines.append(f"|{t}|{axis}|{x['n']}|{x['up']}|{x['down']}|{times['combat']}|{times['main']}|{times['next']}|{times['missing']}|")
        lines+=['','instant 立即现身，eye 调查前，battle 战斗前，adapt 根据局面，hold 留至下回合，greenArea 绿黑换区。']
    if ev:
        lines+=['','|独立评测|配对数|基线胜|候选胜|改善 / 变差|得分率变化|','|---|---:|---:|---:|---:|---:|']
        for s,m in [*by.items(),('合计',totals['evaluation'])]:
            lines.append(f"|{NAMES.get(s,s)}|{m['n']}|{m['base']}|{m['alt']}|{m['up']} / {m['down']}|{m['mean']*100:+.2f} 个百分点|")
    if stage=='完成':
        data['matchups']={s:{o:metrics([r for r in ev if r['subject']==s and r['opponent']==o])
                             for o in roster.OPPONENTS if o!=s} for s in roster.SUBJECTS}
        b.save(root/'summary.json',data)
    b.save(root/'progress.json',data)
    b.save(root/'训练报告.md',('\n'.join(lines)+'\n').encode())


def run(root,workers,pilot):
    manifest=frozen()
    manifest.update(plan=PLAN,chunk=CHUNK)
    freeze_file(root/'manifest.json',manifest)
    schedule=build_cases(PLAN,manifest)
    groups={t:[] for t in PLAN}
    model=None
    splits=seconds=0
    def update(stage):
        report(root,groups,stage,workers,model,splits,seconds)
    try:
        for tag,entries in schedule.items():
            if tag=='evaluation':
                model=isolated.model_for(groups) if ISOLATED else model_for(groups)
                freeze_file(root/'model.json',model)
            gate=model['weights'] if model else {}
            if pilot:
                entries=entries[:4*CHUNK]
            with ThreadPoolExecutor(max_workers=workers) as pool:
                jobs=[pool.submit(block_job,root,tag,k//CHUNK,entries[k:k+CHUNK],manifest,gate)
                      for k in range(0,len(entries),CHUNK)]
                try:
                    for f in as_completed(jobs):
                        x=f.result()
                        groups[tag].extend(x['rows'])
                        splits+=int(x['split'])
                        seconds+=x['seconds']
                        update(tag)
                        n=len(groups[tag])
                        if n>=40:
                            b.require(sum('invalid' in r for r in groups[tag])<=n*.1,'high failure rate')
                finally:
                    for job in jobs:
                        job.cancel()
            groups[tag].sort(key=lambda r:r['seed'])
            if pilot:
                update('续跑验证')
                return
        b.require(manifest==dict(frozen(),plan=PLAN,chunk=CHUNK),'inputs changed')
        update('完成')
    except BaseException:
        update('中止')
        raise


if __name__=='__main__':
    import sys
    if '--single-batch' not in sys.argv:
        import bot_player_generation
        bot_player_generation.main()
        sys.exit(0)
    sys.argv.remove('--single-batch')
    import msvcrt
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root',type=Path)
    parser.add_argument('--workers',type=int,default=4,choices=range(1,5))
    parser.add_argument('--pilot',action='store_true')
    parser.add_argument('--isolated',action='store_true')
    parser.add_argument('--sequence',action='store_true')
    args=parser.parse_args()
    SEQUENCE=args.sequence
    ISOLATED=args.isolated or SEQUENCE
    if ISOLATED:
        PLAN=isolated.SEQUENCE_PLAN if SEQUENCE else isolated.PLAN
    (args.root/'scratch').mkdir(parents=True,exist_ok=True)
    with open(args.root/'lock','a+b') as lock:
        lock.seek(0)
        msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        run(args.root,args.workers,args.pilot)

