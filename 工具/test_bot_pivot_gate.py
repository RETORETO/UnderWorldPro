import unittest
from collections import Counter
from bot_pivot_gate import schedule, w
from bot_pivot_results import interval, summarize


class GateTests(unittest.TestCase):
    def test_matching(self):
        games=list(schedule(93517000))
        reserve=list(schedule(93517000,1))
        self.assertEqual(len({j['Seed'] for i,s,j in games+reserve}),1600)
        counts=Counter()
        for (i,s,j),(k,t,r) in zip(games,reserve):
            self.assertEqual((i,s,dict(j,Seed=r['Seed'])),(k,t,r))
            self.assertEqual(j["Purpose"],"evaluation")
            opp=j["Seats"][2-s]["Id"]
            self.assertEqual(opp in w.HELD,i>=600)
            counts[opp,s,j["FirstPlayer"]]+=1
        self.assertEqual(len(counts),28)
        for (opp,s,f),n in counts.items():
            self.assertEqual(n,25 if opp in w.HELD else 30)

    def test_no_op_and_draw(self):
        row=dict(seed=1,base=.5,candidate=.5,interventions=[])
        self.assertEqual(summarize([row])["base"],[0,1,0])
        self.assertEqual(interval([row],100),[0.,0.])
        with self.assertRaises(ValueError):
            interval([row,row],100)
        self.assertEqual(summarize([row,dict(row,seed=2,candidate=1)])["delta"],.25)

