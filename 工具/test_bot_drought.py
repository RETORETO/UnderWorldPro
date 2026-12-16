"""python -B -m unittest test_bot_drought"""
import unittest

import BOT断档复盘 as d


def match():
    result = dict(PhaseSamples=[], ScoreTraces=[], Opportunities=[], ActionDecisions=[])
    for turn in range(1, 6):
        for phase in ("StartPrepare", "ActionFirst", "EndPassTurn"):
            result["PhaseSamples"].append(dict(Turn=turn, Phase=phase, ObservedAt="PhaseEntry",
                Players=[dict(Player=1, Hand=[], Field=[], Mana=turn-1, Assets=turn-1),
                         dict(Player=2, Hand=["JC044"], Field=[], Mana=turn, Assets=turn)]))
    return result


def act(kind, uid, turn=5, *args):
    return dict(Seat=1, Turn=turn, SelectedKind=kind, SelectedArguments=[uid, *args], Phase=3)


def card(uid, code):
    return dict(Seat=1, SourceUid=uid, TemplateUid=code+"_data")


def offer(uid, index=0, area="target"):
    return dict(Seat=1, DecisionIndex=index, Kind="PlayCard", Args=[uid, area], Key="play:"+uid+"@"+area)


class DroughtTests(unittest.TestCase):
    def test_first_eye_uses_only_own_hand_and_complete_turns(self):
        m = match()
        self.assertEqual(d.first_eye_window(m, 1), "未见")
        m["PhaseSamples"][1]["Players"][0]["Hand"] = ["JC052"]
        m["PhaseSamples"][-1]["Players"][0]["Hand"] = ["JC045"]
        self.assertEqual(d.first_eye_window(m, 1), "三至五回合")
        m["PhaseSamples"][3]["Players"][0]["Hand"] = ["JZ040"]
        self.assertEqual(d.first_eye_window(m, 1), "前两回合")
        del m["PhaseSamples"][-3:]
        self.assertEqual(d.first_eye_window(m, 1), "缺快照")

    def test_supply_and_missing_sample(self):
        m = match()
        self.assertEqual(d.classify(d.turns(m, 1)), d.NO_CARD)
        m["PhaseSamples"][-2]["Players"][0]["Hand"] = ["JC052"]
        self.assertEqual(d.classify(d.turns(m, 1)), d.HIGH_ONLY)
        m["PhaseSamples"][-2]["Players"][0]["Hand"].append("JC044")
        self.assertEqual(d.classify(d.turns(m, 1)), d.NO_WINDOW)
        m["PhaseSamples"].pop()
        with self.assertRaises(ValueError):
            d.turns(m, 1)

    def test_consolidate_areas_and_identify_exact_asset(self):
        m = match()
        m["ScoreTraces"] = [card("a", "JZ040"), card("b", "JC085"), card("c", "JZ040")]
        m["Opportunities"] = [offer("a"), offer("a", area="second")]
        m["ActionDecisions"] = [act("PlayCard", "b"), act("EstablishAsset", "c")]
        t = d.turns(m, 1)
        self.assertEqual(d.classify(t), d.MISSED)
        self.assertEqual(len(t[-1]["Offers"]), 1)
        self.assertEqual(len(t[-1]["Offers"][0]["Windows"][0]["Keys"]), 2)
        self.assertNotIn("建立资产", d.review(t)[0])
        m["ActionDecisions"][-1] = act("EstablishAsset", "a")
        self.assertIn("建立资产", d.review(d.turns(m, 1))[0])

    def test_different_eye_same_turn_or_later(self):
        m = match()
        m["ScoreTraces"] = [card("a", "JZ040"), card("b", "JC045")]
        m["Opportunities"] = [offer("a"), offer("b")]
        m["ActionDecisions"] = [act("PlayCard", "b")]
        self.assertEqual(d.classify(d.turns(m, 1)), d.PLAYED)
        m["ActionDecisions"].insert(0, act("Pass", None, 4))
        m["Opportunities"][1]["DecisionIndex"] = 1
        self.assertEqual(d.classify(d.turns(m, 1)), d.MISSED)
        m["ScoreTraces"].append(card("a", "JC044"))
        self.assertEqual(d.classify(d.turns(m, 1)), "实例证据不足")

    def test_no_hindsight_on_early_reveal(self):
        m = match()
        m["ScoreTraces"] = [card("x", "JC097")]
        m["ActionDecisions"] = [dict(act("RevealCovert", "x"), Phase=1)]
        m["PhaseSamples"][-2]["Players"][0].update(Mana=1, Hand=["JC044"])
        self.assertIn("不能假定预知", d.review(d.turns(m, 1))[0])
        m["PhaseSamples"][-3]["Players"][0].update(Hand=["JC044"])
        self.assertIn("可复查延后现身", d.review(d.turns(m, 1))[0])

    def test_own_curse_requires_same_target_and_confirmed_zero(self):
        m = match()
        m["ScoreTraces"] = [card("e", "JC044"), card("c", "JC089")]
        m["ActionDecisions"] = [act("PlayCard", "e", 1), act("PlayCard", "c", 1, None, "e")]
        lines = ["[TurnManager] 阶段推进: StartReset -> StartPrepare",
                 "[CardManager] 灾难使者 **防御力下降**后满足死亡判据（伤害0 ≥ 上限0）",
                 "[CardManager] 卡牌死亡(Damage): 灾难使者 (UID: e)，死亡地=a",
                 "事件 OnCardLeft 上下文: TriggerContext[ctx=灾难使者, src=灾难使者, area=a, byP1, extra=0]"]
        self.assertEqual(d.departures(lines, d.turns(m, 1), 1)[0]["DecisionIndex"], 1)
        m["ActionDecisions"][1] = act("PlayCard", "c", 1, None, "other")
        self.assertEqual(d.departures(lines, d.turns(m, 1), 1)[0]["Cause"], "死亡")
        lines[2] = "[AreaManager] 地区卡实例 a 已进入玩家P1 分数区"
        lines.append("[AreaManager] 地区 b 赢取结算完成，P1 获得 2 分")
        self.assertEqual(d.departures(lines, d.turns(m, 1), 1)[0]["Cause"], "离场原因待核")
        lines[4] = lines[4].replace("地区 b", "地区 a")
        self.assertEqual(d.departures(lines, d.turns(m, 1), 1)[0]["Cause"], "己方赢区")
        m["ActionDecisions"][0] = act("PlayCard", "e", 1, "a")
        m["Opportunities"] = [offer("e", area="a"), offer("e", area="b"), offer("e", 1, "c")]
        event = d.departures(lines, d.turns(m, 1), 1)[0]
        self.assertEqual(event["Placement"], {"Index": 0, "Turn": 1, "Other": ["b"]})


if __name__ == "__main__":
    unittest.main()
