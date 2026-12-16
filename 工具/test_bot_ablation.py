"""python -B -m unittest test_bot_ablation"""
from copy import deepcopy
from pathlib import Path
import unittest
from unittest.mock import patch

import BOT策略消融 as a


def batch(version, single=False):
    plan = dict(Subject=dict(Id="bell", StrategyVersion=version), Opponents=["a"], Purpose="regression",
                FirstPlayers=[1, 2], SubjectSeats=[1, 2], Seeds=[71, 72], Full=True)
    if single:
        plan.update(OneGamePerSeed=True, Seeds=[71, 72, 73, 74])
    return dict(Plan=plan, Runtime=dict(AssemblySha256="dll", CardDataSha256="cards", Decks={"a": "a"}),
                InputSha256=version, Jobs=a.b.schedule(plan))


def fixture():
    return dict(Result=dict(Winner=1, Turn=8), FairPlay=True, HardDeckReorders=[0, 0], Outcome="terminal",
                Coverage=dict(Choices=[], Actions=[]), EvaluationMetrics=[dict(InvestigationWins=3)],
                ScoreTraces=[dict(Seat=1, SourceUid="s", TemplateUid="JC052_card")],
                PhaseSamples=[dict(Turn=2, Phase="EndPassTurn",
                                   Players=[dict(Player=1, Field=[dict(Code="JC045", Uid="p", Hidden=False)])])],
                ActionDecisions=[dict(Seat=1, SelectedKind="Pass", SelectedArguments=[], Phase=1, Turn=1)])


