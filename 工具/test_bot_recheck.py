"""跨版本缺陷回归不得改动任务种子，或因筛选牌表而漏掉失败局。"""
import unittest

import BOT探索修复回归 as recheck
import bot_batch as b


class RecheckTests(unittest.TestCase):
    def test_preserves_inputs_and_includes_failures(self):
        pairs = [[name, {"Id": name}, {"Id": "other"}, {"ExploreBranch": "play", "ExploreZone": "Hand"}]
                 for name in ["A", "B", "C"]]
        plan = dict(Purpose="exploration", Seeds=[1, 2], SubjectSeats=[1, 2], FirstPlayers=[1],
                    Full=False, ExplorationPairs=pairs)
        jobs = b.schedule(plan)
        failed = jobs[0]["Id"]
        source = dict(Plan=plan, Jobs=jobs, Rows=[dict(Id=j["Id"], OK=j["Id"] != failed) for j in jobs],
                      InputSha256="old")
        result = recheck.select(source, {"B"})
        self.assertEqual(b.schedule(result), [j for j in jobs if j["Input"]["ExploreCard"] in ("A", "B")])
        source["Rows"].pop()
        with self.assertRaisesRegex(ValueError, "未运行"):
            recheck.select(source, {"B"})
