import unittest
from bot_eye_ladder_review import compare


class LadderReview(unittest.TestCase):
    def test_incremental_only(self):
        rows = [dict(seed=1,base=0,cover=1,future=1,changed=dict(future=False)),
                dict(seed=2,base=0,cover=1,future=0,changed=dict(future=True)),
                dict(seed=3,base=0,cover=0,future=1,changed=dict(future=True)),
                dict(seed=4,error="invalid")]
        self.assertEqual(compare(rows,"cover","future"),
                         dict(valid=3,invalid=1,changed=2,score=2,net=0,up=[3],down=[2]))

    def test_unchanged_actions_cannot_change_winner(self):
        with self.assertRaises(ValueError):
            compare([dict(seed=8,cover=0,future=1,changed=dict(future=False))],"cover","future")

