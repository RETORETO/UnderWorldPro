"""Perspective-safe dense features for the first shared policy/value network."""
from pathlib import Path
import numpy as np
import bot_batch as b
from bot_nn_collect import PLAN
from bot_nn_data import games

DECKS = b.load(PLAN)['subjects']
KINDS = ('Pass','PlayCard','EstablishAsset','ActivateAbility','DeployCovert','RevealCovert',
         'ActivateAreaAbility','TapForMana')


def inspect(train, validation):
    names, seeds, runtime = {}, set(), None
    for split,folders in [('train',train),('validation',validation)]:
        b.require(folders, 'empty split')
        for folder in folders:
            m = b.load(folder/'manifest.json')
            meta = m['meta']
            b.require(meta['split']==split and not meta['control'] and meta['plan']==b.load(PLAN)
                      and b.sha(b.encode(meta))==m['batch'], 'wrong split')
            if runtime is None:
                runtime = meta['runtime']
            b.require(meta['runtime']==runtime, 'runtime drift')
            for job in meta['jobs']:
                seed = job['Input']['Seed']
                b.require(seed not in seeds, 'duplicate game')
                seeds.add(seed)
            for key,name in m['vocab'].items():
                b.require(not name.startswith('inst_') and names.get(int(key),name)==name, 'invalid vocabulary')
                if split=='train':
                    names[int(key)] = name
    vocab = {key:i for i,key in enumerate(sorted(names),2)}  # padding=0, unknown=1
    b.require(len(vocab)<32000 and all(k in names.values() for k in KINDS),'missing action types')
    return names,vocab,runtime


