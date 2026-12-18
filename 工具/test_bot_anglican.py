import unittest
from unittest.mock import patch

import BOT圣公会复盘 as audit


class AngelTenureTests(unittest.TestCase):
    def setUp(self):
        self.match = dict(FirstPlayer=1, EvaluationMetrics=[dict(InvestigationWins=3)],
                          ScoreTraces=[dict(Seat=1, DecisionIndex=0, Key="play", TemplateUid="JC081_angel")],
                          ActionDecisions=[dict(Seat=1, Turn=3, SelectedKind="PlayCard", SelectedKey="play",
                                                SelectedArguments=["first", "a"])], PhaseSamples=[])

    def sample(self, turn, uid="first", area="a", phase="PreCombat", observed="PhaseEntry", opponent=None):
        own = [dict(Uid=uid, Area=area, Code="JC081", Hidden=False)] if uid else []
        self.match["PhaseSamples"].append(dict(Turn=turn, Phase=phase, ObservedAt=observed, Players=[
            dict(Player=1, Field=own), dict(Player=2, Field=opponent or [])]))

    def test_hidden_occupant_and_distinct_turns(self):
        self.sample(3, None, phase="ActionFirst", opponent=[dict(Hidden=True, AttachedTo=None, Area="a")])
        self.sample(3)
        self.sample(3, observed="AfterCommand")
        self.sample(4)
        self.sample(5, "replacement")
        with patch.object(audit, "printed_character", side_effect=AssertionError("不可读暗藏牌面")):
            result = audit.angel_tenure(self.match, 1, "=== 开始回合 3，先手玩家: 1 ===\n"
                                        "地区2(a) 调查对抗 结算结果（网络化）— 获胜方: 玩家1，获胜点数: 1")
        self.assertEqual((1, 1, 3, 1, 2, 1, 1, 0), tuple(result[k] for k in (
            "OccupiedAtStart", "CovertAtStart", "AngelCombatTurns", "AngelAreaEyes",
            "NextObserved", "Stayed", "T3Through4", "T3Through5")))

    def test_no_credit_for_reentry_or_late_opposition(self):
        self.sample(3, None, phase="ActionFirst", opponent=[dict(Hidden=False, AttachedTo=None, Area="a", Code="BQ091")])
        self.sample(3, opponent=[dict(Hidden=True, AttachedTo=None, Area="a")])
        self.sample(4, None)
        self.sample(5)
        result = audit.angel_tenure(self.match, 1, "")
        self.assertEqual(0, result["OccupiedAtStart"])
        self.assertEqual(0, result["T3Through5"])
        self.assertEqual(0, result["Stayed"])
        self.assertEqual(1, result["NextObserved"])


if __name__ == "__main__":
    unittest.main()
