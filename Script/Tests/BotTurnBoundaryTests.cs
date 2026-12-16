using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 从结束步骤进入真实恢复、换先手与重置。每次都先检查事件产生的值，再检查重算的幂等性。
    public sealed class BotTurnBoundaryTests : TestRunner
    {
        private static PlayerCardData Card(string code) => ChoiceSpecTextSource.LoadByCardId(code);

        private static void Drain(GameInitializer g)
        {
            g.TurnManager.FlushStagedTriggersIfIdle();
            Settle(g);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "不应遗留选择锁");
        }

        private static void Cross(GameInitializer g, System.Action onCleanup = null)
        {
            Drain(g);
            var tm = g.TurnManager;
            int before = tm.TurnCount, first = tm.FirstPlayerId;
            tm.EnterPhase(TurnManager.TurnPhase.EndCleanup);
            Drain(g);
            onCleanup?.Invoke();
            for (int i = 0; i < 12 && tm.TurnCount == before; i++)
            {
                tm.Pass(tm.PriorityPlayerId);
                Drain(g);
            }
            Assert.AreEqual(before + 1, tm.TurnCount, "回合应恰好推进一次");
            Assert.AreEqual(3 - first, tm.FirstPlayerId);
            Assert.IsTrue(g.StackManager.IsEmpty);
        }

        private static void Stable(GameInitializer g, System.Action check)
        {
            check();
            foreach (int seat in new[] { 1, 2, 1, 2 })
            {
                g.EffectEngine.ReevaluatePrereqs(seat);
                check();
            }
        }

        public void TestJZ021_同一宿主换先手自动失去和恢复屏障()
        {
            var g = BtFixture.Game();
            var host = Field(g, Probe("human", "人类"));
            Assert.IsFalse(host.HasKeyword("屏障"));
            var charm = g.CardManager.CreateCardInstance(Card("JZ021"), 1);
            g.ZoneManager.AttachAndRegister(charm, host);
            void Check(bool first)
            {
                Assert.AreEqual(first, g.PlayerManager.IsFirstPlayer(1));
                Assert.AreEqual(host, charm.AttachedTo);
                Assert.IsTrue(host.HasSubCategory("仙灵"));
                Assert.AreEqual(first, host.HasKeyword("屏障"), "先手变化后应立即更新");
            }
            Stable(g, () => Check(true));
            Cross(g);
            Stable(g, () => Check(false));
            Cross(g);
            Stable(g, () => Check(true));
        }

        public void TestLocalGlobalDefense_BothRemovalOrdersAndMovement()
        {
            foreach (int seat in new[] { 1, 2 })
            foreach (bool localFirst in new[] { true, false })
            {
                var g = BtFixture.Game();
                var unit = Field(g, Card("JC076"), seat);
                var plain = Field(g, Probe("ally"), seat);
                var rival = Field(g, Card("JC076"), 3 - seat);
                int defense = unit.CurrentDefense;
                var local = Field(g, Card("JC059"), seat);
                var global = Field(g, Card("XG017"), seat, 1);
                void Expect(int near, int far, int other) => Stable(g, () =>
                {
                    Assert.AreEqual(defense + near + far, unit.CurrentDefense, "声望角色叠加");
                    Assert.AreEqual(20 + other, plain.CurrentDefense, "同区非声望");
                    Assert.AreEqual(defense, rival.CurrentDefense, "敌方角色");
                });
                Expect(1, 1, 1);
                Cross(g);
                Expect(1, 1, 1);
                Assert.IsTrue(g.CardManager.MoveCardToArea(unit, Area(g, 1)));
                Expect(0, 1, 1);
                Assert.IsTrue(g.CardManager.MoveCardToArea(unit, Area(g)));
                g.ZoneManager.MoveToHand(localFirst ? local : global, seat);
                Expect(localFirst ? 0 : 1, localFirst ? 1 : 0, localFirst ? 0 : 1);
                Cross(g);
                Expect(localFirst ? 0 : 1, localFirst ? 1 : 0, localFirst ? 0 : 1);
                g.ZoneManager.MoveToGraveyard(localFirst ? global : local, seat);
                Expect(0, 0, 0);
            }
        }

        public void TestJC060_TwoSourcesRecipientAndSourceReentry()
        {
            var g = BtFixture.Game();
            var target = Field(g, Card("JC075"));
            var excluded = Field(g, Card("JC042"));
            int printed = IconCountRule.CountOnCard(excluded, "黑刀");
            int n = IconCountRule.CountOnCard(target, "黑刀");
            void Check(int count) => Stable(g, () =>
            {
                Assert.AreEqual(n + count, IconCountRule.CountOnCard(target, "黑刀"));
                Assert.AreEqual(count > 0, target.HasMagicDomain(MagicDomain.Mind));
                Assert.AreEqual(printed, IconCountRule.CountOnCard(excluded, "黑刀"));
            });
            var first = Field(g, Card("JC060"));
            var next = Field(g, Card("JC060"), 1, 1);
            Check(2);
            Cross(g);
            Check(2);
            g.ZoneManager.MoveToHand(first, 1);
            Check(1);
            g.ZoneManager.MoveToArea(first, Area(g), 1);
            Check(2);
            g.ZoneManager.MoveToHand(target, 1);
            Check(0);
            Cross(g);
            g.ZoneManager.MoveToArea(target, Area(g), 1);
            Check(2);
            g.ZoneManager.MoveToHand(next, 1);
            Check(1);
            g.ZoneManager.MoveToHand(first, 1);
            Check(0);
        }

        public void TestBH008_BH014_PriorityAndTemporaryIcons()
        {
            var g = BtFixture.Game();
            var tracker = Field(g, Card("BH008"));
            var rival = Field(g, Card("BH008"), 2);
            var ink = g.CardManager.CreateCardInstance(Card("BH014"), 1);
            g.ZoneManager.AttachAndRegister(ink, tracker);
            var walker = Field(g, Probe("walker"), 2);
            int eyes = tracker.CurrentInvestigation;
            void Check(bool first, bool attached, int bonus) => Stable(g, () =>
            {
                Assert.AreEqual(first, tracker.HasActiveKeyword("机动"));
                Assert.AreEqual(!first, rival.HasActiveKeyword("机动"));
                Assert.AreEqual(first && attached, tracker.HasActiveKeyword("屏障"));
                Assert.AreEqual(eyes + bonus, tracker.CurrentInvestigation);
            });
            Check(true, true, 0);
            Assert.IsTrue(g.CardManager.MoveCardToArea(walker, Area(g, 1)));
            Drain(g);
            Check(true, true, 1);
            Cross(g, () => Check(true, true, 1));
            Check(false, true, 0);
            Cross(g);
            Check(true, true, 0);
            g.ZoneManager.MoveToGraveyard(ink, 1);
            Check(true, false, 0);
        }

        public void TestWM064_AttachmentAndGlobalRenownRemovedIndependently()
        {
            foreach (bool removeInk in new[] { true, false })
            {
                var g = BtFixture.Game();
                var human = Field(g, Card("JC125"));
                var ink = g.CardManager.CreateCardInstance(Card("WM064"), 1);
                int defense = human.CurrentDefense;
                var chief = Field(g, Card("XG017"), 1, 1);
                void Check(bool inked, bool active) => Stable(g, () =>
                {
                    Assert.AreEqual(inked, human.HasSubCategory("罪犯"));
                    Assert.AreEqual(inked, human.HasActiveKeyword("声望"));
                    Assert.AreEqual(defense + (inked ? 2 : 0) + (active && inked ? 1 : 0), human.CurrentDefense);
                });
                Check(false, true);
                g.ZoneManager.AttachAndRegister(ink, human);
                Check(true, true);
                Cross(g);
                Check(true, true);
                g.ZoneManager.MoveToHand(removeInk ? ink : chief, 1);
                Check(!removeInk, removeInk);
                Cross(g);
                Check(!removeInk, removeInk);
                g.ZoneManager.MoveToHand(removeInk ? chief : ink, 1);
                Check(false, false);
            }
        }

        public void TestXQ009_RevealUntilCleanupWithChangedVersionAndCounter()
        {
            foreach (string path in new[] { "same", "reenter", "counter" })
            {
                var g = BtFixture.Game();
                var unit = g.CardManager.CreateCardInstance(Card("JC125"), 1);
                unit.SetCovert(true);
                g.ZoneManager.MoveToArea(unit, Area(g), 1);
                var spell = BtFixture.Hand(g, Card("XQ009").UID);
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, null, unit.UID), g.TurnManager.LastPlayDenyReason);
                if (path == "counter") BtFixture.Response(g, Card("WM008").UID, spell);
                Drain(g);
                Assert.AreEqual(path == "counter", unit.IsCovert);
                if (path != "same")
                {
                    int ver = unit.VersionId;
                    g.ZoneManager.MoveToHand(unit, 1);
                    g.ZoneManager.MoveToArea(unit, Area(g), 1);
                    Assert.IsTrue(unit.VersionId > ver);
                    Assert.IsFalse(unit.IsCovert);
                }
                Cross(g, () => Assert.AreEqual(path == "same", unit.IsCovert, "只在原版本结束步骤潜伏"));
                Assert.AreEqual(path == "same", unit.IsCovert);
                if (unit.IsCovert)
                {
                    g.ZoneManager.MoveToHand(unit, 1);
                    g.ZoneManager.MoveToArea(unit, Area(g), 1);
                }
                Cross(g);
                Assert.IsFalse(unit.IsCovert, "延迟效果不得泄漏到下一回合");
            }
        }

        public void TestJC026_RenewableReductionAndTemporaryMana()
        {
            var g = BtFixture.Game();
            var engineer = Field(g, Card("JC026"));
            Drain(g);
            var equip = BtFixture.Hand(g, Card("JC020").UID);
            var ee = g.EffectEngine;
            int Reduction() => ee.GetCostModification(1, equip, equip.PlayerTemplate.CardName, "");
            Assert.AreEqual(1, Reduction());
            ee.ConsumeCostModification(1, equip, "");
            Assert.AreEqual(0, Reduction());
            ee.ApplyCostModification(1, 2, g.TurnManager.TurnCount, "子类别:装备", consumeOnce: true);
            Assert.AreEqual(2, Reduction());
            g.PlayerManager.GrantTemporaryMana(1, 3);
            Assert.AreEqual(3, g.PlayerManager.GetTemporaryMana(1));
            Cross(g);
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1));
            Assert.AreEqual(1, Reduction());
            g.ZoneManager.MoveToHand(engineer, 1);
            Assert.AreEqual(0, Reduction());
            Cross(g);
            Assert.AreEqual(0, Reduction());
        }
    }
}
