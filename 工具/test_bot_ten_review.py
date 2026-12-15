"""十问复核的反例。测试数据与本地 logs 无关。"""
import unittest
from unittest.mock import patch

import BOT全池核查 as audit
import BOT组合核查 as combo
import BOT十问复核 as runner
import bot_ten_review as ten


class TenReviewTests(unittest.TestCase):
    def test_registry_covers_old_gaps_and_real_bindings(self):
        specs = ten.registry()
        expectations, bindings = audit.catalog()
        selected = ten.review_suites(bindings, expectations)
        self.assertEqual(226, len(specs))
        self.assertEqual(567, sum(len(s["原缺题号"]) for s in specs.values()))
        self.assertTrue({"BotCombinationTests", "BotComboLoopTests", "P3MassTests",
                         "P3KeywordsTests", "WmFeedbackD5Tests"} <= selected)
        for _, ids in ten.boundary_scenarios():
            self.assertTrue(ids)
            for key in ids:
                self.assertTrue(bindings.get(key), key)
                self.assertTrue(all(s in selected for s, _ in bindings[key]), key)
        for spec in specs.values():
            for key in spec["场景"].split():
                self.assertTrue(bindings.get(key), key)
                self.assertTrue(all(s in selected for s, _ in bindings[key]), key)

    def test_scene_must_match_exact_branch_and_run(self):
        spec = dict(原缺题号="48", 补登记="48", 场景="s", 范围="锁定目标并验证换版", 不适用="")
        for passed, ids, valid in [(True, ["s"], True), (False, ["s"], False), (True, ["wrong"], False)]:
            branch = dict(任务="test", 牌号="BQ085", 关联问题=[4, 8], 固定题号=[], 实战题号=[3, 7, 10],
                          场景=ids, 状态="已核查")
            issues = []
            with patch.object(ten, "registry", return_value={"test": spec}):
                result = ten.evaluate([branch], {"test": {}}, [], dict(Cards=[], Forms=[]),
                                      {"s": dict(passed=passed)}, issues, required=True)
            self.assertEqual(valid, branch["关联题通过"])
            self.assertEqual(valid, not issues)
            self.assertEqual(int(valid), result["复核通过"])

    def test_unrelated_question_cannot_replace_omitted_check(self):
        spec = dict(原缺题号="45", 补登记="", 场景="s", 范围="无指定", 不适用="4=无对象")
        row = dict(任务="a", 牌号="example", 关联问题=[4, 5], 固定题号=[5], 实战题号=[],
                   场景=["s"], 状态="已核查")
        with patch.object(ten, "registry", return_value={"a": spec}):
            result = ten.evaluate([row], {"a": {}}, [], dict(Cards=[], Forms=[]), {"s": dict(passed=True)}, [])
        self.assertFalse(row["关联题通过"])
        self.assertEqual([5], row["关联未取证"])
        self.assertEqual("不适用", result["逐题"][0]["状态"])
        self.assertEqual("未取证", result["逐题"][1]["状态"])

    def test_launcher_groups_every_required_suite_once(self):
        all_names = [s for group in runner.groups() for s in group]
        self.assertEqual(len(all_names), len(set(all_names)))
        expectations, bindings = audit.catalog()
        self.assertEqual(set(all_names), ten.review_suites(bindings, expectations))
        for group in runner.groups():
            if any(name.startswith("WMCardBatch") for name in group):
                self.assertEqual(1, len(group))

    def test_repeated_source_version_cannot_prove_a_cycle(self):
        traces = [dict(effect="WM002_3_duel", outcome="Succeeded", source="unit", sourceAtDispatch=i)
                  for i in range(9)]
        traces.extend(dict(effect="WM004_1_blink", outcome="Succeeded", source=str(i % 2), sourceAtDispatch=i)
                      for i in range(8))
        combo.verify_loop_trace("TestVision_BQ015", traces)
        traces[2]["sourceAtDispatch"] = traces[1]["sourceAtDispatch"]
        with self.assertRaisesRegex(ValueError, "版本"):
            combo.verify_loop_trace("TestVision_BQ015", traces)

    def test_poison_stop_needs_an_attempt_and_no_success(self):
        trace = dict(effect="BQ082_2_enter", outcome="Incomplete", verbs=["SecretDuel", "MoveToZone"])
        for name in ("TestPoison_BQ082_LostTarget", "TestPoison_BQ082_ScholarsOnly"):
            combo.verify_loop_trace(name, [trace])
            for rows in ([], [dict(trace, verbs=[])], [trace, dict(trace, outcome="Succeeded")]):
                with self.assertRaisesRegex(ValueError, "合法目标"):
                    combo.verify_loop_trace(name, rows)

    def test_original_target_required_for_successful_seal(self):
        effect = "CQ032_3_Seal"
        t = dict(Steps=[], ActionChanges=[dict(Effect=effect, Verb="Seal", Changes=[
            dict(Field="seal", To="intended", Uid="corpse")])])
        e = dict(Resolution=t, TargetUid="intended", EffectId=effect)
        self.assertTrue(ten.specific("seal", e))
        self.assertFalse(ten.specific("seal", dict(e, TargetUid="other")))

    def test_missing_combo_reports_fail_closed(self):
        with self.assertRaisesRegex(ValueError, "组合或循环"):
            ten.combination_reports([], {}, "test", [], {"Cards": [], "Forms": []})

    def test_request_window_requires_enabled_mode_and_accepted_reply(self):
        answer = dict(Seat=1, Kind="SelectEffectMode", Accepted=True, Effect="x", SelectedUid=None,
                      SelectedUids=[], SelectedIndices=[0], SelectedPlayer=-1, Cancelled=False)
        req = dict(Seat=1, Source="c", Effect="x", Turn=2, ForceChoice=True, Kind=answer["Kind"],
                   Labels=["a", "b"], ModeOptions=[1, 0], OptionDisabled=[True, False],
                   Result=dict(SelectedUid=None, SelectedUids=[], SelectedIndices=[0], SelectedPlayerId=-1,
                               Cancelled=False))
        event = dict(CardUid="example", SourceUid="c", EffectId="x", Turn=2, Branch="play:mode:1",
                     Choices=[answer])
        self.assertTrue(ten.check_window(event, [req], req["Kind"]))
        for bad in [dict(ForceChoice=False), dict(OptionDisabled=[False, True]), dict(Source="other"),
                    dict(Turn=3), dict(Effect="other"), dict(ModeOptions=[0, 1])]:
            self.assertFalse(ten.check_window(event, [dict(req, **bad)], req["Kind"]))
        answer["Accepted"] = False
        self.assertFalse(ten.check_window(event, [req], req["Kind"]))

    def test_cost_uses_amount_and_real_candidates(self):
        pick = dict(Effect=None, Kind="SelectHandCards", Seat=1, Accepted=True, Cancelled=False, SelectedUids=["x"])
        req = dict(Kind=pick["Kind"], Seat=1, Effect=None, Turn=1, Source="card", Options=["x"], Result=pick)
        e = dict(Submitted=True, Accepted=True, ManaDelta=3, Paid=3, SourceUid="card", Choices=[pick], Turn=1, Seat=1)
        self.assertTrue(ten.cost_ok("BQ013", "4-mage", e, dict(Cost=4), [req]))
        self.assertFalse(ten.cost_ok("BQ013", "4-mage", e, dict(Cost=4), [dict(req, Options=["z"])]))
        self.assertFalse(ten.cost_ok("BQ013", "4-mage", dict(e, Paid=2), dict(Cost=4), [req]))
        pick["SelectedUids"].append("x")
        self.assertFalse(ten.cost_ok("BQ013", "4-mage", e, dict(Cost=4), [req]))

    def test_tap_cost_cannot_use_the_target_instead_of_the_source(self):
        e = dict(Submitted=True, Accepted=True, ManaDelta=0, Paid=0, SourceUid="statue",
                 CostText="横置《狴犴铜雕》", SourceBefore=dict(AreaUid="street"))
        field = dict(Uid="statue", Code="JZ046", Area="street", Tapped=True)
        card = dict(Name="狴犴铜雕")
        self.assertTrue(ten.cost_ok("JZ046", "tap", e, card, [], field))
        for change in [dict(Uid="target"), dict(Tapped=False)]:
            self.assertFalse(ten.cost_ok("JZ046", "tap", e, card, [], dict(field, **change)))

    def test_combat_win_needs_actual_local_power_delta(self):
        delta = dict(Field="power1", From=None, To="1", Uid="a")
        trace = dict(Area="a", GateEvent="OnCombatWon", Timing="OnCombatWon", Steps=[],
                     ActionChanges=[dict(Effect="e", Verb="PlaceToken", Changes=[delta])])
        event = dict(Seat=1, TargetUid=None, EffectId="e", SourceBefore=dict(AreaUid="a"), Resolution=trace)
        self.assertTrue(ten.specific("win", event))
        for field, value in [("Uid", "b"), ("Field", "power2"), ("To", "2")]:
            with patch.dict(delta, {field: value}):
                self.assertFalse(ten.specific("win", event))
        trace["GateEvent"] = "OnCardDied"
        self.assertFalse(ten.specific("win", event))


if __name__ == "__main__":
    unittest.main()
