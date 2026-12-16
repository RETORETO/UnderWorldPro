"""python -B 工具/test_bot_batch.py。只替换 Godot 进程，清单、卡组和回执均走实际读写。"""

import io
import subprocess
import tempfile
import unittest
from argparse import Namespace
from contextlib import redirect_stdout
from copy import deepcopy
from pathlib import Path
from unittest.mock import patch

import bot_batch as batch
from BOT对战覆盖 import reports
from BOT强度报告 import summarize
from BOT探索核查 import inspect_match


PATHS = {"white-anglican": "res://Decks/圣公会 BOT.json", "green-black-renown": "res://Decks/绿黑速攻 BOT.json",
         "red-monastery": "res://Decks/纯红隐修会 BOT.json"}


class RunSuiteTests(unittest.TestCase):
    def test_buffered_log_kept_after_timeout(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(batch.subprocess, "run") as run:
            dest = Path(folder) / "stdout"
            run.return_value = subprocess.CompletedProcess([], 1, stdout=b"normal exit")
            _, log, ok = batch.run_suite("fake", dest, [], 2)
            self.assertFalse(ok)
            self.assertEqual(run.call_args.kwargs["stdout"], subprocess.PIPE)
            self.assertEqual(log.read_bytes(), b"normal exit")
            run.side_effect = subprocess.TimeoutExpired("fake", 2, output=b"partial log")
            with self.assertRaises(subprocess.TimeoutExpired):
                batch.run_suite("fake", dest, [], 2)
            self.assertEqual(log.read_bytes(), b"partial log")


class BatchFixture(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.dll = self.root / "UWPro.dll"
        self.dll.write_bytes(b"assembly")
        self.plan = batch.load(Path(__file__).with_name("bot-paired-example.json"))
        self.args = Namespace(out=self.root / "runs", engine=self.dll, no_build=True, jobs=2,
                              resume=False, timeout=20, budget=2)
        self.calls = []
        self.change = lambda match: None
        self.timeout = False
        for mock in (patch.object(batch, "DLL", self.dll), patch.object(batch, "run_suite", self.fake_engine),
                     patch.object(batch, "card_data_sha", return_value="test-card-data")):
            mock.start()
            self.addCleanup(mock.stop)

    def fake_engine(self, engine, dest, flags, timeout):
        entry = Path(flags[1].split("=", 1)[1])
        self.calls.append(entry.stem)
        if self.timeout:
            raise subprocess.TimeoutExpired("fake engine", timeout)
        exp = batch.load(entry)
        for seat in exp["Seats"]:
            path = seat.get("DeckPath") or PATHS[seat["Id"]]
            seat.update(DeckPath=path, DeckJson=(batch.ROOT / batch.deck_key(path)).read_bytes().decode("utf-8-sig"),
                        Name=seat["Id"], Archetype=seat["Id"], Difficulty="Normal", StrategyVersion="baseline")
            seat.setdefault("ParameterVersion", "baseline")
            seat.setdefault("Parameters", {"AssetBias": 0})
        match = dict(Suite="BotBugScreenTests", Assembly="assembly-1", AssemblySha256=batch.sha(self.dll.read_bytes()), Experiment=exp,
                     ExperimentSha256=batch.sha(entry.read_bytes()), BuiltinDeckPaths=PATHS, Purpose=exp["Purpose"],
                     Seed=exp["Seed"], RequestedFirstPlayer=exp["FirstPlayer"], FirstPlayer=exp["FirstPlayer"],
                     Difficulties=["Normal"] * 2, DeckSha256=[batch.sha(s["DeckJson"].encode()) for s in exp["Seats"]],
                     Actions=["pass"], ActionsSha256=batch.sha(b"pass"), DecisionsSha256=batch.sha(b"choices"),
                     ActionDecisions=[{"Seat": 1}], ChoiceDecisions=[], Result={"Winner": 1}, Outcome="terminal",
                     Rejections=0, AcknowledgedNoOps=0, EvaluationPolicy=None, FairPlay=True, HardDeckReorders=[0, 0],
                     Coverage=dict(Version=1, Actions=[], Choices=[], Effects=[], Cards=[]),
                     DecisionTiming=[dict(Seat=i, Count=2, TotalMs=5, P95Ms=3) for i in (1, 2)])
        self.change(match)
        origin = self.root / (entry.stem + ".json")
        batch.save(origin, match)
        runner = dest.with_suffix(".json")
        batch.save(runner, dict(ok=True, status="completed", assemblyId=match["Assembly"],
                                suites=[dict(name="BotBugScreenTests", status="ok")]))
        log = dest.with_suffix(".log")
        log.write_text(f"[SeededBotMatch] terminal seed={exp['Seed']} actions=1 {origin}\n", encoding="utf-8")
        return runner, log, True

    def execute(self, replay=None):
        with redirect_stdout(io.StringIO()):
            return batch.batch(self.args, self.plan, replay)[0]


class BotBatchTests(BatchFixture):
    def test_grouped_exploration_failure_retries_each_original_input(self):
        self.args.explore_group = 2
        with self.assertRaisesRegex(ValueError, "只有探索"):
            self.execute()
        self.plan = dict(Purpose="exploration", Seeds=[73, 75], SubjectSeats=[2], FirstPlayers=[1],
                         Full=False, ExplorationPairs=[["XQ033", "white-anglican", "green-black-renown"]])
        def changed(m):
            m.update(EvaluationPolicy="exploration-only", Exploration=dict(CardUid="XQ033", Seat=2, Status="not-seen"))
        self.change = changed
        def failed_group(engine, dest, flags, timeout):
            if flags[1].endswith(".batch.json"):
                self.assertEqual(len(batch.load(Path(flags[1].split("=", 1)[1]))), 2)
                raise subprocess.TimeoutExpired("fake engine", timeout)
            return self.fake_engine(engine, dest, flags, timeout)
        with patch.object(batch, "run_suite", failed_group):
            first = self.execute()
        self.assertEqual(first["Launched"], 2)
        self.assertEqual(len(self.calls), 2)
        self.assertTrue(all(row["OK"] for row in first["Rows"]))
        self.args.resume = True
        self.assertEqual(self.execute()["Launched"], 0)
        with patch.object(batch, "card_data_sha", return_value="changed"):
            with self.assertRaisesRegex(ValueError, "已变"):
                self.execute()

    def test_optional_exploration_targets(self):
        target = dict(ExploreEffect="abc", ExploreZone="HandZone", ExploreBranch="play:mode:1")
        pair = ["XQ033", "white-anglican", "green-black-renown"]
        self.plan = dict(Purpose="exploration", Full=False, Seeds=[71], ExplorationPairs=[pair, [*pair, target]])
        jobs = batch.schedule(self.plan)
        self.assertEqual(len(jobs), 8)
        self.assertTrue(all(j["Input"].get("ExploreBranch") == "play:mode:1" for j in jobs[4:]))
        self.plan["ExplorationPairs"] = [[*pair, {"Seed": 73}]]
        with self.assertRaises(ValueError):
            batch.schedule(self.plan)

    def test_branch_replay_is_not_a_cross_product(self):
        pairs = [["XQ033", "white-anglican", "green-black-renown",
                  dict(ExploreEffect="a", ExploreZone="Hand", ExploreBranch="play:mode:" + str(i))] for i in range(2)]
        replay = {batch.opening_key(pairs[0]): [555, 2, 1], batch.opening_key(pairs[1]): [777, 1, 2]}
        plan = dict(Purpose="exploration", Full=True, Seeds=[71], ExplorationPairs=pairs, ReplayOpenings=replay)
        jobs = [j["Input"] for j in batch.schedule(plan)]
        self.assertEqual([(555, 2, 1), (777, 1, 2)], [(j["Seed"], j["ExploreSeat"], j["FirstPlayer"]) for j in jobs])
        replay[batch.opening_key(pairs[1])][2] = True
        with self.assertRaises(ValueError):
            batch.schedule(plan)
        replay.pop(batch.opening_key(pairs[1]))
        with self.assertRaises(ValueError):
            batch.schedule(plan)

    def test_six_weights_and_legacy_input(self):
        def expand(match):
            for profile in match["Experiment"]["Seats"]:
                profile["Parameters"] = {**batch.DEFAULT_WEIGHTS, **profile["Parameters"]}
        self.change = expand
        self.assertTrue(all(r["OK"] for r in self.execute()["Rows"]))
        self.args.out = self.root / "wrong"
        self.plan["Candidate"]["Parameters"]["DrawBias"] = 3
        self.change = lambda m: m["Experiment"]["Seats"][0].update(Parameters=batch.DEFAULT_WEIGHTS)
        self.assertIn("参数", self.execute()["Rows"][1]["Error"])

    def test_roles_and_holdout(self):
        jobs = batch.schedule(self.plan)
        self.assertEqual(len(jobs), 8)
        self.assertEqual({(j["SubjectSeat"], j["Input"]["FirstPlayer"]) for j in jobs},
                         {(1, 1), (1, 2), (2, 1), (2, 2)})
        evaluation = batch.schedule(dict(self.plan, Purpose="evaluation"))
        self.assertEqual({j["Input"]["Seed"] for j in evaluation}, {1071})
        for key in ("Seeds", "Opponents"):
            bad = deepcopy(self.plan)
            bad["Holdout"][key] = bad[key]
            with self.assertRaises(ValueError):
                batch.schedule(bad)
        self.plan["Holdout"]["Opponents"] = [dict(Id="alias", DeckPath=PATHS["green-black-renown"])]
        self.assertIn("相同卡组", self.execute()["Rows"][0]["Error"])

    def test_resume_replay_and_coverage(self):
        self.args.budget = 1
        self.assertEqual(self.execute()["Remaining"], 7)
        self.assertEqual(summarize([self.args.out])["ValidPairs"], 0)
        self.args.resume = True
        self.execute()
        self.assertEqual(len(set(self.calls)), 2)
        source = self.args.out / "manifest.json"
        self.args.out, self.args.resume, self.args.budget = self.root / "replay", False, None
        self.assertTrue(all(r["OK"] for r in self.execute(source)["Rows"]))
        report = summarize([source, self.args.out])
        self.assertEqual((report["ValidPairs"], report["DuplicatePairs"], report["Excluded"]), (1, 1, []))
        self.assertEqual(len(list(reports([source, self.args.out], "training"))), 2)
        self.assertEqual(len(list(reports([source]))), 0)
        self.assertEqual(summarize([source], "evaluation")["ValidPairs"], 0)
        self.args.out = self.root / "drift"
        self.change = lambda m: m.update(Result={"Winner": 2})
        self.assertEqual(self.execute(source)["Rows"][0]["FirstDifference"], "终局结果差异")

    def test_card_data_binding_and_diagnostics(self):
        for purpose in ("training", "evaluation", "regression"):
            plan = dict(self.plan, Purpose=purpose)
            self.assertEqual(batch.fingerprint(batch.schedule(plan), plan)["CardDataSha256"], "test-card-data")
        with self.assertRaises(ValueError):
            batch.schedule(dict(self.plan, ExploreSetup="custom"))
        report = self.execute()
        item = summarize([self.args.out])["Pairs"][0]
        self.assertEqual(item["Decisions"]["Baseline"]["ActionCount"], 1)
        self.args.resume = True
        with patch.object(batch, "card_data_sha", return_value="changed"), self.assertRaisesRegex(ValueError, "卡牌资源"):
            self.execute()
        report["Rows"][0]["CardDataSha256"] = "other"
        batch.save(self.args.out / "manifest.json", report)
        self.assertEqual(summarize([self.args.out])["ValidPairs"], 0)

    def test_corrupt_input_suite_or_report(self):
        row = self.execute()["Rows"][0]
        for path in (self.args.out / "inputs" / (row["Id"] + ".json"), self.args.out / row["Report"],
                     self.args.out / "runner" / (row["Id"] + ".json"), Path(row["Log"])):
            path.write_bytes(b"{}")
            self.assertEqual(summarize([self.args.out])["ValidPairs"], 0)
            self.args.resume, self.args.budget = True, 1
            self.execute()
            self.assertEqual(summarize([self.args.out])["ValidPairs"], 1)
        self.assertEqual(len(self.calls), 6)
        self.dll.write_bytes(b"new assembly")
        with self.assertRaisesRegex(ValueError, "程序集"):
            self.execute()

    def test_timeout_and_mixed_reports(self):
        self.timeout = True
        self.assertIn("超时", self.execute()["Rows"][0]["Error"])
        self.args.resume, self.timeout = True, False
        self.execute()
        raw = self.root / "exploration.json"
        calibration = self.root / "calibration.json"
        batch.save(raw, dict(Purpose="exploration"))
        batch.save(calibration, dict(EvaluationPolicy="disable-new-anglican-action"))
        result = summarize([raw, self.args.out, calibration])
        self.assertEqual((result["ValidPairs"], len(result["Excluded"])), (1, 2))

    def test_abnormal_matches_are_excluded(self):
        for key, value in dict(FairPlay=False, HardDeckReorders=[0, 1], Outcome="checkpoint", Purpose="regression", Rejections=1, AcknowledgedNoOps=1,
                               EvaluationPolicy="disable-new-anglican-action", AssemblySha256="old",
                               ExperimentSha256="old").items():
            self.change = lambda m: m.update({key: value})
            self.args.out = self.root / key
            self.execute()
            self.assertEqual(summarize([self.args.out])["ValidPairs"], 0, key)

    def test_parameter_change_vs_reproducibility_failure(self):
        def alter(match):
            if match["Experiment"]["Seats"][0]["ParameterVersion"] == "same-values":
                match["DecisionsSha256"] = batch.sha(b"different")
                match["ActionDecisions"][0]["Seat"] = 2
        self.change = alter
        self.execute()
        result = summarize([self.args.out])
        self.assertEqual(result["ValidPairs"], 0)
        self.assertIn("第 1 项差异", result["Excluded"][0]["Reason"])
        self.args.out = self.root / "different"
        self.plan["Candidate"]["Parameters"]["AssetBias"] = 1
        self.execute()
        self.assertEqual(summarize([self.args.out])["ValidPairs"], 1)

    def test_exploration_is_separate(self):
        self.plan = dict(Purpose="exploration", Full=False, Seeds=[71],
                         ExplorationPairs=[["XQ033", "white-anglican", "green-black-renown"]])
        self.change = lambda m: m.update(Outcome="checkpoint", EvaluationPolicy="exploration-only",
                                         Exploration=dict(CardUid="XQ033", Seat=1, Status="not-seen"))
        self.execute()
        matches = list(reports([self.args.out], "exploration"))
        self.assertEqual(len(matches), 2)
        self.assertEqual(summarize([self.args.out])["ValidPairs"], 0)
        self.assertEqual(inspect_match("fake", "", matches[0], [])["opponent"], "green-black-renown")


if __name__ == "__main__":
    unittest.main()
