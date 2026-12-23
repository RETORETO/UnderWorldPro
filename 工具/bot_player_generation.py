"""Synchronous eight-deck offline generations. Never writes to the player release."""
import argparse
import contextlib
import os
import shutil
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

import bot_player_night as n
import bot_batch as b
import bot_player_pool as pool
import bot_isolated_fit as fit

IDS = pool.SUBJECTS
NAMES = dict(zip(IDS, ("圣公会", "绿黑速攻", "黄白法术", "蓝黑王座会", "现代红黑",
                       "红黄鸣钟", "午夜电台", "黑白复活")))
ROOT = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "UnderWorldPro/BotTraining/eight-sync-4000-r2"


def digest(value):
    return b.sha(b.encode(value))


def assets(root):
    files = [root / name for name in ("GodotPath.txt", "project.godot", "Scenes/TestsRunner.tscn")]
    for folder, pattern in ((".godot/mono/temp/bin/Debug", "*"), ("Cards", "*.json"),
                            ("Cards/Data", "**/*.tres"), ("Decks", "*.json"), ("Script", "**/*.cs"),
                            ("Cards", "**/*.cs"), ("Scenes", "**/*.tscn")):
        files.extend(p for p in (root/folder).glob(pattern) if p.is_file() and p.suffix != ".pdb")
    return {p.relative_to(root).as_posix(): b.sha(p.read_bytes()) for p in set(files)}


def initialize(root):
    # Build the immutable runtime in a sibling folder, then publish by directory rename.
    base = root/"zero"
    if base.exists():
        return
    state = n.frozen()
    profiles = state["profiles"]
    for deck in profiles.values():
        b.require(sum(x["copies"] for x in n.json.loads(deck["DeckJson"])["cards"]) == 50, "deck size")
    with tempfile.TemporaryDirectory(dir=root) as tmp:
        staging = Path(tmp)/"zero"
        dest = staging/"runtime"
        files = assets(b.ROOT)
        for rel in files:
            (dest/rel).parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(b.ROOT/rel, dest/rel)
        b.require(assets(dest) == files and n.frozen() == state, "runtime changed during copy")
        zero = dict(number=0, profiles=profiles, layers={d:[] for d in IDS}, order=IDS,
                    runtime=digest(files), engine=state["engine"], assembly=state["assembly"], cards=state["cards"])
        b.save(staging/"baseline.json", zero)
        b.save(staging/"digest.json", digest(zero))
        staging.rename(base)


@contextlib.contextmanager
def pinned(root):
    zero = b.load(root/"zero/baseline.json")
    origin, dll = b.ROOT, b.DLL
    b.require(digest(zero)==b.load(root/"zero/digest.json") and list(IDS)==zero["order"], "baseline changed")
    try:
        b.ROOT = root/"zero/runtime"
        b.DLL = b.ROOT/dll.relative_to(origin)
        check_runtime(zero)
        yield zero
    finally:
        b.ROOT, b.DLL = origin, dll


def check_runtime(zero):
    b.require(digest(assets(b.ROOT)) == zero["runtime"] and b.sha(b.DLL.read_bytes()) == zero["assembly"]
              and b.card_data_sha() == zero["cards"] and b.sha(b.engine_path().read_bytes()) == zero["engine"],
              "frozen runtime changed")


def plan(number):
    b.require(1 <= number <= 9000, "invalid generation")
    start = 110000000 + 100000 * number
    return dict(train=(1224,start), dev=(224,start+20000), evaluation=(328,start+40000))

def train_models(groups):
    # A private fit takes precedence. A shared fit still needs local evaluation.
    inputs = {t:groups[t] for t in ("train","dev")}
    shared = fit.model_for(inputs)
    candidates = {}
    for deck in IDS:
        own = {t:[r for r in rows if r['subject']==deck] for t,rows in inputs.items()}
        private = fit.model_for(own)
        source = private if private['supported'] else shared
        weights = source['weights'] if source['supported'] else {}
        local = [r for r in own['dev'] if r.get('changed') and fit.fires(weights,r['context'])]
        candidates[deck] = dict(private=private, localDev=n.metrics(local),
            source='private' if private['supported'] else 'shared' if weights else 'none',
            weights=weights if sum(r['gain'] for r in local)>=0 else {})
    return dict(shared=shared, decks=candidates)


