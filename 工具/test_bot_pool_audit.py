"""无引擎证据回归。使用独立小样本，逐个删掉支付、动作、结算或场景。"""
import copy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import BOT全池核查 as review


class PoolAuditTests(unittest.TestCase):
    def test_shared_cast_requires_same_instance_and_child_dispatch(self):
        inspect, draw = "JC062_1_InspectUpToTwoCoverts", "JC062_2_DrawOne"
        task = dict(Code="JC062", Uid="JC062_diaochadangan", Branch="play", Timing="OnSorceryCast",
                    Effect=draw, Actions=["Draw"])
        trace = dict(SharedCastEffects=[inspect, draw], Source="a", Enqueued=dict(Uid="a", Template=task["Uid"]),
                     Steps=[dict(Effect=inspect, Verb="Inspect"), dict(Effect=draw, Verb="Draw")])
        e = dict(Accepted=True, SourceUid="a", Resolution=trace, MatchedEnqueued=1, MatchedCompleted=1,
                 MatchedDispatched=1, Verbs=["Draw"])
        rows = [dict(EffectId="", EntryKind="EventToGraveyard", Enqueued=2,
                     Actions=[dict(EffectId=s["Effect"], Verb=s["Verb"], Dispatched=2) for s in trace["Steps"]])]
        self.assertEqual(rows, review.shared_cast(task, e, rows))
        for invalid in [dict(Source="b"), dict(Steps=trace["Steps"][:1]), dict(SharedCastEffects=[draw, draw])]:
            with self.assertRaises(ValueError):
                review.shared_cast(task, dict(e, Resolution=dict(trace, **invalid)), rows)
        rows[0]["Actions"][1]["EffectId"] = inspect
        with self.assertRaises(ValueError):
            review.shared_cast(task, e, rows)

    def setUp(self):
        key = "WM008|WM008_2_TerminateStackSorcery|Hand|play"
        effect = key.split("|")[1]
        uid = "WM008_niuqumingyun"
        self.task = dict(Key=key, Code="WM008", Uid=uid, Name="扭曲命运", Kind="main", Branch="play",
                         Effect=effect, Zone="Hand", Block="", Timing="OnSorceryCast", Target="StackCard",
                         Actions=["TerminateStackPlay"], Contracts=[{"expectationId": "test"}])
        source = dict(Uid="cast", Template=uid, Zone="Hand", Version=1)
        target = dict(Uid="target", Template="enemy", Zone="Stack", Version=5)
        e = dict(CardUid="WM008", Seat=1, EffectId=effect, Branch="counter-enemy-sorcery",
                 Checks=[dict(Name=n, Passed=True, Detail="actual") for n in review.required_checks(self.task)],
                 Status="asserted", SourceBefore=source, SourceAfter=dict(source, Zone="Graveyard", Version=2),
                 TargetBefore=target, TargetAfter=dict(target, Zone="Graveyard", Version=6),
                 Verbs=["TerminateStackPlay"], Turn=3, SourceZone="Hand", SourceUid="cast", TargetUid="target",
                 Accepted=True, Submitted=True, Unlocked=True, IntentKind="PlayCard", SelectedKey="play:cast@target",
                 MatchedOutcome="Succeeded", MatchedEnqueued=1, MatchedDispatched=1, MatchedCompleted=1,
                 Paid=2, ExpectedPrice=2, ManaDelta=2, ReadyWindows=1, CandidateWindows=1)
        action = dict(Seat=1, TemplateUid=uid, SourceZone="Hand", EffectId="", Kind="PlayCard", Accepted=1,
                      Selected=1, CandidateWindows=1, Opportunities=1)
        outcome = dict(Seat=1, TemplateUid=uid, EntryKind="EventToGraveyard", EffectId=effect,
                       Enqueued=1, Completed=1, Actions=[dict(Verb="TerminateStackPlay", Dispatched=1)])
        self.match = dict(Experiment=dict(ExploreSeat=1), Exploration=e,
                          Actions=['P1 PlayCard ["cast",null,"target"] -> 3/ActionFirst/1'],
                          ActionDecisions=[dict(Seat=1, Turn=3, SelectedKey=e["SelectedKey"], SelectedKind="PlayCard",
                                                SelectedArguments=["cast", None, "target"])],
                          Coverage=dict(Cards=[dict(Seat=1, TemplateUid=uid, DeckCopies=2, OpeningHand=1)],
                                        Actions=[action], Effects=[outcome, dict(Seat=2, TemplateUid="enemy",
                                            EntryKind="EventToGraveyard", Terminated=1)]))

    def test_delete_or_substitute_evidence(self):
        self.assertTrue(review.witness(self.task, self.match)["阶段"]["实战断言"])
        for change in (lambda r: r["ActionDecisions"].clear(),
                       lambda r: r["Actions"].clear(),
                       lambda r: r["Exploration"].pop("Paid"),
                       lambda r: r["Exploration"].update(ManaDelta=0),
                       lambda r: r["Exploration"].update(MatchedCompleted=0),
                       lambda r: r["Exploration"]["Checks"].pop(),
                       lambda r: r["Coverage"]["Actions"].clear(),
                       lambda r: r["Coverage"]["Effects"][0].update(Completed=0),
                       lambda r: r["Coverage"]["Effects"][0]["Actions"].clear(),
                       lambda r: r["Exploration"]["TargetAfter"].update(Uid="another")):
            match = copy.deepcopy(self.match)
            change(match)
            with self.assertRaises(ValueError):
                review.witness(self.task, match)

    def test_fixed_cases_must_have_exact_declaration_method_and_assembly(self):
        data = dict(schemaVersion=3, status="completed", ok=True, exitCode=0, crashedSuites=0,
                    casesFailed=0, engineErrors=0, assemblyId="same",
                    suites=[dict(name="A", status="ok", methods=[dict(name="B", status="passed", scenarios=["S"])])])
        expectation = {"test": dict(requiredScenarios=["S"], semanticClaims=["独立预期"], decisionStatus="Confirmed")}
        key = self.task["Key"]
        result = dict(任务=key, 标识="1", **review.witness(self.task, self.match))
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "fixed.json"

            def status(items, runs):
                review.batch.save(path, data)
                verified = review.audit.fixed_results(items, [], {"same"})
                scene = review.audit.verify_scenario("S", {"S": {("A", "B")}}, verified)
                return review.assess({key: self.task}, expectation, {"S": scene}, None, runs, [])[0]["状态"]

            self.assertEqual("已核查", status([path], [result]))
            self.assertEqual("未尝试", status([path], []))
            self.assertEqual("待核查", status([], [result]))
            data["assemblyId"] = "mixed"
            self.assertEqual("待核查", status([path], [result]))
            data["assemblyId"] = "same"
            data["suites"][0]["methods"][0]["scenarios"] = []
            self.assertEqual("待核查", status([path], [result]))

    def test_deduplicate_content_without_hiding_mixed_assemblies(self):
        key = self.task["Key"]
        job = dict(Id="unit", Input=dict(ExploreCard="WM008", ExploreEffect=self.task["Effect"], ExploreZone="Hand",
                   ExploreBranch="play", Seed=1, ExploreSeat=1, FirstPlayer=2, Full=False, Seats=[{"Id": "a"}, {"Id": "b"}]))
        row = dict(Id="unit", OK=True, Assembly="same", Report="test", ReportSha256="sha", Pending=0, Unacknowledged=0,
                   Rejections=0, NoOps=0)
        manifest = dict(Plan=dict(Purpose="exploration"), Runtime=dict(AssemblySha256="dll"), Jobs=[job], Rows=[row])
        match = dict(self.match, DeckSha256=["a", "b"], ActionsSha256="1", DecisionsSha256="2", Outcome="checkpoint")
        with tempfile.TemporaryDirectory() as folder, patch.object(review.batch, "manifest_data", return_value=manifest), \
                patch.object(review.batch, "verify_receipt", return_value=match):
            first = Path(folder)
            (first / "manifest.json").touch()
            errors = []
            runs, _, duplicates = review.collect([first, first], {key: self.task}, "same", errors)
            self.assertEqual((1, 1, []), (len(runs), duplicates, errors))
            self.assertEqual((0, 0), (runs[0]["拒绝"], runs[0]["无效操作"]))
            self.assertEqual(1, review.rates(runs)["新增分支"])
            blocks = review.hundred_blocks(runs * 101)
            self.assertEqual([1, 0], [r["新增命中"] for r in blocks])
            self.assertEqual([100, 1], [r["样本数"] for r in blocks])
            self.assertEqual([], review.collect([first], {key: self.task}, "mixed", errors)[0])
            self.assertIn("程序集", errors[0]["首差异"])

    def test_token_sources_and_scope(self):
        self.assertIn("EffectLedgerAuditTests", review.suite_names(["TK007"]))
        self.assertIn("BhSecondBatchTests", review.suite_names(["TK012"]))
        scope = review.scope(dict(self.task, Branch="trigger"), {"场景": ["S"]})
        self.assertIn("结算", scope)
        self.assertNotIn("提交", scope)
        self.assertNotIn("入栈", review.scope(dict(self.task, Branch="deploy"), {"场景": []}))


if __name__ == "__main__":
    unittest.main()
