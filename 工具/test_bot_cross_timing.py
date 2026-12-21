import unittest
import json
from collections import Counter
from bot_cross_starts import SUBJECTS,game,w
from bot_cross_summary import summarize
from bot_cross_options import option
from bot_covert_threat import ThreatBook


class CrossTiming(unittest.TestCase):
    def test_schedule(self):
        seeds = set()
        for d in SUBJECTS:
            for evaluate in (True,False):
                roles = Counter()
                for i in range(800 if evaluate else 2400):
                    seat,job = game(d,i,evaluate=evaluate)
                    self.assertEqual(d,job["Seats"][seat-1]["Id"])
                    enemy = job["Seats"][2-seat]
                    self.assertNotEqual(d,enemy["Id"])
                    if enemy["Id"]=="white-anglican":
                        self.assertEqual("angel-pivot",enemy["StrategyVersion"])
                    self.assertEqual(enemy["Id"] in w.HELD, evaluate and i>=600)
                    roles[enemy["Id"],seat,job["FirstPlayer"]] += 1
                    for j in range(4):
                        seed = game(d,i,j,evaluate)[1]["Seed"]
                        self.assertNotIn(seed,seeds)
                        seeds.add(seed)
                self.assertEqual(len(roles),28 if evaluate else 20)
                for (opponent,_,_),n in roles.items():
                    self.assertEqual(n,25 if opponent in w.HELD else 30 if evaluate else 120)

    def test_no_default_draw(self):
        r = summarize([dict(base=1),dict(base=0,error="limit",family="wait"),
                       dict(base=0,gain=1,family="wait",opponent="test")])
        self.assertEqual((3,1,1,1,1),(r["starts"],r["skipped"],r["invalid"],r["paired"]["n"],r["paired"]["net"]))

    def test_bounce_deadline(self):
        book = ThreatBook()
        s = [0]*35
        s[1:6] = [5,0,1,1,2]
        cards = dict(spell=dict(code="JC006"),a=dict(loc="2",flags=[-1]),
                     t=dict(loc="a",code="JC045",flags=[6,0,-1,0,0,0],stats=[4,1,2,0,1]))
        def attempt(**kw):
            info = dict(cost=2,complex=False,fast=True,last=False,targeted=False)
            info.update(kw)
            p = dict(BaseKind="PlayCard",BaseArgs=["spell",None,"t"],AltKind="Pass",Index=5,
                     Context=json.dumps(dict(original=info,skips=None)))
            return option(p,dict(state=s),cards,book,{})
        self.assertEqual(attempt()["family"],"wait-bounce")
        self.assertIsNone(attempt(fast=False))
        self.assertIsNone(attempt(targeted=True))
        self.assertIsNone(attempt(last=True))
        s[6]=1
        self.assertIsNone(attempt())
        s[6]=0
        s[1:3]=[8,1]
        self.assertIsNone(attempt())


if __name__=="__main__":
    unittest.main()
