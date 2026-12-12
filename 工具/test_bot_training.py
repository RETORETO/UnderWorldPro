"""python -B 工具/test_bot_training.py。用可控终局与评分记录验证筛选、复筛、拒绝和续跑。"""

import io
import unittest
from contextlib import redirect_stdout
from pathlib import Path

import bot_batch as batch
import BOT离线训练 as training
from test_bot_batch import BatchFixture


class TrainingTests(BatchFixture):
    def setUp(self):
        super().setUp()
        self.plan = batch.load(Path(__file__).with_name("bot-training-example.json"))
        self.args.budget = None
        self.change = self.traces

    def traces(self, match):
        rows = match["ScoreTraces"] = []
        for ix, seat in enumerate(match["Experiment"]["Seats"], 1):
            params = seat["Parameters"] = {**batch.DEFAULT_WEIGHTS, **seat["Parameters"]}
            for value in (0, 1):
                features = dict(batch.DEFAULT_WEIGHTS, AssetBias=value)
                changes = dict(batch.DEFAULT_WEIGHTS, AssetBias=params["AssetBias"] * value)
                rows.append(dict(Seat=ix, DecisionIndex=ix, BaseScore=9, Score=9 + sum(changes.values()),
                                 Features=features, Contributions=changes))

    def run_training(self):
        with redirect_stdout(io.StringIO()):
            return training.train(self.args, self.plan)

    def test_seeded_candidates_and_reserved_seeds(self):
        trials = training.generate(self.plan)
        self.assertEqual(trials, training.generate(self.plan))
        self.assertEqual(len({t["ParameterVersion"] for t in trials}), 3)
        for t in trials:
            self.assertNotEqual(t["Parameters"], batch.DEFAULT_WEIGHTS)
            for k, v in t["Parameters"].items():
                low, high = self.plan["Ranges"][k]
                self.assertTrue(low <= v <= high)
        self.plan["Confirm"]["Seeds"] = [1071]
        with self.assertRaisesRegex(ValueError, "留出"):
            self.run_training()
        self.assertFalse(self.calls)

    def test_resume_budget_equal_scores_keep_baseline(self):
        self.args.budget = 5
        partial = self.run_training()
        self.assertEqual((partial["Decision"], len(self.calls)), ("paused", 5))
        self.args.resume, self.args.budget = True, None
        result = self.run_training()
        self.assertEqual((result["Decision"], len(self.calls)), ("baseline", 28))
        self.assertEqual(result["RetainedSeat"]["Parameters"], batch.DEFAULT_WEIGHTS)
        self.assertEqual(result["Stages"][0]["Scores"]["candidate"]["TopChanged"], 2)
        self.assertTrue((self.args.out / "训练报告.md").is_file())
        self.assertEqual(result, self.run_training())
        self.assertEqual(len(self.calls), 28)
        self.plan["SearchSeed"] += 1
        with self.assertRaisesRegex(ValueError, "已变"):
            self.run_training()

    def test_consistent_gain_retains_candidate_without_changing_opponent(self):
        def improve(match):
            self.traces(match)
            for i, seat in enumerate(match["Experiment"]["Seats"], 1):
                if seat["Id"] == "green-black-renown":
                    self.assertEqual(seat["Parameters"], batch.DEFAULT_WEIGHTS)
                elif seat["ParameterVersion"].startswith("trial-"):
                    match["Result"] = {"Winner": i}
                    match["Actions"] = ["draw"]
                    match["ActionsSha256"] = batch.sha(b"draw")
                    match["DecisionsSha256"] = batch.sha(b"draw-decision")
        self.change = improve
        report = self.run_training()
        self.assertEqual(report["Decision"], "candidate")
        self.assertEqual(report["RetainedSeat"]["Parameters"], report["Stages"][-1]["Parameters"])
        self.assertEqual(set(report["Stages"][-1]["BySeed"]), {72, 73})
        self.assertNotIn(1071, report["Stages"][-1]["BySeed"])

    def test_false_score_stops_promotion(self):
        def corrupt(match):
            self.traces(match)
            for t in match["ScoreTraces"]:
                t["Score"] += 10
        self.change = corrupt
        report = self.run_training()
        self.assertEqual(report["Decision"], "invalid")
        self.assertIn("评分贡献", report["Reason"])
        self.assertNotIn("RetainedSeat", report)


if __name__ == "__main__":
    unittest.main()
