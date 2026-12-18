"""鸣钟困难压力对照。与竞技训练分目录，不写晋级账本。"""
import argparse
import json
import re
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import bot_batch as b

def check(m, log):
    b.require(m['Purpose']=='challenge' and m['FairPlay'] is False and m['Outcome']=='terminal'
              and m['Result']['Winner'] in (0,1,2) and len(m['HardDeckReorders'])==2
              and all(n==0 or level=='Hard' for n,level in zip(m['HardDeckReorders'],m['Difficulties']))
              and not any(x['Rejected'] for x in m['Coverage']['Choices']), f'无效回执 {log}')


def duels(log, seat):
    # 仅复盘已公开的双方点数。规则在只有一张手牌时自动展示。
    events = []
    forced = False
    for line in log.read_text(encoding='utf-8-sig',errors='replace').splitlines():
        if '[SecretDuel]' not in line:
            continue
        if f'玩家{seat} 手牌仅 1 张' in line:
            forced = True
        hit = re.search(r'比较：P1「(.+?)」=(-?\d+) vs P2「(.+?)」=(-?\d+)', line)
        if hit:
            events.append(dict(Card=hit[seat*2-1],Points=int(hit[seat*2]),
                               Other=int(hit[(3-seat)*2]),Forced=forced))
            forced = False
    return events


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('-o', type=Path, required=True)
    ap.add_argument('--jobs', type=int, choices=range(1, 13), default=6)
    ap.add_argument('--size', type=int, choices=(20, 40, 120), default=120)
    ap.add_argument('--level', choices=['Normal','Medium','Hard'], default='Medium')
    ap.add_argument('--duel', action='store_true', help='仅受测席启用隐秘对抗沉底估价')
    ap.add_argument('--stakes', action='store_true', help='隐秘对抗及稳场候选')
    args = ap.parse_args()
    b.require(not (args.duel and args.stakes), "只能使用一种隐秘估价")
    dest = args.o.resolve()
    dest.mkdir(parents=True, exist_ok=False)
    plan = b.load(b.ROOT/'工具/bot-bell50.json')
    strategy = ('curve-basic' if args.level == 'Normal' else 'curve-stakes' if args.stakes else
                'curve-host-duel' if args.duel else 'curve-host')
    subject = dict(plan['Unlisted'], Archetype=plan['Unlisted']['Id'], Difficulty=args.level, StrategyVersion=strategy)
    schedule = dict(Subject=subject, Opponents=[dict(Id=x, Difficulty='Hard') for x in plan['Opponents']],
                    Purpose='regression', Full=True, OneGamePerSeed=True, SubjectSeats=[1,2], FirstPlayers=[1,2],
                    Seeds=[start+i for start in (33701,33801,33901) for i in range(40)][:args.size])
    game_jobs = b.schedule(schedule)
    for j in game_jobs:
        j['Input']['Purpose'] = 'challenge'
        j['Id'] = b.sha(b.encode(j['Input']))
    engine = b.engine_path()
    runtime = b.fingerprint(game_jobs, schedule)
    dll = runtime['AssemblySha256']
    cards = runtime['CardDataSha256']
    b.save(dest/'plan.json',dict(Assembly=dll, Cards=cards, Inputs=[j['Input'] for j in game_jobs]))
    def run(job):
        data = job['Input']
        tag = str(data['Seed'])
        file = dest/(tag+'.input.json')
        b.save(file,data)
        report, log, ok = b.run_suite(engine,dest/tag,['--only=BotBugScreenTests',f'--bot-experiment={file}'],150)
        paths = b.match_paths(log)
        b.require(ok and len(paths)==1, f'异常局 {log}')
        raw = Path(paths[0]).read_bytes()
        m = json.loads(raw)
        b.validate(m, job, runtime)
        s = job['SubjectSeat']
        check(m, log)
        return dict(Seed=m['Seed'],Seat=s,First=m['FirstPlayer'],Opponent=m['Experiment']['Seats'][2-s]['Id'],
                    Winner=m['Result']['Winner'],Reorders=m['HardDeckReorders'],Report=paths[0],ReportSha256=b.sha(raw),LogSha256=b.sha(log.read_bytes()),
                    Duels=duels(log,s),
                    Trace=[m['ActionsSha256'],m['DecisionsSha256']],Assembly=m['Assembly'],Decks=m['DeckSha256'])
    with ThreadPoolExecutor(args.jobs) as pool:
        rows = list(pool.map(run, game_jobs))
    b.require(len(set(r['Assembly'] for r in rows))==1 and runtime==b.fingerprint(game_jobs, schedule), '版本漂移')
    b.save(dest/'challenge.json',dict(Purpose='challenge',FairPlay=False,Games=rows))
    print(len(rows),sum(r['Winner']==r['Seat'] for r in rows))

if __name__ == '__main__':
    main()

