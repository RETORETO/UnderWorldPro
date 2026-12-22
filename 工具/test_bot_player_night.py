import tempfile
import unittest
from unittest.mock import patch
from pathlib import Path
import bot_player_night as n


class NightTests(unittest.TestCase):
    def test_budget_and_roster(self):
        m = dict(profiles=n.roster.profiles())
        self.assertEqual(set(m["profiles"]), {
            "blue-black-throne", "bell-mages", "radio-luoteren", "revival",
            "red-black-modern", "white-anglican", "green-black-renown", "yellow-white-spells"})
        schedule = n.build_cases(n.PLAN, m)
        self.assertEqual(sum(len(v)*(2 if t=="evaluation" else 3) for t,v in schedule.items()), 5000)
        for tag, games in schedule.items():
            counts = n.Counter()
            for seat, g in games:
                subject, opponent = g["Seats"][seat-1], g["Seats"][2-seat]
                self.assertNotEqual(subject["Id"], opponent["Id"])
                self.assertEqual(g["Purpose"], "evaluation" if tag=="evaluation" else "training")
                self.assertTrue(all(s["Difficulty"]=="Medium" for s in g["Seats"]))
                counts[subject["Id"]] += 1
            self.assertEqual(counts, dict.fromkeys(n.roster.SUBJECTS, len(games)//8))
        with self.assertRaises(ValueError):
            n.build_cases({"train":(1,1),"evaluation":(1,1)},m)

    def test_resume(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(n,"play_chunk") as play:
            root = Path(folder)
            (root/"scratch").mkdir()
            play.return_value = [dict(seed=222)]
            args = (root,"train",0,[(1,dict(Seed=222))],dict(assembly=n.b.sha(n.b.DLL.read_bytes())))
            self.assertEqual(n.block_job(*args,{}), n.block_job(*args,{}))
            with self.assertRaises(ValueError):
                n.block_job(*args,{"changed":1})
            f = root/"chunks/train/0000.gz"
            x = n.read_zip(f)
            x["rows"][0]["seed"] += 1
            n.save_zip(f,x)
            with self.assertRaises(ValueError):
                n.block_job(*args,{})
            play.assert_called_once()

    def test_dev_veto_and_isolation(self):
        rows = [dict(seed=i,context="x|y|z",family="economy",gain=1,changed=True) for i in range(16)]
        groups = dict(train=rows,dev=[],evaluation=rows)
        shadow = n.model_for(groups)
        self.assertFalse(shadow["supported"])
        groups["evaluation"] = []
        self.assertEqual(shadow, n.model_for(groups))
        groups["dev"] = [dict(r,seed=r["seed"]+80) for r in rows]
        self.assertTrue(n.model_for(groups)["supported"])


if __name__ == "__main__":
    unittest.main()

