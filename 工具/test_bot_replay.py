import json
import tempfile
import unittest
from pathlib import Path

import bot_batch as b
import BOT全池重放 as replay
from BOTWeb内存联测 import launch_page


class ReplayTests(unittest.TestCase):
    def test_web_args(self):
        body = 'a\nconst GODOT_CONFIG = {"args":["--foo","--wp-auto=old"],"canvasResizePolicy":2};\nb'
        data = launch_page(body, "botvsbot").decode()
        config = json.loads(data.splitlines()[1].split("=", 1)[1].rstrip(";"))
        self.assertEqual(config, {"args": ["--foo", "--wp-auto=botvsbot", "--wp-animlog"], "canvasResizePolicy": 2})
        self.assertIn(b"--wp-botprofile=red-black-bell", launch_page(body, "botvsbot", "red-black-bell"))
        self.assertNotIn(b"--wp-animlog", launch_page(body, "botcheck"))
        self.assertTrue(data.startswith("a\n") and data.endswith("\nb"))
        with self.assertRaises(ValueError):
            launch_page(body, "bad")
        with self.assertRaises(ValueError):
            launch_page("missing", "botmatch")

    def test_changed_setup_is_a_separate_opening(self):
        case = dict(Key="k", First=2, OpeningSeeds={"1": 71})
        self.assertEqual(replay.opening(case), replay.opening(dict(case, Opponent="white-anglican")))
        for changes in (dict(Setup=["x"]), dict(First=1), dict(OpeningSeeds={"2": 71}),
                        dict(Swap={"A": "B"}), dict(Deck="other"), dict(Council="JC")):
            self.assertNotEqual(replay.opening(case), replay.opening(dict(case, **changes)))

    def test_replay_scope(self):
        rows = replay.plans()
        main = rows["natural"] + rows["base"]
        self.assertEqual(len(main), 2130)
        self.assertEqual(len({c["Key"] for c in main}), len(main))
        keys = {replay.opening(c) for name in rows if name != "base" for c in rows[name]}
        for case in b.load(replay.TOOLS / "bot-ten-openings.json"):
            self.assertIn(replay.opening(case), keys)

    def test_checkpoint_is_not_a_terminal(self):
        branch = dict(任务="k", 限制="", 命中=1)
        row = dict(回执="game", 终局=False, 完整局配置=False, 挂起=1, 未回执=1, 拒绝=0, 无效操作=0)
        replay.check_hits(dict(分支=[branch], 对局=[row]))
        for changes in (dict(拒绝=1), dict(无效操作=1), dict(终局=True), dict(完整局配置=True)):
            with self.assertRaises(ValueError):
                replay.check_hits(dict(分支=[branch], 对局=[dict(row, **changes)]))
        with self.assertRaises(ValueError):
            replay.check_hits(dict(分支=[dict(branch, 命中=0)], 对局=[row]))

    def test_incomplete_boundary_report(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            with self.assertRaises(ValueError):
                replay.boundaries(folder, "current")
            b.save(folder / "stale.json", {"assemblyId": "old"})
            with self.assertRaises(ValueError):
                replay.boundaries(folder, "current")


if __name__ == "__main__":
    unittest.main()
