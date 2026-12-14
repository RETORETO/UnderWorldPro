"""逐牌遍历的受理计数、特殊入口、换面来源、起手轮换和失败隔离。"""
import json
import unittest
from argparse import Namespace
from collections import Counter, defaultdict
from copy import deepcopy

import BOT全卡池探索 as pool
import BOT自动补测 as retry
import BOT探索修复回归 as recheck
import bot_batch as b
from bot_card_usage import Usage, classify, branch_diagnostics


def card(code, normal=False, kind="main", **kwargs):
    return dict(Code=code, Name=code, Uid=code + "_p", Kind=kind, Normal=normal,
                PlayFromGraveyardOnly=code == "BH044", Hidden=code == "LC002", **kwargs)


class UsageTests(unittest.TestCase):
    def setUp(self):
        cards = [card("AA001", True), card("BH044"), card("LC002"), card("TK012", kind="token"),
                 card("TK007", kind="token"), card("XQ035")]
        self.usage = Usage(dict(Cards=cards, Forms=[card("ZHAA001", kind="form", Original="AA001")],
                                Plan={"Decks": []}))
        self.match = dict(Coverage=dict(Cards=[], Actions=[], Effects=[]), Exploration=dict(Transformations=[]))

    def add(self, code, kind, n=1, zone="Hand"):
        self.match["Coverage"]["Actions"].append(dict(TemplateUid=code + "_p", Kind=kind, Accepted=n, SourceZone=zone))

    def test_actions_are_distinct_from_plays_and_games(self):
        self.add("AA001", "EstablishAsset")
        self.add("AA001", "PlayCard", 0)
        self.add("BH044", "PlayCard", 2, "Graveyard")
        self.add("BH044", "PlayCard", 1, "Graveyard")
        self.add("LC002", "DeployCovert")
        self.add("XQ035", "DeployCovert")
        self.usage.record(self.match, "id")
        report = self.usage.report([], [], {"AA001||Hand|play": {"Block": ""}}, {})
        self.assertEqual(report["待补打出"], [{"Key": "AA001||Hand|play"}])
        self.assertEqual(report["汇总"]["已打出"], 1)
        row = report["逐牌"][1]
        self.assertEqual((row["打出次数"], row["墓地打出"], row["打出局数"]), (3, 3, 1))
        self.assertTrue(all(r["状态"] != "已观察" for r in report["特殊入口"]))

    def test_special_routes_need_observed_transitions(self):
        self.add("LC002", "DeployCovert")
        self.add("LC002", "RevealCovert", zone="AreaZone")
        self.match["Coverage"]["Cards"].append(dict(TemplateUid="TK012_p", FieldEntries=2))
        self.match["Exploration"]["Transformations"].append(
            dict(Instance="u", Face="ZHAA001_p", Original="AA001_p", Seat=2, Turn=3))
        self.usage.record(self.match, "proof")
        report = self.usage.report([], [], {}, {"SCN-TK007-TIE-BREAK": {"passed": True}})
        special = {r["牌号"]: r for r in report["特殊入口"]}
        self.assertEqual(special["ZHAA001"]["首次入口对局"], "proof")
        self.assertEqual(special["TK007"]["状态"], "固定场景通过")
        self.assertEqual(special["TK012"]["入口次数"], 2)
        self.assertEqual(special["LC002"]["状态"], "已观察")
        self.match["Exploration"]["Transformations"][0]["Original"] = "AA002_p"
        with self.assertRaises(ValueError):
            self.usage.record(self.match, "bad")
        self.assertEqual(self.usage.total["TK012_p"]["入场"], 2)

    def test_sealed_and_other_sources_balance_and_grave_only_fails_closed(self):
        self.add("AA001", "PlayCard", 3, "SealedZone")
        self.add("AA001", "PlayCard", 1, "Other")
        self.usage.record(self.match, "ok")
        row = self.usage.report([], [], {}, {})["逐牌"][0]
        self.assertEqual((row["打出次数"], row["封印区打出"], row["其他来源打出"]), (4, 3, 1))
        self.add("BH044", "PlayCard", 1, "Hand")
        with self.assertRaises(ValueError):
            self.usage.record(self.match, "wrong-source")
        self.assertEqual(self.usage.total["AA001_p"]["PlayCard"], 4)

    def test_failure_isolation_and_most_advanced_stage(self):
        row = dict(任务="AA001||Hand|play", 阶段=dict(入组=True, 入手=True, 机会=False, 候选=False, 提交=False),
                   证据=dict(NoTarget=12))
        self.assertEqual(classify([row], [dict()])[0], "对局异常待定位")
        self.assertEqual(classify([row], [])[0], "缺合法目标")
        later = deepcopy(row)
        later["阶段"]["候选"] = True
        self.assertEqual(classify([row, later], [])[0], "有候选未提交")

    def test_opening_hints_preserve_inputs_and_recheck(self):
        item = card("AA001", True, ColorCosts=[], DomainCosts=[], Asset=True)
        other = dict(item, Code="BB001")
        deck = dict(Id="d", DeckJson=json.dumps({"cards": [
            dict(templatePath="AA001_p.tres", copies=1), dict(templatePath="BB001_p.tres", copies=49)]}))
        scan = dict(Cards=[item, other], Plan={"Decks": [deck]}, OpeningHints=[
            dict(Seed=1, FirstSeat=[0, 1], SecondSeat=[1, 2]), dict(Seed=2, FirstSeat=[1, 2], SecondSeat=[0, 1])])
        start = deepcopy(scan)
        targets = [dict(Code="AA001", Deck="d")]
        self.assertEqual(pool.opening_seeds(scan, targets, 2, 7), {"AA001": 2})
        self.assertEqual(scan, start)
        pairs = [[t, {"Id": "x"}, {"Id": "y"}] for t in ("AA001", "BB001")]
        plan = dict(Purpose="exploration", Seeds=[3], SubjectSeats=[2], FirstPlayers=[1],
                    ExplorationPairs=pairs, OpeningSeeds={"AA001": 2, "BB001": 1})
        jobs = b.schedule(plan)
        source = dict(Plan=plan, Jobs=jobs, Rows=[dict(Id=j["Id"], OK=i != 0) for i, j in enumerate(jobs)],
                      InputSha256="old")
        self.assertEqual(b.schedule(recheck.select(source, set())), jobs[:1])
        with self.assertRaises(ValueError):
            b.schedule(dict(plan, SubjectSeats=[1, 2]))

    def test_opening_counts_duplicate_support_and_opposing_card_after_swap(self):
        codes = ("AA001", "BB001", "CC001", "DD001")
        def deck(name, first, rest):
            return dict(Id=name, DeckJson=json.dumps({"cards": [
                dict(templatePath=f"{c}_p.tres", copies=n) for c, n in first + [(rest, 47)]]}))
        scan = dict(Cards=[card(c, True, ColorCosts=[], DomainCosts=[], Asset=True) for c in codes],
                    Plan={"Decks": [deck("mine", [("AA001", 1), ("DD001", 2)], "CC001"),
                                    deck("rival", [("DD001", 3)], "BB001")]},
                    OpeningHints=[dict(Seed=10, FirstSeat=[3, 4], SecondSeat=[0, 1, 2]),
                                  dict(Seed=11, FirstSeat=[0, 3], SecondSeat=[0, 1, 2]),
                                  dict(Seed=12, FirstSeat=[1, 3], SecondSeat=[0, 1, 3])])
        key = "AA001|E|AreaZone|trigger"
        target = dict(Code="AA001", Key=key, Deck="mine", Partner="rival",
                      Setup=["before:BB001", "before:BB001", "respond:DD001"])
        self.assertEqual(pool.opening_seeds(scan, [target], 2, 0, {key: {"DD001": "BB001"}}), {key: 11})
        pair = ["AA001", dict(Id="mine"), dict(Id="rival"), dict(ExploreZone="AreaZone",
                ExploreEffect="E", ExploreBranch="trigger", ExploreSetup=target["Setup"])]
        self.assertEqual(b.opening_key(pair), key)
        jobs = b.schedule(dict(Purpose="exploration", Seeds=[5], SubjectSeats=[2], FirstPlayers=[1],
                               ExplorationPairs=[pair], OpeningSeeds={key: 11}))
        self.assertEqual(jobs[0]["Input"]["Seed"], 11)
        self.assertEqual(jobs[0]["Input"]["ExploreSetup"], target["Setup"])

    def test_opening_by_effect_keeps_two_decks_of_same_card_distinct(self):
        pairs = [["AA001", dict(Id="d"+e), dict(Id="x"),
                  dict(ExploreZone="AreaZone", ExploreEffect=e, ExploreBranch="trigger")] for e in ("A", "B")]
        plan = dict(Purpose="exploration", Seeds=[1], SubjectSeats=[1], FirstPlayers=[2],
                    ExplorationPairs=pairs, OpeningSeeds={"AA001|A|AreaZone|trigger": 5, "AA001|B|AreaZone|trigger": 8})
        jobs = b.schedule(plan)
        self.assertEqual({j["Input"]["ExploreEffect"]: j["Input"]["Seed"] for j in jobs}, {"A": 5, "B": 8})
        source = dict(Plan=plan, Jobs=jobs, Rows=[dict(Id=j["Id"], OK=i != 0) for i, j in enumerate(jobs)],
                      InputSha256="old")
        self.assertEqual(b.schedule(recheck.select(source, set())), jobs[:1])

    def test_retry_uses_collateral_plays_not_assets(self):
        opts = Namespace(cards="", effect=None, branch=None, asserted=False, seed=1, attempts=4)
        tasks = {code: dict(Code=code, Key=code, Uid=code, Branch="play", Effect=None, Zone="Hand",
                           Block="", Group="") for code in ("AA", "BB")}
        counts = defaultdict(Counter, AA=Counter(打出受理=1), BB=Counter(受理=1))
        _, active = retry.gaps(tasks, {}, [], opts, counts)
        self.assertEqual([t["Code"] for t in active], ["BB"])

    def test_branch_diagnostics_do_not_hide_anomalies_or_blame_score_for_trigger(self):
        tasks = {"t": dict(Code="A", Name="a", Branch="trigger", Kind="main"),
                 "p": dict(Code="B", Name="b", Branch="play", Kind="main")}
        row = dict(任务="t", 命中=False, 回执="one", 阶段=dict(入手=True, 入栈=False, 候选=True))
        rows = [row, dict(row, 回执="two"), dict(row, 任务="p", 命中=True)]
        issues = [dict(任务="p", 回执="bad", 拒绝=6)]
        failures = branch_diagnostics(tasks, rows, issues, {})
        self.assertEqual(failures[0]["复现回执"], "bad")
        self.assertEqual(failures[0]["反复未命中"], 0)
        self.assertEqual(failures[1]["反复未命中"], 1)
        self.assertEqual(failures[1]["归因"], "触发条件或来源未匹配")
        rows[1]["同席同效果结算"] = 2
        result, = branch_diagnostics(tasks, rows, [], {})
        self.assertEqual(result["归因"], "同效果有结算但来源未对应")
        self.assertEqual((result["反复未命中"], result["复现回执"]), (1, "two"))

    def test_branch_replay_matches_most_advanced_observation(self):
        task = dict(Code="A", Name="a", Branch="play", Kind="main")
        early = dict(任务="p", 命中=False, 回执="early", 终局=True, 阶段=dict(入栈=False))
        late = dict(early, 回执="late", 终局=False, 阶段=dict(入栈=True), 证据=dict(MatchedOutcome="Skipped"))
        full = dict(late, 回执="full", 终局=True, 种子=7, 标识="replay")
        report, = branch_diagnostics({"p": task}, [early, late, full], [], {})
        self.assertEqual((report["复现标识"], report["复现种子"], report["复现回执"]), ("replay", 7, "full"))
        self.assertEqual(report["完整终局"], 2)
        self.assertEqual(report["结算回报"], "Skipped × 2")


if __name__ == "__main__":
    unittest.main()
