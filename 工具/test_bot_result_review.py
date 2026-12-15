import unittest

import bot_result_review as review


def record(card, verb, facts, result="Succeeded"):
    effect, = [key for key in review.CASES["动作"] if key.startswith(card + "_")]
    step = dict(Effect=effect, Verb=verb, ReplyStart=0, ReplyEnd=0, Facts=facts, Changes=[])
    return dict(CardUid=card, SourceUid="source", TargetUid="target", Seat=1, EffectId=effect,
                MatchedOutcome=result, Verbs=[verb], Choices=[],
                Resolution=dict(Effect=effect, Source="source", Area="area", GateEventCard="target",
                                Steps=[dict(Verb=verb, Effect=effect)], ActionChanges=[step]))


class ResultReviewTests(unittest.TestCase):
    def test_prediction_unchanged_order_requires_exact_result(self):
        facts = dict(requests=1, count=2, top=2, orderMatched=1)
        e = record("JZ067", "Predict", facts)
        self.assertEqual(review.classify(e)[0], review.POSITIVE)
        for k, bad in (("orderMatched", 0), ("top", 3), ("count", 1), ("requests", 2), ("top", True)):
            with self.subTest(k=k, value=bad):
                damaged = dict(facts)
                damaged[k] = bad
                self.assertEqual(review.classify(record("JZ067", "Predict", damaged))[0], review.UNKNOWN)

    def test_dispatch_must_be_for_same_source_and_effect(self):
        e = record("WM001", "Predict", dict(requests=1, count=1, top=0, orderMatched=1))
        self.assertEqual(review.classify(e)[0], review.POSITIVE)
        e["SourceUid"] = "other"
        self.assertEqual(review.classify(e)[0], review.UNKNOWN)
        e["SourceUid"] = "source"
        e["Resolution"]["ActionChanges"][0]["Effect"] = "another"
        self.assertEqual(review.classify(e)[0], review.UNKNOWN)

    def test_no_resource_is_not_a_positive_or_an_unknown_count(self):
        self.assertEqual(review.classify(record("JC040", "Curb", dict(enemyMarks=0)))[0], review.NOOP)
        self.assertEqual(review.classify(record("JC040", "Curb", {}))[0], review.UNKNOWN)
        self.assertEqual(review.classify(record("JC040", "Curb", dict(enemyMarks=2)))[0], review.UNKNOWN)

    def test_renown_limit_depends_on_area_and_window(self):
        facts = dict(cap=1, placed=1)
        self.assertEqual(review.classify(record("CQ021", "PlaceToken", facts))[0], review.NOOP)
        facts["cap"] = 2
        self.assertEqual(review.classify(record("CQ021", "PlaceToken", facts))[0], review.UNKNOWN)

    def test_graveyard_damage_must_not_be_silently_accepted(self):
        facts = dict(inPlay=0, trauma=0, afterTrauma=0)
        e = record("JZ041", "DealDamage", facts, "Incomplete")
        self.assertEqual(review.classify(e)[0], review.STALE)
        facts["afterTrauma"] = 1
        self.assertEqual(review.classify(e)[0], review.UNKNOWN)

    def test_lifecycle_cannot_borrow_a_different_method_or_failed_rerun(self):
        refs = ["S.TestOne", "S.TestTwo"]
        tests = {("S", "TestOne"): [("passed", [], "")]}
        self.assertFalse(review.fixed_ok(refs, tests))
        tests["S", "TestTwo"] = [("passed", [], "")]
        self.assertTrue(review.fixed_ok(refs, tests))
        tests["S", "TestOne"].append(("failed", [], ""))
        self.assertFalse(review.fixed_ok(refs, tests))

    def test_index_has_separate_effect_bindings(self):
        self.assertEqual(180, len(review.CASES["持续"]))
        self.assertEqual(19, len(review.CASES["动作"]))
        for group in review.CASES.values():
            for key, refs in group.items():
                self.assertTrue(refs, key)
                self.assertEqual(len(set(refs)), len(refs), key)
                self.assertTrue(all(".Test" in ref for ref in refs), key)
