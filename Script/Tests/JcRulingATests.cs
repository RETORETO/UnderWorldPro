using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public sealed class JcRulingATests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private static CardInstance Card(GameInitializer g, string id, int player = 1)
            => g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), player);

        private static CardInstance Council(GameInitializer g)
            => g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];

        private static CardInstance HiddenVampire(GameInitializer g, int player)
        {
            var card = Card(g, "JC029", player);
            card.SetCovert(true);
            g.ZoneManager.MoveToArea(card, JzWmFixture.Area(g), player);
            Assert.IsTrue(card.IsCovert, "前置：新生血族为暗藏者");
            return card;
        }

        [Scenario("SCN-JC-DEC12-A03")]
        public void TestJC016_敌方正面附属角色压制图标而纯附属与暗藏不压制()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g);
            HiddenVampire(g, 2);
            g.ZoneManager.AttachAndRegister(Card(g, "XQ025", 2), null, area);
            var elite = Card(g, "JC016");
            g.ZoneManager.MoveToArea(elite, area, 1);
            g.EffectEngine.RegisterPersistent(elite);
            Assert.IsTrue(elite.HasIcon("白眼") && elite.HasIcon("黑星"), "敌方只有暗藏者和纯附属");

            var resident = Card(g, "JZ072", 2);
            g.ZoneManager.AttachAndRegister(resident, null, area);
            Assert.IsTrue(CardManager.IsFaceUpAreaCharacter(resident), "童子在附属区且有角色资格");
            Assert.IsFalse(elite.HasIcon("白眼") || elite.HasIcon("黑星"), "敌方附属角色进入时回收两种图标");
            resident.IsDying = true;
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(elite.HasIcon("白眼") && elite.HasIcon("黑星"), "濒死附属角色不计");
            resident.IsDying = false;
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(elite.HasIcon("白眼") || elite.HasIcon("黑星"), "恢复角色资格后重新压制");
            g.ZoneManager.MoveToGraveyard(resident, 2);
            Assert.IsTrue(elite.HasIcon("白眼") && elite.HasIcon("黑星"), "附属角色离场后恢复");
        }

        [Scenario("SCN-JC-DEC12-A04")]
        public void TestJC020_结附仅本方而两项行动仍允许双方()
        {
            var g = BtFixture.Game();
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("knife-host"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("knife-enemy"), 2);
            var ourCovert = HiddenVampire(g, 1);
            var theirCovert = HiddenVampire(g, 2);
            var knife = BtFixture.Hand(g, "JC020_yinbidefeidao");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(knife, enemy), "敌方角色不列为宿主");
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, knife.UID, null, enemy.UID), "服务器拒绝非法宿主");
            Assert.AreEqual(CardZone.Hand, knife.CurrentZone);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, knife.UID, null, ally.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(ally, knife.AttachedTo);
            var tap = BtFixture.Effect(knife, "JC020_1_TapCovert");
            var damage = BtFixture.Effect(knife, "JC020_2_DealDamage");
            foreach (var c in new[] { ourCovert, theirCovert })
                Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(knife, tap, c, g.CardManager, g.PlayerManager), "双方暗藏者均可横置");
            foreach (var c in new[] { ally, enemy })
                Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(knife, damage, c, g.CardManager, g.PlayerManager), "双方角色均可受伤");
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(knife, tap, theirCovert));
            JzWmFixture.Settle(g);
            Assert.IsTrue(knife.IsTapped && theirCovert.IsTapped && !ally.IsTapped, "横置飞刀和目标，不横置宿主");
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(knife, damage, enemy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, knife.CurrentZone);
            Assert.AreEqual(1, enemy.Damage);
        }

        [Scenario("SCN-JC-DEC12-A06")]
        public void TestJC024_机动锁触发席位并在结算收集其他正面角色()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g);
            var hidden = HiddenVampire(g, 1);
            var pure = Card(g, "XQ025");
            g.ZoneManager.AttachAndRegister(pure, null, area);
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("maneuver-enemy"), 2);
            var board = Card(g, "JC024");
            g.ZoneManager.MoveToArea(board, area, 1);
            BtFixture.AssertStacked(g, board);
            g.ZoneManager.MoveToArea(board, area, 2);
            Assert.AreEqual(2, board.ControllerId, "触发入栈后来源易主");
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("maneuver-new"), 1, 1);
            var resident = Card(g, "JZ072");
            g.ZoneManager.AttachAndRegister(resident, null, area);
            JzWmFixture.Settle(g);
            Assert.IsTrue(ally.HasKeyword("机动"), "结算前进入另一地区的原席位角色");
            Assert.IsTrue(resident.HasKeyword("机动"), "附属区的正面角色");
            foreach (var excluded in new[] { board, enemy, hidden, pure })
                Assert.IsFalse(excluded.HasKeyword("机动"), excluded.PlayerTemplate.UID);
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.IsFalse(ally.HasKeyword("机动") || resident.HasKeyword("机动"), "回合末统一回收");
        }

        [Scenario("SCN-JC-DEC12-A09")]
        public void TestJC034_仅暗藏血族不满足而正面参战血族可令对手弃牌()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g);
            g.ZoneManager.AttachAndRegister(Card(g, "JC034"), Council(g));
            JzWmFixture.Field(g, JzWmFixture.Probe("winner", "人类"));
            var hidden = HiddenVampire(g, 1);
            Assert.IsFalse(hidden.IsTapped, "不能因横置而碰巧未命中");
            BtFixture.Hand(g, "JC029_xinshengxuezu", 2);
            int before = g.TurnManager.GetHandOf(2).Count;
            int Win() => g.EffectEngine.RunContinuousDirectAsync(ContinuousDirectKind.CombatWon, 1, area)
                .GetAwaiter().GetResult();
            Assert.AreEqual(0, Win(), "暗藏者的印刷类别不能满足条件");
            Assert.AreEqual(before, g.TurnManager.GetHandOf(2).Count);
            g.ZoneManager.MoveToArea(Card(g, "JC029"), area, 1);
            Assert.AreEqual(1, Win(), "正面未横置的吸血鬼参与战斗");
            Assert.AreEqual(before - 1, g.TurnManager.GetHandOf(2).Count);
            Assert.IsTrue(g.StackManager.IsEmpty, "持续能力直接结算");
        }

        [Scenario("SCN-JC-DEC12-B01")]
        public void TestJC053_移除敌方标志后抽牌需要二费横置()
        {
            foreach (int available in new[] { 1, 2 })
            {
                var g = BtFixture.Game();
                string area = JzWmFixture.Area(g);
                var badge = Card(g, "JC053");
                g.ZoneManager.AttachAndRegister(badge, Council(g));
                Assert.AreEqual(0, BtFixture.Effect(badge, "JC053_1_CostReduce").Cost, "首项费用不变");
                g.AreaManager.AddPowerMark(area, 2, 2);
                g.AreaManager.RemovePowerMark(area, 2, 1);
                var pm = g.PlayerManager;
                Assert.IsTrue(pm.SpendMana(1, pm.GetAvailableMana(1) - available));
                Assert.AreEqual(available, pm.GetAvailableMana(1));
                int hand = g.TurnManager.GetHandOf(1).Count;
                var draw = BtFixture.Effect(badge, "JC053_2_DrawIfEnemyMarkRemoved");
                Assert.AreEqual(available == 2, g.EffectEngine.ActivateAbility(badge, draw, null));
                Assert.AreEqual(available == 2, badge.IsTapped, "不足二费时不横置");
                Assert.AreEqual(available == 2 ? 0 : 1, pm.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                Assert.AreEqual(hand + (available == 2 ? 1 : 0), g.TurnManager.GetHandOf(1).Count);
            }
        }

        [Scenario("SCN-JC-DEC12-C15")]
        public void TestJC128_策略不享受避世密约的阴谋加值()
        {
            var g = BtFixture.Game();
            var strategy = BtFixture.Hand(g, "JC128_tizuiyang");
            var plot = BtFixture.Hand(g, "JC091_mousha");
            Assert.IsTrue(strategy.HasSubCategory("策略"));
            Assert.IsFalse(strategy.HasSubCategory("阴谋"));
            int strategyBase = g.EffectEngine.QuoteBotDuelPoints(strategy, 1);
            int plotBase = g.EffectEngine.QuoteBotDuelPoints(plot, 1);
            using (g.EffectEngine.BeginLegalityProjection())
            {
                Assert.AreEqual(strategyBase, g.EffectEngine.QuoteBotDuelPoints(strategy, 1));
                Assert.AreEqual(plotBase, g.EffectEngine.QuoteBotDuelPoints(plot, 1));
            }
            var plan = BtFixture.Hand(g, "BH020_jihuabishimiyue");
            Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: Council(g).UID, playFaceDown: false),
                g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            using (g.EffectEngine.BeginLegalityProjection())
            {
                Assert.AreEqual(strategyBase, g.EffectEngine.QuoteBotDuelPoints(strategy, 1));
                Assert.AreEqual(plotBase + 2, g.EffectEngine.QuoteBotDuelPoints(plot, 1), "阴谋加二");
            }
            Assert.AreEqual(strategyBase, g.EffectEngine.QuoteBotDuelPoints(strategy, 1), "替罪羊不加值");
        }
    }
}
