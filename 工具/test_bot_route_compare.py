"""python -B -m unittest test_bot_route_compare"""
from copy import deepcopy
import unittest
from unittest.mock import patch
from pathlib import Path

import BOT路线对照 as r


class RouteTests(unittest.TestCase):
    def setUp(self):
        self.old = dict(Plan=dict(Subject=dict(Id="bell"), Seeds=[1], Opponents=["a"]),
                        Runtime=dict(Decks={"a": "a"}, CardDataSha256="x", AssemblySha256="old"))
        self.new = deepcopy(self.old)
        self.new["Plan"]["Subject"]["StrategyVersion"] = "curve-v1"

    def test_allowed_differences(self):
        r.check_plans(self.old, self.new)
        self.new["Runtime"]["AssemblySha256"] = "new"
        self.new["Plan"]["Subject"]["StrategyVersion"] = "baseline"
        r.check_plans(self.old, self.new)
        with self.assertRaises(ValueError):
            r.check_plans(self.old, self.old)

    def test_reject_drift(self):
        for section, key, value in [("Plan", "Seeds", [2]), ("Plan", "Opponents", ["other"]),
                                    ("Runtime", "CardDataSha256", "new"), ("Runtime", "Decks", {}),
                                    ("Plan", "Subject", {"Id": "bell", "StrategyVersion": "other"})]:
            new = deepcopy(self.new)
            new[section][key] = value
            with self.assertRaises(ValueError):
                r.check_plans(self.old, new)

    def test_pair_and_mismatch(self):
        def batch(m, uid):
            m["InputSha256"] = uid
            m["Jobs"] = [dict(Id=uid, SubjectSeat=2)]
            return Path(uid), m, {uid: dict(ReportSha256=uid)}

        def match(m):
            return dict(Experiment=dict(Seats=[dict(Id="a"), m["Plan"]["Subject"]]), Seed=1,
                        FirstPlayer=1, Transport="loopback", DeckSha256=["a", "b"])

        matches = [match(self.old), match(self.new)]
        with patch.object(r, "read", side_effect=lambda p, _: batch(self.old if p == "a" else self.new, p)), \
             patch.object(r.b, "card_data_sha", return_value="x"), patch.object(r.b, "match_paths", return_value=["x"]), \
             patch.object(r.b, "verify_receipt", side_effect=lambda _, job, *_rest: matches[job["Id"] == "b"]), \
             patch.object(r, "inspect_match", side_effect=lambda m, seat: dict(
                 Metrics={}, Result="胜" if m is matches[1] else "负")):
            report = r.collect(["a", "b"])
            self.assertEqual(report["Changes"], {"负→胜": 1})
            self.assertIn("负→胜", r.summary(report))
            matches[1]["Experiment"]["Seats"][0]["StrategyVersion"] = "curve-v1"
            with self.assertRaises(ValueError):
                r.collect(["a", "b"])

    def test_reject_privilege_or_invalid_winner(self):
        good = dict(Result=dict(Winner=1), FairPlay=True, HardDeckReorders=[0, 0], Outcome="terminal",
                    Coverage=dict(Choices=[]))
        for bad in [dict(FairPlay=False), dict(HardDeckReorders=[1, 0]), dict(Result=dict(Winner=True)),
                    dict(Outcome="checkpoint"), dict(Coverage=dict(Choices=[dict(Rejected=1)]))]:
            with self.assertRaisesRegex(ValueError, "公平"):
                r.inspect_match({**good, **bad}, 1)


if __name__ == "__main__":
    unittest.main()
