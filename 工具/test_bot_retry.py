"""离线验证补测的轮转、断点、混程序集阻断与异常单局导出。"""

import io
import unittest
from contextlib import redirect_stdout
from unittest.mock import patch

import BOT自动补测 as retry
from test_bot_batch import BatchFixture, PATHS


class RetryTests(BatchFixture):
    def setUp(self):
        super().setUp()
        self.scan = self.root / "scan"
        body = (retry.b.ROOT / retry.b.deck_key(PATHS["white-anglican"])).read_bytes()
        retry.b.save(self.scan / "decks/auto.json", body)
        source = dict(Assembly="assembly-1", Plan=dict(Decks=[dict(Id="auto", DeckJson=body.decode())]))
        tasks = {}
        for code in ("WM008", "XQ033"):
            key = retry.pool.task_key(code, None, "Hand", "play")
            tasks[key] = dict(Key=key, Group="", Code=code, Deck="auto", Effect=None, Zone="Hand", Branch="play", Block="")
        vars(self.args).update(history=[self.scan], cards="", asserted=False, effect=None, branch="play", partner_deck=None,
                               seed=71, full=True, opponents=["white-anglican", "green-black-renown"],
                               attempts=3, rounds=2, limit=2, budget=1)
        result = dict(阶段={"实战断言": False}, 状态="not-seen", 命中=False)
        for mock in (patch.object(retry.audit, "catalog", return_value=({}, {})),
                     patch.object(retry.audit, "load_queue", return_value=(tasks, source)),
                     patch.object(retry.audit, "witness", return_value=result)):
            mock.start()
            self.addCleanup(mock.stop)
        self.broken = False
        self.change = self.match

    def match(self, data):
        exp = data["Experiment"]
        exp["Seats"][exp["ExploreSeat"]-1]["Archetype"] = "generic"
        data["EvaluationPolicy"] = "exploration-only"
        data["Exploration"] = dict(CardUid=exp["ExploreCard"], Seat=exp["ExploreSeat"], Status="not-seen")
        if self.broken:
            data["Exploration"]["FirstDifference"] = "target mismatch"

    def run_retry(self):
        with redirect_stdout(io.StringIO()):
            retry.run(self.args)
        return retry.b.load(self.args.out / "补测报告.json")

    def test_round_resume(self):
        self.assertEqual(self.run_retry()["新增有效局"], 1)
        self.args.resume, self.args.budget = True, None
        report = self.run_retry()
        self.assertEqual(report["新增有效局"], 4, report["异常"])
        self.assertEqual([(r["种子"], r["席位"]) for r in report["轮次"]], [(71, 1), (72, 2)])
        self.assertEqual(self.run_retry()["新增有效局"], 4)
        self.assertEqual(len(self.calls), 4)
        self.dll.write_bytes(b"new assembly")
        with self.assertRaises(ValueError):
            self.run_retry()

    def test_error_isolation(self):
        self.broken = True
        self.args.cards = "WM008"
        issue = self.run_retry()["异常"][0]
        self.assertEqual(issue["首差异"], "target mismatch")
        self.assertIn("--bot-experiment=", issue["回归命令"])
        for profile in retry.b.load(retry.Path(issue["单局输入"]))["Seats"]:
            self.assertIn("DeckJson", profile)
            self.assertNotIn("DeckPath", profile)


if __name__ == "__main__":
    unittest.main()
