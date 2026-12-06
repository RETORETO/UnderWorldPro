"""台账生成器的元数据保留与准备触发切分回归：python -X utf8 工具/test-effect-ledger.py。"""
import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("effect_ledger", Path(__file__).with_name("生成效果台账.py"))
ledger = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ledger)


class EffectLedgerTests(unittest.TestCase):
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


if __name__ == "__main__":
    unittest.main()
