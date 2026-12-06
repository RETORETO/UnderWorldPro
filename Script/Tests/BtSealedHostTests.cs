using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class BtSealedHostTests : TestRunner
    {
        private static readonly string[] Cards = { "JC100_jianyahuanxiang", "JC110_xianrendelvdi", "XQ041_qidizhimeng" };

        private static List<StackEffectInstance> Collect(GameInitializer g, CardInstance self, CardInstance host)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { self },
                RunTriggerPhase = list => found.AddRange(list)
            };
            bus.Emit(GameEvent.OnSealed, new TriggerContext
            {
                SourceCard = self, ContextCard = self, SealedHost = host,
                TriggeringPlayerId = self.ControllerId, SourceZoneAtTrigger = CardZone.SealedZone,
                TargetAreaId = JzWmFixture.Area(g)
            });
            return found;
        }

        private static CardInstance Source(GameInitializer g, string uid)
        {
            var self = g.CardManager.CreateCardInstance(JzWmFixture.Load(uid.Substring(0, 2), uid), 1);
            g.ZoneManager.MoveToSealedZone(self, JzWmFixture.Area(g), 1);
            return self;
        }

        [Scenario("SCN-XQ041-ADMISSION-CFDAD077BE")]
        public void TestS02_真实三卡本方敌方角色宿主均触发()
        {
            foreach (var uid in Cards)
            {
                var g = JzWmFixture.Game(); var self = Source(g, uid);
                foreach (int pid in new[] { 1, 2 })
                {
                    var host = JzWmFixture.Field(g, JzWmFixture.Probe("bt-host"), pid);
                    Assert.AreEqual(1, Collect(g, self, host).Count, uid + " 不额外筛宿主阵营");
                }
            }
        }

        [Scenario("SCN-XQ041-ADMISSION-CA09FBBC2F")]
        public void TestS02_真实三卡秘社附属及暗藏者宿主不触发()
        {
            foreach (var uid in Cards)
            {
                var g = JzWmFixture.Game(); var self = Source(g, uid);
                var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                Assert.AreEqual(0, Collect(g, self, council).Count, uid + " 秘社不是角色宿主");
                var attachment = JzWmFixture.Probe("bt-attachment"); attachment.CategoryFlag = CardCategory.Attachment;
                Assert.AreEqual(0, Collect(g, self, JzWmFixture.Field(g, attachment)).Count, uid + " 附属不是角色宿主");
                var covert = JzWmFixture.Field(g, JzWmFixture.Probe("bt-covert")); covert.SetCovert(true);
                Assert.AreEqual(0, Collect(g, self, covert).Count, uid + " 暗藏者不是正面角色");
            }
        }

        [Scenario("SCN-XQ041-ADMISSION-DE9713F5E9")]
        public void TestS02_真实三卡缺宿主不触发()
        {
            foreach (var uid in Cards)
            {
                var g = JzWmFixture.Game();
                Assert.AreEqual(0, Collect(g, Source(g, uid), null).Count, uid + " 显式宿主限制缺上下文须失败");
            }
        }

        public void TestS02_未声明字段的旧WM071封印行为不变()
        {
            var g = JzWmFixture.Game(); var self = Source(g, "WM071_beilandanna");
            Assert.AreEqual(1, Collect(g, self, null).Count, "未声明新字段时缺宿主仍按旧规则收集");
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.AreEqual(1, Collect(g, self, council).Count, "旧转生不因秘社宿主被过滤");
        }
    }
}
