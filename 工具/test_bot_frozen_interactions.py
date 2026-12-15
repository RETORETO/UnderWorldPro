"""固定组合报告须拒绝缺失、替换和缺少实际结算的证据。"""
import tempfile
import unittest
from pathlib import Path

from BOT冻结组合验证 import SUITE, scope, verify, verify_trace


def event(effect, verb, seat=1, kind="Trigger", outcome="Succeeded"):
    return dict(effect=effect, verbs=[verb], seat=seat, kind=kind, outcome=outcome)


class FrozenInteractionTests(unittest.TestCase):
    def test_different_list_is_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            data = Path(folder) / "list.csv"
            data.write_text("序号,类型\n1,双卡\n", encoding="utf-8-sig")
            with self.assertRaisesRegex(ValueError, "原始冻结清单"):
                scope(data)

    def test_duplicate_passes_do_not_replace_a_missing_test(self):
        cases = {"a": {}, "b": {}}
        report = dict(suites=[dict(name=SUITE, methods=[dict(name="a", status="passed")] * 2)])
        with self.assertRaisesRegex(ValueError, "不一致"):
            verify(cases, report)

    def test_direct_action_does_not_prove_legal_play(self):
        with self.assertRaises(ValueError):
            verify_trace(93, [event("WM062_1_LatentThenOptionalMove", "Latent", kind="Direct")])
        verify_trace(93, [event("WM062_1_LatentThenOptionalMove", "Latent", kind="EventToGraveyard")])

    def test_global_leave_trigger_is_not_self_only(self):
        trigger = event("CQ013_3_DestroyOtherCharactersLocal", "Destroy")
        verify_trace(220, [trigger])
        with self.assertRaises(ValueError):
            verify_trace(220, [trigger, trigger])

    def test_poison_anchor_requires_second_duel_and_no_second_revival(self):
        first = dict(event("BQ082_2_duel", "SecretDuel"), source="a", verbs=["SecretDuel", "MoveToZone"])
        anchor = event("BQ084_3_anchor", "PutToArea")
        second = dict(first, source="b", outcome="Incomplete")
        verify_trace(202, [first, anchor, second])
        for last in ([], [dict(second, source="a")], [dict(second, outcome="Succeeded")],
                     [dict(second, verbs=["MoveToZone"])]):
            with self.assertRaisesRegex(ValueError, "复活学者"):
                verify_trace(202, [first, anchor] + last)

    def test_draw_loop_requires_alternating_successes(self):
        turns = [event("WM006_4_DrawWhenEnemyDrawsOutsideDrawStep", "Draw", p) for p in [2, 1] * 3]
        verify_trace(210, turns)
        with self.assertRaises(ValueError):
            verify_trace(210, turns[1:] + turns[:1])
        turns[-1]["outcome"] = "Skipped"
        with self.assertRaises(ValueError):
            verify_trace(210, turns)

    def test_counter_requires_both_branches(self):
        row = dict(序号=5, 类型="双卡", 机制="堆叠终止", 关系路径="CQ028/CQ028_PickTwo#1",
                   牌号="CQ028 × BH002", 牌名="")
        casts = [event("CQ028_PickTwo", "PutToArea")]
        method = dict(name="TestFrozen005_CQ028_BH002", status="passed", effectTraces=casts)
        data = dict(suites=[dict(name=SUITE, methods=[method])])
        cases = {method["name"]: row}
        with self.assertRaisesRegex(ValueError, "终止"):
            verify(cases, data)
        casts.append(event("CQ028_PickTwo", "", outcome="Terminated"))
        with self.assertRaisesRegex(ValueError, "低费"):
            verify(cases, data)
