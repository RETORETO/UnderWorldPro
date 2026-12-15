using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotCombinationTests : TestRunner
    {
        private static CardInstance Unit(GameInitializer g, string code, int seat = 1, int index = 0)
            => Field(g, ChoiceSpecTextSource.LoadByCardId(code), seat, index);

        private static CardInstance Cast(GameInitializer g, string code, string area = null, CardInstance host = null)
        {
            BtFixture.Action(g);
            var card = BtFixture.Hand(g, ChoiceSpecTextSource.LoadByCardId(code).UID);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, area, host?.UID), code + " 声明");
            BtFixture.AssertStacked(g, card);
            Settle(g);
            return card;
        }

        [Scenario("SCN-BOT-PAIR-JZ073-BH016")]
        public void TestPair_JZ073_BH016()
        {
            var g = BtFixture.Game();
            string area = Area(g);
            g.AreaManager.AddPowerMark(area, 1, 3);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 1);
            var local = Unit(g, "BH016", 2);
            var far = Unit(g, "BH016", 2, 1);
            Settle(g);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(local, 1), "原有屏障");
            var source = Cast(g, "JZ073", area);
            Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone, "道祖神手牌打出应结附地区");
            Assert.IsTrue(CardManager.IsDualCategoryAreaAttachment(source), "同时属于附属与角色");
            Assert.AreEqual(3, source.CurrentDefense, "防御取自本区标志");
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, BtFixture.Effect(source, "JZ073_3_DenyBarrier"), null), "可横置发动");
            Settle(g);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(local, 1), "本区失去屏障");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(far, 1), "相邻地区保留屏障");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(local, 1), "回合结束恢复屏障");
        }

        [Scenario("SCN-BOT-DUALENTRY")]
        public void TestDualEntry()
        {
            var g = BtFixture.Game();
            var child = Cast(g, "JZ072", Area(g));
            Assert.IsTrue(CardManager.IsDualCategoryAreaAttachment(child), "童子手牌打出应结附地区");
            var charm = Cast(g, "JC121", Area(g, 1));
            Assert.AreEqual(CardZone.AreaZone, charm.CurrentZone, "空鸣御守无宿主时仍为地区角色");
        }
    }
}
