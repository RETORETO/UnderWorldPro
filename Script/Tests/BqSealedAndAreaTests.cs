using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Game;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class BqSealedAndAreaTests : TestRunner
    {
        [Scenario("SCN-BQ088-OPTIONAL-REPEAT-RETAINS-AREA-AND-SCARAB-HOST")]
        public void TestBQ088_固定地区和圣甲虫宿主_可重复可放弃_宿主失效只略过封印()
        {
            foreach (string branch in new[] { "zero", "decline", "repeat", "no-host", "stale" })
            {
                var game = BtFixture.Game();
                var spell = BtFixture.Hand(game, "BQ088_shenghuaxielou");
                string otherArea = JzWmFixture.Area(game);
                string area = JzWmFixture.Area(game, 1);
                var wrongHost = BtFixture.Hand(game, "BQ075_binglihuayanshi", 2);
                game.ZoneManager.AttachAndRegister(wrongHost, null, otherArea);
                var other = BtFixture.Hand(game, "XQ025_jiankongtantou");
                game.ZoneManager.AttachAndRegister(other, null, area);
                CardInstance host = null;
                if (branch != "no-host")
                {
                    host = BtFixture.Hand(game, "BQ075_binglihuayanshi");
                    game.ZoneManager.AttachAndRegister(host, null, otherArea);
                }
                var printing = JzWmFixture.Load("XQ", "XQ046_wumingshiti");
                var firstCorpse = BtFixture.Grave(game, printing);
                var secondCorpse = BtFixture.Grave(game, printing);
                var firstMill = game.CardManager.CreateCardInstance(JzWmFixture.Probe("bq088-first-mill"), 1);
                var secondMill = game.CardManager.CreateCardInstance(JzWmFixture.Probe("bq088-second-mill"), 1);
                game.ZoneManager.MoveToDeckTop(secondMill, 1);
                game.ZoneManager.MoveToDeckTop(firstMill, 1);
                bool hasRepeat = branch is "repeat" or "decline" or "stale";
                if (hasRepeat) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
                var play = game.TurnManager.PlayMultiTargetCardAsync(1, spell.UID);
                var plan = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, plan?.RequestKind);
                Assert.IsTrue(plan.OptionAreaUids.Contains(area));
                Assert.IsFalse(plan.OptionUids.Contains(wrongHost.UID) || plan.OptionUids.Contains(other.UID));
                Assert.AreEqual(0, plan.MultiMinCards);
                if (host != null) Assert.IsTrue(plan.OptionUids.Contains(host.UID));
                else Assert.AreEqual(0, plan.OptionUids.Count);
                gateway.AnswerFieldAt(0, area, host != null ? new[] { host.UID } : System.Array.Empty<string>());
                Assert.IsTrue(play.IsCompleted && play.GetAwaiter().GetResult());
                Assert.AreEqual(area, game.StackManager.Top.TargetAreaId);

                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(CardZone.Graveyard, firstMill.CurrentZone);
                Assert.AreEqual(1, LocalZombies(game, area));
                if (host != null)
                {
                    var seal = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, seal?.RequestKind);
                    Assert.IsFalse(seal.ForceChoice);
                    Assert.IsTrue(seal.OptionUids.Contains(secondCorpse.UID));
                    Assert.IsFalse(seal.OptionUids.Contains(firstMill.UID));
                    if (branch == "stale")
                    {
                        game.ZoneManager.MoveToHand(host, 1);
                        game.ZoneManager.AttachAndRegister(host, null, otherArea);
                    }
                    if (branch == "decline") gateway.CancelAt(0);
                    else gateway.AnswerAt(0, secondCorpse.UID);
                }
                if (hasRepeat)
                {
                    Assert.AreEqual(ChoiceRequest.Kind.NumberInput, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAmountAt(0, branch == "decline" ? 0 : 1);
                    if (branch == "repeat")
                    {
                        Assert.AreEqual(host.UID, gateway.PendingRequestAt(0)?.SourceUid);
                        gateway.AnswerAt(0, firstCorpse.UID);
                    }
                }
                JzWmFixture.Settle(game);
                bool repeated = branch is "repeat" or "stale";
                Assert.AreEqual(repeated ? 2 : 1, LocalZombies(game, area));
                Assert.AreEqual(0, LocalZombies(game, otherArea));
                Assert.AreEqual(repeated ? CardZone.Graveyard : CardZone.Deck, secondMill.CurrentZone);
                Assert.AreEqual(branch == "repeat" ? host : null, firstCorpse.SealedBy);
                Assert.AreEqual(branch is "repeat" or "zero" ? host : null, secondCorpse.SealedBy);
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.FieldMultiPick));
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        private static int LocalZombies(GameInitializer game, string area)
            => game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, area)
                .Count(card => card.PlayerTemplate?.UID == "TK001_xingshi" && card.IsTapped);

        [Scenario("SCN-BQ086-ENTER-LOCKS-NAMED-GRAVE-AND-FRIENDLY-RESEARCH-SLOTS")]
        public void TestBQ086_真实进场逐槽锁定本方无名尸体和研究附属()
        {
            foreach (string changed in new[] { "none", "corpse", "research" })
            {
                var game = BtFixture.Game();
                var source = BtFixture.Hand(game, "BQ086_yajiadadesadijin");
                string area = JzWmFixture.Area(game);
                string far = JzWmFixture.Area(game, 1);
                var printing = JzWmFixture.Load("XQ", "XQ046_wumingshiti");
                var corpse = BtFixture.Grave(game, printing);
                var selectedCorpse = BtFixture.Grave(game, printing);
                var otherCorpse = game.CardManager.CreateCardInstance(printing, 2);
                game.ZoneManager.MoveToGraveyard(otherCorpse, 2);
                var otherName = BtFixture.Grave(game, JzWmFixture.Probe("bq086-not-nameless"));
                var research = BtFixture.Hand(game, "BQ075_binglihuayanshi");
                var selectedResearch = BtFixture.Hand(game, "BQ094_feigemabianliangshiyanshi");
                var enemyResearch = BtFixture.Hand(game, "BQ075_binglihuayanshi", 2);
                var unrelated = BtFixture.Hand(game, "XQ025_jiankongtantou");
                foreach (var target in new[] { research, selectedResearch, enemyResearch, unrelated })
                    game.ZoneManager.AttachAndRegister(target, null, far);

                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetUid: area));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                var grave = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, grave?.RequestKind);
                Assert.IsTrue(grave.OptionUids.Contains(corpse.UID) && grave.OptionUids.Contains(selectedCorpse.UID));
                Assert.IsFalse(grave.OptionUids.Contains(otherCorpse.UID) || grave.OptionUids.Contains(otherName.UID));
                Assert.IsTrue(game.StackManager.IsEmpty, "两槽选毕才入栈");
                gateway.AnswerAt(0, selectedCorpse.UID);
                var field = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, field?.RequestKind);
                Assert.IsTrue(field.OptionUids.Contains(research.UID) && field.OptionUids.Contains(selectedResearch.UID));
                Assert.IsFalse(field.OptionUids.Contains(enemyResearch.UID) || field.OptionUids.Contains(unrelated.UID));
                gateway.AnswerAt(0, selectedResearch.UID);
                Assert.AreEqual("BQ086_3_EnterSealNamedCorpseOnResearch", game.StackManager.Top?.EffectDataEffect?.EffectId);
                Assert.IsTrue(game.StackManager.Top.TargetCardUids.SequenceEqual(new[] { selectedCorpse.UID, selectedResearch.UID }));

                if (changed == "corpse")
                {
                    game.ZoneManager.MoveToHand(selectedCorpse, 1);
                    game.ZoneManager.MoveToGraveyard(selectedCorpse, 1);
                }
                if (changed == "research")
                {
                    game.ZoneManager.MoveToHand(selectedResearch, 1);
                    game.ZoneManager.AttachAndRegister(selectedResearch, null, far);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(changed == "none" ? CardZone.SealedZone : CardZone.Graveyard, selectedCorpse.CurrentZone);
                Assert.AreEqual(changed == "none" ? selectedResearch : null, selectedCorpse.SealedBy);
                Assert.AreEqual(CardZone.Graveyard, corpse.CurrentZone);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-BQ086-LOCAL-FRIENDLY-DEATH-TARGETS-ENEMY-ROLE-OR-COVERT-SACRIFICE")]
        public void TestBQ086_本区友方死亡才由敌人选择牺牲正面角色或暗藏者()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "BQ086_yajiadadesadijin");
            string area = JzWmFixture.Area(game);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetUid: area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, game.CombatManager.TraumaCapacity(area, 1));

            var farFriendly = JzWmFixture.Field(game, JzWmFixture.Probe("bq086-far-friendly"), 1, 1);
            var localEnemy = JzWmFixture.Field(game, JzWmFixture.Probe("bq086-local-enemy"), 2);
            var localFriendly = JzWmFixture.Field(game, JzWmFixture.Probe("bq086-local-friendly"));
            var enemyRole = JzWmFixture.Field(game, JzWmFixture.Probe("bq086-enemy-role"), 2, 1);
            var enemyCovert = JzWmFixture.Field(game, JzWmFixture.Probe("bq086-enemy-covert"), 2);
            enemyCovert.SetCovert(true);
            var enemyGear = BtFixture.Hand(game, "BQ075_binglihuayanshi", 2);
            game.ZoneManager.AttachAndRegister(enemyGear, null, area);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            Assert.IsTrue(game.CardManager.ResolveDeath(farFriendly, CardManager.DeathCause.Destroy));
            Assert.IsTrue(game.CardManager.ResolveDeath(localEnemy, CardManager.DeathCause.Destroy));
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(game.CardManager.ResolveDeath(localFriendly, CardManager.DeathCause.Destroy));
            var player = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, player?.RequestKind);
            Assert.IsTrue(player.OptionPlayerIds.SequenceEqual(new[] { 2 }));
            gateway.AnswerPlayerAt(0, 2);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var sacrifice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, sacrifice?.RequestKind);
            Assert.AreEqual(2, sacrifice.PlayerId);
            Assert.IsTrue(sacrifice.OptionUids.Contains(enemyRole.UID) && sacrifice.OptionUids.Contains(enemyCovert.UID));
            Assert.IsFalse(sacrifice.OptionUids.Contains(source.UID) || sacrifice.OptionUids.Contains(enemyGear.UID));
            gateway.AnswerAt(0, enemyCovert.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, enemyCovert.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemyRole.CurrentZone);
        }

        [Scenario("SCN-BQ099-NONASSET-UNTERMINABLE-AND-CONFUSED-IN-AREA")]
        public void TestBQ099_非资产_真实终止事务无效_混乱决定落地且公开护盾一()
        {
            var game = BtFixture.Game();
            var beast = BtFixture.Hand(game, "BQ099_younianbimengjushou");
            string intended = JzWmFixture.Area(game);
            string actual = JzWmFixture.Area(game, 1);
            var firstResident = JzWmFixture.Field(game, JzWmFixture.Probe("bq099-first-resident"));
            var actualResident = JzWmFixture.Field(game, JzWmFixture.Probe("bq099-destination-resident"), 2, 1);
            game.TurnManager.SetRandomSource(new PickSecond());
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, beast.UID));
            Assert.AreEqual(CardZone.Hand, beast.CurrentZone);

            Assert.IsTrue(game.TurnManager.PlayCard(1, beast.UID, targetUid: intended));
            var cancel = BtFixture.Hand(game, "XQ004_mochuxianshi", 2);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, cancel.UID, targetCardUid: beast.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(beast, game.StackManager.Top?.SourceCard, "终止事务正常结算，巨兽仍在栈中");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, beast.CurrentZone);
            Assert.AreEqual(actual, beast.ZoneDetailId);
            Assert.AreEqual(1, beast.Counters[GameMarkers.Shield]);
            Assert.AreEqual(CardZone.AreaZone, firstResident.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, actualResident.CurrentZone);
        }

        [Scenario("SCN-BQ099-SKIP-LOCAL-INVESTIGATION-SLOW-COVERTS-AND-RUMOR")]
        public void TestBQ099_本区只略过调查且暗藏者迟缓_离场撤销_效果弃牌走传闻()
        {
            var game = BtFixture.Game();
            var beast = BtFixture.Hand(game, "BQ099_younianbimengjushou");
            string chosen = JzWmFixture.Area(game);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("bq099-rumor-host"));
            JzWmFixture.Field(game, JzWmFixture.Probe("bq099-other-occupant"), 2, 1);
            game.ZoneManager.MoveToArea(beast, chosen, 1);
            JzWmFixture.Settle(game);
            string area = beast.ZoneDetailId;
            string remote = game.AreaManager.GetOrderedAreaUids().Single(uid => uid != area);
            Assert.IsTrue(game.EffectEngine.AreaSkipsCombat(area, "调查"));
            Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(area, "战斗"));
            Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(remote, "调查"));

            foreach (int seat in new[] { 1, 2 })
            {
                var covert = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"bq099-covert-{seat}"), seat);
                covert.SetCovert(true);
                game.ZoneManager.MoveToArea(covert, area, seat);
                Assert.IsTrue(covert.HasActiveKeyword("迟缓"));
                Assert.IsTrue(covert.IsTapped);
                game.ZoneManager.MoveToArea(covert, remote, seat);
                Assert.IsFalse(covert.HasActiveKeyword("迟缓"));
            }
            var faceUp = JzWmFixture.Field(game, JzWmFixture.Probe("bq099-face-up"), 2);
            Assert.IsFalse(faceUp.HasActiveKeyword("迟缓"));

            game.ZoneManager.MoveToHand(beast, 1);
            Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(area, "调查"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.DiscardCards(1, new[] { beast }, 1, causePlayerId: 2, byEffect: true);
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.Contains(host.UID));
            gateway.AnswerAt(0, host.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, beast.CurrentZone);
            Assert.AreEqual(host, beast.SealedBy);
        }

        private sealed class PickSecond : IRandomSource
        {
            public int Next(int maxExclusive) => maxExclusive > 1 ? 1 : 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive + Next(maxExclusive - minInclusive);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { }
        }
    }
}
