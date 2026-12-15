"""组合筛查的边界与反例。这些测试不要求运行 Godot。"""
from dataclasses import replace
import unittest

import bot_interactions as s
from BOT组合筛查 import validate


def mode(code, timing, verb="", target="None", args="", index=0):
    return s.Mode(code, code + "_A", index, timing, target, ((verb, args),) if verb else ())


def matches(*modes, extra=None):
    cards = {m.code: dict(Category="Character", Kind="main", Name=m.code, Cost=1,
                          Organization="", Traits=[], Domains=[]) for m in modes}
    for code, attrs in (extra or {}).items():
        cards.setdefault(code, {}).update(attrs)
    return list(s.relationships(cards, modes))


class InteractionTests(unittest.TestCase):
    def test_draw_is_not_move_to_hand(self):
        listener = mode("B", "OnDraw")
        draw = mode("A", "OnSorceryCast", "Draw")
        move = mode("C", "EnterTrigger", "MoveToZone", args="自身,手牌")
        self.assertEqual([e.src for e in matches(draw, move, listener)], [draw])

    def test_discard_cannot_pay_deck_only_trigger(self):
        src = mode("A", "EnterTrigger", "Discard")
        mill = mode("B", "OnSorceryCast", "MillTopToGraveyard")
        listener = mode("BQ077", "OnEnterGraveyard")
        book = mode("JZ007", "OnEnterGraveyard")
        self.assertEqual([(e.src, e.dst) for e in matches(src, mill, listener, book)], [(mill, listener)])

    def test_no_attachment_or_core_from_zombie(self):
        gen = mode("A", "EnterTrigger", "GenerateToken", args="TK001_xingshi,1")
        result = matches(gen, *(mode(c, "EnterTriggerOther") for c in ("BQ076", "BQ056", "XG013", "B")),
                         extra={"TK001": dict(Category="TokenCharacter", Traits=["行尸"])})
        self.assertEqual([r.dst.code for r in result], ["B"])

    def test_payment_type_and_count(self):
        gen = mode("A", "EnterTrigger", "GenerateToken", args="TK009_zhongbai,1")
        pay = [replace(mode(eid.split("_")[0], "CharacterActivated"), effect=eid) for eid in s.PAYMENTS]
        result = matches(gen, *pay, extra={"TK009": dict(Category="TokenCharacter", Traits=["邪教徒"])})
        self.assertEqual({r.dst.code for r in result}, {"XG013", "TK008", "CQ027"})
        self.assertIn("3份", next(e.action for e in result if e.dst.code == "TK008"))

    def test_discounts_separate_organizations_and_domains(self):
        rule = "费用减少,2,组织:鸣钟教派|域:血,一次性,打出"
        card = dict(Traits=["灾难"], Domains=["-1"], Organization="猎魔人")
        self.assertFalse(s.discounted(card, rule))
        self.assertTrue(s.discounted(dict(card, Domains=["Blood"]), rule))
        self.assertTrue(s.discounted(dict(card, Organization="鸣钟教派"), rule))
        self.assertTrue(s.discounted(card, "费用减少,1,子类别:灾难,一次性,打出"))
        self.assertFalse(s.discounted(card, "费用减少,1,有域图标,一次性,打出"))

    def test_trauma_is_separate_from_damage(self):
        hurt, trauma = mode("B", "OnDamaged"), mode("C", "OnTrauma")
        step = mode("A", "EnterTrigger", "DealDamage", args="1,创伤")
        self.assertEqual([e.dst for e in matches(step, hurt, trauma)], [trauma])

    def test_flicker_self_and_hidden_entry(self):
        a = mode("A", "OnSecretDuelEnded", "Flicker")
        b = mode("B", "EnterTrigger", "SecretDuel")
        covert = mode("C", "OnSorceryCast", "PutToArea", "Graveyard", "暗藏")
        self.assertFalse(list(s.short_cycles(matches(a, b))))
        self.assertFalse(matches(covert, b))
        self.assertEqual(len(list(s.short_cycles(matches(replace(a, target="Character"), b)))), 1)

    def test_mode_and_effect_must_both_match(self):
        a = mode("A", "EnterTrigger", "SecretDuel")
        b = mode("B", "OnSecretDuelEnded", "Flicker", "Character")
        ab = s.Edge(a, b, "OnSecretDuelEnded", "0.SecretDuel")
        ba = s.Edge(b, a, "EnterTrigger", "0.Flicker")
        for wrong in (replace(b, index=1), replace(b, effect="B_Other")):
            self.assertFalse(list(s.short_cycles([ab, replace(ba, src=wrong)])))
        self.assertEqual(list(s.short_cycles([ba, ab])), [(ab, ba)])
        self.assertFalse(list(s.short_cycles([replace(ab, event="counter"), ba])))

    def test_loop_anchor_needs_effect_and_mode(self):
        a = replace(mode("WM002", "EnterTrigger"), effect="WM002_3_EnterSecretDuel")
        b = replace(mode("WM004", "OnSecretDuelEnded"), effect="WM004_1_FlickerAfterDuelIfYellow3")
        ab = s.Edge(a, b, "OnSecretDuelEnded", "0.SecretDuel")
        ba = s.Edge(b, a, "EnterTrigger", "0.Flicker")
        self.assertIn("Vision", s.known_loop([ab, ba]))
        for other in (replace(a, index=1), replace(a, effect="WM002_1")):
            self.assertFalse(s.known_loop([replace(ab, src=other), replace(ba, dst=other)]))

    def test_sebastian_cannot_revive_any_scholar(self):
        a = mode("BQ082", "EnterTrigger", "MoveToZone", "Graveyard", "目标,争夺区,正面")
        b, c = mode("B", "EnterTrigger"), mode("C", "EnterTrigger")
        edges = matches(a, b, c, extra={"BQ082": {"Traits": ["罪犯", "学者"]}, "B": {"Traits": ["学者"]}})
        self.assertEqual([e.dst for e in edges if e.event == "EnterTrigger"], [c])

    def test_triple_counter_requires_same_spell(self):
        a = mode("A", "EnterTrigger", "Draw")
        b = mode("B", "OnDraw")
        cast = mode("C", "OnSorceryCast", "Draw")
        counter = mode("WM008", "OnSorceryCast", "TerminateStackPlay")
        modes = [a, b, cast, counter]
        triples = list(s.disruptions(matches(*modes), modes))
        self.assertEqual([(e.src, e.dst, guard) for e, guard, *_ in triples], [(cast, b, counter)])

    def test_caps_and_dedup_are_order_independent(self):
        for kind, maximum in s.LIMITS.items():
            rows = [s.Candidate(kind, ("SRC", str(i)), "类" + str(i % 3), i % 7,
                                "路径" + str(i), "测试") for i in range(maximum * 2)]
            rows += [replace(r, codes=r.codes[::-1], score=r.score-1) for r in rows]
            rows.append(s.Candidate(kind, ("OLD", "SRC"), "已有", 100, "已有", "已有", "TestA"))
            result = s.shortlist(rows, maximum)
            self.assertEqual(s.shortlist(rows[::-1], maximum), result)
            self.assertEqual(len({r.key for r in result}), maximum)
            self.assertEqual(len(result), maximum)
            self.assertFalse(any(r.prior for r in result))
            self.assertEqual(len(s.shortlist(rows[:1], maximum)), 1)

    def test_index_must_not_mix_conflicting_default_action(self):
        def action(path, verb):
            return dict(cardUid="A", effectId="E", source="council", kind="action",
                        nodeId="A@Effects/E/" + path + "Actions/0", verbs=verb, fields="Args=1")
        pool = dict(Cards=[], Forms=[])
        base = [dict(cardUid="A", effectId="E", source="council", kind="ability",
                     timing="CouncilActivated", fields=""), action("", "Draw")]
        _, modes = s.catalog(pool, base + [action("Modes/0/", "Draw")])
        self.assertEqual(len(modes[0].actions), 1)
        with self.assertRaisesRegex(ValueError, "动作序号冲突"):
            s.catalog(pool, base + [action("Modes/0/", "Destroy")])

    def test_assembly_mismatch_rejected(self):
        with self.assertRaisesRegex(ValueError, "版本不一致"):
            validate({"Assembly": "a"}, {"assemblyId": "a"}, {"assemblyId": "b"})


if __name__ == "__main__":
    unittest.main()
