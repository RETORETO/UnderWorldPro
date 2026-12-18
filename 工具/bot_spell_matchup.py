"""Read-only matchup review of recorded regression games. No model imports."""
import gzip
from collections import defaultdict
from pathlib import Path
import json
import sys
from bot_silver_review import read, SUBJECT
from hashlib import sha256

FOE = 'green-black-renown'
REM = ('JC006','BQ073','XG003')
DEF = ('JC078','JZ005','WM008','XQ004','JC006')
def analyze(root, job, row):
    spec, uid = job['Input'], job['Id']
    seat = [s['Id'] for s in spec['Seats']].index(SUBJECT)+1
    enemy = 3-seat
    report = read(root/'stage'/(uid+'.report.json'), row['reportSha'])
    data = (root/'stage'/(uid+'.jsonl.gz')).read_bytes()
    assert row['ok'] and row['traceSha'].upper()==sha256(data).hexdigest().upper()
    assert report['FairPlay'] and report['HardDeckReorders']==[0,0] and report['Purpose']=='regression'
    assert report['ExperimentSha256'].upper()==uid.upper()
    assert report['Seed']==spec['Seed'] and report['Difficulties']==['Medium']*2
    assert report['FirstPlayer']==spec['FirstPlayer'] and report['Rejections']==0
    result = report['Result']
    metrics = report['EvaluationMetrics']
    m = dict(seed=report['Seed'],seat=seat,first=seat==report['FirstPlayer'],end=result['Turn'],
             win=result['Winner']==seat,score=result['Score'+str(seat)],foe=result['Score'+str(enemy)],
             inv=metrics[seat-1]['InvestigationWins'],opp=metrics[enemy-1]['InvestigationWins'],
             draws=metrics[seat-1]['CardsToHandFromDeck'],rivalDraws=metrics[enemy-1]['CardsToHandFromDeck'],
             terminal=report['TerminalEvidence'])
    ops=defaultdict(list); elder=set()
    for a in report['Opportunities']:
        if a['Seat']==seat and a['Kind']=='PlayCard' and len(a['Args'])==2:
            elder.add((a['DecisionIndex'],a['Args'][0]))
        if a['Seat']==seat and a['Kind']=='PlayCard' and len(a['Args'])==3:
            ops[a['DecisionIndex']].append(a['Args'])
    # Investigation choice options identify cards drawn, not the investigators.
    investigations = {(x['Turn'],x['AreaSlot']):set() for x in report['ChoiceDecisions']
                      if x['Seat']==enemy and x['Kind']=='CombatInvestigation'}
    assert len(investigations)==m['opp']
    face_turns=set()
    bank=[]; death={}; elderTurns=set(); last={}; fields={}; board={}
    for z in report['PhaseSamples']:
        if z['ObservedAt']!='PhaseEntry': continue
        if z['Phase']=='CombatInvestigation':
            fields[z['Turn'],z['Slot']]=[c for c in z['Players'][enemy-1]['Field'] if not c['Hidden'] and not c['Tapped']]
        if z['Phase']=='PreCombat' and z['Turn']==4:
            for k,i in [('us',seat),('them',enemy)]:
                v=z['Players'][i-1]
                board[k]=[v['Assets'],len(v['Hand']),sum(bool(c['Area']) and not c['AttachedTo'] for c in v['Field']),v['Mana']]
    casts=[]; spends=[]; windows={}; reach=set(); held=set(); silver=[]; assets=[]; targets=set()
    for line in gzip.decompress(data).splitlines():
        f=json.loads(line)
        if f['seat']!=seat: continue
        s=f['state']; t,ph,slot=s[:3]; mana=s[5]
        cards={c['id']:c for c in f['cards']}
        def code(i):
            return (cards.get(i,{}).get('code') or '?').split('_')[0]
        def loc(i):
            return cards.get(cards.get(i,{}).get('loc'),{}).get('loc')
        live={i for i,c in cards.items() if c['flags'][0]==6 and c['flags'][2]==1 and not any(c['flags'][3:5]) and code(i)=='XG001'}
        if live:
            silver.append(t)
            face_turns.update((i,t) for i in live)
        if f['choice']: continue
        n=f['index']; act=report['ActionDecisions'][n]
        assert act['Seat']==seat and act['Turn']==t
        kind=act['SelectedKind']; args=act['SelectedArguments'] or []
        src=code(args[0]) if args else '-'
        dst=args[-1] if len(args)==3 else None
        hand=[code(i) for i,c in cards.items() if c['flags'][0]==0]
        held.update(hand)
        alt=[]; protection=[]
        if any((n,i) in elder and code(i)=='LC011' for i in cards): elderTurns.add(t)
        for area in cards.values():
            if area['flags'][0]!=-1: continue
            k=t,int(area['loc'])
            if k in investigations and (ph<6 or ph<=8 and slot<k[1]):
                investigations[k]={v['Uid'] for v in fields.get(k,[]) if v['Area']==area['id']}
                last[str(k)]=[v['Code'] for v in fields.get(k,[]) if v['Area']==area['id']]
        for a,_,b in ops[n]:
            x=code(a); y=cards.get(b)
            if x in DEF and b in live: protection.append(x)
            if x in REM and y and y['flags'][2]==-1 and y['flags'][0]==6:
                reach.add(x); targets.add(x+'>'+code(b))
                alt.append(x+'>'+code(b))
                k=(t,int(loc(b) or 0))
                if b in investigations.get(k,()) and (ph<6 or ph<=8 and slot<k[1]) and code(b) in ('WM015','JC017','BH011','JC084'):
                    windows[str(k)]=[n,x,code(b),mana,kind,src,b]
        for i in live:
            if ph==6 and slot==int(loc(i) or 0):
                death[str((t,i))]=[n,mana,hand,[code(a) for a,_,b in ops[n] if b==i],src,alt]
        if kind in ('PlayCard','RevealCovert','DeployCovert','EstablishAsset','ActivateAbility'):
            target=cards.get(dst,{})
            info=dict(t=t,n=n,uid=args[0],ph=ph,slot=slot,mana=mana,kind=kind,src=src,dst=code(dst),
                      zone=target.get('flags',[None])[0],side=target.get('flags',[None]*3)[2],
                      hand=hand,live=len(live),alt=alt,protect=protection,
                      stack=[(e['code'] or '?')[:5] for e in f['stack']],area=loc(dst))
            if kind=='PlayCard':
                if src=='XG003' and info['side']==1:
                    info['others']=[(c['flags'][0],code(c['id'])) for c in cards.values() if c['flags'][2]==-1 and c['flags'][0] in (4,6,8)]
                    info['rank']=[[q['Key'],round(q['Score'],1)] for q in act['Candidates'][:5]]
                    info['library']=s[9]
                casts.append(info)
            if kind=='EstablishAsset':
                assets.append(src)
                bank.append(info)
            if kind!='EstablishAsset': spends.append(info)
    for e in report['SilverTransitions']:
        if e['Cause']=='combat-damage': e['window']=death.get(str((e['Turn'],e['SilverUid'])))
    m['silverTurns']=len(face_turns)
    m['eligible']=sum(t < m['end'] for i,t in face_turns)
    m['retained']=sum((i,t+1) in face_turns for i,t in face_turns)
    return dict(**m,bank=bank,board=board,elder=sorted(elderTurns),investigations=last,casts=casts,spends=spends,windows=windows,firstSilver=min(silver,default=None),
                held=sorted(held),reach=sorted(reach),targets=sorted(targets),assets=assets,
                exits=report['SilverTransitions'],plays={x['TemplateUid'][:5]:x['Seat'+str(enemy)] for x in report['CardPlays'] if x['Seat'+str(enemy)]})

def scan(root):
    rows={r['id']:r for r in read(root/'result.json')['rows']}
    games=[analyze(root,j,rows[j['Id']]) for j in read(root/'batch.json')['jobs']
           if {s['Id'] for s in j['Input']['Seats']}=={SUBJECT,FOE}]
    assert len(games)==len({g['seed'] for g in games})==32
    assert all(len(g['investigations'])==g['opp'] for g in games)
    return games

if __name__=='__main__':
    if not __debug__:
        raise RuntimeError('Run without -O to retain audit checks')
    print(json.dumps(scan(Path(sys.argv[1])),ensure_ascii=False))
