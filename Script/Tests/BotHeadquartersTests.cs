using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 同样的来源与代价分别经过普通墓地及真实建立的总部。检查结算前的物理区，防止把
    // 先在普通墓地收集、再随 BQ095 迁移的能力算作总部区入口。
    public sealed class BotHeadquartersTests : TestRunner
    {
        private static PlayerCardData Card(string id) => ChoiceSpecTextSource.LoadByCardId(id);

        private static void Compare(System.Action<GameInitializer, CardZone> test)
        {
            foreach (var zone in new[] { CardZone.Graveyard, CardZone.HeadquartersZone })
            {
                var g = BtFixture.Game();
                if (zone == CardZone.HeadquartersZone) BqHeadquartersTests.BuildHeadquarters(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 8);
                Assert.AreEqual(zone == CardZone.HeadquartersZone, g.ZoneManager.HasHeadquarters(1));
                Assert.IsFalse(g.ZoneManager.HasHeadquarters(2));
                test(g, zone);
                Assert.IsTrue(g.StackManager.IsEmpty);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        private static void Finish(GameInitializer g, CardInstance source, CardZone zone)
        {
            Assert.AreEqual(zone, source.CurrentZone, source.PlayerTemplate.UID);
            BtFixture.AssertStacked(g, source);
            Settle(g);
        }

        private static EffectData Action(GameInitializer g, CardInstance c, string effect)
        {
            var options = ActivateEligibility.GetEligibleAbilities(1, g.TurnManager, g.PlayerManager, g.CardManager);
            Assert.IsTrue(options.Any(p => p.Item1 == c && p.Item2?.EffectId == effect), effect);
            return BtFixture.Effect(c, effect);
        }

        private static CardInstance Discard(GameInitializer g, string id, int cause = 1)
        {
            var c = g.CardManager.CreateCardInstance(Card(id), 1);
            g.ZoneManager.MoveToHand(c, 1);
            Assert.AreEqual(1, g.TurnManager.DiscardCards(1, new[] { c }, causePlayerId: cause, byEffect: true));
            return c;
        }

        public void TestBH013_弃置后从原区结附() => Compare((g, zone) =>
        {
            var host = Field(g, Probe("host"));
            var c = Discard(g, "BH013");
            Finish(g, c, zone);
            Assert.AreEqual(host, c.AttachedTo);
            Assert.AreEqual(22, host.CurrentDefense);
        });

        public void TestBH039_入墓放势力() => Compare((g, zone) =>
        {
            if (zone == CardZone.Graveyard)
            {
                var lab = g.CardManager.CreateCardInstance(Card("BQ075"), 1);
                g.ZoneManager.AttachAndRegister(lab, null, Area(g));
            }
            var area = Area(g, 1);
            int before = g.AreaManager.GetPowerMark(area, 1);
            var gate = TestGateway.InstallAny(g, new PendingGateway());
            var c = Discard(g, "BH039");
            Assert.AreEqual(1, gate.PendingCount);
            gate.AnswerAt(0, area);
            Finish(g, c, zone);
            Assert.AreEqual(before + 1, g.AreaManager.GetPowerMark(area, 1));
        });

        public void TestBQ075_仅对手弃置结附地区一() => Compare((g, zone) =>
        {
            var own = Discard(g, "BQ075");
            Assert.IsTrue(g.StackManager.IsEmpty);
            var c = Discard(g, "BQ075", 2);
            Finish(g, c, zone);
            Assert.AreEqual(zone, own.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, c.CurrentZone);
            Assert.AreEqual(Area(g), c.ZoneDetailId);
        });

        private static void Water(GameInitializer g)
        {
            for (int i = 0; i < 2; i++)
            {
                var c = g.AreaManager.GetAreaInstance(Area(g, i));
                var t = (AreaCardData)c.AreaTemplate.Duplicate();
                t.SubCategories = new Godot.Collections.Array<string>(c.AreaTemplate.SubCategories);
                t.SubCategories.Remove("水域");
                if (i == 1) t.SubCategories.Add("水域");
                Assert.IsTrue(c.ApplyTransform(t));
            }
        }

        public void TestBQ077_牌库入墓后进入水域() => Compare((g, zone) =>
        {
            Water(g);
            var other = Discard(g, "BQ077");
            Assert.IsTrue(g.StackManager.IsEmpty);
            var c = g.CardManager.CreateCardInstance(Card("BQ077"), 1);
            g.ZoneManager.MoveToDeckTop(c, 1);
            g.CardManager.MoveCardToGraveyard(c, GraveyardEntryCause.Effect);
            Finish(g, c, zone);
            Assert.AreEqual(zone, other.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(Area(g, 1), c.ZoneDetailId);
        });

        public void TestBQ097_实付法师封印后抓牌() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("BQ097"));
            var mage = Field(g, Probe("mage", "法师"));
            var e = Action(g, c, "BQ097_4_GraveyardActionTapMageSealSelfDraw");
            int hand = g.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, null, -1, null, null, null, null, new() { mage.UID }));
            Assert.IsTrue(mage.IsTapped);
            Finish(g, c, zone);
            Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 1), c.SealedBy);
            Assert.AreEqual(hand + 1, g.TurnManager.GetHandOf(1).Count);
        });

        public void TestCQ027_三个祭品按原区入墓后回场() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("CQ027"));
            var costs = Enumerable.Range(0, 3).Select(i => Field(g, Probe("cost" + i))).ToArray();
            var e = Action(g, c, "CQ027_5_GraveyardActionSacrificeThree");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, null, -1, null, Area(g, 1),
                null, null, null, null, -1, costs.Select(x => x.UID).ToList()));
            Assert.IsTrue(costs.All(x => x.CurrentZone == zone));
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(Area(g, 1), c.ZoneDetailId);
        });

        public void TestCQ031_隐秘对抗胜利后回场() => Compare((g, zone) =>
        {
            for (int i = 0; i < 2; i++) Field(g, Probe("host" + i), 2, i);
            var c = BtFixture.Grave(g, Card("CQ031"));
            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty);
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.IsTrue(g.AreaManager.GetOrderedAreaUids().Contains(c.ZoneDetailId));
        });

        public void TestJZ007_闪烁后收藏抓二() => Compare((g, zone) =>
        {
            var host = Field(g, Probe("host"));
            var c = g.CardManager.CreateCardInstance(Card("JZ007"), 1);
            g.ZoneManager.AttachAndRegister(c, host);
            int hand = g.TurnManager.GetHandOf(1).Count;
            var spell = g.CardManager.CreateCardInstance(Card("JZ005"), 1);
            g.EffectEngine.ResolveEffect(spell.PlayerTemplate.EffectDataList.Single(e =>
                e.Timing == EffectTiming.OnSorceryCast), spell, host);
            Finish(g, c, zone);
            Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 1), c.AttachedTo);
            Assert.AreEqual(hand + 2, g.TurnManager.GetHandOf(1).Count);
        });

        public void TestJZ051_封印三张无名尸回场() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("JZ051"));
            var costs = Enumerable.Range(0, 3).Select(_ => BtFixture.Grave(g, Card("XQ046"))).ToArray();
            Assert.IsTrue(costs.All(x => x.CurrentZone == zone));
            var e = Action(g, c, "JZ051_2_SealThreeCorpsesToReturn");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, null, -1, null, Area(g, 1), null, null,
                costs.Select(x => x.UID).ToList()));
            Assert.IsTrue(costs.All(x => x.SealedBy == CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(Area(g, 1), c.ZoneDetailId);
        });

        public void TestJZ066_入墓后封印于水域() => Compare((g, zone) =>
        {
            Water(g);
            var c = Discard(g, "JZ066");
            Finish(g, c, zone);
            Assert.AreEqual(g.AreaManager.GetAreaInstance(Area(g, 1)), c.SealedBy);
        });

        public void TestLC026_横置无知路人回手() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("LC026"));
            var walker = Field(g, Card("JC125"));
            int mana = g.PlayerManager.GetAvailableMana(1);
            var e = Action(g, c, "LC026_3_GraveyardActionReturnToHand");
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(c, e, null));
            Assert.IsTrue(walker.IsTapped);
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.Hand, c.CurrentZone);
        });

        public void TestWM010_仅本方隐秘对抗胜利回手() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("WM010"));
            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty);
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.Hand, c.CurrentZone);
        });

        public void TestWM071_被夺控仍洗回拥有者牌库() => Compare((g, zone) =>
        {
            var c = Field(g, Card("WM071"));
            g.ZoneManager.ChangeController(c, 2);
            Assert.IsTrue(g.CardManager.DestroyInstance(c, 2));
            Finish(g, c, zone);
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).Contains(c));
            Assert.IsFalse(g.TurnManager.GetDeckOf(2).Contains(c));
        });

        public void TestWM081_横置枯井回到枯井地区() => Compare((g, zone) =>
        {
            var well = g.CardManager.CreateCardInstance(Card("WM098"), 1);
            g.ZoneManager.AttachAndRegister(well, null, Area(g, 1));
            var c = BtFixture.Grave(g, Card("WM081"));
            var e = Action(g, c, "WM081_2_GraveyardActionUnsealByWell");
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, null));
            Assert.IsTrue(well.IsTapped);
            Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(well.ZoneDetailId, c.ZoneDetailId);
        });

        public void TestXG022_仅有本方隐秘才封印() => Compare((g, zone) =>
        {
            var host = Field(g, Probe("host"), 2);
            var other = Discard(g, "XG022");
            Assert.IsTrue(g.StackManager.IsEmpty);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var c = Discard(g, "XG022");
            Finish(g, c, zone);
            Assert.AreEqual(zone, other.CurrentZone);
            Assert.AreEqual(host, c.SealedBy);
        });

        public void TestXG027_敌方死亡付费暗藏进场() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("XG027"));
            var enemy = Field(g, Probe("enemy"), 2, 1);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.CardManager.DestroyInstance(enemy, 1));
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.IsTrue(c.IsCovert);
            Assert.AreEqual(Area(g, 1), c.ZoneDetailId);
        });

        public void TestXQ010_对手令弃置后到地区一() => Compare((g, zone) =>
        {
            var c = Discard(g, "XQ010", 2);
            Finish(g, c, zone);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(Area(g), c.ZoneDetailId);
        });

        public void TestXQ034_实付费用抓一() => Compare((g, zone) =>
        {
            TestGateway.Install(g, new AutoAnswerGateway { ForceChoiceFirst = true });
            int mana = g.PlayerManager.GetAvailableMana(1), hand = g.TurnManager.GetHandOf(1).Count;
            var c = Discard(g, "XQ034");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            Finish(g, c, zone);
            Assert.AreEqual(hand + 1, g.TurnManager.GetHandOf(1).Count);
        });

        public void TestXQ035_封印另一角色横置进场() => Compare((g, zone) =>
        {
            var c = BtFixture.Grave(g, Card("XQ035"));
            var cost = BtFixture.Grave(g, Probe("cost"));
            var e = Action(g, c, "XQ035_2_GraveyardActionSealThenReturn");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, null, -1, null, null, null, null, new() { cost.UID }));
            Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 1), cost.SealedBy);
            Finish(g, c, zone);
            Assert.IsTrue(c.IsTapped);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            Assert.AreEqual(Area(g), c.ZoneDetailId);
        });
    }
}
