import unittest
from unittest.mock import patch

import BOT全卡组回归 as regression


class RegressionMatrixTests(unittest.TestCase):
    def test_history_stable(self):
        cases = list(regression.historical())
        self.assertEqual(len(cases), 33)
        self.assertEqual(regression.b.sha(regression.b.encode(cases)),
                         "FCB742FE3C30B5617978321082564E3E4AC497DF7696B8C2136A2CE0D9D53D93")

    def test_extended_catalog(self):
        ids = ["future", *reversed(regression.ORIGINAL)]
        with patch.object(regression, "catalog", return_value=ids):
            cases = list(regression.matrix())
        self.assertEqual(cases[:33], list(regression.historical()))
        self.assertEqual(len(cases), 36)
        for case, level in zip(cases[33:], ("normal", "medium", "hard")):
            self.assertIn("future", case)
            self.assertIn(f"--bot-difficulty={level},{level}", case)

    def test_smoke(self):
        cases = list(regression.matrix(smoke=True))
        self.assertEqual(len(cases), 3)
        for case, level in zip(cases, ("normal", "medium", "hard")):
            self.assertIn("--bot-full", case)
            self.assertIn(f"--bot-difficulty={level},{level}", case)

    def test_missing_original(self):
        with patch.object(regression, "catalog", return_value=regression.ORIGINAL[1:]):
            with self.assertRaises(ValueError):
                list(regression.matrix())