def compile_game(g, job, vocab):
    # No teacher-score fields. Resolve all pointers before creating any model input.
    state, e, a, label = (g[k] for k in ('state','entity','action','label'))
    n = len(state)
    active = label[:,1].astype(bool)
    b.require(np.isin(g['observer'],[1,2]).all() and not label[active,3].any(), 'bad observer or choice')
    seats = np.array([DECKS.index(s['Id']) for s in job['Input']['Seats']])
    deck = seats[g['observer']-1]
    ep, ap = g['entity_ptr'],g['action_ptr']
    counts = np.diff(ap)
    b.require((counts[active]>1).all() and (label[active,0]>=0).all()
              and (label[active,0]<counts[active]).all(),'bad labels')
    fi = np.repeat(np.arange(n),np.diff(ep))
    ai = np.repeat(np.arange(n),counts)
    keep = active[ai]
    ai, a = ai[keep],a[keep]
    # Area arrays use board slots, never the numeric values of zone handles.
    slots = np.zeros(len(e)+1,np.int32)
    area = e[:,3]==-1
    slot = e[area,1]
    b.require(((slot>=1)&(slot<=3)).all(),'unknown area slot')
    slots[np.flatnonzero(area)+1] = slot
    board = np.zeros((n,4,16),np.int32)
    board[fi[area],slot,:4] = e[area,17:21]
    field = e[:,3]==6
    loc = np.where(field,e[:,1],0)
    b.require((loc>=0).all() and (loc<=np.diff(ep)[fi]).all(),'bad location')
    slots[np.flatnonzero(field)+1] = slots[np.where(loc[field],ep[fi[field]]+loc[field],0)]
    for side,offset in [(1,4),(-1,10)]:
        use = field & (e[:,5]==side)
        values = np.column_stack((np.ones(use.sum(),np.int32),e[use,7],e[use,10:14]))
        np.add.at(board[:,:,offset:offset+6],(fi[use],slots[1:][use]),values)
    stack_count = np.diff(g['stack_ptr'])
    top = np.vstack([np.zeros((1,6),np.int32),g['stack']])[np.where(stack_count,g['stack_ptr'][1:],0)]
    # Hand identities are pooled without order. Deck contents and opponent hand are absent.
    hand = e[:,3]==0
    hand_size = np.bincount(fi[hand],minlength=n)
    hands = np.zeros((n,32),np.int32)
    b.require(hand_size.max()<=hands.shape[1], 'hand too large')
    hands[fi[hand],np.arange(hand.sum())-(hand_size.cumsum()-hand_size)[fi[hand]]] = e[hand,0]
    phase = state[:,1]
    b.require(((phase>=0)&(phase<32)).all(),'unknown phase')
    global_x = np.column_stack((state[:,[0,3,4]],state[:,5:],np.eye(32,dtype=np.int32)[phase],
                                np.eye(4,dtype=np.int32)[state[:,2]],board[:,1:].reshape(n,-1),
                                stack_count,top[:,[0,1,5]]))
    refs = a[:,[1,2,3,5]]
    b.require((refs>=0).all() and (refs<=np.diff(ep)[ai,None]).all(),'bad action reference')
    src,region,tgt,activation = np.where(refs,refs+ep[ai,None],0).T
    cards = np.vstack([np.zeros((1,e.shape[1]),np.int32),e])
    destination = np.where(region,region,np.where(activation,activation,np.where(tgt,tgt,src)))
    where = slots[destination]
    count = np.zeros(len(cards),np.int32)
    if len(g['counter']):
        ci = np.repeat(np.arange(n),np.diff(g['counter_ptr']))
        np.add.at(count,ep[ci]+g['counter'][:,0],g['counter'][:,2])
    # Preserve payment choices and the local board. Index 0 always denotes absence.
    pay = np.zeros(len(g['action']),np.int32)
    paid_stats = np.zeros((len(pay),6),np.int32)
    if len(g['material']):
        mat = g['material']
        mi = np.repeat(np.arange(n),np.diff(g['material_ptr']))
        b.require((mat[:,0]>=0).all() and (mat[:,0]<counts[mi]).all() and
                  (mat[:,2]>=0).all() and (mat[:,2]<=np.diff(ep)[mi]).all(),'bad material')
        mid = ap[mi]+mat[:,0]
        mref = np.where(mat[:,2],ep[mi]+mat[:,2],0)
        np.add.at(paid_stats,mid,cards[mref,9:15])
        pay[mid] = cards[mref,0]
    local = board[ai,where]
    delta = local[:,6:9]-local[:,12:15]
    is_ally = np.where(cards[tgt,5]==1,1,-1)
    adjacent = np.zeros((n,4),dtype=np.int32)
    adjacent[fi[area],slot] = e[area,0]
    copies = ((hands[ai]==cards[src,0,None]) & (hands[ai]!=0)).sum(1)
    action_x = np.column_stack((a[:,6:],cards[src,3:],cards[tgt,3:],count[src],count[tgt],
                                local,paid_stats[keep],delta,delta+cards[src,10:13],
                                delta-is_ally[:,None]*cards[tgt,10:13],np.eye(4,dtype=np.int32)[where],
                                (where==state[ai,2])&(where>0),copies,state[ai,5]-cards[src,9],
                                cards[src,9]<=state[ai,5],(slots[src]==state[ai,2])&(slots[src]>0)))
    # A candidate can refer to a source, destination, target and effect simultaneously.
    action_tokens = np.column_stack((a[:,0],cards[src,0],cards[region,0],cards[tgt,0],a[:,4],cards[activation,0],
                                     adjacent[ai,where],pay[keep]))
    def tokens(x):
        unique, inverse = np.unique(x,return_inverse=True)
        lookup = np.asarray([vocab.get(int(k),1) if k else 0 for k in unique],np.int16)
        return lookup[inverse].reshape(x.shape)
    def small(x):
        b.require(x.min()>=-32768 and x.max()<32768,'feature overflow')
        return x.astype(np.int16)
    return (small(global_x[active]),tokens(np.column_stack((top[:,3:5],hands))[active]),small(deck[active]),
            small(action_x),tokens(action_tokens),small(counts[active]),small(label[active,0]),small(label[active,2]))


def read_data(folders, split, vocab):
    groups = []
    for folder in folders:
        jobs = b.load(folder/'manifest.json')['meta']['jobs']
        rows = [compile_game(g,j,vocab) for g,j in zip(games(folder,split),jobs,strict=True)]
        groups.append(tuple(np.concatenate(col) for col in zip(*rows)))
    return tuple(np.concatenate(col) for col in zip(*groups))

