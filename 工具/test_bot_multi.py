"""python -B 工具/test_bot_multi.py。仅替换进程，保留批次、汇总、独立样本账本和固定门禁。"""

import io
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import BOT多轮训练 as multi
import BOT冻结版本 as release
import BOT名单训练 as roster
import bot_batch as batch
from test_bot_batch import BatchFixture, PATHS


class MultiTests(BatchFixture):
    def setUp(self):
        super().setUp()
        self.args.unlisted = self.args.train_only = False
        self.args.ledger = self.root / "history.json"
        self.args.budget = None
        self.plan = batch.load(Path(__file__).with_name("bot-multi-example.json"))
        self.change = self.complete
        decks = {"blue-dragon-feast": "res://Decks/纯蓝龙之欢宴 BOT.json",
                 "black-purple-criminals": "res://Decks/黑紫罪犯 BOT.json",
                 "shoggoth-locking": "res://Decks/锁定修格斯 BOT.json"}
        for mock in (patch.dict(PATHS, decks), patch.object(multi, "run_suite", self.gate)):
            mock.start()
            self.addCleanup(mock.stop)

    def test_registered_bell_strategy_survives_incremental_freeze(self):
        first, second = self.root / "first.json", self.root / "second.json"
        live = batch.ROOT / "Cards/bot_release.json"
        with redirect_stdout(io.StringIO()):
            release.freeze([], first, None, live)
            release.freeze([], second, None, first)
        self.assertEqual(first.read_bytes(), second.read_bytes())
        rows = release.previous_profiles(second, release.catalog())
        for level in ("Normal", "Medium", "Hard"):
            self.assertEqual(rows["white-anglican", level]["StrategyVersion"], "angel-pivot" if level == "Medium" else "angel-tenure")
            self.assertEqual(rows["yellow-white-spells", level]["StrategyVersion"], "spell-force-window")
            self.assertEqual(rows["green-black-renown", level]["StrategyVersion"], "renown-victory")
        self.assertEqual(rows["red-black-bell", "Normal"]["StrategyVersion"], "curve-basic-patient")
        for level in ("Medium", "Hard"):
            self.assertEqual(rows["red-black-bell", level]["StrategyVersion"], "curve-patient-eye")

    def test_difficulty_keeps_its_own_strategy(self):
        trial = dict(StrategyVersion="curve-host", ParameterVersion="test", Parameters=batch.DEFAULT_WEIGHTS)
        simple = multi.trial_for_level(dict(StrategyVersion="curve-basic"), trial)
        self.assertEqual(simple["StrategyVersion"], "curve-basic")
        self.assertEqual(simple["Parameters"], trial["Parameters"])
        self.assertEqual(trial["StrategyVersion"], "curve-host")

    def gate(self, engine, dest, flags, timeout):
        entry = Path(flags[1].split("=", 1)[1])
        batch.save(Path(str(entry) + ".result.json"),
                   dict(InputSha256=batch.sha(entry.read_bytes()), Assembly="assembly-1",
                        AssemblySha256=batch.sha(self.dll.read_bytes()),
                        Checks=[dict(Name=k, Passed=True) for k in multi.CHECKS]))
        runner = dest.with_suffix(".json")
        batch.save(runner, dict(ok=True, status="completed", assemblyId="assembly-1",
                                suites=[dict(name="BotTrainingGateTests", status="ok")]))
        return runner, None, True

    def complete(self, match):
        raw = batch.load(self.args.out / self.phase(match) / "inputs" / (match["ExperimentSha256"] + ".json"))
        match["ScoreTraces"] = []
        for i, seat in enumerate(match["Experiment"]["Seats"]):
            seat.update(raw["Seats"][i])
            seat["Difficulty"] = match["Difficulties"][i] = raw["Seats"][i].get("Difficulty", "Normal")
            seat["Parameters"] = {**batch.DEFAULT_WEIGHTS, **seat["Parameters"]}
            match["DecisionTiming"][i]["SamplesMs"] = [2, 3]
            match["ScoreTraces"].append(dict(Seat=i+1, DecisionIndex=i, BaseScore=3, Score=3,
                                             Features=batch.DEFAULT_WEIGHTS, Contributions=batch.DEFAULT_WEIGHTS))

    def phase(self, match):
        return next(path.name for path in self.args.out.iterdir()
                    if (path / "inputs" / (match["ExperimentSha256"] + ".json")).exists())

    def study(self):
        with redirect_stdout(io.StringIO()):
            return multi.run(self.args, self.plan)

    def test_resume_and_selection(self):
        self.args.budget = 2
        self.assertEqual(self.study()["Status"], "paused")
        self.args.resume, self.args.train_only, self.args.budget = True, True, None
        result = self.study()
        self.assertEqual((result["Status"], len(self.calls)), ("trained", 16))
        self.assertFalse((self.args.out / "choices.json").exists())
        self.args.train_only = False
        result = self.study()
        self.assertEqual((result["Status"], len(self.calls)), ("completed", 64), result.get("Error"))
        self.assertEqual(len({r["Candidate"]["ParameterVersion"] for r in result["Stages"][-3:]}), 1)
        self.assertEqual([x["Difficulty"] for x in result["Choices"]], list(multi.LEVELS))
        self.assertTrue(all(x["ParameterVersion"] == "baseline" for x in result["Choices"]))
        self.assertEqual(self.study()["Status"], "completed")
        self.assertEqual(len(self.calls), 64)
        self.args.resume = False
        self.args.out = self.root / "new"
        self.assertIn("曾用于", self.study()["Error"])

    def test_unlisted_and_gate_integrity(self):
        self.args.unlisted = self.args.train_only = True
        report = self.study()
        self.assertEqual(report["Status"], "trained", report.get("Error"))
        self.assertEqual(report["Subject"], "neutral-test")
        path = self.args.out / "round-01/gate-input.json.result.json"
        data = batch.load(path)
        data["Checks"].pop()
        batch.save(path, data)
        self.args.resume = True
        self.assertIn("固定检查", self.study()["Error"])

    def test_freeze_recomputes_training_and_requires_complete_history(self):
        report = self.study()
        folder = self.args.out.resolve()
        decks = {report["Subject"]: report["Lock"]["DeckSha256"]}
        self.assertEqual(release.checked(folder, decks), report["Choices"])
        report["Stages"][0]["Metrics"]["ChangedPairs"] += 1
        batch.save(folder / "多轮报告.json", report)
        with self.assertRaisesRegex(ValueError, "训练汇总"):
            release.checked(folder, decks)
        report["Stages"].pop(0)
        batch.save(folder / "多轮报告.json", report)
        with self.assertRaisesRegex(ValueError, "轮次"):
            release.checked(folder, decks)

    def test_split_baselines(self):
        self.args.level = "Hard"
        self.args.base = self.root / "old.json"
        data = batch.load(batch.ROOT / "Cards/bot_release.json")["Data"]
        for i, row in enumerate(data["Profiles"][:3]):
            row["Parameters"]["DrawBias"] = i + 1
            row["ParameterVersion"] = "prior-" + row["Difficulty"]
        batch.save(self.args.base, dict(Data=data, Sha256=batch.sha(batch.encode(data))))
        result = self.study()
        self.assertEqual(result["Status"], "completed", result.get("Error"))
        self.assertEqual(result["Stages"][0]["Parent"], "prior-Hard")
        self.assertEqual([r["Parameters"]["DrawBias"] for r in result["Choices"]], [1, 2, 3])
        dest = self.root / "new.json"
        with redirect_stdout(io.StringIO()):
            release.freeze([self.args.out], dest, None, self.args.base)
        self.assertEqual(batch.load(dest), batch.load(self.args.base))
        with self.assertRaisesRegex(ValueError, "现行版本"):
            release.freeze([self.args.out], dest, None)

    def test_grouping_and_performance(self):
        entries = [(dict(Baseline="Loss", Candidate="Win", Seed=i, Opponent=str(j)), [1, 2], [1, 3])
                   for i in range(3) for j in range(3)]
        metrics = dict(multi.stats(entries), ByOpponent=multi.uncertainty(entries, "Opponent"),
                       BySeed=multi.uncertainty(entries, "Seed"), PerformanceOK=True)
        self.assertTrue(multi.selection(metrics, True)[0])
        self.assertFalse(multi.selection(dict(metrics, PerformanceOK=False), True)[0])
        self.assertFalse(multi.selection(metrics, False)[0])

    def test_incremental_freeze_preserves_other_profiles_and_checks_digest(self):
        path = self.root / "old.json"
        with redirect_stdout(io.StringIO()):
            release.freeze([], path, None)
        base = batch.load(path)
        row = base["Data"]["Profiles"][-1]
        row["ParameterVersion"] = "previous"
        row["Parameters"]["AssetBias"] = 1
        batch.save(path, base)
        with self.assertRaisesRegex(ValueError, "损坏"):
            release.previous_profiles(path, release.catalog())
        base["Sha256"] = batch.sha(batch.encode(base["Data"]))
        batch.save(path, base)
        dest = self.root / "new.json"
        with redirect_stdout(io.StringIO()):
            release.freeze([], dest, None, path)
        self.assertEqual(batch.load(dest), base)

    def test_explicit_catalog_extension_never_overwrites_an_existing_bot(self):
        old, new = self.root / "old.json", self.root / "extended.json"
        with redirect_stdout(io.StringIO()):
            release.freeze([], old, None)
            decks = dict(release.catalog(), future="A"*64)
            with patch.object(release, "catalog", return_value=decks):
                with self.assertRaises(ValueError):
                    release.freeze([], new, None, old)
                release.freeze([], new, None, old, ["future"])
                self.assertEqual(len(release.previous_profiles(new, decks)), len(decks)*3)
                with self.assertRaises(ValueError):
                    release.freeze([], old, None, new, ["future"])
                with self.assertRaises(ValueError):
                    release.freeze([], batch.ROOT / "Cards/bot_release.json", None, new)

    def test_roster_rotation_uses_distinct_opponents_and_seeds(self):
        ids = list(release.catalog())
        plans = list(roster.matrix(self.plan, ids))
        self.assertEqual([p["Subject"]["Id"] for p in plans], ids)
        self.assertEqual(plans[0], self.plan)
        seeds = set()
        for p in plans:
            trained = set(p["Opponents"]) | {p["Subject"]["Id"]}
            self.assertFalse(trained.intersection(p["Holdout"]["Opponents"]))
            new = set(p["Seeds"] + p["Holdout"]["Seeds"])
            self.assertFalse(new & seeds)
            seeds.update(new)


if __name__ == "__main__":
    unittest.main()
