import unittest
from collections import defaultdict
import bot_player_pool as pool


class PlayerPoolTests(unittest.TestCase):
    def test_cycle(self):
        games = list(pool.schedule(224, 99000000))
        pairs = defaultdict(set)
        for seat, g in games:
            a, b = g["Seats"][seat-1], g["Seats"][2-seat]
            self.assertIn(a["Id"], pool.SUBJECTS)
            self.assertNotEqual(a["Id"], b["Id"])
            self.assertIn(b["Id"], pool.OPPONENTS)
            self.assertEqual((a["Difficulty"], b["Difficulty"]), ("Medium", "Medium"))
            self.assertEqual(g["Purpose"], "training")
            pairs[a["Id"], b["Id"]].add((seat, g["FirstPlayer"]))
        self.assertEqual(len(pairs), 56)
        self.assertTrue(all(len(s) == 4 for s in pairs.values()))
        self.assertEqual(games[208:], list(pool.schedule(16, 99000000, start=208)))

    def test_evaluation_and_overrides(self):
        self.assertEqual(set(pool.OPPONENTS), {"white-anglican", "green-black-renown", "red-black-modern",
            "yellow-white-spells", "blue-black-throne", "bell-mages", "radio-luoteren", "revival"})
        self.assertEqual(set(pool.profiles()), set(pool.OPPONENTS))
        for seat, g in pool.schedule(16, 99500000, evaluation=True):
            self.assertEqual(g["Purpose"], "evaluation")
            self.assertIn(g["Seats"][2-seat]["Id"], pool.OPPONENTS)
        self.assertEqual(pool.profiles()["radio-luoteren"]["Archetype"], "rumor-radio")
        self.assertEqual(pool.profiles()["revival"]["StrategyVersion"], "revival-v2")

