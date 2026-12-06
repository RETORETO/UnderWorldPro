using Script.Enums;

namespace Script.Tests
{
    public class BtPaymentCostReproTests : TestRunner
    {
        [Scenario("SCN-XQ032-ADMISSION-E9F299AD48")]
        public void TestT03_响应窗口前已扣标志并进入计分区()
        {
            var g = BtFixture.Game();
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ032_mianbikuxiu"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            source.AddCounter("冥想标志", 4);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "XQ032_2_RemoveFourToScoreAndDrawThree"), null), "真实能力发动");
            BtFixture.AssertStacked(g, source);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "发动结束，已经到正常响应边界");
            Assert.AreEqual(CardZone.ScoreZone, source.CurrentZone, "进入响应窗口前代价已把本卡置入计分区");
            Assert.AreEqual(0, source.Counters.TryGetValue("冥想标志", out int n) ? n : 0, "标志代价在入栈前支付");
        }

        [Scenario("SCN-XQ032-ADMISSION-5264438DAF")]
        public void TestT03_支付失败不半支付()
        {
            var g = BtFixture.Game();
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ032_mianbikuxiu"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            source.AddCounter("冥想标志", 3);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "XQ032_2_RemoveFourToScoreAndDrawThree"), null), "不足四个拒绝发动");
            Assert.AreEqual(3, source.Counters["冥想标志"], "失败不部分扣标志");
            Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone, "失败不移动本卡");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "失败不扣费用");
            Assert.IsTrue(g.StackManager.IsEmpty, "失败不入栈");
        }

        /// <summary>0–3 个标志一律拒绝，且不留任何副作用（不足 `至少 4`）。</summary>
        [Scenario("SCN-XQ032-ADMISSION-3B5D70F3E7")]
        public void TestT03_零到三个标志都拒绝发动()
        {
            for (int n = 0; n <= 3; n++)
            {
                var g = BtFixture.Game();
                var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ032_mianbikuxiu"), 1);
                g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
                if (n > 0) source.AddCounter("冥想标志", n);

                Assert.IsFalse(g.EffectEngine.ActivateAbility(source,
                        BtFixture.Effect(source, "XQ032_2_RemoveFourToScoreAndDrawThree"), null),
                    $"{n} 个标志 ⇒ 不得发动");
                Assert.AreEqual(n, source.Counters.TryGetValue("冥想标志", out int left) ? left : 0,
                    $"{n} 个标志：失败不扣标志");
                Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone, $"{n} 个标志：失败不移动");
                Assert.IsTrue(g.StackManager.IsEmpty, $"{n} 个标志：失败不入栈");
            }
        }

        /// <summary>**别的卡上的冥想标志不能代付**（`SelfOnly`：代价只数本卡自己）。</summary>
        [Scenario("SCN-XQ032-ADMISSION-9EAD18CAF1")]
        public void TestT03_其他卡的标志不能代付()
        {
            var g = BtFixture.Game();
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ032_mianbikuxiu"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            source.AddCounter("冥想标志", 3);
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("bt-meditation-other"));
            other.AddCounter("冥想标志", 5);

            Assert.IsFalse(g.EffectEngine.ActivateAbility(source,
                    BtFixture.Effect(source, "XQ032_2_RemoveFourToScoreAndDrawThree"), null),
                "本卡只有 3 个 ⇒ 别的卡的 5 个不能顶上");
            Assert.AreEqual(3, source.Counters["冥想标志"], "本卡标志不动");
            Assert.AreEqual(5, other.Counters["冥想标志"], "别的卡标志也不该被动");
            Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone, "本卡不动");
        }

        /// <summary>多于四个（6 个）同样合法：「至少四个」是下限，不是固定 4。</summary>
        [Scenario("SCN-XQ032-ADMISSION-BB0ECCEE69")]
        public void TestT03_多于四个也可发动且至少扣四下()
        {
            var g = BtFixture.Game();
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ032_mianbikuxiu"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            source.AddCounter("冥想标志", 6);
            int deck = g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;

            Assert.IsTrue(g.EffectEngine.ActivateAbility(source,
                BtFixture.Effect(source, "XQ032_2_RemoveFourToScoreAndDrawThree"), null), "6 个标志 ⇒ 可发动");
            int left = source.Counters.TryGetValue("冥想标志", out int n) ? n : 0;
            Assert.IsTrue(left <= 2, $"至少移除 4 个（6 个里最多剩 2，实际剩 {left}）");
            Assert.AreEqual(CardZone.ScoreZone, source.CurrentZone, "同一次代价里已进计分区");
            JzWmFixture.Settle(g);
            Assert.AreEqual(deck - 3, g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "结算抓三张");
        }
    }
}
