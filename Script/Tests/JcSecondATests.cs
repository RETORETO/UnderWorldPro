using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public sealed class JcSecondATests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private static CardInstance Card(GameInitializer g, string id, int player = 1)
            => g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), player);

        private static CardInstance Field(GameInitializer g, string id, int player = 1)
            => JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId(id), player);

        private static void HandSize(GameInitializer g, int player, int count)
        {
            foreach (var c in g.TurnManager.GetHandOf(player).Skip(count).ToList())
                g.ZoneManager.MoveToExiled(c);
            for (int i = g.TurnManager.GetHandOf(player).Count; i < count; i++)
                g.ZoneManager.MoveToHand(Card(g, "JC029", player), player);
            Assert.AreEqual(count, g.TurnManager.GetHandOf(player).Count);
        }

        [Scenario("SCN-JC-DEC12-A01")]
        public void TestJC013和028_可选择合格自身但牺牲后旧目标丢失()
        {
            foreach (string id in new[] { "JC013", "JC028" })
            {
                var g = BtFixture.Game();
                var source = Field(g, id);
                var skill = source.PlayerTemplate.EffectDataList.Single(e => e.Timing == EffectTiming.CharacterActivated);
                Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(source, skill, source, g.CardManager, g.PlayerManager), id);
                int old = source.VersionId;
                Assert.IsTrue(g.EffectEngine.ActivateAbility(source, skill, source), id);
                BtFixture.AssertStacked(g, source);
                Assert.AreEqual(old, g.StackManager.Top.TargetVersionId, "支付前的目标版本");
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                Assert.IsTrue(source.VersionId != old);
                if (id == "JC013") g.ZoneManager.MoveToArea(source, JzWmFixture.Area(g), 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(id == "JC013" ? CardZone.AreaZone : CardZone.Graveyard, source.CurrentZone);
                Assert.IsFalse(source.IsTapped || source.HasFormOverride || source.IsAttached, "不横置新版本，不自附");
            }
        }

        [Scenario("SCN-JC-DEC12-A02")]
        public void TestJC015_先选择目标再横置牺牲()
        {
            var g = BtFixture.Game();
            var priest = Field(g, "JC015");
            var skill = BtFixture.Effect(priest, "JC015_QuMoRen_Activate");
            Assert.IsTrue(skill.FaqNote.Contains("先选择") && skill.FaqNote.Contains("不支付"));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(priest, skill, null));
            Assert.AreEqual(CardZone.AreaZone, priest.CurrentZone);
            Assert.IsFalse(priest.IsTapped);
            var target = Field(g, "JC013", 2);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(priest, skill, target));
            Assert.AreEqual(CardZone.Graveyard, priest.CurrentZone);
            target.SetCovert(true);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone, "支付后翻背丢失目标，不返还代价");
        }

        [Scenario("SCN-JC-DEC12-A05")]
        public void TestJC022_战斗获胜时确认参战而后续横置移区不撤销抓牌()
        {
            foreach (bool tapped in new[] { true, false })
            {
                var g = BtFixture.Game();
                var fairy = Field(g, "JC022");
                fairy.SetTapped(tapped);
                int hand = g.TurnManager.GetHandOf(1).Count;
                g.TurnManager.EmitPoints.OnCombatWon(1, JzWmFixture.Area(g));
                Assert.AreEqual(tapped ? 0 : 1, g.StackManager.Entries.Count(e => e.SourceCardUid == fairy.UID));
                fairy.SetTapped(true);
                g.ZoneManager.MoveToArea(fairy, JzWmFixture.Area(g, 1), 2);
                JzWmFixture.Settle(g);
                Assert.AreEqual(hand + (tapped ? 0 : 1), g.TurnManager.GetHandOf(1).Count);
            }
        }

        [Scenario("SCN-JC-DEC12-A07")]
        public void TestJC026_首张正面装备按席位记录含免费与先打后登场()
        {
            foreach (bool late in new[] { true, false })
            {
                var g = BtFixture.Game();
                var host = JzWmFixture.Field(g, JzWmFixture.Probe("gear-host"));
                var knife = BtFixture.Hand(g, "JC020_yinbidefeidao");
                var next = BtFixture.Hand(g, "JC020_yinbidefeidao");
                int Discount() => g.EffectEngine.GetCostModification(1, next, next.PlayerTemplate.CardName);
                void Deploy()
                {
                    Field(g, "JC026");
                    JzWmFixture.Settle(g);
                    BtFixture.Action(g);
                }
                if (!late)
                {
                    Deploy();
                    g.ZoneManager.AttachAndRegister(Card(g, "JC020"), host);
                    Assert.IsFalse(g.TurnManager.PlayCard(1, knife.UID, targetCardUid: host.UID + "-invalid"));
                    Assert.AreEqual(1, Discount(), "检索、直接结附和无效宣告均不占首张");
                }
                Assert.IsTrue(g.TurnManager.PlayCard(1, knife.UID, targetCardUid: host.UID, freePlay: !late));
                JzWmFixture.Settle(g);
                if (late) Deploy();
                Assert.AreEqual(0, Discount(), late ? "晚登场不补首张" : "免费打出也占首张");
                Assert.IsFalse(g.EffectEngine.GetActiveCostMods().Any(m => m.PlayerId == 1 && m.FilterText == "子类别:装备"),
                    "快照不再包含失效的减费");
                g.TurnManager.NextTurn();
                Assert.AreEqual(1, Discount(), "下回合恢复");
            }
        }

        [Scenario("SCN-JC-DEC12-A08")]
        [Scenario("SCN-JC-DEC12-A12")]
        public void TestJC031_放弃不计同批可选一笔入栈即计且按钮指向目标玩家()
        {
            var g = BtFixture.Game();
            var summoner = Field(g, "JC031");
            var skill = BtFixture.Effect(summoner, "JC031_1_DiscardOnAllyDeath");
            Assert.AreEqual("由目标玩家自选弃牌", skill.Condition.AskNoLabel);
            Assert.IsTrue(PlayerTargetPool.Collect(skill.Target, 1, g.PlayerManager).Contains(1));
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { DeclineTriggerOrder = true });
            g.CardManager.ResolveDeath(Field(g, "JC029"), CardManager.DeathCause.Destroy);
            Assert.IsTrue(g.StackManager.IsEmpty && !summoner.IsAbilityLimitReached(skill.EffectId, 1));
            gateway.DeclineTriggerOrder = false;
            gateway.Requests.Clear();
            var victims = new[] { Field(g, "JC029"), Field(g, "JC125") };
            g.CardManager.BeginDeathBatch();
            g.TurnManager.BeginTriggerBatch();
            try
            {
                foreach (var c in victims) g.CardManager.DealDamageToInstance(c, 10, false, false, true, true);
            }
            finally
            {
                g.CardManager.EndDeathBatch();
                g.TurnManager.EndTriggerBatch();
            }
            Assert.AreEqual(2, gateway.LastOf(ChoiceRequest.Kind.SelectTriggerOrder).OptionUids.Count, "同批保留两笔供排序");
            Assert.IsTrue(summoner.IsAbilityLimitReached(skill.EffectId, 1));
            g.CardManager.ResolveDeath(Field(g, "JC029"), CardManager.DeathCause.Destroy);
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectPlayer), "前条未结算也不再问目标");
            Assert.AreEqual(1, g.StackManager.Entries.Count(e => e.SourceCardUid == summoner.UID));
            int hand = g.TurnManager.GetHandOf(2).Count;
            JzWmFixture.Settle(g);
            Assert.AreEqual(hand - 1, g.TurnManager.GetHandOf(2).Count);
        }

        [Scenario("SCN-JC-DEC12-A10")]
        public void TestJC035_准备可收集结算才检查对手手牌上限()
        {
            foreach (int initial in new[] { 3, 4 })
            {
                var g = BtFixture.Game();
                var curse = Card(g, "JC035");
                string area = JzWmFixture.Area(g);
                g.ZoneManager.AttachAndRegister(curse, null, area);
                HandSize(g, 2, initial);
                int before = g.AreaManager.GetPowerMark(area, 1);
                g.TurnManager.EmitPoints.OnTurnStarted();
                BtFixture.AssertStacked(g, curse);
                HandSize(g, 2, 7 - initial);
                JzWmFixture.Settle(g);
                Assert.AreEqual(before + (initial == 4 ? 1 : 0), g.AreaManager.GetPowerMark(area, 1));
            }
        }

        [Scenario("SCN-JC-DEC12-A11")]
        public void TestJC040_敌方一次弃两张易主后仍遏制原对手两次量()
        {
            var g = BtFixture.Game();
            var source = Field(g, "JC040");
            string area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 2, 3);
            var cards = new[] { BtFixture.Hand(g, "JC029_xinshengxuezu", 2), BtFixture.Hand(g, "JC029_xinshengxuezu", 2) };
            g.TurnManager.DiscardCards(2, cards, batchSize: 2, causePlayerId: 1, byEffect: true);
            Assert.AreEqual(1, g.StackManager.Entries.Count(e => e.SourceCardUid == source.UID));
            g.ZoneManager.MoveToArea(source, area, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 2), "原触发席位遏制该批弃牌的原对手");
        }

        [Scenario("SCN-JC-DEC12-B05")]
        public void TestJC064和068_维护只索取原版本的费用()
        {
            foreach (var id in new[] { "JC064", "JC068" })
            foreach (var state in new[] { "原版本", "离场", "重进" })
            {
                var g = BtFixture.Game();
                var source = Card(g, id);
                void Attach()
                {
                    if (id == "JC064") g.ZoneManager.AttachAndRegister(source, null, JzWmFixture.Area(g));
                    else g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
                }
                Attach();
                g.TurnManager.EmitPoints.OnTurnStarted();
                BtFixture.AssertStacked(g, source);
                if (state != "原版本") g.ZoneManager.MoveToGraveyard(source, 1);
                if (state == "重进") Attach();
                int before = g.PlayerManager.GetAvailableMana(1);
                var gateway = TestGateway.Install(g, new AutoAnswerGateway { NumberAnswer = 1 });
                JzWmFixture.Settle(g);
                Assert.AreEqual(before - (state == "原版本" ? 1 : 0), g.PlayerManager.GetAvailableMana(1), id + state);
                Assert.AreEqual(state == "离场" ? CardZone.Graveyard : CardZone.AttachedZone, source.CurrentZone);
                Assert.IsFalse(source.IsTapped);
                if (state != "原版本") Assert.AreEqual(0, gateway.Requests.Count, "旧维护不再索费");
            }
        }

        [Scenario("SCN-JC-DEC12-B06")]
        public void TestJC065_目标对手已有屏障禁止打出而响应屏障只阻止牺牲()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g);
            var hidden = Field(g, "JC029", 2);
            hidden.SetCovert(true);
            g.AreaManager.AddPowerMark(area, 2, 2);
            var spell = BtFixture.Hand(g, "JC065_shenwenxianyiren");
            Assert.IsFalse(g.PlayerActionService.TryBeginPlayerTargetPlayOnline(1, spell.UID), "沿用原拖拽地区");
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, area, targetPlayerId: 1));
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, area, null));
            Assert.AreEqual(2, g.StackManager.Top.TargetPlayerId);
            Assert.AreEqual(area, g.StackManager.Top.TargetAreaId);
            var reply = BtFixture.Hand(g, "XG023_abaiduosidewange", 2);
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, reply.UID, freePlay: true));
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.EffectEngine.HasPlayerTargetBarrier(2));
            Assert.AreEqual(CardZone.AreaZone, hidden.CurrentZone, "不牺牲暗藏者");
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 2), "独立遏制仍生效");
            BtFixture.Action(g);
            var late = BtFixture.Hand(g, "JC065_shenwenxianyiren");
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, late.UID, area));
            Assert.AreEqual(CardZone.Hand, late.CurrentZone);
            Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-JC-DEC12-B08")]
        public void TestJC083_易主后原触发席位选数展示并处理其自己的牌库()
        {
            foreach (int player in new[] { 1, 2 })
            {
                var g = BtFixture.Game();
                var sphinx = Field(g, "JC083", player);
                var top = Card(g, "JC029", player);
                g.ZoneManager.MoveToDeckTop(top, player);
                var other = g.TurnManager.GetDeckOf(3 - player)[0];
                var gw = TestGateway.Install(g, new AutoAnswerGateway { NumberAnswer = player == 1 ? 2 : 0 });
                g.TurnManager.EmitPoints.OnTurnStarted();
                BtFixture.AssertStacked(g, sphinx);
                g.ZoneManager.MoveToArea(sphinx, JzWmFixture.Area(g), 3 - player);
                JzWmFixture.Settle(g);
                var request = gw.LastOf(ChoiceRequest.Kind.NumberInput);
                Assert.AreEqual(player, request.PlayerId);
                Assert.AreEqual(0, request.NumberMin);
                Assert.AreEqual(20, request.NumberMax);
                var reveal = g.TurnManager.ToSnapshot().RevealLog.Last();
                Assert.AreEqual(player, reveal.PlayerId);
                Assert.AreEqual(top.UID, reveal.Card.Uid);
                if (player == 1) Assert.IsTrue(g.TurnManager.GetHandOf(player).Contains(top));
                else Assert.AreEqual(top, g.TurnManager.GetDeckOf(player).Last());
                Assert.AreEqual(other, g.TurnManager.GetDeckOf(3 - player)[0]);
            }
        }
    }
}
