"""Compare the fixed spell matchup with one-variable variants on identical valid pairs."""
from collections import Counter
from pathlib import Path
import json
import sys
from bot_spell_matchup import analyze, read, SUBJECT, FOE


def load(root, names, version, excluded):
    games = {}
    for name in names:
        p = root / name
        batch = read(p / 'batch.json')
        assert batch['split'] == 'smoke' and not batch['control']
        rows = {r['id']: r for r in read(p / 'result.json')['rows']}
        for job in batch['jobs']:
            spec = job['Input']
            seats = {s['Id']: s for s in spec['Seats']}
            if set(seats) != {SUBJECT, FOE}:
                continue
            assert seats[SUBJECT].get('StrategyVersion', 'baseline') == version
            seed = spec['Seed']
            row = rows[job['Id']]
            if seed in excluded:
                print('omitted', name, seed, row.get('error', 'paired exclusion'))
                continue
            assert seed not in games and row['ok'] and row['winner'] in (1, 2), (name, seed)
            game = analyze(p, job, row)
            report = read(p / 'stage' / (job['Id'] + '.report.json'))
            assert report['Result']['Winner'] == row['winner']
            assert report['AssemblySha256'] == batch['runtime']['AssemblySha256']
            seats[SUBJECT].pop('StrategyVersion', None)
            game['match'] = [spec, report['DeckSha256'], batch['runtime']['CardDataSha256']]
            game['assembly'] = report['AssemblySha256']
            games[seed] = game
    return games


def stats(g):
    plays = g['casts']
    deaths = [e for e in g['exits'] if e['Cause'] == 'combat-damage']
    actions = g['spends']
    return Counter(games=1, wins=int(g['win']), turns=g['end'], points=g['score'],
                   zero=int(g['score'] == 0), eyes=g['inv'], enemyEyes=g['opp'],
                   curse=sum(a['src'] == 'XG003' for a in plays),
                   ownCurse=sum(a['src'] == 'XG003' and a['side'] == 1 for a in plays),
                   shieldAssets=g['assets'].count('JC078'),
                   shieldUsed=sum(a['src'] == 'JC078' for a in plays),
                   dead=len(deaths), silverTurns=g['silverTurns'], eligible=g['eligible'], retained=g['retained'],
                   activeShieldAsset=sum(a['live'] > 0 and a['src']=='JC078' for a in g['bank']),
                   defensiveAsset=sum(a['live'] > 0 and a['src'] in ('JC078','JZ005','JC006') for a in g['bank']),
                   silverShield=sum(a['src']=='JC078' and a['dst']=='XG001' for a in plays),
                   immediate=sum(a['kind'] == 'DeployCovert' and b['kind'] == 'RevealCovert'
                                 and a['uid'] == b['uid'] and a['src'] == 'XG001' and a['n']+1 == b['n']
                                 for a, b in zip(actions, actions[1:])),
                   elder=sum(a['src'] == 'LC011' for a in plays),
                   elderAssets=g['assets'].count('LC011'),
                   peace=sum(a['src'] == 'BQ073' for a in plays),
                   detective=sum(a['src'] == 'BQ073' and a['dst'] == 'WM015' for a in plays))


def compare(batches):
    base = batches['old']
    for name, games in batches.items():
        assert base.keys() == games.keys()
        ref = base if name in ('old', 'fix') else batches['fix']
        assert all(g['match'] == base[s]['match'] for s,g in games.items())
        for label, group in [('replay',False),('fresh',True)]:
            keys = [s for s in base if (s >= 6138000) == group]
            assert len(keys) == 32 and set(Counter((games[s]['seat'],games[s]['first']) for s in keys).values()) == {8}
            summary = Counter()
            for s in keys:
                summary.update(stats(games[s]))
            print(name, label, dict(summary))
            print('gains', [s for s in keys if games[s]['win'] > ref[s]['win']],
                  'losses', [s for s in keys if games[s]['win'] < ref[s]['win']])


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Audit checks require Python without -O')
    root = Path('logs/botnn')
    prefix = sys.argv[1]
    excluded = {6138158}  # old run reached the action limit, replaced by 6138206
    groups = {'old': load(root, ['silverFinal','gb8old','gb8oldExtra'], 'baseline', excluded)}
    for tag in ('Fix','Elder','Peace'):
        version = 'baseline' if tag == 'Fix' else 'spell-' + tag.lower()
        groups[tag.lower()] = load(root, [prefix+tag+s for s in ('','New','Extra')], version, excluded)
    for tags in [('old',),('fix','elder','peace')]:
        assert len({g['assembly'] for tag in tags for g in groups[tag].values()}) == 1
    compare(groups)
    (root / (prefix+'audit.json')).write_text(json.dumps(groups,ensure_ascii=False),encoding='utf8')
