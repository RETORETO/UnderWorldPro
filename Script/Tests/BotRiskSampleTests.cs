using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 原回执中的同名动作、来源自身离栈和延迟消费不能单独证明目标受到了效果。
    public sealed class BotRiskSampleTests : TestRunner
    {
        private static CardInstance Hand(GameInitializer g, string code)
        {
            var card = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(code), 1);
            g.ZoneManager.MoveToHand(card, 1);
            return card;
        }

        private static void Finish(GameInitializer g, CardInstance source)
        {
            BtFixture.AssertStacked(g, source);
            Settle(g);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        public void TestCQ028_重复选降防分别锁定且不追换版目标()
        {
            foreach (bool replace in new[] { false, true })
            {
                var g = BtFixture.Game();
                var first = Field(g, Probe("first"), 2);
                var second = Field(g, Probe("second"), 2, 1);
                var spell = Hand(g, "CQ028");
                StackModePick Pick(CardInstance c) => new StackModePick
                {
                    ModeIndex = 2, Choices = new List<TargetChoice> { TargetChoice.Card(c.UID) }
                };
                var picks = new[] { Pick(first), Pick(second) };
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, modePicks: picks),
                    g.TurnManager.LastPlayDenyReason);
                int chosen = first.VersionId;
                if (replace)
                {
                    g.CardManager.MoveCardToGraveyard(first);
                    g.ZoneManager.MoveToArea(first, Area(g), 2);
                    Assert.IsTrue(first.VersionId != chosen);
                }
                else picks[1].Choices.Clear();
                Finish(g, spell);
                Assert.AreEqual(replace ? 20 : 19, first.CurrentDefense, "第一项不得追到回场的新版本");
                Assert.AreEqual(19, second.CurrentDefense, "第二项独立结算，调用方复用列表不影响已锁定的目标");
                g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
                Assert.AreEqual(20, first.CurrentDefense);
                Assert.AreEqual(20, second.CurrentDefense);
            }
        }

        public void TestCQ028_数量不符缺目标和过期版本均不扣费()
        {
            var g = BtFixture.Game();
            var victim = Field(g, Probe("victim"), 2);
            var spell = Hand(g, "CQ028");
            int mana = g.PlayerManager.GetAvailableMana(1);
            var draw = new StackModePick { ModeIndex = 3 };
            var debuff = new StackModePick { ModeIndex = 2 };
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, modeIndex: 3));
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, modePicks: new[] { draw }));
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, modePicks: new[] { draw, draw, draw }));
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, modePicks: new[] { draw, debuff }));
            debuff.Choices.Add(TargetChoice.Card(victim.UID));
            debuff.SelectedCardVersions = new List<int> { victim.VersionId };
            g.CardManager.MoveCardToGraveyard(victim);
            g.ZoneManager.MoveToArea(victim, Area(g), 2);
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, modePicks: new[] { draw, debuff }));
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(g.StackManager.IsEmpty && !g.TurnManager.IsAtomicLocked);
            debuff.SelectedCardVersions[0] = victim.VersionId;
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, modePicks: new[] { draw, debuff }),
                g.TurnManager.LastPlayDenyReason);
            Assert.AreEqual(3, g.StackManager.Top.ModePicks[0].ModeIndex, "定额多选保持声明顺序");
            Finish(g, spell);
            Assert.AreEqual(19, victim.CurrentDefense);
        }

        public void TestJC069_同区与跨区锁定目标均只授予一次()
        {
            foreach (int area in new[] { 0, 1 })
            {
                var g = BtFixture.Game();
                var dog = Field(g, ChoiceSpecTextSource.LoadByCardId("JC069"));
                var target = Field(g, Probe("locked"), 2, area);
                var ability = BtFixture.Effect(dog, "JC069_2_MoveToLockedThenGainDarkEye");
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(g.PlayerActionService.ActivateAbility(dog, ability, target));
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                g.CardManager.AddCounter(target, "锁定标志");
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(dog, ability, target));
                Finish(g, dog);
                Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(Area(g, area), dog.ZoneDetailId);
                Assert.AreEqual(1, dog.GetAttribute("调查"));
                BtFixture.Action(g);
                Assert.IsFalse(g.PlayerActionService.ActivateAbility(dog, ability, target));
                g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
                Assert.AreEqual(0, dog.GetAttribute("调查"));
            }
        }

        public void TestJC078_实付打出后只防目标伤害且到期()
        {
            var g = BtFixture.Game();
            var one = Field(g, Probe("protected"));
            var other = Field(g, Probe("other"));
            var shield = Hand(g, "JC078");
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, shield.UID, null, one.UID), g.TurnManager.LastPlayDenyReason);
            Finish(g, shield);
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            g.CardManager.DealDamageToInstance(one, 2);
            g.CardManager.DealDamageToInstance(other, 2);
            Assert.AreEqual(0, one.Damage);
            Assert.AreEqual(2, other.Damage);
            g.CardManager.DealDamageToInstance(one, 1, isTrauma: true);
            Assert.AreEqual(1, one.Trauma);
            int before = one.Damage;
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            g.CardManager.DealDamageToInstance(one, 2);
            Assert.AreEqual(before + 2, one.Damage);
        }

        public void TestJC115_实卡产费不入栈且同一步骤可用()
        {
            var g = BtFixture.Game();
            var fund = Hand(g, "JC115");
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            g.ZoneManager.AttachAndRegister(fund, council);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1));
            Assert.IsTrue(g.TurnManager.TryTapForTemporaryMana(1, fund.UID, out var reason), reason);
            Assert.IsTrue(fund.IsTapped && g.StackManager.IsEmpty);
            Assert.AreEqual(1, g.PlayerManager.GetTemporaryMana(1));
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1) - 1);
            Assert.IsFalse(g.TurnManager.TryTapForTemporaryMana(1, fund.UID, out _));
            var unit = Field(g, Probe("protected"));
            var shield = Hand(g, "JC078");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, shield.UID, null, unit.UID), g.TurnManager.LastPlayDenyReason);
            Finish(g, shield);
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1));
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
        }

        public void TestJC126_原库顶正面入资产后可产费()
        {
            var g = BtFixture.Game();
            var spell = Hand(g, "JC126");
            var top = g.TurnManager.GetDeckOf(1)[0];
            var next = g.TurnManager.GetDeckOf(1)[1];
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID), g.TurnManager.LastPlayDenyReason);
            Finish(g, spell);
            Assert.AreEqual(next, g.TurnManager.GetDeckOf(1)[0]);
            Assert.AreEqual(CardZone.AssetZone, top.CurrentZone);
            Assert.AreEqual(TargetKind.Asset, CardManager.MapInstanceToTargetKind(top));
            Assert.IsFalse(top.IsCovert || top.IsTapped);
            Assert.AreEqual(mana - 3 + 1, g.PlayerManager.GetAvailableMana(1));
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.TryTapForTemporaryMana(1, top.UID, out var reason), reason);
            Assert.IsTrue(top.IsTapped);
            Assert.AreEqual(1, g.PlayerManager.GetTemporaryMana(1));
        }

        public void TestXQ020_双槽搬移守恒并复检换版()
        {
            foreach (bool replace in new[] { false, true })
            {
                var g = BtFixture.Game();
                var from = Field(g, Probe("from"));
                var to = Field(g, Probe("to"), 1, 1);
                var enemy = Field(g, Probe("enemy"), 2);
                g.CardManager.AddCounter(from, "时间标志", 2);
                g.CardManager.AddCounter(from, "冥想标志");
                g.CardManager.AddCounter(to, "时间标志");
                var spell = Hand(g, "XQ020");
                bool Play(CardInstance dest) => g.TurnManager.PlayCard(1, spell.UID, multiChoices: new[]
                    { TargetChoice.Card(from.UID), TargetChoice.Card(dest.UID) });
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(Play(enemy));
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(Play(to), g.TurnManager.LastPlayDenyReason);
                if (replace)
                {
                    g.CardManager.MoveCardToGraveyard(to);
                    g.ZoneManager.MoveToArea(to, Area(g, 1), 1);
                }
                int old = to.Counters.GetValueOrDefault("时间标志");
                Finish(g, spell);
                Assert.AreEqual(replace ? 2 : 0, from.Counters.GetValueOrDefault("时间标志"));
                Assert.AreEqual(replace ? 1 : 0, from.Counters.GetValueOrDefault("冥想标志"));
                Assert.AreEqual(old + (replace ? 0 : 2), to.Counters.GetValueOrDefault("时间标志"));
                Assert.AreEqual(replace ? 0 : 1, to.Counters.GetValueOrDefault("冥想标志"));
                Assert.AreEqual(0, enemy.Counters.Count);
            }
        }
    }
}
