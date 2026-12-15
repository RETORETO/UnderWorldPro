import unittest

from bot_effect_checks import decision_result, event_result, rumor_seal
from bot_pool_proofs import matches_source, shared_spell, targeted_result
from bot_settlement_checks import check_dispatches


def draw():
    effect = "LC006_1_DrawTwoOnTrauma"
    verb = dict(Effect=effect, Verb="Draw")
    moves = [dict(Field="zone", Uid=uid, From="Deck", To="Hand") for uid in ("a", "b")]
    moves.append(dict(Field="hand", Uid="P1", From="1", To="3"))
    trace = dict(Source="s", Effect=effect, Enqueued=dict(Uid="s", Template="LC006_card", Version=4),
                 Decisions=[dict(verb, Reason="Dispatch")], Steps=[verb],
                 ActionChanges=[dict(verb, Changes=moves, ReplyStart=0, ReplyEnd=0)])
    return dict(Resolution=trace, CardUid="LC006", Seat=1, SourceUid="s", EffectId=effect,
                MatchedCompleted=1, MatchedEnqueued=1, MatchedOutcome="Succeeded",
                SourceZone="AreaZone", Branch="trigger", Verbs=["Draw"])


class TestSettlement(unittest.TestCase):
    def test_shared_entry_is_not_interchangeable(self):
        task = dict(Code="JC062", Zone="Hand", Branch="play", Effect="JC062_2_DrawOne")
        e = dict(Accepted=True, Submitted=True, SourceUid="s", IntentKind="PlayCard", SourceZone="Hand")
        play = dict(Kind="PlayCard", Accepted=1, SourceZone="Hand")
        stack = dict(EffectId="", EntryKind="EventToGraveyard", Enqueued=1, Completed=1, Actions=[
            dict(EffectId="JC062_1_InspectUpToTwoCoverts", Verb="Inspect", Dispatched=1),
            dict(EffectId="JC062_2_DrawOne", Verb="Draw", Dispatched=1)])
        self.assertEqual(shared_spell(task, e, [play], [stack]), "Draw")
        self.assertFalse(shared_spell(task, e, [play, play], [stack]))
        self.assertFalse(shared_spell(task, e, [play], [stack, stack]))
        stack["Actions"][1]["Dispatched"] = 2
        self.assertFalse(shared_spell(task, e, [play], [stack]))

    def test_asset_destruction_requires_exact_target_transition(self):
        old = dict(Uid="asset", Template="LC006", Zone="AssetZone", Version=2)
        new = dict(old, Zone="Graveyard", Version=3)
        action = dict(Verb="Destroy", Changes=[dict(Uid="asset", Field="zone", From="AssetZone", To="Graveyard")])
        e = dict(EffectId="JC107_1_DestroyAttachmentOrAsset", TargetUid="asset", TargetBefore=old, TargetAfter=new,
                 Resolution=dict(ActionChanges=[action]))
        self.assertTrue(targeted_result(e))
        self.assertFalse(targeted_result(dict(e, TargetAfter=dict(new, Version=2))))
        action["Changes"][0]["Uid"] = "other"
        self.assertFalse(targeted_result(e))

    def test_quantity_owner_and_unique_id(self):
        self.assertEqual(check_dispatches(draw())[0]["符合"], 1)
        for index, field, value in ((0, "Uid", "b"), (0, "From", "Stack"), (2, "Uid", "P2"), (2, "To", "2")):
            e = draw()
            e["Resolution"]["ActionChanges"][0]["Changes"][index][field] = value
            self.assertFalse(any(row["符合"] for row in check_dispatches(e)))

    def test_bound_to_one_entry(self):
        for field, value in (("MatchedEnqueued", 2), ("MatchedCompleted", 2), ("MatchedOutcome", "Skipped"),
                             ("SourceUid", "another"), ("SourceZone", "Hand")):
            self.assertFalse(check_dispatches(dict(draw(), **{field: value})))
        e = draw()
        e["Resolution"]["Enqueued"]["Uid"] = "other"
        self.assertFalse(check_dispatches(e))
        e = draw()
        e["Resolution"]["ActionChanges"][0]["ReplyEnd"] = 2
        self.assertFalse(check_dispatches(e))

    def test_modes_and_template(self):
        e = dict(draw(), Branch="trigger:mode:1", MatchedModes="0,1")
        task = dict(Code="LC006", Uid="LC006_card", Zone="AreaZone", Effect=e["EffectId"], Branch=e["Branch"])
        self.assertTrue(matches_source(task, e))
        self.assertFalse(matches_source(task, dict(e, MatchedModes="10")))
        self.assertFalse(matches_source(dict(task, Uid="LC006_other"), e))
        self.assertFalse(matches_source(dict(task, Branch="trigger:mode:0"), e))

    def test_two_core_calls_do_not_consume_final_curb(self):
        specs = [dict(Verb=v) for v in ("InvokeCoreAbility", "InvokeCoreAbility", "Curb")]
        chain = ["ChooseInvokedCoreTarget", "PlaceCounter", "Curb"] * 2 + ["Curb"]
        def result(expected, actual):
            return decision_result(expected, specs, actual, [dict(Verb=v, Reason="Dispatch") for v in actual])
        self.assertEqual(result(chain, chain), "顺序与次数吻合")
        self.assertNotEqual(result(chain, chain[:-1]), "顺序与次数吻合")
        altered = chain[:3] + ["Tap"] + chain[4:]
        self.assertNotEqual(result(altered, altered), "顺序与次数吻合")

    def test_move_enter_requires_same_subject_and_area(self):
        task = dict(Effect="WM082_2_DrawInMatchingArea", Timing="EnterTrigger", Zone="AreaZone")
        trace = dict(Timing="EnterTrigger", GateOrigin="AreaZone", GateEvent="OnMove",
                     GateSourceVersion=2, Source="s", GateEventCard="s", EventCard="s",
                     Area="a1", Enqueued=dict(Uid="s", AreaUid="a1", Version=2))
        def check(t, rule=task):
            return event_result(rule, {}, {"证据": {"Resolution": t}})
        self.assertEqual(check(trace), "触发记录吻合")
        self.assertNotEqual(check(dict(trace, Area="a2")), "触发记录吻合")
        self.assertNotEqual(check(dict(trace, EventCard="other")), "触发记录吻合")
        self.assertNotEqual(check(trace, dict(task, Effect="other")), "触发记录吻合")

    def test_legacy_rumor_requires_own_grave_and_host(self):
        task = dict(Effect="Keyword_传闻", Timing="OnEnterGraveyard", Zone="Graveyard")
        before = dict(Uid="s", Version=4, Zone="Graveyard")
        e = dict(SourceUid="s", SourceZone="Graveyard", SourceBefore=before, MatchedCompleted=1,
                 SourceAfter=dict(Uid="s", Version=5, Zone="SealedZone"), MatchedOutcome="Succeeded")
        step = dict(Effect=task["Effect"], Verb="Seal", Version=4, Target="host", SourceZone="Graveyard")
        changes = [dict(Uid="s", Field="zone", From="Graveyard", To="SealedZone"),
                   dict(Uid="s", Field="seal", From=None, To="host")]
        trace = dict(Source="s", EventCard="s", Effect=task["Effect"], Enqueued=before, Steps=[step],
                     ActionChanges=[dict(step, Changes=changes)])
        self.assertTrue(rumor_seal(task, e, trace))
        self.assertFalse(rumor_seal(task, e, dict(trace, GateEvent="OnMove")))
        changes[1]["To"] = "wrong"
        self.assertFalse(rumor_seal(task, e, trace))
