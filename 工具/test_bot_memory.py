"""人机席位、回包和实际版本使用必须可从两场独立终局核对。"""
import json
import unittest

from BOT内存验收 import terminals


class MemoryTests(unittest.TestCase):
    def setUp(self):
        self.first = dict(Web=False, Mode="scripted-human", First="Normal", Second="Normal",
                          FirstDecisions=0, FirstVersion=None, SecondDecisions=1, SecondVersion="baseline",
                          Errors=0, Illegal=0, Rejected=0, Pending=0, Actions=2, Judged=2, Choices=1, Acks=1,
                          Winner=1, Samples=3, P95Ms=1)
        self.second = dict(self.first, Mode="two-bots", First="Medium", Second="Hard", FirstDecisions=1,
                           FirstVersion="baseline")

    def read(self, **change):
        data = ["loaded=33 fallback=3", json.dumps(self.first), json.dumps(dict(self.second, **change)), "PASS"]
        return terminals("\n".join("[BotCheck] " + line for line in data), False, 33)

    def test_modes(self):
        self.assertEqual(self.read(), [self.first, self.second])
        for bad in (dict(Web=True), dict(Mode="scripted-human"), dict(First="Normal"), dict(SecondDecisions=0),
                    dict(FirstVersion=None), dict(P95Ms=float("inf")), dict(Errors=1), dict(Pending=1),
                    dict(Acks=0), dict(Rejected=1), dict(Illegal=1), dict(Judged=1)):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                self.read(**bad)
