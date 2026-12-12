using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class JcRulingBTests : TestRunner
    {
        private const string Child = "JZ072_daoheshenshetongzi";

        private static CardInstance Attach(GameInitializer g, string uid, int player = 1)
        {
            var card = BtFixture.Hand(g, uid, player);
            g.ZoneManager.AttachAndRegister(card, null, JzWmFixture.Area(g));
            return card;
        }

        private static void BecomeGoblin(GameInitializer g, CardInstance statue)
        {
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(statue,
                BtFixture.Effect(statue, "JC027_A_BecomeGoblinCharacter"), null));
            JzWmFixture.Settle(g);
            Assert.IsTrue(CardManager.IsFaceUpAreaCharacter(statue));
            BtFixture.Action(g);
        }

        private static AutoAnswerGateway SacrificeEach(GameInitializer g, CardInstance pick)
        {
            var source = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC046_wumiantuluzhe"));
            var gateway = TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = pick.UID });
            g.EffectEngine.ResolveEffect(BtFixture.Effect(source, "JC046_B_UncoverEachPlayerSacrificesCharacter"),
                source, null, "");
            return gateway;
        }

        [Scenario("SCN-JC-DEC12-B02")]
        public void TestJC046与049_变身中的地精可被牺牲且到期失去资格()
        {
            var g = BtFixture.Game();
            var spell = BtFixture.Hand(g, "JC049_shenyuanxiyu");
            var cost = spell.PlayerTemplate.ExtraCost.Sacrifice;
            var statue = Attach(g, "JC027_huayuandijingxiang");
            bool CanOffer() => g.EffectEngine.GetSacrificeCandidates(spell, cost).Contains(statue);
            Assert.IsFalse(CanOffer());
            BecomeGoblin(g, statue);
            Assert.IsTrue(CanOffer());
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.IsFalse(CanOffer(), "恢复纯附属资格后不得支付");
            var other = Attach(g, "JC027_huayuandijingxiang");
            BecomeGoblin(g, other);
            var gateway = SacrificeEach(g, other);
            var request = gateway.Requests.First(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget && r.PlayerId == 1);
            Assert.IsTrue(request.OptionUids.Contains(other.UID) && !request.OptionUids.Contains(statue.UID));
            Assert.AreEqual(CardZone.Graveyard, other.CurrentZone);
            var third = Attach(g, "JC027_huayuandijingxiang");
            BecomeGoblin(g, third);
            g.PlayerManager.GrantTemporaryMana(1, 3);
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, extraSacrificeUid: third.UID));
            Assert.AreEqual(CardZone.Graveyard, third.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone);
            BtFixture.AssertStacked(g, spell);
        }

        [Scenario("SCN-JC-DEC12-B03")]
        public void TestJC046与065_地区附属由角色池转入同区暗藏者池()
        {
            foreach (var uid in new[] { Child, "JZ073_daozushen" })
            {
                var g = BtFixture.Game();
                g.AreaManager.AddPowerMark(JzWmFixture.Area(g), 2, 2);
                var attached = Attach(g, uid, 2);
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("jc046-choice"), 2);
                var first = SacrificeEach(g, other);
                Assert.IsTrue(first.Requests.Any(r => r.PlayerId == 2 && r.OptionUids.Contains(attached.UID)));
                Assert.AreEqual(CardZone.Graveyard, other.CurrentZone);
                attached.SetCovert(true);
                Assert.AreEqual(CardZone.AttachedZone, attached.CurrentZone);
                var far = JzWmFixture.Field(g, JzWmFixture.Probe("jc065-far"), 2, 1);
                far.SetCovert(true);
                var second = SacrificeEach(g, attached);
                Assert.IsFalse(second.Requests.Any(r => r.PlayerId == 2 && r.OptionUids.Contains(attached.UID)));
                Assert.AreEqual(CardZone.AttachedZone, attached.CurrentZone);
                BtFixture.Action(g);
                var spell = BtFixture.Hand(g, "JC065_shenwenxianyiren");
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, JzWmFixture.Area(g)));
                JzWmFixture.Settle(g);
                var pick = second.Requests.First(r => r.PlayerId == 2 && r.RequestKind == ChoiceRequest.Kind.SelectTarget);
                Assert.IsTrue(pick.OptionUids.SequenceEqual(new[] { attached.UID }));
                Assert.AreEqual(CardZone.Graveyard, attached.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, far.CurrentZone);
            }
        }

        [Scenario("SCN-JC-DEC12-B04")]
        public void TestJC059_同区附属角色随潜伏换控和来源离场重算()
        {
            var g = BtFixture.Game();
            var attached = Attach(g, Child);
            var plain = Attach(g, "XG028_weijinpinlinshishourongsuo");
            int baseline = attached.CurrentDefense, plainDefense = plain.CurrentDefense;
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("jc059-far"), 1, 1);
            var source = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC059_anquanbaoweibumen"));
            Assert.AreEqual(source.PlayerTemplate.Defense, source.CurrentDefense);
            Assert.AreEqual(20, far.CurrentDefense);
            Assert.AreEqual(plainDefense, plain.CurrentDefense);
            Assert.AreEqual(baseline + 1, attached.CurrentDefense);
            attached.SetCovert(true);
            Assert.AreEqual(baseline, attached.CurrentDefense);
            attached.SetCovert(false);
            Assert.AreEqual(baseline + 1, attached.CurrentDefense);
            g.ZoneManager.ChangeController(attached, 2);
            Assert.AreEqual(baseline, attached.CurrentDefense);
            g.ZoneManager.ChangeController(attached, 1);
            Assert.AreEqual(baseline + 1, attached.CurrentDefense);
            g.ZoneManager.MoveToGraveyard(source, 1);
            Assert.AreEqual(baseline, attached.CurrentDefense);
        }

        [Scenario("SCN-JC-DEC12-B07")]
        public void TestJC077_地精变身后同区非灵体代受一次()
        {
            var g = BtFixture.Game();
            var statue = Attach(g, "JC027_huayuandijingxiang");
            var guardian = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC077_biyoushengling"));
            var enemy = JzWmFixture.Probe("jc077-blocker");
            enemy.MagicDomains.Add(MagicDomain.Mind);
            enemy.MagicDomains.Add(MagicDomain.Mind);
            var blocker = JzWmFixture.Field(g, enemy, 2);
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("jc077-far"), 1, 1);
            Assert.IsNull(g.EffectEngine.ResolveDamageRedirect(statue));
            Assert.IsNull(g.EffectEngine.ResolveDamageRedirect(blocker));
            Assert.IsNull(g.EffectEngine.ResolveDamageRedirect(far));
            BecomeGoblin(g, statue);
            Assert.AreEqual(guardian, g.EffectEngine.ResolveDamageRedirect(statue));
            guardian.CurrentDefense = 5;
            g.CardManager.DealDamageToInstance(statue, 1);
            Assert.AreEqual(1, guardian.Damage);
            Assert.AreEqual(0, statue.Damage);
            Assert.AreEqual(CardZone.AreaZone, statue.CurrentZone);
            statue.Grant("Keyword", "灵体", 1);
            Assert.IsNull(g.EffectEngine.ResolveDamageRedirect(statue));
        }

        private static CardInstance Family(GameInitializer g)
        {
            var template = Godot.ResourceLoader.Load<CouncilCardData>(
                "res://Cards/Data/CouncilCards/JC/MSJC012_aifuluodejiazu.tres");
            var council = g.CardManager.CreateCardInstance(template, 1);
            g.ZoneManager.MoveToCouncil(council, 1);
            return council;
        }

        [Scenario("SCN-JC-DEC12-D01")]
        public void TestMSJC012_庄园替换人类即时撤销且保留其他来源()
        {
            var g = BtFixture.Game();
            var council = Family(g);
            var cheap = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC056_diqujingyuan"));
            var attached = Attach(g, Child);
            attached.Grant("SubCategory", "人类", 1);
            Assert.IsTrue(attached.HasSubCategory("奴仆"), "地区附属当前为两费本方人类角色");
            Assert.IsTrue(cheap.HasSubCategory("奴仆") && cheap.EffectiveSubCategories.Contains("奴仆"));
            cheap.SetCovert(true);
            Assert.IsFalse(cheap.HasSubCategory("奴仆"));
            cheap.SetCovert(false);
            Assert.IsTrue(cheap.HasSubCategory("奴仆"));
            g.ZoneManager.ChangeController(cheap, 2);
            Assert.IsFalse(cheap.HasSubCategory("奴仆"));
            g.ZoneManager.ChangeController(cheap, 1);
            Assert.IsTrue(cheap.HasSubCategory("奴仆"));
            var estate = BtFixture.Hand(g, "XQ015_aifuluodezhuangyuan");
            g.ZoneManager.AttachAndRegister(estate, council);
            Assert.IsTrue(cheap.HasSubCategory("吸血鬼") && !cheap.HasSubCategory("人类"));
            Assert.IsFalse(cheap.HasSubCategory("奴仆") || cheap.EffectiveSubCategories.Contains("奴仆"));
            g.ZoneManager.MoveToGraveyard(estate, 1);
            Assert.IsTrue(cheap.HasSubCategory("奴仆") && cheap.HasSubCategory("人类"));
            var dying = JzWmFixture.Field(g, JzWmFixture.Probe("jc012-death", "人类"));
            Assert.IsTrue(g.CardManager.ResolveDeath(dying, CardManager.DeathCause.Sacrifice));
            Assert.IsTrue(dying.HadSubCategoryAtDeath("奴仆") && !dying.HasSubCategory("奴仆"));
            attached.Grant("SubCategory", "奴仆", 1);
            g.ZoneManager.MoveToHand(council, 1);
            Assert.IsFalse(cheap.HasSubCategory("奴仆"));
            Assert.IsTrue(attached.HasSubCategory("奴仆"), "撤回秘社授予时保留独立来源");
        }

        [Scenario("SCN-JC-DEC12-D02")]
        public void TestMSJC012_两项均横置三个不同本方正面角色且含合格附属()
        {
            foreach (int index in new[] { 0, 1 })
            {
                var g = BtFixture.Game();
                var council = Family(g);
                var effect = council.CouncilTemplate.ActivationOptions[index].EffectDataList[0];
                var category = index == 0 ? "奴仆" : "吸血鬼";
                var first = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC056_diqujingyuan"));
                JzWmFixture.Settle(g);
                BtFixture.Action(g);
                if (index == 1)
                    g.ZoneManager.AttachAndRegister(BtFixture.Hand(g, "XQ015_aifuluodezhuangyuan"), council);
                var second = JzWmFixture.Field(g, JzWmFixture.Probe("jc012-second", category));
                var attached = Attach(g, Child);
                attached.Grant("SubCategory", category, 1);
                var hidden = JzWmFixture.Field(g, JzWmFixture.Probe("jc012-hidden", category));
                hidden.SetCovert(true);
                var tapped = JzWmFixture.Field(g, JzWmFixture.Probe("jc012-tapped", category));
                tapped.SetTapped(true);
                var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("jc012-enemy", category), 2);
                var plain = Attach(g, "XG028_weijinpinlinshishourongsuo");
                plain.Grant("SubCategory", category, 1);
                var candidates = g.EffectEngine.GetCardCostCandidates(council, effect.CardCost);
                Assert.AreEqual(3, candidates.Count);
                Assert.IsTrue(candidates.Contains(attached) && candidates.Contains(first) && candidates.Contains(second));
                int mana = g.PlayerManager.GetAvailableMana(1);
                int target = index == 0 ? -1 : 2;
                Assert.IsFalse(g.EffectEngine.ActivateAbility(council, effect, null, target, null, null, null, null,
                    new List<string> { first.UID, second.UID, first.UID }));
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(council.IsTapped || first.IsTapped || second.IsTapped);
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                var activation = g.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, effect.EffectId, null, target);
                var request = gateway.PendingRequestAt(0);
                Assert.IsNotNull(request);
                Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, request.RequestKind);
                Assert.AreEqual(3, request.MultiMinCards);
                Assert.AreEqual(3, request.MultiMaxCards);
                Assert.IsTrue(request.OptionUids.ToHashSet().SetEquals(new[] { attached.UID, first.UID, second.UID }));
                gateway.AnswerManyAt(0, first.UID, second.UID, attached.UID);
                Assert.IsTrue(activation.IsCompleted && activation.Result);
                Assert.IsTrue(first.IsTapped && second.IsTapped && attached.IsTapped && council.IsTapped);
                Assert.IsFalse(hidden.IsTapped || enemy.IsTapped || plain.IsTapped);
                BtFixture.AssertStacked(g, council);
            }
        }
    }
}
