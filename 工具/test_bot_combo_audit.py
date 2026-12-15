"""逐项证据的反例，防止用可选空目标和派发次数替代实际结果。"""
import unittest

from BOT组合核查 import verify_change


def evidence(verb, changes, **facts):
    segment = dict(Verb=verb, Facts=facts, Changes=changes)
    trace = dict(Source="source", ActionChanges=[segment], Resolved={})
    return dict(ChoiceDecisions=[], Exploration=dict(
        Resolution=trace, SourceUid="source", SourceAfter={}, Seat=1, Turn=2, TargetUid="host",
        TargetsBefore=[], TargetsAfter=[], MatchedOutcome="Succeeded", MatchedCompleted=1, MatchedEnqueued=1))


class CombinationAuditTests(unittest.TestCase):
    def test_well_requires_nonzero_exact_trauma_on_chosen_role(self):
        task = dict(Code="WM081")
        for count, target, value in [(0, "host", "0"), (1, "other", "1"), (2, "host", "1"), (2, "host", "2")]:
            change = {"Field": "trauma", "Uid": target, "From": None, "To": value}
            game = evidence("DealDamage", [change], wellSeals=count)
            game["Exploration"]["TargetsBefore"] = [dict(Uid="host", Template="JC059")]
            if count == 2 and value == "2":
                self.assertIn("创伤+2", verify_change(task, game))
            else:
                with self.assertRaises(ValueError):
                    verify_change(task, game)

    def test_optional_slots_require_two_different_victims(self):
        game = evidence("Destroy", [])
        game["Exploration"].update(MatchedModes="0", Verbs=["Destroy", "Destroy"])
        for target in ("area", "a", "b"):
            game["ChoiceDecisions"].append(dict(Seat=1, Turn=2, Source="source", Kind="SelectTarget",
                                                Result=dict(Cancelled=False, SelectedUid=target), Options=[target]))
            if target == "area":
                continue
            game["Exploration"]["TargetsBefore"].append(dict(Uid=target, AreaUid="area", Covert=True))
            game["Exploration"]["TargetsAfter"].append(dict(Uid=target, Zone="Graveyard"))
            game["Exploration"]["Resolution"]["ActionChanges"][0]["Changes"].append(
                {"Uid": target, "Field": "zone", "From": "AreaZone", "To": "Graveyard"})
        task = dict(Code="XG019")
        self.assertIn("进墓", verify_change(task, game))
        game["ChoiceDecisions"][2] = game["ChoiceDecisions"][1]
        with self.assertRaises(ValueError):
            verify_change(task, game)
        game["ChoiceDecisions"].clear()
        with self.assertRaises(ValueError):
            verify_change(task, game)

    def test_zero_local_characters_cannot_prove_denial(self):
        game = evidence("DenyKeywordUntilTurnEnd", [], localRoles=0, barrierDenied=0)
        game["Exploration"]["SourceAfter"]["Zone"] = "AttachedZone"
        game["Exploration"]["Paid"] = 1
        with self.assertRaises(ValueError):
            verify_change(dict(Code="JZ073"), game)
