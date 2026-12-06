using System;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P05·T05 / 用户裁定 R01·2026-11-13】JC082 索亚之书·收藏：
    /// 卡文「本回合中，当你赢得**下一次**调查对抗时，你可以抓一张牌」。
    ///
    /// 规格（R01）：
    ///  · 无卡文外"每回合一次"——唯一限制是"横置＋支付2"这个代价（重置后可再次发动）；
    ///  · 每次发动被接受 ⇒ 登记**一次机会**；费用/横置失败 ⇒ **不登记**；
    ///  · 首次匹配（本方获胜）⇒ **询问前**消费，**选"否"也消费**；
    ///  · 未获胜 ⇒ 不消费（"下一次"还没到来）；回合重置 ⇒ 机会到期清空。
    ///
    /// 旧实现用 `MaxUsesPerTurn=1` 冒充"下一次"：拒绝时不入堆叠 ⇒ 计数不增长 ⇒
    /// 同回合第二场获胜会**再问一次**（本文件第一条用例即此复现）。
    /// </summary>
    public class BtOpportunityReproTests : TestRunner
    {
        private static (GameInitializer Game, CardInstance Book, AutoAnswerGateway Gateway) Setup(
            int myInvestigation = 2, int rivalInvestigation = 0, bool firstChoice = false)
        {
            var g = BtFixture.Game();
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { ForceChoiceFirst = firstChoice });
            var book = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC082_suoyazhishu"), 1);
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            g.ZoneManager.AttachAndRegister(book, council);
            var mine = JzWmFixture.Probe("bt-investigator"); mine.Investigation = myInvestigation;
            JzWmFixture.Field(g, mine);
            var rival = JzWmFixture.Probe("bt-weak"); rival.Investigation = rivalInvestigation;
            JzWmFixture.Field(g, rival, 2);
            return (g, book, gateway);
        }

        private static void Win(GameInitializer g, int areaIndex = 0)
        {
            void Close(CombatManager.CombatType type, int winner, int diff, int area, Action resolved) => resolved?.Invoke();
            g.CombatManager.OnCombatWindowRequired += Close;
            try { g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Investigation, JzWmFixture.Area(g, areaIndex), areaIndex + 1, null); }
            finally { g.CombatManager.OnCombatWindowRequired -= Close; }
            JzWmFixture.Settle(g);
        }

        // ==================== 复现：拒绝也必须消费（原红） ====================

        [Scenario("SCN-JC082-C-FIRST-WIN-DECLINE-CONSUMES")]
        public void TestT05_首次获胜选否后再次获胜不再兑现同一承诺()
        {
            var x = Setup(); var g = x.Game;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "正常发动收藏");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "激活时不询问抓牌");
            Win(g);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "首次获胜即时询问并选择否");
            Win(g);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "已拒绝的同一次机会不得再次询问");
        }

        // ==================== 复现：卡文外每回合一次（原红） ====================

        public void TestT05_重置后可按裁定再次发动()
        {
            var x = Setup(); var g = x.Game;
            var ability = BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, ability, null), "首次发动");
            JzWmFixture.Settle(g); Win(g);
            x.Book.SetTapped(false); // 受控夹具模拟重置，未清能力计数、未换身份。
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, ability, null), "重置后不应存在卡文外每回合一次限制");
        }

        // ==================== 机会消费的正向/反向 ====================

        /// <summary>选"是"抓一张后，同一机会**不得**再问第二次。</summary>
        [Scenario("SCN-JC082-C-SECOND-WIN-NO-CHANCE")]
        public void TestT05_接受抓牌后同一机会不再重复询问()
        {
            var x = Setup(firstChoice: true); var g = x.Game;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "正常发动收藏");
            JzWmFixture.Settle(g);
            int handBefore = g.TurnManager.GetHandOf(1).Count;

            Win(g);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "首次获胜询问一次");
            Assert.AreEqual(handBefore + 1, g.TurnManager.GetHandOf(1).Count, "选『是』⇒ 抓一张");

            Win(g);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "机会已消费 ⇒ 第二次不再询问");
            Assert.AreEqual(handBefore + 1, g.TurnManager.GetHandOf(1).Count, "第二次不再抓牌");
        }

        /// <summary>
        /// 对手赢下对抗 ⇒ **不消费**（"下一次**你**赢得"还没到），随后本方获胜仍会询问。
        /// 两次对抗在**不同地区**：第一次在双方都有的地区（对手 3 vs 本方 1 ⇒ 对手赢），
        /// 第二次在**只有本方角色**的地区（本方赢）。全程不改动任何卡的横置/属性——
        /// 胜负是场面自然结果，不是"把对手横置"这种夹具手段。
        /// </summary>
        public void TestT05_未获胜不消费机会随后获胜仍会询问()
        {
            var x = Setup(myInvestigation: 1, rivalInvestigation: 3); var g = x.Game;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "正常发动收藏");
            JzWmFixture.Settle(g);

            Win(g, 0);
            Assert.AreEqual(0, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "对手获胜 ⇒ 不询问（机会保留）");
            Assert.IsTrue(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "未获胜不得消费机会");

            var solo = JzWmFixture.Probe("bt-solo"); solo.Investigation = 2;
            JzWmFixture.Field(g, solo, 1, 1);   // 第二个地区只有本方角色 ⇒ 下一次对抗本方必胜
            BtFixture.Action(g);
            Win(g, 1);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "此后本方获胜 ⇒ 机会仍在，正常询问");
        }

        /// <summary>费用不足 ⇒ 发动被拒 ⇒ **不登记机会**（此后获胜也不询问）。</summary>
        public void TestT05_费用不足不登记机会()
        {
            var x = Setup(); var g = x.Game;
            int avail = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerManager.SpendMana(1, avail), "先把可用费用清空");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "费用不足应被拒");
            Assert.IsFalse(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "被拒的发动不得留下机会");
            Win(g);
            Assert.AreEqual(0, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "无机会 ⇒ 不询问");
        }

        /// <summary>已横置 ⇒ 发动被拒 ⇒ **不登记机会**。</summary>
        public void TestT05_横置失败不登记机会()
        {
            var x = Setup(); var g = x.Game;
            x.Book.SetTapped(true);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "已横置应被拒");
            Assert.IsFalse(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "被拒的发动不得留下机会");
            Win(g);
            Assert.AreEqual(0, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "无机会 ⇒ 不询问");
        }

        /// <summary>机会态随快照下行（客户端收集侧要与服务端同解）：登记后出现，消费后消失。</summary>
        public void TestT05_机会态随快照投影()
        {
            var x = Setup(); var g = x.Game;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "正常发动收藏");
            JzWmFixture.Settle(g);
            Assert.IsTrue(HasProjected(g, x.Book.UID, "JC082_B_KeepPledgeActivate"), "登记的机会应随快照下行");

            Win(g);
            Assert.IsFalse(HasProjected(g, x.Book.UID, "JC082_B_KeepPledgeActivate"), "消费后投影里不应再有该机会");

            // 客户端侧恢复入口（`CardManager.FromSnapshot` 同款）：空投影必须清空本地机会
            x.Book.SetOpportunitiesThisTurn(null);
            Assert.IsFalse(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "空投影应清空本地机会");
        }

        private static bool HasProjected(GameInitializer g, string uid, string opportunityId)
        {
            Script.Net.ZoneCardRef found = null;
            foreach (var r in g.ZoneManager.ToSnapshot())
                if (r.Uid == uid) { found = r; break; }
            Assert.IsNotNull(found, $"快照应含 UID={uid}");
            return found.OpportunityIds.Contains(opportunityId);
        }

        // ==================== 到期与"新机会" ====================

        /// <summary>回合重置 ⇒ 旧机会到期清空（未重新发动就不再有"下一次"）。</summary>
        public void TestT05_回合重置后旧机会到期()
        {
            var x = Setup(); var g = x.Game;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate"), null), "正常发动收藏");
            JzWmFixture.Settle(g);
            Assert.IsTrue(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "发动后被登记");

            x.Book.ResetAbilityUsesThisTurn();  // 回合重置（真实入口＝CardManager.ResetAllAbilityUsesThisTurn）
            Assert.IsFalse(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "回合重置应清空机会");
            Win(g);
            Assert.AreEqual(0, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "机会已到期 ⇒ 不询问");
        }

        /// <summary>重置后重新发动 ⇒ 登记**新**机会 ⇒ 下一次获胜正常询问（不是"永久失效"）。</summary>
        public void TestT05_重置后新机会正常询问()
        {
            var x = Setup(); var g = x.Game;
            var ability = BtFixture.Effect(x.Book, "JC082_B_KeepPledgeActivate");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, ability, null), "首次发动");
            JzWmFixture.Settle(g); Win(g);
            Assert.AreEqual(1, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "首次获胜询问（选否，已消费）");

            x.Book.SetTapped(false);
            x.Book.ResetAbilityUsesThisTurn();  // 回合重置
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(x.Book, ability, null), "重置后可再次发动");
            JzWmFixture.Settle(g);
            Assert.IsTrue(x.Book.HasOpportunityThisTurn("JC082_B_KeepPledgeActivate"), "重新发动 ⇒ 登记新机会");

            Win(g);
            Assert.AreEqual(2, x.Gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "新机会（重置后发动）应正常询问");
        }
    }
}
