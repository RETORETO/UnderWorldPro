import unittest
from unittest.mock import patch
from bot_eye_policy import audit


class EyeAuditTests(unittest.TestCase):
    def setUp(self):
        self.base = dict(actions=['P1 Pass [] -> 1/PreCombat/0'], decks=['a','b'],
                         actionHash='a',decisionHash='b',winner=1,path='mock',packets=[])
        self.p = dict(Index=0,Selected=True,BaseKind="Pass",BaseArgs=[],AltKind="ActivateAbility",
                      AltArgs=["x","y"],Turn=1,Phase=5,Area=0)
        self.alt = dict(self.base,packets=[self.p],
                        actions=['P1 ActivateAbility ["x","y"] -> 1/PreCombat/0'])
        self.report = dict(ActionDecisions=[dict(Seat=1,Turn=1,Phase=5,AreaSlot=0,
                           SelectedKind="ActivateAbility",SelectedArguments=["x","y"])])

    def test_changed_and_unchanged(self):
        with patch("bot_eye_policy.b.load",return_value=self.report):
            self.assertIs(audit(self.alt,1,self.base),self.alt)
            self.assertIs(audit(self.base,1,self.base),self.base)

    def test_reject_drift(self):
        with patch("bot_eye_policy.b.load",return_value=self.report):
            for bad in [dict(self.base,winner=2),dict(self.alt,packets=[self.p,self.p]),
                        dict(self.alt,actions=self.base["actions"]),
                        dict(self.alt,packets=[dict(self.p,Phase=4)])]:
                with self.assertRaises(ValueError):
                    audit(bad,1,self.base)

