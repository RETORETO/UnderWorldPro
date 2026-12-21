import json
import unittest
from bot_district_pivots import claim, candidate, ThreatBook


class TestDistrictPivots(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.book=ThreatBook()

    def test_renown_cannot_reverse_claim_or_stack(self):
        self.assertEqual(claim(2,2,3,-1,2),-1)
        self.assertEqual(claim(1,0,3,0,3),0)
        self.assertEqual(claim(2,0,3,0,1),1)
        self.assertEqual(claim(2,2,3,0,0),0)

    def ability(self, opponent=False, blocked=False, phase=5, skip=0):
        state=[0]*35
        state[:6]=[5,phase,1,1,1,1]
        state[9],state[12],state[13],state[17]=10,5,8,int(blocked)
        state[27:29]=[5,8]
        actor=dict(id="x",loc="a",code="XQ029",flags=[6,0,1,0,0,0],
                   stats=[2,0,0,1,1,0,0,0])
        region=dict(id="a",loc="1",flags=[-1],stats=[0]*8+[3,3,1,2])
        cards=dict(x=actor,a=region)
        if opponent:
            cards["enemy"]=dict(id="enemy",loc="a",code="JC076",flags=[6,0,-1,0,0,0],
                                 stats=[3,0,0,1,1,0,0,0])
        ctx=dict(other=dict(cost=1,complex=False),skips={"a":skip})
        p=dict(Index=0,AltKind="ActivateAbility",AltArgs=["x","XQ029_1_GainDarkEyeRenownThenDeckBottom"],
               Context=json.dumps(ctx))
        return candidate(p,dict(state=state),cards,self.book,set())

    def test_attack_and_block(self):
        self.assertEqual(self.ability()["family"],"finish")
        self.assertEqual(self.ability(opponent=True)["family"],"block")

    def test_power_window_after_investigation(self):
        self.assertFalse(self.ability(phase=7)["draw"])
        self.assertIsNone(self.ability(phase=8))
        self.assertIsNone(self.ability(blocked=True,skip=4))

