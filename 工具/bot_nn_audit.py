"""Scan packed teacher decisions for duplicate public identities and repeated asset taps.
Template-only audit. Confirm suspects with the original match before reclassifying samples.
"""
import argparse
from pathlib import Path
import re
import numpy as np
from bot_nn_data import b,games


def identities():
    result = {}
    for p in (b.ROOT/'Cards/Data/PlayerCards').rglob('*.tres'):
        t = p.read_text(encoding='utf-8-sig')
        identity = re.search(r'^UniqueField = "(.+)"',t,re.M)
        uid = re.search(r'^UID = "(.+)"',t,re.M)
        flag = re.search(r'^CategoryFlag = (\d+)',t,re.M)
        if identity and uid and flag and int(flag[1])&5:
            result[uid[1]] = identity[1]
    return result


def audit(folders,split):
    ids = identities()
    duplicates, taps = [],[]
    total = 0
    for folder in folders:
        m = b.load(folder/'manifest.json')
        symbols = {int(k):v for k,v in m['vocab'].items()}
        unique = {k:ids[v] for k,v in symbols.items() if v in ids}
        for job,g in zip(m['meta']['jobs'],games(folder,split),strict=True):
            total += 1
            seed = job['Input']['Seed']
            ep = g['entity_ptr']
            act = g['action']
            entity = g['entity']
            rows = np.flatnonzero(g['label'][:,0]>=0)
            chosen = act[g['action_ptr'][rows]+g['label'][rows,0]]
            last = {}
            for ix,a in zip(rows,chosen):
                kind = symbols[a[0]]
                seat = int(g['observer'][ix])
                prior = last.pop(seat,None)
                if not a[1] or kind not in ('PlayCard','RevealCovert','TapForMana'):
                    continue
                src = entity[ep[ix]+a[1]-1]
                turn,phase = map(int,g['state'][ix,:2])
                if kind=='TapForMana' and src[3]==4:
                    lo,hi = g['stack_ptr'][ix:ix+2]
                    if hi>lo:
                        key = (seat,turn,phase,g['stack'][lo:hi].tobytes())
                        if key==prior:
                            taps.append(dict(seed=seed,seat=seat,turn=turn,index=int(ix)))
                        last[seat] = key
                if kind=='TapForMana' or src[0] not in unique:
                    continue
                for j,c in enumerate(entity[ep[ix]:ep[ix+1]],1):
                    if j!=a[1] and c[3] in (6,8) and c[5]==1 and c[6]==c[7]==0 and unique.get(c[0])==unique[src[0]]:
                        duplicates.append(dict(seed=seed,seat=seat,turn=turn,index=int(ix),kind=kind,
                                               card=symbols[src[0]],existing=symbols[c[0]]))
                        break
    return dict(games=total,duplicates=duplicates,consecutiveTaps=taps)


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('root',type=Path)
    ap.add_argument('output',type=Path)
    ap.add_argument('--smoke',action='store_true')
    args = ap.parse_args()
    folders = [args.root] if args.smoke else [
        args.root/'packed'/s for s in b.load(args.root/'accepted.json')['train']]
    result = audit(folders,'smoke' if args.smoke else 'train')
    b.save(args.output,result)
    print(result['games'],len(result['duplicates']),len(result['consecutiveTaps']))

