import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import bot_player_generation as g
from bot_player_generation import IDS


class SynchronousTests(unittest.TestCase):
    def setUp(self):
        self.zero=dict(profiles={d:dict(Id=d) for d in IDS},layers={d:[] for d in IDS},
                       runtime="pinned",number=0)

    def test_balance_and_frozen_schedule(self):
        seen=set()
        for generation in (1,2):
            with patch.object(g.pool,"profiles",side_effect=AssertionError("live read")):
                cases=g.n.build_cases(g.plan(generation),self.zero)
            self.assertEqual(sum(len(v)*(2 if t=="evaluation" else 3) for t,v in cases.items()),5000)
            for phase,group in cases.items():
                opponents={d:[] for d in IDS}
                for seat,job in group:
                    self.assertNotIn(job['Seed'],seen)
                    seen.add(job['Seed'])
                    a,b=job['Seats'][seat-1],job['Seats'][2-seat]
                    opponents[a['Id']].append(b['Id'])
                for d,others in opponents.items():
                    self.assertEqual(set(others),set(IDS)-{d})
                    self.assertEqual(len(others),len(group)//8)
                    self.assertLessEqual(max(map(others.count,others))-min(map(others.count,others)),1)

    def test_shared_fit_dev_veto_and_no_evaluation_leak(self):
        def rows(count):
            return [dict(subject=IDS[i%8],family='eye',context='eye|test',changed=True,
                         seed=i,seat=1,base=2,alt=1,gain=1) for i in range(count)]
        inputs=dict(train=rows(80),dev=rows(16),evaluation=rows(8))
        inputs['dev'][0]['gain']=-1
        inputs['dev'][8]['gain']=-1
        model=g.train_models(inputs)
        self.assertFalse(model['decks'][IDS[0]]['weights'])
        self.assertTrue(model['decks'][IDS[1]]['weights'])
        inputs['evaluation']=[]
        self.assertEqual(model,g.train_models(inputs))

    def test_two_generations_and_frozen_benchmark(self):
        from contextlib import nullcontext
        from unittest.mock import patch
        # The simulator is stubbed. The schedule, model, gates, reports and publication run normally.
        calls=[]
        def block(folder,tag,i,cases,manifest,gate):
            calls.append((tag,manifest['layers']))
            rows=[]
            for seat,job in cases:
                d=job['Seats'][seat-1]['Id']
                win=tag!='evaluation' or d==IDS[0]
                rows.append(dict(seed=job['Seed'],subject=d,opponent=job['Seats'][2-seat]['Id'],seat=seat,
                    base=3-seat,alt=seat if win else 3-seat,changed=True,gain=int(win),
                    family='eye',context='eye|test'))
            return dict(rows=rows,split=False)
        stages=dict(train=(80,100),dev=(16,200),evaluation=(56,300))
        with tempfile.TemporaryDirectory() as tmp, patch.object(g,'initialize'), \
             patch.object(g,'pinned',return_value=nullcontext(self.zero)), patch.object(g,'check_runtime'), \
             patch.object(g.n,'frozen',return_value=dict(profiles=self.zero['profiles'])), \
             patch.object(g.n,'block_job',side_effect=block), patch.object(g,'plan',return_value=stages), \
             patch.object(g.n,'SEQUENCE',True), patch.object(g.n,'ISOLATED',True):
            root=Path(tmp)
            g.run(root,1,2,'train')
            self.assertTrue(all(not any(layers.values()) for _,layers in calls))
            calls.clear()
            g.run(root,1,2,'train')
            self.assertFalse(calls)
            g.run(root,2,2,'train')
            for _,layers in calls:
                self.assertEqual([d for d in IDS if layers[d]], [IDS[0]])
                self.assertEqual(len(layers[IDS[0]]),1)
            state=g.current(root,self.zero)
            self.assertEqual(len(state['layers'][IDS[0]]),2)
            g.run(root,2,2,'benchmark')
            self.assertEqual(g.current(root,self.zero),state)
            self.assertTrue((root/'benchmark-0002/summary.json').exists())
            with self.assertRaises(ValueError):
                g.run(root,4,2,'train')

    def test_only_qualified_subject_advances_and_pointer_is_last(self):
        candidates=dict(decks={d:dict(source='shared',weights={'cut:eye':.05}) for d in IDS})
        rows=[dict(subject=d,opponent=o,seed=i,seat=1,base=2,alt=1,
                   changed=True,family='eye',gain=int(d==IDS[0]))
              for d in IDS for i,o in enumerate(IDS) if d!=o]
        results=g.decisions(rows,candidates,7)
        self.assertEqual([d for d in IDS if results[d]['approved']],[IDS[0]])
        self.assertFalse(g.decisions(rows[1:],candidates,7)[IDS[0]]['approved'])
        state=g.successor(self.zero,candidates,results,17)
        self.assertFalse(any(self.zero['layers'].values()))
        self.assertEqual(state['layers'][IDS[0]][0]['salt'],17)
        self.assertFalse(state['layers'][IDS[1]])
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            g.n.freeze_file(root/'g0001/generation.json',state)
            self.assertEqual(g.current(root,self.zero),self.zero)
            g.publish(root,self.zero,state)
            self.assertEqual(g.current(root,self.zero),state)
            g.b.save(root/'g0001/generation.json',self.zero)
            with self.assertRaises(ValueError):
                g.current(root,self.zero)

