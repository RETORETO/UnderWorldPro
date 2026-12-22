"""Single legal intervention, identical proposal rule across all three partitions."""
import os
import random
import json
from collections import Counter
import bot_batch as b
import bot_win_train as w

PLAN = dict(train=(1232,98900000), dev=(224,99000000), evaluation=(316,99100000))


SEQUENCE_PLAN = dict(train=(1232,99200000), dev=(224,99300000), evaluation=(316,99400000))
ROUTES=('instant','eye','battle','adapt','hold')


def sequence_window(seed,subject):
    rng=random.Random(seed+812)
    trial=rng.choice(ROUTES)
    if subject=='green-black-renown' and rng.random()<.50:
        trial='greenArea'
    elif rng.random()<.14:
        trial='quick'
    return dict(StartTurn=rng.choice([1,1,2,3]),Trial=trial,Rotation=rng.randrange(1024))


def window(seed):
    rng=random.Random(seed+431)
    start=rng.choice([1,2,3,4,5,6,1,3])
    return dict(StartTurn=start,ContestOnly=rng.randrange(8)==0,Rotation=rng.randrange(1024))


def keys(context):
    axis,*_=context.split('|')
    return [f"{axis}:{i}:{value}" for i,value in enumerate(context.split('|'))]


def fires(weights,context):
    axis=context.split('|')[0]
    return sum(weights.get(k,0.) for k in keys(context))>=weights.get('cut:'+axis,float('inf'))


def proposal(packets):
    b.require(len(packets)<=1,'multiple interventions')
    if not packets:
        return None
    p=packets[0]
    x,y=p['BaseArgs'],p['AltArgs']
    a=p['Family']
    kinds=(p['BaseKind'],p['AltKind'])
    b.require(a==p['Context'].split('|')[0],'wrong axis')
    if a in ('hide','direct',*ROUTES):
        valid=x==y and len(x)==2 and set(kinds)=={'PlayCard','DeployCovert'}
    elif a in ('area','body','greenArea'):
        i=int(a=='body')
        valid=len(x)==len(y)==2 and kinds[0]==kinds[1] and x[i]==y[i] and x[1-i]!=y[1-i]
    elif a=='asset':
        valid=kinds==('EstablishAsset',)*2 and x!=y
    else:
        valid=a in ('waitReveal','waitSpell','waitAbility') and kinds[1]=='Pass'
    b.require(valid,'multi-axis proposal')
    return p


def verify(base,alt,gate,identical):
    p=proposal(base['packets'])
    q=proposal(alt['packets'])
    selected=bool(p and fires(gate,p['Context']))
    b.require(not p or not p['Selected'],'baseline intervention')
    b.require(q==({**p,'Selected':selected} if p else None),'inconsistent policy')
    if selected:
        w.check(base,alt,p,'alternate')
        return p
    identical(base,alt)
    return None


def followup(a,c,p):
    if not p or p['Family'] not in ('hide','waitReveal','waitSpell','waitAbility',*ROUTES):
        return None
    start=next(i for i,(x,y) in enumerate(zip(a['actions'],c['actions'])) if x!=y)
    kind='RevealCovert' if p['Family'] in ('hide',*ROUTES) else p['BaseKind']
    for i,line in enumerate(c['actions'][start+1:],1):
        m=w.JOB.fullmatch(line)
        if m and int(m[1])==a['seat'] and m[2]==kind:
            args=json.loads(m[3])
            if args[:1]==p['BaseArgs'][:1] and (kind!='ActivateAbility' or args[:2]==p['BaseArgs'][:2]):
                turn,phase,_=line.rsplit(' -> ',1)[1].split('/')
                return dict(distance=i,sameArgs=args==p['BaseArgs'],turn=int(turn),phase=phase,
                            current=int(turn)==p['Turn'],before=c['actions'][start+i-1].rsplit(' -> ',1)[-1])
    return False


def model_for(groups):
    # Only training labels enter the ridge fit. Separate coefficients per action type.
    os.environ['OPENBLAS_NUM_THREADS']='1'
    import numpy as np
    train,dev=([r for r in groups[t] if r.get('changed')] for t in ('train','dev'))
    probes={}
    approved={}
    shadow={}
    cut=.05
    for axis in sorted(set(r['family'] for r in train)):
        rows=[r for r in train if r['family']==axis]
        probe=probes[axis]=dict(train=w.summarize(rows))
        if len(rows)<40:
            continue
        counts=Counter(k for r in rows for k in keys(r['context']))
        ix={k:i for i,k in enumerate(sorted(k for k,n in counts.items() if n>=12))}
        x=np.zeros((len(rows),len(ix)))
        for i,r in enumerate(rows):
            for k in keys(r['context']):
                if k in ix:
                    x[i,ix[k]]=1
        y=np.array([r['gain'] for r in rows])
        beta=np.linalg.solve(x.T@x+48*np.eye(len(ix)),x.T@y)
        policy={k:round(float(beta[i]),9) for k,i in ix.items()}
        policy['cut:'+axis]=cut
        picked=[r for r in dev if r['family']==axis and fires(policy,r['context'])]
        probe['dev']=w.summarize(picked)
        if len(picked)>=8 and sum(r['gain'] for r in picked)>=2:
            approved.update(policy)
        shadow.update(policy)
    return dict(supported=bool(approved),cut=cut,probes=probes,weights=approved or shadow,
                axes=[k[4:] for k in (approved or shadow) if k.startswith('cut:')],
                inputs=b.sha(b.encode([train,dev])))

