"""台账生成器的元数据、能力切分及 R62 等效实现回归。运行 python -X utf8 工具/test-effect-ledger.py。"""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("effect_ledger", Path(__file__).with_name("生成效果台账.py"))
ledger = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ledger)


class EffectLedgerTests(unittest.TestCase):
    def test_percentage_reaches_one_hundred_only_after_completion(self):
        self.assertEqual("<100%", ledger.render_rate(296, 297))
        self.assertEqual("100%", ledger.render_rate(297, 297))

    def test_seven_columns_preserve_tests_and_note(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "ledger.md"
            path.write_text("| JZ007-1 | 古卷 | 卡文 | ⛔ 阻塞 | impl.cs | BatchTests | 保留备注 A\\|B |\n", encoding="utf-8")
            rows, _ = ledger.parse_old(path)
            self.assertEqual(("⛔ 阻塞", "BatchTests", "保留备注 A|B"), rows[("JZ007", 1)])

    def test_repeated_render_does_not_lose_metadata_or_accumulate_escapes(self):
        cards = [("JZ007_scroll", "古卷", [("", "卡文")], "impl.cs")]
        expected = {("JZ007", 1): ("🟡 已接线", "BatchTests", "类别 Character|Attachment")}
        rows = expected
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "ledger.md"
            for _ in range(3):
                text, _, _, _, _ = ledger.render_pack("JZ", cards, rows, {}, "测试")
                path.write_text(text, encoding="utf-8")
                rows, _ = ledger.parse_old(path)
                self.assertEqual(expected, rows)

    def test_prepare_forced_trigger_is_one_complete_effect(self):
        text = "准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤。"
        entries = ledger.split_line(text)
        self.assertEqual(1, len(entries))
        self.assertEqual(text, entries[0][1])

    def test_forced_trigger_keeps_its_timing_and_leaves_printed_score_separate(self):
        text = "1分值 现身强制触发：进行一次隐秘对抗。"
        self.assertEqual(
            [("➖", "1分值"), ("", "现身强制触发：进行一次隐秘对抗。")],
            ledger.split_line(text),
        )

    def test_variable_action_and_forced_trigger_keep_their_prefixes(self):
        text = "结附于本方秘社 行动X，横置：放置X个标志。 强制触发：抓一张牌。"
        self.assertEqual(
            [("[前缀]", "结附于本方秘社"), ("", "行动X，横置：放置X个标志。"),
             ("", "强制触发：抓一张牌。")],
            ledger.split_line(text),
        )

    def test_graveyard_trigger_keeps_source_zone(self):
        text = "强制触发：牺牲本卡。 墓地触发：将本卡置于你的手中。"
        self.assertEqual(
            [("", "强制触发：牺牲本卡。"), ("", "墓地触发：将本卡置于你的手中。")],
            ledger.split_line(text),
        )

    def test_secret_score_with_punctuation_keeps_following_ability(self):
        ability = "行动2：换生灵马克西姆成为目标角色的复制品，但其名称仍为换生灵马克西姆，且仍然具有此能力。"
        self.assertEqual(
            [("➖", "隐秘：+4。"), ("", ability)],
            ledger.split_line(f"隐秘：+4。 {ability}"),
        )

    def test_terminal_core_keyword_keeps_sentence_end_without_fake_effect(self):
        action = "行动，支付1【名誉点】：将你牌库底的一张牌置于手中。该能力每回合只能发动一次。"
        self.assertEqual(
            [("", action), ("[前缀]", "【核心】预测3。")],
            ledger.split_line(f"{action} 【核心】预测3。"),
        )

    def test_phase_and_task_win_prefixes_stay_with_their_triggers(self):
        for trigger in (
            "准备阶段触发：抓一张牌。",
            "结束步骤触发：抓一张牌。",
            "结束阶段强制触发：抓一张牌。",
            "赢取触发：抓一张牌。",
        ):
            with self.subTest(trigger=trigger):
                self.assertEqual(
                    [("", "进场触发：放置一个时间标志。"), ("", trigger)],
                    ledger.split_line(f"进场触发：放置一个时间标志。 {trigger}"),
                )

    def test_standalone_shoggoth_deck_requirement_is_not_an_effect(self):
        self.assertEqual([("➖", "修格斯秘社限定")], ledger.split_line("修格斯秘社限定"))
        self.assertEqual([("➖", "修格斯秘社限定 唯一")], ledger.split_line("修格斯秘社限定 唯一"))

    def test_transform_registration_can_share_the_front_face_source(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "Cards/Effects/PlayerCards/BH/BH005_jihuaxunidaoshi.cs"
            source.parent.mkdir(parents=True)
            source.write_text('CardEffectFactory.Register("ZHBH005_jihuaxunidaoshi", Build);', encoding="utf-8")
            with patch.object(ledger, "ROOT", root):
                implementations = ledger.index_impl()
            self.assertEqual(implementations["BH005_jihuaxunidaoshi"], implementations["ZHBH005_jihuaxunidaoshi"])


class TieBreakLedgerTests(unittest.TestCase):
    """只模拟输入文件。真实对抗行为由 SCN-TK007-TIE-BREAK 验证。"""

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.files = {
            "裁定记录.json": json.dumps({"rulings": [{"rulingId": "R62", "status": "Confirmed",
                                                     "scope": {"affectedCards": ["TK007"]}}]}),
            "CombatManager.cs": ("ResolveAreaCombatAsync() { ChoiceRequest.Kind.TieBreak; "
                                 "_playerManager.ConsumeTieBreak(firstPlayer); }"),
            "PlayerManager.cs": "public bool CanTieBreak() {} public void ConsumeTieBreak() { FirstPrivilegeCount--; }",
            "EffectLedgerAuditTests.cs": ('[Scenario("SCN-TK007-TIE-BREAK")]\n'
                                          'public void TestTK007_先手破平等效系统() {}'),
        }

    def implementations(self):
        def read(path):
            name = Path(path).name
            if name not in self.files:
                raise FileNotFoundError(name)
            return self.files[name]

        with patch.multiple(ledger, ROOT=self.root, read=read):
            return ledger.index_impl()

    def test_only_explicit_tk007_resource_gets_system_implementation(self):
        implementations = self.implementations()
        self.assertEqual({"TK007_xianshoubiaozhi": "CombatManager.cs + PlayerManager.cs"}, implementations)
        cards = [(uid, "标志", [("", "触发")], implementations.get(uid, ""))
                 for uid in ("TK007_xianshoubiaozhi", "TK008_other")]
        text, counts, *_ = ledger.render_pack("TK", cards, {}, {}, "测试")
        self.assertEqual(1, counts[ledger.ST_WIRED])
        self.assertEqual(1, counts[ledger.ST_NOT_STARTED])
        self.assertEqual(0, counts[ledger.ST_VERIFIED])
        self.assertNotIn("SCN-TK007-TIE-BREAK", text)
        self.assertIn("TK008 标志 | 触发 | ⬜ 未开始 | — | — |", text)

    def test_absent_unconfirmed_or_unrelated_ruling_is_insufficient(self):
        ruling = self.files.pop("裁定记录.json")
        self.assertFalse(self.implementations())
        for invalid in ('{"rulings":[]}', ruling.replace("R62", "R63"),
                        ruling.replace("Confirmed", "NeedsRuling"), ruling.replace("TK007", "TK008")):
            with self.subTest(ruling=invalid):
                self.files["裁定记录.json"] = invalid
                self.assertFalse(self.implementations())

    def test_lost_consumer_or_detached_scenario_revokes_implementation(self):
        for name, symbol in (
            ("CombatManager.cs", "ChoiceRequest.Kind.TieBreak"),
            ("CombatManager.cs", "_playerManager.ConsumeTieBreak(firstPlayer)"),
            ("PlayerManager.cs", "CanTieBreak"),
            ("PlayerManager.cs", "FirstPrivilegeCount--"),
            ("EffectLedgerAuditTests.cs", "SCN-TK007-TIE-BREAK"),
            ("EffectLedgerAuditTests.cs", "TestTK007_先手破平等效系统"),
        ):
            with self.subTest(symbol=symbol), patch.dict(self.files, {name: self.files[name].replace(symbol, "")}):
                self.assertFalse(self.implementations())

    def test_verified_row_needs_position_scenario_ruling_and_live_implementation(self):
        row = ("| TK007-1 | TK007 先手标志 | 触发 | ✅ 已核查 | CombatManager.cs + PlayerManager.cs "
               "| EffectLedgerAuditTests SCN-TK007-TIE-BREAK | R62 |\n")

        def check(text):
            (self.root / "玩家卡-TK.md").write_text(text, encoding="utf-8")
            impl = self.implementations().get(ledger.TIE_BREAK_UID, "")
            cards = [(ledger.TIE_BREAK_UID, "先手标志", [("", "触发")], impl)]
            with patch.multiple(ledger, ROOT=self.root, LEDGER_DIR=self.root,
                                collect=lambda: {"TK": cards}, index_tests=dict), \
                    patch.object(ledger.sys, "argv", ["生成效果台账.py", "--check", "--pkg=TK"]), \
                    patch("builtins.print"):
                return ledger.main()

        self.assertEqual(0, check(row))
        for field in ("CombatManager.cs + PlayerManager.cs", "SCN-TK007-TIE-BREAK", "R62"):
            with self.subTest(missing=field):
                self.assertEqual(1, check(row.replace(field, "—")))
        self.files.pop("CombatManager.cs")
        self.assertEqual(1, check(row), "完整台账文字不能代替已缺失的生产实现")


if __name__ == "__main__":
    unittest.main()
