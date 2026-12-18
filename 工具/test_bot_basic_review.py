import unittest
from unittest.mock import patch
from pathlib import Path

import BOT基础操作复盘 as review


class BasicPlayReviewTests(unittest.TestCase):
    def test_only_selected_subject_actions_count(self):
        actions = [{"Seat": 1, "Phase": phase, "Turn": 2, "SelectedKey": "play:x",
                    "SelectedKind": "PlayCard"} for phase in (3, 4, 6, 8, 9)]
        traces = [dict(Seat=seat, Key=key, DecisionIndex=i, TemplateUid="JC049_shenyuanxiyu")
                  for i in range(5) for seat, key in [(1, "play:x"), (1, "play:y"), (2, "play:x")]]
        player = dict(Player=1, Hand=["JC042"], Assets=2, Field=[
            dict(Hidden=True, Area="a", Code="JC044"),
            dict(Hidden=False, Area="b", Code="JZ040"),
            dict(Hidden=False, Area="b", Code="JC045")])
        m = dict(Result=dict(Winner=1), EvaluationMetrics=[dict(InvestigationWins=2)],
                 PhaseSamples=[dict(Phase="EndPassTurn", Turn=2, Players=[player])],
                 ActionDecisions=actions, ScoreTraces=traces)
        v = review.metrics(m, 1)
        self.assertEqual((5, 2, 1, 1, 1), tuple(v[k] for k in (
            "Whisper", "WhisperActionPhase", "WhisperAfterInvestigation", "WhisperPower", "WhisperEnd")))
        self.assertEqual((1, 1, 0), (v["T2Areas"], v["T2Eye"], v["T3Sample"]))
        m["ScoreTraces"] = None
        with self.assertRaises(ValueError):
            review.metrics(m, 1)

    def test_no_acknowledged_empty_sacrifice(self):
        review.b.verify_payment_log("事务 深渊细语 进入堆叠".encode())
        with self.assertRaises(ValueError):
            review.b.verify_payment_log("深渊细语 无合法牺牲对象 → 不能打出（A21）".encode())

    def test_reject_exploration_or_partial(self):
        for purpose, remaining in (("exploration", 0), ("training", 1)):
            with patch.object(review.b, "manifest_data", return_value={
                "Plan": {"Purpose": purpose}, "Remaining": remaining}):
                with self.assertRaises(ValueError):
                    review.review(Path("."))
