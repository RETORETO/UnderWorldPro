using System.Collections.Generic;
using System.Linq;
using Script.Game.Entities;

namespace Script.Tests
{
    public class BtOptionalPayTests : TestRunner
    {
        [Scenario("SCN-XQ034-ADMISSION-07A4C0DB4C")]
        public void TestT04_拒绝支付不入堆栈不扣费不抓牌()
        {
            var g = BtFixture.Game();
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { ForceChoiceFirst = false });
            var source = BtFixture.Hand(g, "XQ034_linggan");
            int mana = g.PlayerManager.GetAvailableMana(1);
            int deck = g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count;
            g.TurnManager.DiscardCards(1, new List<CardInstance> { source });
            Assert.IsFalse(g.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "XQ034_2_DrawOnDiscardFromHand"), "拒绝支付不能先把抓牌触发压栈");
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "入栈前必须询问是否支付");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒付不扣费");
            Assert.AreEqual(deck, g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count, "拒付不抓牌");
        }

        /// <summary>P02 验收：接受支付 ⇒ 扣 1 点、入栈、结算抓 1 张。</summary>
        [Scenario("SCN-XQ034-ADMISSION-496D00B1AE")]
        public void TestT04_接受支付扣一抓一()
        {
            var g = BtFixture.Game();
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { ForceChoiceFirst = true });
            var source = BtFixture.Hand(g, "XQ034_linggan");
            int mana = g.PlayerManager.GetAvailableMana(1);
            int deck = g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count;
            g.TurnManager.DiscardCards(1, new List<CardInstance> { source });

            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "入栈前询问一次");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1), "接受支付 ⇒ 扣 1 点（入栈前）");
            Assert.IsTrue(g.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "XQ034_2_DrawOnDiscardFromHand"),
                "支付成功 ⇒ 该触发正常入栈");
            JzWmFixture.Settle(g);
            Assert.AreEqual(deck - 1, g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count, "结算抓一张");
        }

        /// <summary>
        /// P02 验收：余额不足 ⇒ **不询问**、不入栈、不扣费、不抓牌（`CanPayOptionalTriggerCost` 前置门禁）。
        /// </summary>
        [Scenario("SCN-XQ034-ADMISSION-4EEA86416F")]
        public void TestT04_余额不足不入栈不扣费()
        {
            var g = BtFixture.Game();
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { ForceChoiceFirst = true });
            int all = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerManager.SpendMana(1, all), "前置：把手里的费用花光");
            Assert.AreEqual(0, g.PlayerManager.GetAvailableMana(1), "前置：可用费用 0");

            var source = BtFixture.Hand(g, "XQ034_linggan");
            int deck = g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count;
            g.TurnManager.DiscardCards(1, new List<CardInstance> { source });

            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "付不起 ⇒ 不弹窗");
            Assert.IsFalse(g.StackManager.Entries.Any(), "付不起 ⇒ 不入栈");
            Assert.AreEqual(0, g.PlayerManager.GetAvailableMana(1), "付不起 ⇒ 不扣费（也不能变成负数）");
            JzWmFixture.Settle(g);
            Assert.AreEqual(deck, g.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).Count, "不抓牌");
        }
    }
}
