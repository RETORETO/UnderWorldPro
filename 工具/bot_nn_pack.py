"""Pack only verified fair-play traces. Pointers index flat rows, entity references start at 1 per frame."""
import argparse
from collections import defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import numpy as np
import bot_batch as b
from bot_nn_collect import PLAN, schedule, validate_match

WIDTH = dict(state=35, entity=21, counter=3, stack=6, target=4, action=10, material=6,
             origin=2, choice=10, option=4, reply=3, label=4)


def pack(report, stream, vocab):
    data = {name: [] for name in WIDTH}
    ptr = {name: [0] for name in ('entity','counter','stack','target','action','material','option','reply')}

    def token(text):
        if not text:
            return 0
        code = int.from_bytes(hashlib.sha256(text.encode()).digest()[:4], 'big') & 0x7fffffff
        b.require(code and vocab.setdefault(str(code), text) == text, "token collision")
        return code

    acts, choices = report["ActionDecisions"], report["ChoiceDecisions"]
    groups = defaultdict(list)
    for branch, name in enumerate(('Opportunities','ScoreTraces')):
        for a in report[name]:
            ix = a['DecisionIndex']
            b.require(0 <= ix < len(acts) and acts[ix]['Seat'] == a['Seat'], 'candidate mismatch')
            groups[ix].append((branch,a))
    observers = []
    seen = [0,0]
    for line in stream:
        f = json.loads(line)
        ix, seat, choice = f['index'], f['seat'], f['choice']
        d = (choices if choice else acts)[ix]
        b.require(ix == seen[choice] and seat == d['Seat'] and
                  f['state'][:3] == [d['Turn'], d['Phase'], d['AreaSlot']], "trace alignment")
        seen[choice] += 1
        observers.append(seat)
        data['state'].append(f['state'])
        cards = f['cards']
        # An opaque local reference is for gathering entity vectors, never a numeric feature.
        ids = {c['id']: n for n,c in enumerate(cards,1)}
        def ref(uid):
            return ids.get(uid,0)
        def side(player):
            return 1 if player == seat else -1 if player == 3-seat else 0
        for n,c in enumerate(cards,1):
            zone, owner, controller, hidden, covert, tapped = c['flags']
            b.require(zone != 1 and (zone != 0 or owner == 1), 'private zone')
            b.require(not (hidden or covert and controller != 1) or
                      all(c[k] is None for k in ('code','stats','host','counters')), 'hidden identity')
            loc = int(c['loc']) if zone == -1 else ref(c['loc'])
            data['entity'].append([token(c['code']),loc,ref(c['host']),*c['flags'],*(c['stats'] or [0]*12)])
            for key,value in sorted((c['counters'] or {}).items()):
                data['counter'].append([n,token(key),value])
        for n,e in enumerate(f['stack'],1):
            b.require(not e['hidden'] or not any(e[k] for k in ('src','code','effect','impact','targets')), 'hidden stack')
            data['stack'].append([e['side'],e['hidden'],ref(e['src']),token(e['code']),token(e['effect']),e['impact']])
            for t in e['targets'] or []:
                data['target'].append([n,ref(t['card']),ref(t['area']),t['side']])

        selected, eligible = -1, False
        if choice:
            data['choice'].append([token(d['Kind']),ref(d['Source']),token(d['Effect']),d['SlotIndex'],
                                   d['SlotCount'],d['SlotOptional'],d['ActivationCost'],d['NumberMin'] or 0,
                                   d['NumberMax'] or 0,d['SelectCount'] or 0])
            for kind,key in enumerate(('Options','AreaOptions','PlayerOptions','ModeOptions')):
                for j,x in enumerate(d[key] or []):
                    mask = d['OptionDisabled'] or []
                    enabled = kind != 3 or j >= len(mask) or mask[j]
                    value = ref(x) if kind < 2 else side(x) if kind == 2 else x
                    data['option'].append([kind,j,value,enabled])
            # Separate partial labels. No fabricated targets for unobserved options.
            r = d['Result']
            data['reply'].append([0,ref(r['SelectedUid']),side(r['SelectedPlayerId'])])
            data['reply'].append([1,r['Cancelled'],int(r['Confirmed']) + 2*int(r['Pay'])])
            for kind,key in enumerate(('SelectedUids','SelectedAreaUids','BottomUids','SelectedIndices',
                                       'SelectedAmounts','SelectedTraumaAmounts')):
                for j,x in enumerate(r[key] or []):
                    data['reply'].append([kind+2,j,ref(x) if kind<3 else x])
        else:
            data['choice'].append([0]*10)
            candidates = {}
            for branch,a in groups[ix]:
                kind = a['Kind']
                if kind == 'MulliganReport':
                    continue  # teacher's chosen discard list is never an input
                args = a['Args'] or []
                ability = kind in ('ActivateAbility','ActivateAreaAbility')
                src = ref(args[0]) if args else 0
                area = ref(args[1]) if len(args)>1 and not ability else 0
                effect = token(args[1]) if ability and len(args)>1 else 0
                mats = a.get('Materials') or a.get('ActivationMaterials') or {}
                cost = sorted((token(k),ref(m['Uid']),m['Verb'],token(m['Marker']),m['Count'])
                              for k,values in mats.items() for m in values)
                cost.extend((0,ref(x),0,0,0) for x in a['SacrificeUids'] or [])
                mana = a.get('Mana') if branch == 0 else a['VariableMana']
                target = ref(args[2]) if len(args)>2 else 0
                row = (token(kind),src,area,target,effect,ref(a.get('Area') or a.get('ActivationArea')),
                       mana if mana is not None else -1,a['CoreRenown'] or 0,a['SacrificePrice'],len(cost))
                matches = (a['Key']==d['SelectedKey'] and kind==d['SelectedKind'] and
                           args==(d['SelectedArguments'] or []) and (d['ActivationMaterials'] or {})==mats
                           and d['VariableMana']==mana)
                key = (row,tuple(cost))
                flags = candidates.setdefault(key,[0,0,False,False])
                flags[branch] = 1
                flags[2] |= matches
                flags[3] |= bool(a.get('Payload') or a.get('ActivationPayload') or len(args)>3 or
                                 (len(args)>2 and args[2] and not target) or
                                 (args and not src) or (len(args)>1 and args[1] and not (area or effect)) or
                                 any(not x[1] for x in cost))
            labels = []
            for j,((row,cost),flags) in enumerate(sorted(candidates.items())):
                data['action'].append(row)
                data['origin'].append(flags[:2])
                data['material'].extend([j,*x] for x in cost)
                if flags[2]:
                    labels.append(j)
            if len(labels)==1:
                selected = labels[0]
                eligible = len(candidates)>1 and all(x[0] and not x[3] for x in candidates.values())
            if d['SelectedKind']=='MulliganReport':
                for j,x in enumerate(d['SelectedArguments'] or []):
                    data['reply'].append([8,j,ref(x)])
        winner = report['Result']['Winner']
        data['label'].append([selected,eligible,side(winner),choice])
        for key in ptr:
            ptr[key].append(len(data[key]))
    b.require(seen == [len(acts),len(choices)] and seen[0], 'incomplete trace')
    out = {k:np.asarray(v,dtype=np.int32).reshape(len(v),WIDTH[k]) for k,v in data.items()}
    out.update({k+'_ptr':np.asarray(v,dtype=np.int32) for k,v in ptr.items()})
    out['observer'] = np.asarray(observers,dtype=np.int8)  # lookup only for the player's own deck
    return out

