import unittest
import bot_isolated_fit as fit
import bot_player_night as night


class IsolatedTraining(unittest.TestCase):
    def test_trials(self):
        old=set()
        for plan in (night.PLAN,fit.PLAN):
            for n,seed in plan.values():
                seeds=set(range(seed,seed+n))
                self.assertFalse(old & seeds)
                old |= seeds
        self.assertEqual(len(old),3548)
        windows=[fit.window(i) for i in range(98900000,98901232)]
        self.assertEqual(set(w['StartTurn'] for w in windows),set(range(1,7)))
        self.assertTrue(100<sum(w['ContestOnly'] for w in windows)<200)
        self.assertLess(sum(w['Rotation']%5==0 for w in windows),300)

    def test_single_axis(self):
        p=dict(BaseArgs=['a','x'],AltArgs=['a','x'],BaseKind='PlayCard',AltKind='DeployCovert',
               Family='hide',Context='hide|early',Selected=False)
        self.assertEqual(fit.proposal([p]),p)
        for args in [['b','x'],['a','y'],['b','y']]:
            with self.assertRaises(ValueError):
                fit.proposal([dict(p,AltArgs=args)])
        with self.assertRaises(ValueError):
            fit.proposal([p,p])
        fit.verify(dict(packets=[p]),dict(packets=[p]),{},lambda a,c: None)

    def test_validation(self):
        def data(n,f):
            return [dict(seed=i,context=f+'|late',family=f,gain=1,changed=True) for i in range(n)]
        g=dict(train=data(39,'hide'),dev=data(8,'hide'),evaluation=[])
        self.assertFalse(fit.model_for(g)['weights'])
        g['train']=data(40,'hide')+data(40,'asset')
        g['dev']=data(7,'hide')
        self.assertFalse(fit.model_for(g)['supported'])
        g['dev']=data(8,'hide')
        policy=fit.model_for(g)
        self.assertTrue(policy['supported'])
        self.assertTrue(fit.fires(policy['weights'],'hide|late'))
        self.assertFalse(fit.fires(policy['weights'],'asset|late'))
        g['evaluation']=data(40,'asset')
        self.assertEqual(fit.model_for(g),policy)


if __name__=='__main__':
    unittest.main()

