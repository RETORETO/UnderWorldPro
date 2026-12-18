"""Compare yellow-white medium smoke schedules using visible seat traces only."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path

SUBJECT = "yellow-white-spells"


def read(path, digest=None):
    data = path.read_bytes()
    if digest and hashlib.sha256(data).hexdigest().upper() != digest.upper():
        raise ValueError(path)
    return json.loads(data)


def review(root):
    batch = read(root / 'batch.json')
    if batch['split'] != 'smoke' or batch['control']:
        raise ValueError('Expected a recorded regression schedule')
    rows = {r['id']: r for r in read(root / 'result.json')['rows']}
    games = {}
    for job in batch['jobs']:
        spec, uid = job['Input'], job['Id']
        decks = [s['Id'] for s in spec['Seats']]
        seat = decks.index(SUBJECT) + 1
        key = (decks[2-seat], spec['Seed'], seat, spec['FirstPlayer'])
        row = rows[uid]
        if not row['ok'] or row['winner'] not in (1, 2):
            continue
        if key in games or spec['Purpose'] != 'regression' or any(s['Difficulty'] != 'Medium' for s in spec['Seats']):
            raise ValueError(key)
        report = read(root / 'stage' / (uid + '.report.json'), row['reportSha'])
        if not report['FairPlay'] or report['HardDeckReorders'] != [0, 0] or report['Result']['Winner'] != row['winner']:
            raise ValueError(uid)
        data = (root / 'stage' / (uid + '.jsonl.gz')).read_bytes()
        if hashlib.sha256(data).hexdigest().upper() != row['traceSha'].upper():
            raise ValueError(uid)
        seen, prior = set(), {}
        m = Counter(games=1, wins=int(row['winner'] == seat), turns=row['turns'])
        for line in gzip.decompress(data).splitlines():
            frame = json.loads(line)
            if frame['seat'] != seat:
                continue
            turn, phase, area = frame['state'][:3]
            cards = {c['id']: c for c in frame['cards']}
            silver = {i for i, c in cards.items() if (c['code'] or '').startswith('XG001_')
                      and c['flags'][0] == 6 and c['flags'][2] == 1 and not any(c['flags'][3:5])}
            # An area disappearing between views is evidence of turnover,
            # not proof that winning it was the sole cause of this exit.
            for i, loc in prior.items():
                if i not in silver:
                    zone = cards.get(i, {}).get('flags', [-1])[0]
                    region = cards.get(loc)
                    if region and region['flags'][0] == 5:
                        m['ownClaim' if region['flags'][1] == 1 else 'foeClaim'] += 1
                    else:
                        m['areaGone' if not region else 'toHand' if zone == 0 else
                          'toGrave' if zone == 2 else 'otherExit'] += 1
            prior = {i: cards[i]['loc'] for i in silver}
            seen.update((i, turn) for i in silver)
            if frame['choice']:
                continue
            action = report['ActionDecisions'][frame['index']]
            if action['Seat'] != seat or action['Turn'] != turn:
                raise ValueError((key, frame['index']))
            args = action['SelectedArguments']
            if not args or action['SelectedKind'] not in ('PlayCard', 'ActivateAbility'):
                continue
            src = (cards.get(args[0], {}).get('code') or '').split('_')[0]
            target = args[-1]
            if src == 'JC078':
                m['shields'] += 1
                loc = cards.get(target, {}).get('loc')
                local = phase == 6 and str(area) == cards.get(loc, {}).get('loc')
                m['shieldStack' if frame['stack'] else 'shieldLocal' if local else 'shieldOther'] += 1
                m['shieldSilver'] += int(target in silver)
            if target in silver and src in ('JC006', 'XQ003', 'BQ005'):
                m[src] += 1
        if seen:
            first = min(t for _, t in seen)
            if first < row['turns']:
                m['firstEligible'] = 1
                m['firstKept'] = int(any((i, first + 1) in seen for i, t in seen if t == first))
        m['present'] = int(bool(seen))
        m['silverTurns'] = len(seen)
        m['eligible'] = sum(t < row['turns'] for i, t in seen)
        m['retained'] = sum((i, t+1) in seen for i, t in seen)
        games[key] = m
    return games


def compare(old, new):
    pairs = sorted(old.keys() & new.keys())
    print('paired', len(pairs), 'excluded valid rows', len(old)+len(new)-2*len(pairs))
    for foe in [None] + sorted({k[0] for k in pairs}):
        keys = [k for k in pairs if not foe or k[0] == foe]
        print(foe or 'total', 'gains/losses',
              sum(new[k]['wins'] > old[k]['wins'] for k in keys),
              sum(new[k]['wins'] < old[k]['wins'] for k in keys))
        for games in (old, new):
            counts = Counter()
            for k in keys:
                counts.update(games[k])
            print(dict(counts))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('roots', type=Path, nargs='+')
    args = parser.parse_args()
    batches = [read(root / 'batch.json') for root in args.roots]
    if any(b['jobs'] != batches[0]['jobs'] or b['plan'] != batches[0]['plan'] for b in batches):
        parser.error('Mismatched opponents, decks, parameters, seeds or seats')
    results = [review(root) for root in args.roots]
    if len(results) == 1:
        print(sum(results[0].values(), Counter()))
    for variant in results[1:]:
        compare(results[0], variant)