class AblationTests(unittest.TestCase):
    def test_curve_deadlines_count_face_up_decisions_only(self):
        m = fixture()
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="v", TemplateUid="JC094_card"))
        for turn, uid, kind in [(5, "s", "DeployCovert"), (6, "v", "PlayCard"), (8, "s", "RevealCovert")]:
            m["ActionDecisions"].append(dict(Seat=1, Phase=4, Turn=turn, SelectedKind=kind,
                                             SelectedArguments=[uid]))
        m["Coverage"]["Actions"] = [dict(Seat=1, Kind=k, TemplateUid="JC052_card", Selected=1)
                                    for k in ("DeployCovert", "RevealCovert")]
        row = a.diagnose(m, 1)
        self.assertEqual([row[k] for k in a.ROUTE_KEYS], [1, 1, 0])
        m["PhaseSamples"][0]["Players"][0]["Field"][0]["Hidden"] = True
        self.assertIsNone(row["SkuldOfferedOnTime"])
        m["Opportunities"] = [dict(Seat=1, DecisionIndex=i, Kind=kind, Args=[uid])
                              for i, kind, uid in ((2, "PlayCard", "v"), (3, "RevealCovert", "s"))]
        self.assertEqual(a.diagnose(m, 1)["SkuldOfferedOnTime"], 0)
        m["ActionDecisions"][-1]["Turn"] = 7
        row = a.diagnose(m, 1)
        self.assertEqual([row[k] for k in a.ROUTE_KEYS], [0, 1, 1])
        self.assertEqual([row[k] for k in a.OFFER_KEYS], [0, 1, 1])

    def test_matrix_single_and_subsets(self):
        for single in (True, False):
            manifests = [batch(v, single) for v in (a.BASE, "curve-both", "curve-tenure")]
            self.assertEqual(len(manifests[0]["Jobs"]), 4 if single else 8)
            self.assertEqual(a.validate_batches(manifests[:2]), [a.BASE, "curve-both"])
            self.assertEqual(len(a.validate_batches(manifests)), 3)

    def test_v6_variants_and_cross_batch_rejection(self):
        self.assertEqual(a.validate_batches([batch(a.BASE), batch("curve-sweep")]), [a.BASE, "curve-sweep"])
        with self.assertRaisesRegex(ValueError, "一至三个"):
            a.check_variants(a.V6_VARIANTS)
        versions = [a.BASE, "curve-race", "curve-ambush", "curve-v2"]
        self.assertEqual(a.validate_batches([batch(v) for v in versions]), versions)
        self.assertEqual(a.VARIANTS, ("curve-tenure", "curve-covert", "curve-both"))
        with self.assertRaisesRegex(ValueError, "混用"):
            a.validate_batches([batch(v) for v in [a.BASE, "curve-both", "curve-v2"]])
        with self.assertRaisesRegex(ValueError, "混用"):
            a.merge_groups([Path("one"), Path("two")], ["curve-covert", "curve-race"])

    def test_v8_group(self):
        versions = [a.BASE, *a.V8_VARIANTS]
        self.assertEqual(len(versions), 8)
        self.assertEqual(a.validate_batches([batch(v) for v in versions]), versions)
        with self.assertRaises(ValueError):
            a.check_variants(["curve-v3", "curve-keep"])
        with self.assertRaises(ValueError):
            a.check_variants([*a.V8_VARIANTS, "curve-redraw"])

    def test_midgame_samples_and_decisions(self):
        m = fixture()
        m["Result"]["Turn"] = 4
        def snap(turn, **fields):
            return dict(Turn=turn, Phase="EndPassTurn", Players=[dict(Player=2, Field=[]),
                        dict(Player=1, Hand=["JC044"], Assets=turn, **fields)])
        field = [dict(Code=c, Area=area, Hidden=hidden, Uid=str(i)) for i, (c, area, hidden) in enumerate([
            ("JC044", "a", False), ("JC045", "a", False), ("JZ040", "b", False),
            ("JC094", "c", False), ("JC045", "d", True)])]
        m["PhaseSamples"] += [snap(3, Field=[]), snap(3, Field=field), snap(4), snap(5, Field=[])]
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="v", TemplateUid="JC094_card"))
        for seat, t, uid, k in [(1, 2, "s", "EstablishAsset"), (2, 3, "s", "EstablishAsset"),
                                (1, 3, "v", "EstablishAsset"), (1, 4, "s", "DeployCovert")]:
            m["ActionDecisions"].append(dict(Seat=seat, Turn=t, SelectedKind=k, Phase=4, SelectedArguments=[uid]))
        m["Coverage"]["Actions"] = [dict(Seat=1, Kind="DeployCovert", TemplateUid="JC052_card", Selected=1)]
        row = a.diagnose(m, 1)
        self.assertEqual(len(row["MidgameUses"]), 2)
        stats = a.midgame_summary([row])
        self.assertEqual([stats[k] for k in ("MidSamples", "MidEyeAreas", "MidHand", "MidAssets", "MidCharacters",
                                           "MidNoEye", "MidJC094EstablishAsset", "MidJC052DeployCovert")],
                         [1, 2, 1, 3, 3, 0, 1, 1])
        self.assertIsNone(stats["T4Hand"])
        self.assertEqual(stats["T5Samples"], 0)
        m["PhaseSamples"].append(snap(4, Field=[]))
        stats = a.midgame_summary([a.diagnose(m, 1)])
        self.assertEqual((stats["MidSamples"], stats["MidEyeAreas"], stats["MidNoEye"]), (2, 1, 1))

    def test_paired_balance_excludes_missing_turns_and_distinguishes_tradeoffs(self):
        def game(old, new, end="负"):
            def row(cards, result, samples):
                return dict(VoodooOnTime=cards[0], SkuldOnTime=cards[1], Result=result, MidgameSamples=samples)
            def sample(turn, eyes, hand):
                return dict(Turn=turn, EyeAreas=eyes, Hand=hand, Assets=3, Characters=2)
            return dict(Versions={a.BASE: row(old, "胜", [sample(3, 1, 2), sample(4, 2, 1)]),
                                  "curve-tempo": row(new, end, [sample(3, 0, 2), sample(5, 0, 1)])})
        games = [game((0, 0), (1, 1)), game((1, 0), (0, 1)), game((0, 1), (0, 0), "胜")]
        pair = a.paired_balance(games, "curve-tempo")
        self.assertEqual((pair["Matched"], pair["DryGained"], pair["DryAvoided"]), (3, 3, 0))
        self.assertEqual(pair["Delta"]["EyeAreas"], -1)
        self.assertEqual(pair["Deadline"]["Earlier"], {"胜→负": 1})
        self.assertEqual(pair["Deadline"]["Swap"], {"胜→负": 1})
        self.assertEqual(pair["Deadline"]["Later"], {"胜→胜": 1})
        self.assertIsNone(a.paired_balance([], "curve-tempo")["Delta"]["Hand"])

    def test_v7_group(self):
        versions = [a.BASE, "curve-spare", "curve-access", "curve-v3"]
        self.assertEqual(a.validate_batches([batch(v) for v in versions]), versions)
        for old in ("curve-both", "curve-race", "curve-sweep"):
            with self.assertRaisesRegex(ValueError, "混用"):
                a.check_variants([old, "curve-access"])

    def test_missing_window_uses_subject_seat_and_respects_deadline(self):
        m = fixture()
        m["Opportunities"] = [dict(Seat=1, DecisionIndex=0, Kind="Pass")]
        m["PhaseSamples"] = [dict(Turn=t, Phase="ActionFirst", ObservedAt="PhaseEntry",
                                  Players=[dict(Player=2, Hand=["JC042"], Field=[]),
                                           dict(Player=1, Hand=["JC044", "JC094"], Field=[], Mana=3)])
                             for t in (2, 6)]
        m["Result"]["Turn"] = 6
        row = a.diagnose(m, 1)
        self.assertEqual(row["Misses"], dict(Eye="起点手中有眼未见信徒", Voodoo="在手且起点费用加一低于原价",
                                             Skuld="提前终局"))
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="v", TemplateUid="JC094_card"))
        m["ActionDecisions"].append(dict(Seat=1, Phase=3, Turn=6, SelectedKind="EstablishAsset", SelectedArguments=["v"]))
        self.assertEqual(a.diagnose(m, 1)["Misses"]["Voodoo"], "曾建资产")

    def test_opening_does_not_count_expensive_eye_as_two_cost_payoff(self):
        m = fixture()
        player = dict(Player=1, Hand=["JC052", "JC042"], Field=[])
        m["PhaseSamples"].append(dict(Turn=2, Phase="ActionFirst", ObservedAt="PhaseEntry", Players=[player]))
        m["Opportunities"] = [dict(Seat=1, DecisionIndex=0, Kind="Pass", Args=[])]
        self.assertEqual(a.diagnose(m, 1)["Misses"]["Eye"], "起点仅有信徒减费后仍超过二费的眼")
        player["Hand"].append("JZ040")
        self.assertEqual(a.diagnose(m, 1)["Misses"]["Eye"], "起点手中有眼且有信徒")
        with patch.object(a, "printed_card", return_value="Cost = 4\nMagicDomains = Array[int]([4])"):
            self.assertEqual(a.eye_price("TEST123"), (4, True))
        a.eye_price.cache_clear()

    def test_track_surplus_decision_separately_from_incidental_flip(self):
        m = fixture()
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="x", TemplateUid="JC044_card"))
        for turn, phase, planned in [(1, 3, True), (1, 5, False), (3, 3, False), (3, 8, False), (5, 3, True)]:
            selected = "deploy:x@a" if phase == 3 else "reveal:x"
            candidate = dict(Key=selected if planned else "other", Plan=dict(Decision="conceal-with-surplus"))
            m["ActionDecisions"].append(dict(Seat=1, Turn=turn, Phase=phase, SelectedArguments=["x", "a"],
                SelectedKind="DeployCovert" if phase == 3 else "RevealCovert", SelectedKey=selected,
                Candidates=[candidate]))
        row = a.diagnose(m, 1)
        self.assertEqual([r["RevealIndex"] for r in row["SurplusPlans"]], [2, None])
        stats = a.aggregate([dict(Versions={"v": dict(row, Changed=False)})], "v")
        self.assertEqual((stats["SurplusCount"], stats["SurplusGames"], stats["SurplusCompleted"],
                          stats["FirstActionRevealCount"]), (2, 1, 1, 2))

    def test_second_surplus_and_delayed_window_marks(self):
        a.check_variants(a.V9_VARIANTS)
        with self.assertRaises(ValueError):
            a.check_variants(["curve-flex", "curve-tempo"])
        m = fixture()
        for phase, kind, tag in [(4, "DeployCovert", "conceal-with-surplus"), (5, "Pass", "surplus-wait-draw"),
                                 (6, "RevealCovert", "surplus-battle")]:
            m["ActionDecisions"].append(dict(Seat=1, Turn=3, Phase=phase, SelectedKind=kind, SelectedKey=kind,
                SelectedArguments=["x","a"], Candidates=[dict(Key="wrong", Plan=dict(Decision="surplus-removal")),
                                                        dict(Key=kind, Plan=dict(Decision=tag))]))
        row = a.diagnose(m, 1)
        self.assertEqual(row["SurplusPlans"][0]["RevealReason"], "surplus-battle")
        stats = a.aggregate([dict(Versions={"v": dict(row, Changed=False)})], "v")
        self.assertEqual((stats["SecondSurplus"], stats["SecondCompleted"], stats["FirstActionRevealCount"]), (1, 1, 0))
        self.assertEqual(stats["StageChoices"], {"surplus-battle": 1, "surplus-wait-draw": 1})

    def test_first_action_reveal_scope(self):
        m = fixture()
        m["FirstPlayer"] = 2  # 本席第一回合后手，第二、四回合先手
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="a", TemplateUid="JC044_card"))
        schedule = [(1, 1, 4, "a"), (1, 1, 5, "a"),  # 后手不计
                    (1, 2, 3, "a"), (2, 2, 5, "a"), (1, 2, 5, "a"), (1, 2, 6, "a"),
                    (1, 4, 3, "s"), (1, 4, 8, "s"),  # JC052 同时保有原口径
                    (1, 6, 3, "a"), (1, 6, 5, "p"), (1, 7, 5, "a")]
        for seat, turn, phase, uid in schedule:
            m["ActionDecisions"].append(dict(Seat=seat, Turn=turn, Phase=phase, SelectedArguments=[uid],
                SelectedKind="DeployCovert" if phase in (3, 4) else "RevealCovert"))
        m["Coverage"]["Actions"] = [dict(Seat=1, Kind=k, TemplateUid="JC052_card", Selected=1)
                                    for k in ("DeployCovert", "RevealCovert")]
        row = a.diagnose(m, 1)
        self.assertEqual([(e["Code"], e["Turn"], e["DeployIndex"], e["RevealIndex"], e["RevealPhase"])
                          for e in row["FirstActionReveals"]], [("JC044", 2, 3, 5, 5), ("JC052", 4, 7, 8, 8)])
        self.assertEqual(len(row["CovertDelays"]), 1)
        self.assertEqual((row["DeployCovert"], row["RevealCovert"]), (1, 1))
        stats = a.aggregate([dict(Versions={"v": dict(row, Changed=False)})], "v")
        self.assertEqual((stats["FirstActionRevealCount"], stats["FirstActionRevealGames"],
                          stats["FirstActionJC044Count"]), (2, 1, 1))

    def test_covert_same_uid_same_seat(self):
        m = fixture()
        m["ScoreTraces"].append(dict(Seat=1, SourceUid="y", TemplateUid="JC052_card"))
        actions = [(1, "s", True), (1, "y", True), (1, "s", False), (2, "s", True),
                   (3, "y", False), (5, "s", False), (5, "s", True), (6, "s", True), (7, "s", False)]
        for turn, uid, deploy in actions:
            m["ActionDecisions"].append(dict(Seat=1, Turn=turn, Phase=5, SelectedArguments=[uid],
                SelectedKind="DeployCovert" if deploy else "RevealCovert"))
        m["ActionDecisions"].insert(3, dict(Seat=2, Turn=1, Phase=5, SelectedArguments=["y"], SelectedKind="RevealCovert"))
        m["Coverage"]["Actions"] = [dict(Seat=1, Kind=k, Selected=n, TemplateUid="JC052_s")
                                     for k, n in [("DeployCovert", 5), ("RevealCovert", 4)]]
        row = a.diagnose(m, 1)
        self.assertEqual([d["Delay"] for d in row["CovertDelays"]], [0, 2, 3, None, 1])
        self.assertEqual(row["CovertDelays"][1]["RevealIndex"], 6)
        row.update(Changed=False)
        short = dict(row, Turns=2, InvestigationWins=2, CovertDelays=[])
        stats = a.aggregate([dict(Versions={"v": r}) for r in (row, short)], "v")
        self.assertEqual([stats[k] for k in a.DELAY_KEYS], [1, 2, 1, 1])
        self.assertEqual((stats["Turns"], stats["InvestigationWinsPerTurn"]), (10, 0.5))

    def test_reject_mismatch(self):
        base, new = batch(a.BASE), batch("curve-covert")
        for key, change in [("Plan", dict(Seeds=[1])), ("Plan", dict(Opponents=["b"])),
                            ("Plan", dict(FirstPlayers=[2])), ("Plan", dict(Purpose="exploration")),
                            ("Plan", dict(EvaluationPolicy="calibration")), ("Runtime", dict(Decks={})),
                            ("Runtime", dict(AssemblySha256="other")), ("Runtime", dict(CardDataSha256="other"))]:
            broken = deepcopy(new)
            broken[key].update(change)
            with self.assertRaises(ValueError):
                a.validate_batches([base, broken])
        for invalid in [[base, base], [base, new, new], [base, dict(new, Replay={})]]:
            with self.assertRaises(ValueError):
                a.validate_batches(invalid)

    def test_reject_overlapping_seeds_or_different_runtime_on_merge(self):
        data = dict(Plan=dict(Seeds=[10]), Batches={a.BASE: {}, "curve-both": {}}, Summary={}, Runtime={"Assembly": "A"}, Games=[])
        roots = [Path("one"), Path("two")]
        for other in (data, dict(data, Plan=dict(Seeds=[11]), Runtime={"Assembly": "B"})):
            with patch.object(a, "collect", side_effect=[data, other]), self.assertRaises(ValueError):
                a.merge_groups(roots, ["curve-both"])
        with patch.object(a, "collect", side_effect=[data, dict(data, Plan=dict(Seeds=[11]))]):
            self.assertEqual(len(a.merge_groups(roots, ["curve-both"])["Groups"]), 2)

    def test_payment_and_combat_decisions(self):
        m = fixture()
        for uid, marker in [("p", "时间标志"), ("p", "其他"), ("?", "时间标志")]:
            m["ActionDecisions"].append(dict(Seat=1, Phase=4, Turn=7, SelectedKind="ActivateAbility",
                SelectedArguments=["x", "JC044_B_RemoveTimeMarkerToCurb", "p"],
                ActivationMaterials=dict(Markers=[dict(Uid=uid, Marker=marker, Count=1)])))
        for phase in (4, 5, 6, 8):
            m["ActionDecisions"].append(dict(Seat=1, Phase=phase, Turn=8, SelectedKind="RevealCovert",
                                             SelectedArguments=["s"]))
        m["Coverage"]["Actions"].append(dict(Seat=1, Kind="RevealCovert", Selected=4, TemplateUid="JC052_s"))
        m["ChoiceDecisions"] = [dict(Seat=seat, Turn=7, Phase=4, RequestId="req", Source="x",
            Kind="SelectActivationCost", Effect="JC044_B_RemoveTimeMarkerToCurb", Options=options,
            Result=dict(Cancelled=cancel, SelectedUid="p", SelectedUids=["p"]))
            for seat, cancel, options in [(1, False, ["p"]), (1, True, ["p"]), (2, False, ["p"]), (1, False, [])]]
        row = a.diagnose(m, 1)
        self.assertEqual(row["PriestChoice"], 1)
        self.assertEqual((row["MarkerIntent"], row["UnknownPayment"]), (1, 2))
        self.assertEqual((row["RevealCovert"], row["PreCombat"], row["Combat"]), (4, 1, 2))
        m["FairPlay"] = False
        with self.assertRaises(ValueError):
            a.diagnose(m, 1)

    def test_paired_changes(self):
        def mock_read(v, digest):
            m = batch(v)
            return Path(v), m, {j["Id"]: dict(Report="r", ReportSha256="h") for j in m["Jobs"]}

        def verify(folder, job, manifest, row):
            m = fixture()
            m.update(Experiment=job["Input"], Assembly="same", Transport="local", DeckSha256=["a", "b"],
                     Seed=job["Input"]["Seed"], FirstPlayer=job["Input"]["FirstPlayer"],
                     ActionsSha256="same", DecisionsSha256="same")
            m["EvaluationMetrics"] *= 2
            if manifest["InputSha256"] != a.BASE and job["SubjectSeat"] == 2:
                m["DecisionsSha256"] = "changed"
                m["Result"]["Winner"] = 2
            return m

        with patch.object(a, "read", side_effect=mock_read), patch.object(a.b, "verify_receipt", side_effect=verify), \
             patch.object(a.b, "match_paths", return_value=["x"]), patch.object(a.b, "card_data_sha", return_value="cards"):
            report = a.collect([a.BASE, "curve-tenure"])
        stats = report["Summary"]["curve-tenure"]
        self.assertEqual((stats["Changed"], stats["ChangedScore"], stats["Flips"]), (4, [4, 0, 0], {"负→胜": 4}))
        self.assertIn("负→胜", a.markdown(report))


if __name__ == "__main__":
    unittest.main()

