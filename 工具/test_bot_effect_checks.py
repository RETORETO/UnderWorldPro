import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from copy import deepcopy

import bot_effect_checks as checks
from bot_action_evidence import action_rows, specific_result
import BOT卡效补证 as followup


class EffectChecks(unittest.TestCase):
    @staticmethod
    def game_step(verb, changes):
        step = dict(Effect="test", Verb=verb)
        trace = dict(Effect="test", Source="source", Steps=[step],
                     ActionChanges=[dict(**step, ReplyStart=0, ReplyEnd=0, Changes=changes)])
        return dict(CardUid="BH001", Seat=1, SourceUid="source", EffectId="test",
                    Verbs=[verb], Choices=[], Resolution=trace)

    def test_action_evidence_rejects_other_steps_and_orphan_draws(self):
        e = self.game_step("Draw", [dict(Uid="P1", Field="hand", From="2", To="3")])
        def result():
            return action_rows(e)[0]["结果"]
        self.assertEqual(result(), "缺变化")
        segment = e["Resolution"]["ActionChanges"][0]
        segment["Changes"].append(dict(Uid="card", Field="zone", From="Deck", To="Hand"))
        self.assertEqual(result(), "变化")
        e["Seat"] = 2
        self.assertEqual(result(), "缺变化")
        e["Resolution"]["Source"] = "another"
        self.assertEqual(result(), "无效")
        e["Resolution"]["Source"] = "source"
        segment["Verb"] = "Discard"
        self.assertEqual(result(), "无效")

    def test_resolution_cleanup_is_not_destruction(self):
        move = dict(Uid="source", Field="zone", From="Stack", To="Graveyard")
        e = self.game_step("Destroy", [move])
        self.assertEqual(action_rows(e)[0]["结果"], "缺变化")
        e["Resolution"]["Decisions"] = [dict(Reason="Dispatch", Target="victim")]
        move.update(From="AreaZone")
        self.assertEqual(action_rows(e)[0]["结果"], "缺变化")
        move.update(Uid="victim")
        self.assertEqual(action_rows(e)[0]["结果"], "变化")

    def test_prediction_reply_is_only_a_choice_and_must_be_in_scope(self):
        e = self.game_step("Predict", [])
        e["Choices"] = [dict(Accepted=True, Cancelled=False, Effect="test", Kind="Prediction")]
        self.assertEqual(action_rows(e)[0]["结果"], "缺变化")
        segment = e["Resolution"]["ActionChanges"][0]
        segment["ReplyEnd"] = 1
        self.assertEqual(action_rows(e)[0]["结果"], "选择")
        e["Choices"][0]["Cancelled"] = True
        self.assertEqual(action_rows(e)[0]["结果"], "缺变化")
        segment["ReplyEnd"] = 2
        self.assertEqual(action_rows(e)[0]["结果"], "无效")

    def test_drink_needs_blood_and_host_on_the_same_instance(self):
        e = self.game_step("DrinkBlood", [
            dict(Uid="piece", Field="zone", From="Graveyard", To="AttachedZone"),
            dict(Uid="piece", Field="host", From=None, To="ally"),
            dict(Uid="unrelated", Field="blood", From=None, To="1")])
        self.assertEqual(action_rows(e)[0]["结果"], "缺变化")
        e["Resolution"]["ActionChanges"][0]["Changes"][-1]["Uid"] = "piece"
        self.assertEqual(action_rows(e)[0]["结果"], "变化")
        effect = "BQ027_2_AfterSecretDuelDrinkBlood"
        t = e["Resolution"]
        step = t["ActionChanges"][0]
        t["Effect"] = t["Steps"][0]["Effect"] = step["Effect"] = e["EffectId"] = effect
        step["ReplyEnd"] = 1
        e.update(MatchedOutcome="Succeeded", TargetUid="ally",
                 Choices=[dict(Kind="SelectHandCards", Effect=effect, Seat=1, SelectedUids=["piece"],
                               Accepted=True, Cancelled=False)])
        def proved():
            return specific_result(effect, e, action_rows(e))[0]
        self.assertTrue(proved())
        e["TargetUid"] = "other"
        self.assertFalse(proved())
        e["TargetUid"] = "ally"
        e["Choices"][0]["SelectedUids"] = []
        self.assertFalse(proved())

    def test_cq029_two_grants_to_source_cannot_prove_newcomer(self):
        e = self.game_step("Gain", [dict(Uid="source", Field="guard", From=None, To="1")])
        t = e["Resolution"]
        effect = "CQ029_4_BarrierOnOtherUniqueAllyEnter"
        e.update(MatchedOutcome="Succeeded", EffectId=effect, CardUid="CQ029", Verbs=["Gain", "Gain"])
        t.update(Effect=effect, GateEventCard="ally", EventCard="ally")
        for key in ("Steps", "ActionChanges"):
            t[key][0]["Effect"] = effect
            t[key].append(deepcopy(t[key][0]))
        self.assertFalse(specific_result(effect, e, action_rows(e))[0])
        t["ActionChanges"][1]["Changes"][0]["Uid"] = "ally"
        self.assertTrue(specific_result(effect, e, action_rows(e))[0])
        t["EventCard"] = ""
        self.assertFalse(specific_result(effect, e, action_rows(e))[0])

    def test_checked_in_replays_do_not_omit_duplicate_card_branches(self):
        plan = followup.b.load(followup.PLAN.with_name("bot-natural-230.json"))
        self.assertEqual(len(plan), 230)
        self.assertEqual(len({x["Key"] for x in plan}), len(plan))
        for x in plan:
            self.assertIn(x["First"], [1, 2])
            self.assertIn(list(x["OpeningSeeds"]), [["1"], ["2"]])
        self.assertEqual(404, sum(method.startswith("TestGrant_") for method in checks.LIFECYCLES))

    def test_accepted_intent_cannot_hide_a_later_target_rejection(self):
        with TemporaryDirectory() as folder:
            path = Path(folder) / "group.log"
            ok = "[SeededBotMatch] normal seed=14332 actions=70 a.json\n"
            path.write_text(ok, encoding="utf-8")
            self.assertEqual(followup.b.match_paths(path), ["a.json"])
            path.write_text(ok + "❌ [TurnManager] 出牌被拒（Target）：需要先选定目标的组合\n" +
                            ok.replace("a.json", "b.json"), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "出牌被拒"):
                followup.b.match_paths(path)

    def test_natural_coverage_needs_a_clean_terminal_game_and_one_complete_chain(self):
        sample = dict(标识="m", 完整局配置=True, 终局=True, 挂起=0, 未回执=0, 拒绝=0, 无效操作=0,
                      席位=2, 先手=1, 种子=7, 卡组=["a", "b"], 说明="", 复现命令="replay",
                      同席同牌区域=dict(FieldEntries=1, GraveyardEntries=0))
        rec = dict(标识="m", 完整=1, 触发="触发记录吻合", 结算="Succeeded", 复合="顺序与次数吻合")
        def verify(game, proof):
            data = dict(对局=[game], 证据={"task": dict(BOT=[proof], 固定=[rec])})
            return next(followup.natural_evidence(data))["同次完整结算"]
        self.assertEqual(verify(sample, rec), 1)
        for field in ("完整局配置", "终局", "挂起", "未回执", "拒绝", "无效操作"):
            self.assertEqual(verify({**sample, field: not sample[field]}, rec), 0)
        self.assertEqual(verify(sample, dict(rec, 完整=0)), 0)
        self.assertEqual(verify(sample, dict(rec, 结果核验=False)), 0)

    def test_final25_only_accepts_documented_effects_with_state_proof(self):
        plan = followup.b.load(followup.PLAN.with_name("bot-natural-final25.json"))
        self.assertEqual(25, len({r["Key"] for r in plan}))
        self.assertEqual(24, len({r["Key"].split("|")[0] for r in plan}))
        for case in plan:
            effect = case["Key"].split("|")[1]
            self.assertIs(checks.natural_change(effect, {})[0], False, effect)
        self.assertIsNone(checks.natural_change("unrelated", {})[0])

    def test_dispatched_optional_action_requires_payment_draw_and_attachment(self):
        fee = "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters"
        blood = "BQ038_2_DrinkOnEachFriendlyStrike"
        def valid(effect, a, b, **trace):
            return checks.natural_change(effect, dict(Resolution=dict(Effect=effect,
                                         BeforeAction=a, AfterAction=b, **trace)))[0]
        start = dict(payer=2, mana=2, hand=5)
        end = dict(payer=2, mana=1, hand=6)
        self.assertTrue(valid(fee, start, end))
        for wrong in (start, dict(end, mana=2), dict(end, payer=1), dict(end, hand=5)):
            self.assertFalse(valid(fee, start, wrong))
        self.assertTrue(valid(blood, dict(blood=0), dict(blood=1), GateEventCard="striker"))
        self.assertFalse(valid(blood, dict(blood=1), dict(blood=1), GateEventCard="striker"))
        self.assertFalse(valid(blood, dict(blood=0), dict(blood=1)))

    def test_seven_seals_need_the_linked_area_win_and_movement_needs_same_instance(self):
        house = "CQ033_2_WinAreaIfSecretAndSevenSealed"
        def win(n, done):
            trace = dict(Effect=house, BeforeAction=dict(seals=n), AreaWinResolved=done)
            return checks.natural_change(house, dict(Resolution=trace))[0]
        self.assertTrue(win(7, True))
        self.assertFalse(win(6, True))
        self.assertFalse(win(7, False))
        move = "JZ010_2_MoveAndLatentAfterStrike"
        card = dict(Uid="card", Zone="AreaZone", AreaUid="a")
        def valid(**changes):
            end = dict(card, AreaUid="b", Covert=True)
            end.update(changes)
            return checks.natural_change(move, dict(Resolution=dict(Effect=move, Source="card"),
                                        SourceBefore=card, SourceAfter=end, TargetAfter=dict(Zone="Graveyard")))[0]
        self.assertTrue(valid())
        self.assertFalse(valid(AreaUid="a"))
        self.assertFalse(valid(Uid="replacement"))
        self.assertFalse(valid(Covert=False))

    def test_collected_or_direct_not_a_successful_stack(self):
        task = dict(Branch="trigger:mode:1", Effect="E", Uid="T")
        ref = ("suite", "method")
        base = dict(template="T", effect="E", modes="1")
        for kind in ("Collected", "Direct"):
            self.assertIsNone(followup.from_fixed(task, dict(base, kind=kind, outcome="Succeeded")))
        for change in (dict(template="Other"), dict(effect="Other"), dict(modes="0")):
            index = {ref: [dict(base, **change)]}
            self.assertEqual(list(followup.bound(task, {ref}, index)), [])
        self.assertEqual(list(followup.bound(task, {ref}, {("suite", "other"): [base]})), [])

    def test_event_alias_is_tied_to_origin_and_version(self):
        t = dict(Timing="EnterTriggerOther", GateOrigin="AreaZone", GateEvent="OnMove",
                 GateSourceVersion=2, Source="self", GateEventCard="other", Enqueued=dict(Version=2))
        def check(trace):
            return checks.event_result(dict(Timing=t["Timing"], Zone="AreaZone"), dict(EventCardExcludeSelf=True),
                                       {"证据": dict(Resolution=trace)})
        self.assertEqual(check(t), followup.OK_EVENT)
        for changes in (dict(GateEvent="OnDiscard"), dict(GateSourceVersion=3), dict(GateOrigin="Deck"),
                        dict(GateEventCard="self")):
            self.assertNotEqual(check(dict(t, **changes)), followup.OK_EVENT)

    def test_baseline_accounts_for_overlapping_tasks(self):
        plan = followup.b.load(followup.PLAN)
        self.assertEqual(len(set(x["Key"] for x in plan)), 230)
        self.assertEqual(len(set(x.get("PreviousKey", x["Key"]) for x in plan)), 230)
        self.assertEqual(sum(x["Repeated"] for x in plan), 198)
        self.assertEqual(sum("触发条件" in x["Topics"] for x in plan), 189)
        self.assertEqual(sum("复合结算" in x["Topics"] for x in plan), 75)
        self.assertEqual(sum(len(x["Topics"]) == 2 for x in plan), 34)

    def test_shown_card_cannot_borrow_before_return_window(self):
        def check(zone):
            task = dict(Timing="OnSecretDuelEnded", Zone=zone)
            t = dict(Timing=task["Timing"], GateEvent="OnSecretDuelEndingBeforeShownReturn",
                     GateOrigin=zone, GateSourceVersion=3, Enqueued=dict(Version=3))
            return checks.event_result(task, {}, {"证据": dict(Resolution=t)})
        self.assertEqual(check("AreaZone"), followup.OK_EVENT)
        self.assertNotEqual(check("DuelShown"), followup.OK_EVENT)

    def test_same_seat_card_movement_is_diagnostic_only(self):
        t = dict(Zone="AreaZone", Timing="EnterTrigger")
        row = dict(同席同效果结算=0, 同席同牌区域=dict(FieldEntries=0, GraveyardEntries=0))
        self.assertEqual(followup.missing_event_hint(t, [row]), "同席同牌未进场")
        row["同席同牌区域"]["FieldEntries"] = 1
        self.assertIn("核对类别", followup.missing_event_hint(t, [row]))
        row["同席同效果结算"] = 2
        self.assertIn("需区分", followup.missing_event_hint(t, [row]))
        self.assertFalse(followup.evidence(dict(t, Effect="TestTap", Actions=["Tap"], Branch="trigger"), {}, {},
                                           dict(row, 证据={}))["完整"])

    def test_jc012_cost_before_stack_and_single_tap(self):
        task = dict(Branch="activate", Effect="JC012_2_Tap", Zone="AttachedZone", Actions=["Tap"])
        steps = [dict(Verb="Tap", Effect=task["Effect"])]
        rule = dict(Modes=[dict(Index=0, Steps=[dict(Verb="Tap")])])
        def run(zone, count):
            trace = dict(Enqueued=dict(Zone=zone), Steps=steps * count, Decisions=[dict(steps[0], Reason="Dispatch")] * count)
            return followup.evidence(task, rule, {}, {"证据": dict(Resolution=trace, MatchedOutcome="Succeeded",
                                                                SourceZone="AttachedZone")})["完整"]
        self.assertTrue(run("Graveyard", 1))
        self.assertFalse(run("AttachedZone", 1))
        self.assertFalse(run("Graveyard", 2))

    def test_mass_uses_unique_target_pairs_and_fails_closed(self):
        spec = [dict(Verb="Tap", PerTarget=True)]
        def fact(reason, target=None):
            return dict(Verb="Tap", Reason=reason, Target=target)
        start, end = fact("MassBegin"), fact("MassEnd")
        events = [start, fact("Eligible", "a"), fact("Dispatch", "a"),
                  fact("Eligible", "b"), fact("Dispatch", "b"), end]
        def verify(log):
            verbs = [f["Verb"] for f in log if f["Reason"] == "Dispatch"]
            return checks.decision_result(["Tap"], spec, verbs, log)
        self.assertEqual(verify(events), "顺序与次数吻合")
        self.assertEqual(verify([start, end]), "无符合目标")
        for wrong in (events[:-1], events[:3]+events[1:3]+[end], events[:4]+[events[2], end],
                      events[:1]+events[2:], events+[events[2]]):
            self.assertNotEqual(verify(wrong), "顺序与次数吻合")

    def test_skip_requires_exact_gate_and_never_counts_as_full(self):
        specs = [dict(Verb="Draw", RequirePredicate="AreaDestroyed")]
        skip = dict(Verb="Draw", Reason="ConditionFalse", Predicate="AreaDestroyed")
        self.assertEqual(checks.decision_result(["Draw"], specs, [], [skip]), "条件未满足")
        for wrong in (dict(skip, Predicate="Other"), dict(skip, Reason="DependencyFailed"),
                      dict(skip, Reason="VersionChanged")):
            self.assertEqual(checks.decision_result(["Draw"], specs, [], [wrong]), "跳过依据与声明不符")
        actual = [dict(Verb="Draw", Reason="Dispatch"), dict(Verb="Draw", Reason="OptionalDeclined")]
        self.assertEqual(checks.decision_result(["Draw"], specs, ["Draw"], actual), "可选决定与声明不符")
        self.assertEqual(checks.decision_result(["Draw"], [dict(Verb="Draw", Optional=True)],
                                                ["Draw"], actual), "放弃可选步骤")

    def test_death_at_dispatch_keeps_separate_original_versions(self):
        e = dict(SourceUid="u", SourceZone="AreaZone")
        t = dict(DeathZone="AreaZone", DeathCard="u", EventCard="u", DeathArea="A",
                 Enqueued=dict(Zone="AreaZone", Version=3), GateSourceVersion=3, DeathVersion=3,
                 DispatchSource=dict(Zone="Graveyard", Version=4, Uid="u"), DeathAtDispatch=4)
        self.assertTrue(checks.death_at_dispatch(e, t))
        for change in (dict(DeathAtDispatch=2), dict(GateSourceVersion=1),
                       dict(DispatchSource=dict(Zone="AreaZone", Version=4, Uid="u")), dict(EventCard="other")):
            self.assertFalse(checks.death_at_dispatch(e, dict(t, **change)))

    def record(self, code):
        effect, zone, branch, verbs = checks.CASES[code]
        task = dict(Code=code, Uid=code + "_test", Effect=effect, Zone=zone, Branch=branch, Actions=verbs)
        action = branch != "trigger"
        before = dict(Uid="src", Template=task["Uid"], Version=3, Zone=zone)
        after = dict(before, Version=4, Zone="Graveyard")
        trace = dict(Source="src", Effect=effect, Enqueued=dict(before), Resolved=after,
                     Steps=[dict(Effect=effect, Verb=v, SourceZone="Stack") for v in verbs])
        e = dict(Resolution=trace, Seat=1, SourceUid="src", SourceZone=zone, SourceBefore=before, SourceAfter=after,
                 Verbs=list(verbs), MatchedEnqueued=1, MatchedCompleted=1, MatchedOutcome="Succeeded",
                 Submitted=action, Accepted=action, Unlocked=True, Paid=2, ManaDelta=2, Choices=[])
        return task, e, trace

    def test_revive_checks_order_owner_and_covert_destination(self):
        task, e, t = self.record("JC092")
        t.update(Area="A", Targets=[dict(Uid="body", Zone="AreaZone", Covert=True, AreaUid="A")])
        e["TargetsBefore"] = [dict(Uid="body", Zone="Graveyard", Owner=1)]
        e["Choices"] = [dict(Seat=1, Accepted=True, Cancelled=False, Kind="MultiTargetSlot",
                             SelectedUid=uid, Effect=task["Effect"]) for uid in ("A", "body")]
        self.assertTrue(checks.inspect(task, e))
        for field, value in (("Choices", e["Choices"][::-1]), ("TargetsBefore", [dict(e["TargetsBefore"][0], Owner=2)]),
                             ("Resolution", dict(t, Targets=[dict(t["Targets"][0], Covert=False)]))):
            with self.subTest(field=field), self.assertRaises(ValueError):
                checks.inspect(task, dict(e, **{field: value}))

    def test_replacement_checks_response_and_delayed_payment(self):
        task, e, t = self.record("JZ042")
        t.update(CouncilBefore="old", CouncilAfter="MSJZ03_morizhong")
        e.update(Responses=[], Paid=15, ManaDelta=15)
        self.assertTrue(checks.inspect(task, e))
        for field, value in (("Paid", 0), ("Responses", ["counter"]), ("Resolution", dict(t, CouncilAfter="old"))):
            with self.subTest(field=field), self.assertRaises(ValueError):
                checks.inspect(task, dict(e, **{field: value}))

    def test_transform_preserves_identity_location_and_order(self):
        for code in ("WM026", "WM048"):
            task, e, t = self.record(code)
            t["Enqueued"]["AreaUid"] = "A"
            t["Resolved"].update(Template="ZH" + task["Uid"], Zone="AreaZone", AreaUid="A")
            e["Transformations"] = [dict(Instance="src", Original=task["Uid"], Seat=1, Face=t["Resolved"]["Template"])]
            if code == "WM026":
                t.update(Timing="OnCardDied", DeathCard="src", EventCard="src", DeathArea="A", DeathZone="AreaZone",
                         DeathVersion=3)
                t["Enqueued"].update(Zone="Graveyard", AreaUid=None)
                t["Steps"][0]["SourceZone"] = "Graveyard"
                t["Steps"][1]["SourceZone"] = "AreaZone"
            self.assertTrue(checks.inspect(task, e))
            for change in (dict(Version=3), dict(AreaUid="B"), dict(Uid="copy")):
                after = dict(t["Resolved"], **change)
                with self.subTest(code=code, change=change), self.assertRaises(ValueError):
                    checks.inspect(task, dict(e, SourceAfter=after, Resolution=dict(t, Resolved=after)))
            if code == "WM026":
                t["Steps"][1]["SourceZone"] = "Graveyard"
                with self.assertRaises(ValueError):
                    checks.inspect(task, e)

    def test_self_death_requires_same_version_and_area(self):
        task, e, t = self.record("JZ060")
        t["Enqueued"]["Zone"] = "Graveyard"
        t.update(Timing="OnCardDied", DeathCard="src", EventCard="src", DeathArea="one", DeathZone="AreaZone",
                 DeathVersion=3, Area="one", NewTokens=["new"], ExistingTokens=["old"])
        self.assertTrue(checks.inspect(task, e))
        for key, value in (("DeathCard", "other"), ("DeathVersion", 2), ("DeathArea", "two"), ("NewTokens", ["old"])):
            with self.subTest(key=key), self.assertRaises(ValueError):
                checks.inspect(task, dict(e, Resolution=dict(t, **{key: value})))

    def test_sealing_event_is_not_destination_or_self(self):
        task, e, t = self.record("WM066")
        t.update(Timing="OnSealedOther", EventCard="sealed", SealedOn="host", Host=dict(Uid="host"),
                 HostController=1, HostCategory="Character", Purple=True, Area="two", NewTokens=["new"], ExistingTokens=[])
        e.update(TargetUid="sealed", Choices=[dict(Seat=1, Effect=task["Effect"], Kind="SelectTarget",
                                                 SelectedUid="two", Accepted=True, Cancelled=False)])
        self.assertTrue(checks.inspect(task, e))
        for key, value in (("EventCard", "src"), ("Area", "sealed"), ("HostController", 2), ("Purple", False)):
            with self.subTest(key=key), self.assertRaises(ValueError):
                checks.inspect(task, dict(e, Resolution=dict(t, **{key: value})))

    def test_repeated_shuffle_steps_and_curb_need_independent_results(self):
        task, e, t = self.record("XQ002")
        e["Choices"] = [dict(Seat=1, Kind="SelectPlayer", SelectedPlayer=2, Accepted=True, Cancelled=False)]
        t.update(TargetPlayer=2, Grave=["dead"], InOwnerDeck=["dead", "src"], MarksBefore=3, MarksAfter=2)
        t["Resolved"]["Zone"] = "Deck"
        for s in t["Steps"][1:]:
            s["SourceZone"] = "Deck"
        self.assertTrue(checks.inspect(task, e))
        for key, value in (("TargetPlayer", 1), ("MarksAfter", 3), ("Steps", t["Steps"][1:]), ("InOwnerDeck", ["src"])):
            with self.subTest(key=key), self.assertRaises(ValueError):
                checks.inspect(task, dict(e, Resolution=dict(t, **{key: value})))

    def test_skipped_or_not_unlocked_never_proves_success(self):
        task, e, t = self.record("XQ045")
        t.update(SealsAtDestroy=["sealed"], Targets=[dict(Uid="victim", Zone="Graveyard")])
        e["TargetUid"] = "victim"
        self.assertTrue(checks.inspect(task, e))
        self.assertFalse(checks.inspect(task, dict(e, MatchedCompleted=0, MatchedOutcome="Skipped")))
        self.assertFalse(checks.inspect(task, dict(e, Unlocked=False)))
        t["SealsAtDestroy"] = []
        with self.assertRaises(ValueError):
            checks.inspect(task, e)

    def test_entry_checks_gate_subject_even_without_context(self):
        task, e, t = self.record("WM026")
        rule, row = dict(EventCardMustBeSelf=True), dict(证据=e)
        task["Timing"] = t["Timing"] = "EnterTrigger"
        t["EventCard"] = ""
        t["GateEventCard"] = "src"
        self.assertEqual("触发记录吻合", checks.event_result(task, rule, row))
        t["EventCard"] = "src"
        t["GateEventCard"] = "other"
        self.assertEqual("事件对象待复核", checks.event_result(task, rule, row))
        task["Timing"] = t["Timing"] = "EnterTriggerOther"
        t["GateEventCard"] = ""
        self.assertEqual("事件对象待复核", checks.event_result(task, rule, row))
        self.assertEqual("应排除自身的事件待复核", checks.event_result(task, dict(EventCardExcludeSelf=True), row))

    def test_mass_expansion_only_repeats_the_per_target_step(self):
        task = dict(Effect="WM045_4_Advance3LatentAll", Branch="trigger")
        specs = checks.step_specs(task, dict(Modes=[dict(Index=0, Steps=[dict(Verb="Latent", PerTarget=True)])]))
        def verify(*verbs):
            steps = [dict(Effect=task["Effect"], Verb=v) for v in verbs]
            return checks.chain_result(task, dict(证据=dict(Resolution=dict(Steps=steps))),
                                       ["Sacrifice", "Latent", "ShuffleCovert"], specs)[0]
        self.assertEqual("逐目标顺序吻合，数量待核", verify("Sacrifice", "Latent", "Latent", "ShuffleCovert"))
        self.assertEqual("同一分支动作次序不符", verify("Sacrifice", "ShuffleCovert", "Latent", "Latent"))
        self.assertEqual("顺序或额外动作待复核", verify("Sacrifice", "Sacrifice", "Latent", "ShuffleCovert"))

    def test_compound_reordered_missing_and_legal_core_expansion(self):
        task, e, t = self.record("WM026")
        row = dict(证据=e)
        self.assertEqual("顺序与次数吻合", checks.chain_result(task, row, task["Actions"])[0])
        t["Steps"].reverse()
        self.assertEqual("同一分支动作次序不符", checks.chain_result(task, row, task["Actions"])[0])
        t["Steps"].pop()
        self.assertEqual("部分执行待复核", checks.chain_result(task, row, task["Actions"])[0])
        task["Actions"] = ["InvokeCoreAbility", "InvokeCoreAbility", "Curb"]
        row["调用席牌表"] = ["A"]
        self.assertEqual(["Draw", "Draw", "Curb"], checks.expanded_actions(task, row, {"A": ["Draw"]}))
        row["调用席牌表"].append("B")
        self.assertEqual(task["Actions"], checks.expanded_actions(task, row, {"A": ["Draw"], "B": ["Tap"]}))

    def test_passive_zone_leak_or_failed_withdrawal_is_not_a_pass(self):
        effect = dict(Id="test", Timing="Continuous", Zones=["AreaZone"], Origin="printed",
                      Passive=dict(Active=["AreaZone"], Tested=13, Condition="CouncilMark", States=[False, True, False]))
        def review(item):
            return checks.passive_rows(dict(Cards=[dict(Code="T", Name="unit", Effects=[item])], Forms=[]), [], {})
        self.assertFalse(review(effect)[1])
        partial = deepcopy(effect)
        partial["Passive"]["Tested"] = 2
        self.assertTrue(review(partial)[1])
        leak = deepcopy(effect)
        leak["Passive"]["Active"].append("Hand")
        leak["Passive"]["States"][-1] = True
        self.assertEqual(len(review(leak)[1]), 2)

    def test_positive_cases_have_distinct_entry_and_effect_keys(self):
        self.assertEqual(12, len(set(checks.probe_keys())))
        self.assertIn("JC092||Hand|play", checks.probe_keys())

    def test_later_success_does_not_erase_a_fixed_failure(self):
        _, suite, method = checks.FIXTURES[0]
        rows = [("failed", [], "bad"), ("passed", [], "ok")]
        result = checks.fixed_reference({(suite, method): rows})
        self.assertFalse(any(x["通过"] for x in result))
        self.assertTrue(checks.fixed_reference({(suite, method): rows[1:]})[0]["通过"])

    def test_retry_needs_a_success_for_each_scope(self):
        miss = dict(任务="a", 成功结算=0, 核查="触发记录吻合", 限制="")
        triggers = [miss, dict(miss, 任务="b", 限制="无入口"), dict(miss, 任务="c", 成功结算=1)]
        chains = [dict(miss, 任务=k, 成功结算=1, 核查="部分执行待复核") for k in ("a", "c")]
        self.assertEqual([dict(Key="a", Topics=["触发条件", "复合结算"]), dict(Key="c", Topics=["复合结算"])],
                         checks.remaining_effects(triggers, chains))
        chains.append(dict(miss, 任务="c", 成功结算=1, 核查="顺序与次数吻合"))
        self.assertEqual(["a"], [x["Key"] for x in checks.remaining_effects(triggers, chains)])

    def test_uncover_preparation_is_a_diagnostic_not_a_hit(self):
        first = dict(任务="x", 牌号="T", 牌名="T", 复现标识="first", 种子=2, 结算="", 成功结算=0,
                     核查="未入栈", 时机="UncoverTrigger", 尝试=2, 同牌暗藏=1, 同牌现身=0, 限制="")
        records = [first, dict(first, 同牌现身=1, 复现标识="second")]
        extra = dict(触发条件=records, 复合结算=[], 待补测=checks.remaining_effects(records, []))
        row, = checks.followup_rows(extra, dict(分支归因=[]))
        self.assertEqual(row["复现标识"], "second")
        self.assertEqual(row["核查"], "未入栈")
        self.assertIn("同牌有现身", row["建议"])
