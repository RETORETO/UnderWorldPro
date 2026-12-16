using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 补齐旧用例中直接 ResolveEffect、来源区不同或只有入栈检查的分支。
    public sealed class BotEffectWitnessTests : TestRunner
    {
        private static PlayerCardData Card(string id) => ChoiceSpecTextSource.LoadByCardId(id);
        private static GameInitializer Table()
        {
            var g = BtFixture.Game();
            g.PlayerManager.GrantTemporaryMana(1, 20);
            Asset(g, 1, CardColor.White, MagicDomain.Mind);
            Asset(g, 1, CardColor.White, MagicDomain.Mind);
            return g;
        }

        private static CardInstance Hand(GameInitializer g, string code)
        {
            var c = g.CardManager.CreateCardInstance(Card(code), 1);
            g.ZoneManager.MoveToHand(c, 1);
            return c;
        }

        private static CardInstance Cast(GameInitializer g, string id, string area = null, CardInstance target = null)
        {
            var c = Hand(g, id);
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, area, target?.UID), g.TurnManager.LastPlayDenyReason);
            BtFixture.AssertStacked(g, c);
            Settle(g);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            return c;
        }

        public void TestJC047_JC050_JC056_同区空场与有效对象()
        {
            foreach (var id in new[] { "JC047", "JC050", "JC056" })
            foreach (bool local in new[] { false, true })
            {
                var g = Table();
                var face = Field(g, Probe("unit"), 2, local ? 0 : 1);
                var hidden = Field(g, Probe("hidden"), 1, local ? 0 : 1);
                hidden.SetCovert(true);
                var remote = Field(g, Probe("remote"), 2, 1);
                int hp = face.Damage;
                var c = Cast(g, id, Area(g));
                var zone = local && id == "JC050" ? CardZone.Graveyard : CardZone.AreaZone;
                Assert.AreEqual(zone, face.CurrentZone, id);
                Assert.AreEqual(zone, hidden.CurrentZone, id);
                Assert.AreEqual(hp + (local && id == "JC047" ? 1 : 0), face.Damage, id);
                Assert.AreEqual(0, hidden.Damage, id);
                Assert.AreEqual(local && id == "JC056", hidden.IsTapped, id);
                Assert.IsFalse(face.IsTapped || remote.IsTapped);
                Assert.AreEqual(CardZone.AreaZone, remote.CurrentZone);
                Assert.AreEqual(0, remote.Damage);
                Assert.AreEqual(id == "JC056" ? CardZone.AreaZone : CardZone.Graveyard, c.CurrentZone);
            }
        }

        public void TestJC007_JC051_同源检索入手与结附()
        {
            foreach (bool emblem in new[] { false, true })
            {
                var g = Table();
                var match = g.CardManager.CreateCardInstance(Card(emblem ? "JC012" : "BQ009"), 1);
                g.TurnManager.ReturnCardToDeck(match, 1, true);
                TestGateway.Install(g, new AutoAnswerGateway { PreferUid = match.UID });
                if (emblem)
                {
                    var c = Hand(g, "JC051");
                    Assert.IsTrue(g.PlayerActionService.DeployCovert(1, c.UID, Area(g)));
                    Settle(g);
                    Assert.AreEqual(CardZone.Deck, match.CurrentZone);
                    BtFixture.Action(g);
                    Assert.IsTrue(g.PlayerActionService.RevealCovert(1, c.UID));
                    Settle(g);
                    Assert.IsFalse(c.IsCovert);
                    Assert.AreEqual(CardZone.AttachedZone, match.CurrentZone);
                    Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 1), match.AttachedTo);
                }
                else
                {
                    Cast(g, "JC007", Area(g));
                    Assert.AreEqual(CardZone.Hand, match.CurrentZone);
                }
                Assert.IsFalse(g.TurnManager.GetDeckOf(1).Contains(match));
            }
        }

        public void TestWM086_手牌打出装备复归与宿主缺席()
        {
            foreach (bool present in new[] { false, true })
            {
                var g = Table();
                var host = present ? Field(g, Probe("host")) : null;
                var gear = BtFixture.Grave(g, Card("CQ015"));
                var c = Cast(g, "WM086", target: gear);
                Assert.AreEqual(CardZone.Graveyard, c.CurrentZone);
                Assert.AreEqual(present ? CardZone.AttachedZone : CardZone.Graveyard, gear.CurrentZone);
                Assert.AreEqual(host, gear.AttachedTo);
            }
        }

        public void TestLC020_进场实选有伤与无伤()
        {
            foreach (int trauma in new[] { 0, 2 })
            {
                var g = Table();
                var chosen = Field(g, Probe("chosen"));
                var other = Field(g, Probe("other"));
                if (trauma > 0) g.CardManager.DealDamageToInstance(chosen, trauma, isTrauma: true);
                g.CardManager.DealDamageToInstance(other, 1, isTrauma: true);
                Assert.AreEqual(trauma, chosen.Trauma);
                TestGateway.Install(g, new AutoAnswerGateway { PreferUid = chosen.UID });
                Cast(g, "LC020", Area(g));
                Assert.AreEqual(0, chosen.Trauma);
                Assert.AreEqual(1, other.Trauma);
            }
        }

        public void TestXQ026_合法命名后暗藏不触发现身消耗()
        {
            var g = Table();
            var role = Card("JC031");
            TestGateway.Install(g, new AutoAnswerGateway { CardNameAnswer = role.CardName });
            var warrant = Cast(g, "XQ026", target: CouncilMarks.GetCouncil(g.ZoneManager, 1));
            Assert.AreEqual(role.CardName, warrant.NamedCardName);
            var unit = Hand(g, "JC031");
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, unit.UID, Area(g)));
            Settle(g);
            Assert.IsTrue(unit.IsCovert);
            Assert.AreEqual(CardZone.AttachedZone, warrant.CurrentZone);
            Assert.IsTrue(g.CardManager.RevealCard(unit));
            BtFixture.AssertStacked(g, warrant);
            Settle(g);
            Assert.AreEqual(CardZone.Graveyard, warrant.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, unit.CurrentZone);
        }

        public void TestJZ037_手牌实付清场与空场均毁灭()
        {
            foreach (bool populated in new[] { false, true })
            {
                var g = Table();
                var units = new System.Collections.Generic.List<CardInstance>();
                if (populated)
                {
                    units.Add(Field(g, Probe("unit")));
                    var covert = Field(g, Probe("hidden"), 2, 1);
                    covert.SetCovert(true);
                    units.Add(covert);
                    var attachment = g.CardManager.CreateCardInstance(Card("JZ072"), 2);
                    g.ZoneManager.AttachAndRegister(attachment, null, Area(g, 1));
                    attachment.SetCovert(true);
                    units.Add(attachment);
                }
                var areas = g.AreaManager.GetOrderedAreaUids().ToArray();
                Assert.IsTrue(areas.Length == 2 && !areas.Any(g.AreaManager.IsAreaDestroyed));
                int mana = g.PlayerManager.GetAvailableMana(1);
                var spell = Cast(g, "JZ037");
                Assert.AreEqual(mana - 9, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.IsTrue(units.All(c => c.CurrentZone == CardZone.Graveyard));
                Assert.IsTrue(areas.All(g.AreaManager.IsAreaDestroyed));
            }
        }
    }
}