def decisions(rows, models, expected):
    result = {}
    for deck in IDS:
        test = [r for r in rows if r['subject']==deck]
        stats = n.metrics(test)
        candidate = models['decks'][deck]
        reasons = []
        if not candidate['weights']:
            reasons.append("未通过开发筛选")
        if len(test)!=expected or stats['invalid'] or len({r['seed'] for r in test})!=expected:
            reasons.append("配对不完整")
        if {r['opponent'] for r in test} != set(IDS)-{deck}:
            reasons.append("对手覆盖不足")
        if stats['changed']<4:
            reasons.append("实际触发少于4组")
        if stats['up']-stats['down']<2:
            reasons.append("净增胜局不足2")
        result[deck]=dict(stats, reasons=reasons, approved=not reasons, source=candidate['source'])
    return result


def successor(state, models, results, salt):
    layers = {}
    for deck in IDS:
        layers[deck] = list(state['layers'][deck])
        if results[deck]['approved']:
            weights=models['decks'][deck]['weights']
            b.require(weights, "empty promotion")
            layers[deck].append(dict(weights=weights,salt=salt))
    return dict(state, number=state['number']+1, layers=layers, parent=digest(state))


def current(root, zero):
    if not (root/'current.json').exists():
        return zero
    pointer=b.load(root/'current.json')
    state=b.load(root/f"g{pointer['number']:04}"/'generation.json')
    b.require(pointer==dict(number=state['number'],digest=digest(state)) and
              state['runtime']==zero['runtime'] and state['profiles']==zero['profiles'], "generation mismatch")
    return state


def publish(root, state, next_state):
    # The only mutable publication is a single atomic pointer, written last.
    b.require(next_state['number']==state['number']+1 and next_state['parent']==digest(state),
              "stale parent")
    number=next_state['number']
    n.freeze_file(root/f"g{number:04}"/"generation.json",next_state)
    b.save(root/'current.json',dict(number=number,digest=digest(next_state)))


def summarize(folder, groups, results, number, status):
    details = {}
    lines=[f"# 八套同步迭代 G{number} · {status}", "",
           "|卡组|基线胜|候选胜|触发|转胜|转负|处理|", "|---|---:|---:|---:|---:|---:|---|"]
    rows=groups.get('evaluation',groups.get('benchmark',[]))
    for deck in IDS:
        m=results[deck]
        details[deck]={o:n.metrics([r for r in rows if r['subject']==deck and r['opponent']==o])
                       for o in IDS if o!=deck}
        decision="、".join(m['reasons']) or "通过"
        lines.append(f"|{NAMES[deck]}|{m['base']}|{m['alt']}|{m['changed']}|{m['up']}|{m['down']}|{decision}|")
    lines.extend(["","仅统计正常终局，未触发的配对也进入分母。门槛用于离线筛选，不代表统计显著。"])
    summary=dict(generation=number, status=status, subjects=results, matchups=details,
                 totals={tag:n.metrics(items) for tag,items in groups.items()})
    b.save(folder/'summary.json',summary)
    b.save(folder/'训练报告.md',("\n".join(lines)+"\n").encode())
    return summary

