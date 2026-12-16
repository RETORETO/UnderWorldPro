import json
import unittest
from bot_decision_audit import analyze


class DecisionAuditTests(unittest.TestCase):
    def test_face_only_and_seat(self):
        m = dict(PhaseSamples=[dict(Turn=1, Phase="StartReset", Players=[
            dict(Player=1, Hand=["JC094"], Field=[]), dict(Player=2, Hand=["JZ040"], Field=[])]),
            dict(Turn=1, Phase="EndPassTurn", Players=[dict(Player=1, Field=[
                dict(Code="JC045", Hidden=True, Uid="p")])])],
            ScoreTraces=[dict(Seat=1, SourceUid="s", TemplateUid="JZ040_skull")],
            Opportunities=[dict(Seat=1, DecisionIndex=0, Kind="PlayCard", Args=["s"])],
            ActionDecisions=[dict(Seat=1, Turn=1, SelectedKind="EstablishAsset", SelectedArguments=["s"])])
        out = analyze(m, 1)
        json.dumps(out)
        self.assertEqual(out["Assets"], {"JZ040": 1})
        r = out["Metrics"]
        self.assertEqual((r["OpeningEye"], r["OpeningWhiteEye"]), (0, 1))
        self.assertEqual((r["T1EyeOffered"], r["T1SkullOffered"], r["T1EyeSelected"], r["T1EyeRetained"]), (1, 1, 0, 0))
        self.assertEqual(r["T1SkullRetained"], 0)
        m["PhaseSamples"].append(dict(Turn=2, Phase="EndPassTurn", Players=[dict(Player=1, Field=[
            dict(Code="JZ040", Hidden=False, Uid="s"), dict(Code="JC094", Hidden=False, Uid="v")])]))
        r = analyze(m, 1)["Metrics"]
        self.assertEqual((r["T2EyeRetained"], r["T2WhiteEyeRetained"], r["T2SkullRetained"]), (1, 1, 1))

    def test_target_is_not_payment(self):
        use = dict(Seat=2, Turn=3, SelectedKind="ActivateAbility", SelectedArguments=["v", "JC094_1", "z"])
        m = dict(PhaseSamples=[dict(Turn=3, Phase="ActionFirst", Players=[dict(Player=2, Field=[
            dict(Code="JC094", Uid="v", Hidden=False, Area="a"),
            dict(Code="JC085", Uid="z", Hidden=False, Area="a")])])],
            ActionDecisions=[use, dict(Seat=2, Turn=3, SelectedKind="PlayCard", SelectedArguments=["z","a"]),
                             dict(use, ActivationMaterials={"Sacrifice": [{"Uid": "z"}]}), dict(use, Turn=4)])
        r = analyze(m, 2)["Metrics"]
        self.assertEqual((r["SameAreaObserved"], r["VoodooActivated"], r["ComboActivated"], r["RepeatActivations"]),
                         (1, 3, 1, 1))
        self.assertNotIn("OpeningEye", r)

    def test_missing_evidence(self):
        self.assertEqual(analyze({}, 1)["Metrics"], {})


if __name__ == "__main__":
    unittest.main()