def prepare(folder, out):
    meta, result = (b.load(folder/f) for f in ('batch.json','result.json'))
    plan = b.load(PLAN)
    split = meta['split']
    b.require(not meta['control'] and meta['plan']==plan and b.sha(b.encode(meta))==result['batch'], 'batch mismatch')
    jobs = meta['jobs']
    start = jobs[0]['Input']['Seed']-plan['seeds'][split]
    b.require(jobs==list(schedule(plan,split,start,len(jobs))), 'wrong schedule')
    out.mkdir(parents=True,exist_ok=False)
    vocab, rows = {}, []
    for job,rc in zip(jobs,result['rows'],strict=True):
        uid = job['Id']
        b.require(rc['ok'] and rc['id']==uid,'quarantined')
        source = folder/'stage'/(uid+'.report.json')
        trace = folder/'stage'/(uid+'.jsonl.gz')
        raw = source.read_bytes()
        b.require(b.sha(raw)==rc['reportSha'] and b.sha(trace.read_bytes())==rc['traceSha'],'bad digest')
        report = json.loads(raw)
        validate_match(plan,job,meta['runtime'],report)
        with gzip.open(trace) as stream:
            arrays = pack(report,stream,vocab)
        target = out/(uid+'.npz')
        np.savez_compressed(target,**arrays)
        counts = np.diff(arrays['action_ptr'])
        labels = arrays['label']
        rows.append(dict(id=uid,sha=b.sha(target.read_bytes()),frames=len(labels),
                         choices=int(labels[:,3].sum()),policy=int(labels[:,1].sum()),
                         over5=int((counts>5).sum()),maximum=int(counts.max()),
                         unmatched=int(((labels[:,0]<0)&(counts>0)).sum()),
                         bytes=target.stat().st_size,trace=trace.stat().st_size,raw=len(raw)))
    manifest = dict(format=1,batch=result['batch'],meta=meta,vocab=vocab,rows=rows)
    b.save(out/'manifest.json',manifest)
    print(split,len(rows),{k:sum(r[k] for r in rows) for k in rows[0] if k not in ('id','sha','maximum')},
          'max',max(r['maximum'] for r in rows))


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('folder',type=Path)
    ap.add_argument('out',type=Path)
    args = ap.parse_args()
    prepare(args.folder,args.out)

