using Script.Enums;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class BqEquipmentTests : TestRunner
    {
        [Scenario("SCN-BQ024-ATTACHMENT-EXPOSURE-AND-LIVE-ICON-COUNT")]
        [Scenario("SCN-BQ024-OPTIONAL-ENTER-DRAW")]
        public void TestBQ024_只结附人类或吸血鬼_无暴露抓牌_授予随本方角色附属增减()
        {
            foreach (var (exposed, decline) in new[] { (false, false), (true, false), (false, true) })
            {
                var game = BtFixture.Game();
                var human = JzWmFixture.Field(game, JzWmFixture.Probe("bq024-human", "人类"));
                var vampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq024-vampire", "吸血鬼"), 2, 1);
                var animal = JzWmFixture.Field(game, JzWmFixture.Probe("bq024-animal", "蝙蝠"));
                var armor = BtFixture.Hand(game, "BQ024_jizhuiqiangzhizhuangjia");
                var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                if (exposed) game.CardManager.AddCounter(council, CouncilMarks.Exposed);

                Assert.IsTrue(game.CardManager.IsLegalPlayTarget(armor, vampire), "允许结附对手吸血鬼");
                Assert.IsFalse(game.CardManager.IsLegalPlayTarget(armor, animal), "蝙蝠不属于任一合法子类别");
                int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                int defenseBefore = human.CurrentDefense;
                var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { DeclineTriggerOrder = decline });
                Assert.IsTrue(game.TurnManager.PlayCard(1, armor.UID, targetCardUid: human.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(human, armor.AttachedTo);
                if (!exposed)
                    Assert.IsFalse(gateway.LastOf(ChoiceRequest.Kind.SelectTriggerOrder).OptionForced[0]);
                Assert.AreEqual(handBefore - 1 + (exposed || decline ? 0 : 1),
                    game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.AreEqual(1, IconCountRule.CountOnCard(human, "黑刀"));
                Assert.AreEqual(1, IconCountRule.CountOnCard(human, "黑星"));
                Assert.AreEqual(defenseBefore + 1, human.CurrentDefense);

                var otherRoleAttachment = BtFixture.Hand(game, "BQ022_hejinzhihu");
                var enemyEquipment = BtFixture.Hand(game, "BQ022_hejinzhihu", 2);
                var facility = BtFixture.Hand(game, "JC009_yuandongliuhaokeyansuo");
                game.ZoneManager.AttachAndRegister(otherRoleAttachment, vampire);
                game.ZoneManager.AttachAndRegister(enemyEquipment, vampire);
                game.ZoneManager.AttachAndRegister(facility, council);
                Assert.AreEqual(2, IconCountRule.CountOnCard(human, "黑刀"));
                Assert.AreEqual(2, IconCountRule.CountOnCard(human, "黑星"));
                Assert.AreEqual(defenseBefore + 2, human.CurrentDefense);
                game.ZoneManager.MoveToGraveyard(otherRoleAttachment, 1);
                Assert.AreEqual(1, IconCountRule.CountOnCard(human, "黑刀"));
                Assert.AreEqual(1, IconCountRule.CountOnCard(human, "黑星"));
                Assert.AreEqual(defenseBefore + 1, human.CurrentDefense);
            }
        }

        [Scenario("SCN-BQ024-PREVENTED-COMBAT-TRAUMA-NO-EVENT-AND-NO-CONVERSION")]
        public void TestBQ024_创伤防止保留旧创伤_不触发受创伤且战斗创伤不转伤害()
        {
            var game = BtFixture.Game();
            var wearer = JzWmFixture.Field(game, JzWmFixture.Load("LC", "LC006_waerdexiushi"));
            string area = wearer.ZoneDetailId;
            var armor = BtFixture.Hand(game, "BQ024_jizhuiqiangzhizhuangjia");
            var attacker = JzWmFixture.Field(game, JzWmFixture.Probe("bq024-trauma-attacker"), 2);
            attacker.Grant("Attribute", "创伤", 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            game.CardManager.DealDamageToInstance(wearer, 1, isTrauma: true);
            Assert.AreEqual(1, wearer.Trauma);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind,
                "实际 LC006 受到创伤会进入触发排序");
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, armor.UID, targetCardUid: wearer.UID));
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, wearer.Trauma, "装备没有治疗旧创伤");
            int windowsBefore = gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder);

            game.CardManager.DealDamageToInstance(wearer, 1, isTrauma: true);
            Assert.AreEqual(1, wearer.Trauma);
            Assert.AreEqual(windowsBefore, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));

            var combat = new CombatTraumaInput(wearer.UID);
            game.CombatManager.InputGateway = combat;
            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 2, diff: 3).GetAwaiter().GetResult();
            Assert.AreEqual(1, combat.Requests);
            Assert.AreEqual(1, wearer.Damage, "只有原本分配的普通伤害落地");
            Assert.AreEqual(1, wearer.Trauma, "指定分配为创伤的两点归零");
            Assert.AreEqual(windowsBefore, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
            Assert.AreEqual(CardZone.AreaZone, wearer.CurrentZone);
        }

        private sealed class CombatTraumaInput : IInputGateway
        {
            private readonly string _target;
            public int Requests { get; private set; }

            public CombatTraumaInput(string target) => _target = target;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest request)
            {
                Assert.AreEqual(ChoiceRequest.Kind.CombatStrength, request.RequestKind);
                Assert.AreEqual(2, request.TraumaCapacity);
                Assert.IsTrue(request.OptionUids.Contains(_target));
                Requests++;
                return System.Threading.Tasks.Task.FromResult(new ChoiceResult
                {
                    RequestId = request.RequestId,
                    SelectedUids = new() { _target },
                    SelectedAmounts = new() { 1 },
                    SelectedTraumaAmounts = new() { 2 },
                });
            }
        }
    }
}
