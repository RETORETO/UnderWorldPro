import unittest
from bot_covert_threat import ThreatBook, roles


def card(key, zone, side, covert=0):
    return dict(code=key, loc="district", flags=[zone,side,side,covert,covert,0])


def board():
    state = [0]*35
    state[0:5] = [7,3,0,1,1]
    state[20] = 7
    return dict(state=state, cards=[
        card("MSJC004",3,-1), card(None,6,-1,1), card("JC017",6,1),
        *[card("JC044",4,-1) for _ in range(4)]
    ])


class ThreatTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.book = ThreatBook()

    def test_mask(self):
        f = board()
        before = self.book.forecast(f,"district")
        f["cards"][1].update(code="JC052",stats=[999],id="not-a-feature")
        f["cards"][1]["flags"][3] = 0
        f["cards"].extend([card("JC081",0,-1), card("JC081",1,-1),card("JC052",4,-1,1)])
        self.assertEqual(before,self.book.forecast(f,"district"))

    def test_sweep_needs_loyalty_and_mana(self):
        f = board()
        self.assertIn("地区清场",self.book.forecast(f,"district")["possible"])
        f["state"][20] = 6
        result = self.book.forecast(f,"district")
        self.assertNotIn("地区清场",result["possible"])
        self.assertIn("地区清场",result["conditional"])
        f["state"][20] = 7
        f["cards"].pop()
        self.assertNotIn("地区清场",self.book.forecast(f,"district")["possible"])

    def test_window_and_temporary(self):
        f = board()
        f["state"][21] = 1
        self.assertIn("地区清场",self.book.forecast(f,"district")["onlyWithTemporary"])
        f["state"][1:3] = [7,1]
        f["cards"].append(dict(id="district",loc="1",flags=[-1,0,0,0,0,0]))
        self.assertEqual([],self.book.forecast(f,"district")["compare"])

    def test_public_and_departure(self):
        self.assertNotIn("BH007",self.book.eligible)
        self.assertNotIn("地区清场",roles(self.book.cards["CQ013"],False))
        self.assertNotIn("地区清场",roles(self.book.cards["JC094"],False))

    def test_unseen_build_is_not_excluded(self):
        f = board()
        f["cards"][0]["code"] = "unseen"
        f["cards"].append(card("JC052",2,-1))
        result = self.book.forecast(f,"district")
        self.assertTrue(result["unknown"])
        self.assertIn("地区清场",result["possible"])


if __name__ == "__main__":
    unittest.main()
