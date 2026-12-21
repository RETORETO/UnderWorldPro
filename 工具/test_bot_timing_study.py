import json
import unittest

from bot_timing_study import classify, deadline, focus, focus_rank, ThreatBook


class TimingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.book = ThreatBook()

    def trial(self, a="RevealCovert", z="Pass", phase=3, temporary=0, spell="JC078", **opts):
        def card(k, side):
            return dict(code=k, loc="r", flags=[6,side,side,0,0])
        cards = dict(src=card("LC006",1), spell=card(spell,1), victim=card("LC006",-1),
                     r=dict(loc="1",flags=[-1]))
        action = dict(area="r", fast=True, last=False, targeted=False, cost=3, complex=False)
        action.update(opts)
        alt = dict(action,cost=1,fast=False)
        packet = dict(Index=1, BaseKind=a, AltKind=z, BaseArgs=["src"],
                      AltArgs=["spell","r","victim"] if z=="PlayCard" else ["src"],
                      Context=json.dumps(dict(original=action, other=alt, skips={})))
        state = [4,phase,1,1,1,4,temporary] + [0]*23
        return classify(packet, dict(state=state, stack=[]), cards, {}, self.book)

    def test_answer_requires_removal(self):
        self.assertIsNone(self.trial(z="PlayCard"))
        self.assertEqual(self.trial(z="PlayCard",spell="BQ073")["family"], "answer-over-reveal")

    def test_focus_limits_search(self):
        row = dict(family="end-use",card="XG022",hand=6,handLimit=7)
        self.assertTrue(focus(row))
        self.assertFalse(focus(dict(row, hand=7)))
        self.assertFalse(focus(dict(row, family="last-use",card="XQ029")))

    def test_focus_prefers_fresh_reveal_and_live_enemy(self):
        row = dict(family="wait-reveal",fresh=True,phase=3,card="LC006",
                   enemyPassed=False,risk=0,enemyMana=2,index=10)
        self.assertTrue(focus(row))
        self.assertLess(focus_rank(row),focus_rank(dict(row,enemyPassed=True)))
        self.assertFalse(focus(dict(row,phase=1,fresh=False,age=None)))

    def test_deadlines(self):
        self.assertEqual(deadline([4,5,0],1,6,0),"now")
        self.assertEqual(deadline([4,5,0],2,6,0),"later")
        self.assertEqual(deadline([4,5,0],1,7,1),"now")
        self.assertEqual(deadline([4,6,1],1,6,0),"closed")
        self.assertEqual(deadline([4,8,1],2,6,0),"now")
        self.assertEqual(deadline([4,9,0],1,7,0),"closed")

    def test_no_delay_on_danger_or_expiry(self):
        self.assertEqual(self.trial()["family"],"wait-reveal")
        for kwargs in (dict(targeted=True), dict(last=True), dict(temporary=2),
                       dict(fast=False), dict(complex=True), dict(phase=5)):
            self.assertIsNone(self.trial(**kwargs))

    def test_conceal_consumes_temporary_first(self):
        self.assertEqual(self.trial("PlayCard","DeployCovert",temporary=1)["family"],"conceal")
        self.assertIsNone(self.trial("PlayCard","DeployCovert",temporary=2))

