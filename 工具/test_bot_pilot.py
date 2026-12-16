import unittest
from collections import Counter

import bot_batch as b
import BOT新卡组试训 as pilot
from bot_decision_audit import analyze


class PilotTests(unittest.TestCase):
    def setUp(self):
        self.source = b.load(b.ROOT / "工具/bot-bell50.json")

    def test_bell_deck(self):
        profile = pilot.deck_profile(self.source["Unlisted"])
        cards = {item["Code"]: item["Copies"] for item in profile["Cards"]}
        self.assertEqual((profile["Count"], profile["Colors"]), (50, {"红": 25, "黑": 25}))
        self.assertEqual((cards["JC047"], cards["JZ040"]), (1, 3))
        self.assertFalse({"JC053", "JC095"} & set(cards))

    def test_strategy_is_opt_in_and_survives_search(self):
        self.assertNotIn("StrategyVersion", pilot.baseline_plan(self.source, "Hard")["Subject"])
        self.source["Unlisted"]["StrategyVersion"] = "curve-v1"
        stages, study, _ = pilot.plans(self.source, "Hard", None, [])
        self.assertEqual(stages["baseline"]["Subject"]["StrategyVersion"], "curve-v1")
        parent = pilot.multi.versions(study)
        trial = pilot.multi.proposal(study, parent, 1)
        trained, locked = pilot.multi.pick_trial(parent, {**parent, **trial}, [trial])
        self.assertTrue(trained)
        self.assertEqual(locked["StrategyVersion"], "curve-v1")
        for index in (1, None):
            plan = pilot.multi.pairing(study, parent, trial, parent, index, "Hard")
            for job in b.schedule(plan):
                actor = job["Input"]["Seats"][job["SubjectSeat"] - 1]
                self.assertEqual(actor["StrategyVersion"], "curve-v1")
        self.source["Unlisted"]["StrategyVersion"] = "other"
        with self.assertRaises(ValueError):
            pilot.baseline_plan(self.source, "Hard")

    def test_rotation_and_separation(self):
        parts, _, used = pilot.plans(self.source, "Hard", 31801, [31791, 31792])
        self.assertEqual(len(used), 46)
        self.assertEqual(len(b.schedule(parts["baseline"])), 80)
        jobs = b.schedule(parts["openings"])
        self.assertEqual(len(jobs), 40)
        self.assertEqual(len(set(j["Input"]["Seed"] for j in jobs)), 40)
        groups = Counter((j["Input"]["Seats"][2-j["SubjectSeat"]]["Id"], j["SubjectSeat"],
                          j["Input"]["FirstPlayer"]) for j in jobs)
        self.assertEqual((len(groups), set(groups.values())), (20, {2}))
        for conflict in (31601, 31701, 31801, 31901):
            with self.assertRaises(ValueError):
                pilot.plans(self.source, "Hard", 31801, [conflict])
        with self.assertRaises(ValueError):
            b.schedule(dict(parts["openings"], Seeds=[1, 2]))
        for purpose in ("evaluation", "training"):
            with self.assertRaisesRegex(ValueError, "独立种子诊断"):
                b.schedule(dict(parts["openings"], Purpose=purpose, Holdout=self.source["Holdout"],
                                Candidate={"ParameterVersion": "test"}))

    def test_deduplicate_windows_by_seat_and_effect(self):
        def option(index, target, seat=1):
            return dict(Seat=seat, DecisionIndex=index, Kind="ActivateAbility", Args=["source","JC094_1",target])
        match = dict(Opportunities=[option(0,"a"), option(0,"b"), option(1,"a",2), option(2,"b")],
                     ScoreTraces=[option(2,"b")],
                     ActionDecisions=[dict(Seat=1, SelectedKind="Pass"), dict(Seat=2, SelectedKind="Pass"),
                                      dict(Seat=1, SelectedKind="ActivateAbility", SelectedArguments=["source","JC094_1","b"])])
        self.assertEqual(pilot.ability_windows(match, 1)["JC094_1"],
                         dict(Offered=2, Scored=1, Selected=1, FirstOpportunity=0))

    def test_discount_pieces_do_not_imply_a_play(self):
        row = dict(Turn=2, Phase="ActionFirst", ObservedAt="PhaseEntry", Players=[dict(
            Player=1, Hand=["JC045"], Field=[dict(Code="JC042", Uid="s", Hidden=False)])])
        m = dict(PhaseSamples=[row])
        self.assertEqual(analyze(m, 1)["Metrics"]["T2DiscountPieces"], 1)
        self.assertNotIn("T2EyeSelected", analyze(m, 1)["Metrics"])
        row["Phase"] = "ActionSecond"
        self.assertNotIn("T2DiscountPieces", analyze(m, 1)["Metrics"])
        row["Phase"] = "ActionFirst"
        row["Players"][0]["Field"][0]["Hidden"] = True
        self.assertNotIn("T2DiscountPieces", analyze(m, 1)["Metrics"])

    def test_discount_target_asset_counts_copies(self):
        player = dict(Player=1, Hand=["JC045"], Field=[dict(Code="JC042", Uid="s", Hidden=False)])
        m = dict(PhaseSamples=[dict(Turn=2, Phase="ActionFirst", ObservedAt="PhaseEntry", Players=[player])],
                 ScoreTraces=[dict(Seat=1, SourceUid="p", TemplateUid="JC045_test")],
                 ActionDecisions=[dict(Seat=1, Turn=2, SelectedKind="EstablishAsset", SelectedArguments=["p"])])
        self.assertEqual(analyze(m, 1)["Metrics"]["T2DiscountTargetAsset"], 1)
        for hand in (["JC045", "JC045"], ["JC045", "JC044"], ["JZ040"]):
            player["Hand"] = hand
            self.assertNotIn("T2DiscountTargetAsset", analyze(m, 1)["Metrics"])
