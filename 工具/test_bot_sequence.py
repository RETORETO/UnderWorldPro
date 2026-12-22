import unittest
from collections import Counter
import bot_isolated_fit as fit
import bot_player_night as night


class SequenceTests(unittest.TestCase):
    def test_schedule(self):
        m=dict(profiles=night.roster.profiles())
        batches=night.build_cases(fit.SEQUENCE_PLAN,m)
        self.assertEqual(sum(len(v)*(2 if k=='evaluation' else 3) for k,v in batches.items()),5000)
        for group in batches.values():
            counts=Counter()
            for seat,g in group:
                uid=g['Seats'][seat-1]['Id']
                trial=fit.sequence_window(g['Seed'],uid)['Trial']
                if trial=='greenArea':
                    self.assertEqual(uid,'green-black-renown')
                counts[trial]+=1
            self.assertEqual(set(counts),set(fit.ROUTES)|{'greenArea','quick'})

    def test_followup_and_target(self):
        for axis in fit.ROUTES:
            p=dict(BaseArgs=['a','b'],AltArgs=['a','b'],Turn=4,Family=axis,
                   Context=axis+'|early',BaseKind='PlayCard',AltKind='DeployCovert')
            fit.proposal([p])
            base=dict(actions=['original'],seat=1)
            alt=dict(actions=['different','P2 RevealCovert ["a"] -> 4/PreCombat/1',
                'P1 RevealCovert ["a"] -> 4/CombatInvestigation/2'])
            self.assertTrue(fit.followup(base,alt,p)['current'])
            alt['actions'][-1]='P1 RevealCovert ["a"] -> 5/StartPrepare/1'
            self.assertFalse(fit.followup(base,alt,p)['current'])
            with self.assertRaises(ValueError):
                fit.proposal([dict(p,AltArgs=['a','c'])])


if __name__=='__main__':
    unittest.main()