def run(root,number,workers,mode):
    n.SEQUENCE=n.ISOLATED=True
    root.mkdir(parents=True, exist_ok=True)
    initialize(root)
    with pinned(root) as zero:
        state=current(root,zero)
        if mode=='init':
            return state['number']
        benchmark = mode=='benchmark'
        if benchmark:
            b.require(number==state['number'], "benchmark the current generation")
            stages=dict(benchmark=(224,110000000+100000*number+60000))
            folder=root/f"benchmark-{number:04}"
        else:
            if mode=='train' and number==state['number'] and number>0:
                return b.load(root/f'g{number:04}'/'summary.json')
            b.require(number==state['number']+1, "request exactly the next generation")
            stages=plan(number)
            folder=root/f"g{number:04}"
            if mode=='smoke':
                stages=dict(train=(8,109920000), dev=(0,109930000),evaluation=(8,109940000))
                folder=root/f"smoke-{number:04}"
        (folder/'scratch').mkdir(parents=True,exist_ok=True)
        manifest=dict(n.frozen(state['profiles']),schema=4,plan=stages,chunk=n.CHUNK,
                      parent=digest(state),zero=digest(zero),layers=state['layers'],salt=number*100003,
                      generationRunner=b.sha(Path(__file__).read_bytes()))
        n.freeze_file(folder/'manifest.json',manifest)
        schedule=n.build_cases(stages,manifest)
        groups={tag:[] for tag in schedule}
        processed=invalid=splits=0
        def progress(stage):
            info=dict(processed=processed,invalidPairs=invalid,splits=splits,stage=stage,
                      generation=number,workers=workers,mode=mode,updated=time.strftime('%Y-%m-%d %H:%M:%S'))
            b.save(folder/'progress.json',info)
        for tag,items in schedule.items():
            gate={}
            if tag=='evaluation':
                models=train_models(groups)
                n.freeze_file(folder/'model.json',models)
                gate={d:models['decks'][d]['weights'] for d in IDS}
            if mode=='pilot':
                items=items[:8]
            with ThreadPoolExecutor(max_workers=workers) as ex:
                jobs=[ex.submit(n.block_job,folder,tag,i//n.CHUNK,items[i:i+n.CHUNK],manifest,gate)
                      for i in range(0,len(items),n.CHUNK)]
                try:
                    for future in as_completed(jobs):
                        chunk=future.result()
                        groups[tag].extend(chunk['rows'])
                        processed+=len(chunk['rows'])*(2 if tag in ('evaluation','benchmark') else 3)
                        invalid+=sum('invalid' in r for r in chunk['rows'])
                        splits+=int(chunk['split'])
                        progress(tag)
                        b.require(invalid<=max(2,processed//30), "too many failed pairs")
                finally:
                    for job in jobs:
                        job.cancel()
            groups[tag].sort(key=lambda r:r['seed'])
            if mode=='pilot':
                progress("paused")
                return processed
        check_runtime(zero)
        b.require(digest(current(root,zero))==manifest['parent'] and
                  manifest['generationRunner']==b.sha(Path(__file__).read_bytes()) and
                  all(manifest[k]==v for k,v in n.frozen(state['profiles']).items() if k!='schema'),
                  "batch inputs changed")
        if benchmark:
            results={}
            for d in IDS:
                rows=[r for r in groups['benchmark'] if r['subject']==d]
                results[d]=dict(n.metrics(rows),reasons=['对照第0代'],approved=False)
                results[d]['changed']=sum(any(a['Fired'] for a in r.get('frozenAlt',[])) for r in rows)
            status="第0代对照"
        else:
            results=decisions(groups['evaluation'],models,stages['evaluation'][0]//len(IDS))
            status="同步换代" if mode=='train' else "流程测试，不换代"
        report=summarize(folder,groups,results,number,status)
        if mode=='train':
            publish(root,state,successor(state,models,results,manifest['salt']))
        progress("complete")
        return report


def main():
    import msvcrt
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path,nargs='?',default=ROOT)
    parser.add_argument("--generation",type=int,required=True)
    parser.add_argument("--workers",type=int,choices=range(1,5),default=2)
    group=parser.add_mutually_exclusive_group()
    for flag in ("init","smoke","pilot","benchmark","train"):
        group.add_argument("--"+flag,action="store_const",dest="mode",const=flag)
    parser.add_argument("--sequence",action="store_true",help="sequence is already the default")
    args=parser.parse_args()
    root=args.root.resolve()
    root.mkdir(parents=True, exist_ok=True)
    with open(root/"generation.lock","a+b") as lock:
        lock.seek(0)
        msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        result=run(root,args.generation,args.workers,args.mode or "init")
        if isinstance(result,dict):
            print(result['status'],[d for d,v in result['subjects'].items() if v['approved']])
        else:
            print(result)


if __name__=="__main__":
    main()

