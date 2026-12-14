from copy import deepcopy
from unittest import TestCase

from BOT全卡池探索 import generate, observe, prioritize, sample, task_key


def card(code, **values):
    prototype = dict(Code=code, Uid=code + "_template", Name=code, Kind="main", Cost=2, Original=None,
                     Normal=True, Deploy=False, Asset=True, Hidden=False, CannotBePlayedNormally=False,
                     PlayableFromGraveyard=False, PlayFromGraveyardOnly=False, SecretPlan=False, Effects=[])
    return dict(prototype, **values)


def effect(name, **values):
    modes = [dict(Index=i, Target="None", Actions=["Draw"]) for i in range(2)]
    return dict(dict(Id=name, Timing="OnSorceryCast", Zones=["Hand"], HasModes=True, Modes=modes), **values)


def pool():
    cards = [
        card("AA001", Effects=[effect("a")]), card("BB001"),
        card("XX001", Normal=False, PlayableFromGraveyard=True, PlayFromGraveyardOnly=True),
        card("TK991", Kind="token", Normal=False),
    ]
    form = card("ZHAA001", Kind="form", Original="AA001", Normal=False, Effects=[effect("flip")])
    return dict(Cards=cards, Forms=[form], Plan=dict(Missing={"TK991": "指示物"},
                Decks=[dict(Id="generated", Targets=["AA001", "BB001", "XX001"])]))


def tasks():
    return generate(pool(), [dict(cardUid="AA001", effectId="flip", expectationId="exp", decisionStatus="NeedsRuling"),
                             dict(cardUid="AA001", cardRuleKey="UniqueField", expectationId="unique")],
                    {"AA001": "未进入样本卡组", "BB001": "有候选未打出"})


class PoolTest(TestCase):
    def test_scanner_preserves_provenance_and_no_front_entry(self):
        queue, ledger = tasks()
        self.assertEqual(len(ledger), 5)
        self.assertTrue(queue["XX001||Hand|play"]["Block"])
        self.assertFalse(queue["XX001||Graveyard|play"]["Block"])
        self.assertEqual(queue["XX001||Graveyard|play"]["Group"], "新增牌")
        self.assertFalse(any(not t["Block"] for t in queue.values() if t["Kind"] in ("form", "token")))
        self.assertEqual(queue["ZHAA001|flip|Hand|play:mode:0"]["Contracts"][0]["decisionStatus"], "NeedsRuling")
        self.assertTrue(queue["AA001|UniqueField|AreaZone|rule:unique"]["Block"])
        self.assertNotIn("AA001|flip|Unknown|rule:exp", queue)
        self.assertIn("AA001|a|Hand|play:mode:1", queue)
        self.assertIn("AA001|a|Hand|play:mode:0", queue)
        mode = sample(list(queue.values()), 5, [], "play:mode:1", "a")
        self.assertEqual(["AA001|a|Hand|play:mode:1"], [m["Key"] for m in mode])

    def test_plan_uses_physical_zone_before_transform(self):
        data = pool()
        data["Cards"][0].update(SecretPlan=True, Category="Attachment")
        data["Cards"][1].update(SecretPlan=True, Category="Character")
        queue, _ = generate(data, [], {})
        self.assertIn("AA001||AttachedZone|advance", queue)
        self.assertNotIn("AA001||AreaZone|advance", queue)
        self.assertIn("BB001||AreaZone|advance", queue)

    def test_new_cards_auto_enroll_without_baseline_or_roster(self):
        data = pool()
        data["Cards"].append(card("ZZ999", Effects=[effect("ability", Timing="CharacterActivated",
                                                    Zones=["Hand", "AreaZone"])]))
        with self.assertRaises(ValueError):
            generate(data, [], {})
        data["Plan"]["Decks"][0]["Targets"].append("ZZ999")
        queue, _ = generate(data, [], {})
        for zone in ("Hand", "AreaZone"):
            self.assertFalse(queue[task_key("ZZ999", "ability", zone, "activate:mode:0")]["Block"])
        data["Plan"]["Decks"][0]["Targets"].append("AA001")
        with self.assertRaises(ValueError):
            generate(data, [], {})

    def test_rotation_prefers_misses_then_rare_hits_and_one_task_per_group(self):
        queue, _ = tasks()
        initial = prioritize(queue, {}, 71)
        self.assertEqual(initial, prioritize(deepcopy(queue), {}, 71))
        pair = sample(initial, 2, [])
        self.assertNotEqual(pair[0]["Group"], pair[1]["Group"])
        self.assertEqual([t["Code"] for t in sample(initial, 1, {"BB001"})], ["BB001"])
        first, second = [item["Key"] for item in pair]
        history = {1: dict(任务=first, 命中=1), 2: dict(任务=second, 命中=0)}
        keys = [t["Key"] for t in prioritize(queue, history, 71) if not t["Block"]]
        self.assertEqual(keys[-2:], [second, first])
        history.update({3: dict(任务=first, 命中=1), 4: dict(任务=second, 命中=1)})
        keys = [t["Key"] for t in prioritize(queue, history, 71) if not t["Block"]]
        self.assertEqual(keys[-2:], [second, first])

    def test_matching_the_mode_and_receipt_is_not_a_semantic_assertion(self):
        task = tasks()[0]["AA001|a|Hand|play:mode:1"]
        audit = dict(CardUid="AA001", Seat=1, SourceZone="Hand", EffectId="a", IntentKind="PlayCard",
                     MatchedEnqueued=1, MatchedModes="1", MatchedCompleted=1, MatchedDispatched=1,
                     ReadyWindows=1, CandidateWindows=0, Accepted=True, Status="observed", Reason="observed")
        match = dict(Experiment=dict(ExploreSeat=1), Exploration=audit, Seed=71, FirstPlayer=1, Coverage=dict(Cards=[]))
        row = observe(match, task, "x")
        self.assertEqual((row["命中"], row["断言通过"]), (1, 0))
        audit.update(MatchedCompleted=0, MatchedOutcome="Skipped")
        self.assertEqual(observe(match, task, "x")["命中"], 0)
        for wrong in ({"MatchedModes": "0"}, {"SourceZone": "AreaZone"}, {"Seat": 2}, {"EffectId": "other"}):
            with self.assertRaises(ValueError):
                observe(dict(match, Exploration=dict(audit, **wrong)), task, "x")
