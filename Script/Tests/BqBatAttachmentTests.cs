using System.Linq;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    public class BqBatAttachmentTests : TestRunner
    {
        [Scenario("SCN-BQ026-UNATTACHED-MANEUVER-AT-PRECOMBAT")]
        public void TestBQ026_未结附时在对抗前真实机动到另一地区()
        {
            var game = BtFixture.Game();
            var bats = BtFixture.Hand(game, "BQ026_xixuebianfuqun");
            string origin = JzWmFixture.Area(game);
            string destination = JzWmFixture.Area(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, bats.UID, targetUid: origin));
            JzWmFixture.Settle(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "DoPreCombat");
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { destination }));
            gateway.AnswerAt(0, destination);
            JzWmFixture.Settle(game);
            Assert.AreEqual(destination, bats.ZoneDetailId);
            Assert.AreEqual(CardZone.AreaZone, bats.CurrentZone);
        }

        [Scenario("SCN-BQ026-ENTRY-ATTACH-VAMPIRES-AND-FOLLOW-HOST")]
        public void TestBQ026_进区可选本地区吸血鬼_结附时不可独立移动但随宿主移动()
        {
            var game = BtFixture.Game();
            string origin = JzWmFixture.Area(game);
            string other = JzWmFixture.Area(game, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("bq026-vampire", "吸血鬼"), 1);
            var enemyVampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq026-enemy-vampire", "吸血鬼"), 2);
            var remoteVampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq026-remote-vampire", "吸血鬼"), 1, 1);
            var human = JzWmFixture.Field(game, JzWmFixture.Probe("bq026-human", "人类"));
            var bats = BtFixture.Hand(game, "BQ026_xixuebianfuqun");
            var blade = BtFixture.Hand(game, "JC020_yinbidefeidao");
            Assert.IsFalse(game.TurnManager.CanDeployCovert(bats));
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            Assert.IsTrue(game.TurnManager.PlayCard(1, bats.UID, targetUid: origin));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.ToHashSet().SetEquals(new[] { host.UID, enemyVampire.UID }));
            Assert.IsFalse(choice.OptionUids.Contains(remoteVampire.UID));
            Assert.IsFalse(choice.OptionUids.Contains(human.UID));
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(blade, bats), "装备不能结附于独立蝙蝠群");
            gateway.AnswerAt(0, enemyVampire.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(enemyVampire, bats.AttachedTo);
            Assert.AreEqual(0, gateway.PendingCount, "结附落地不复开自己的进入地区选择");
            Assert.IsFalse(game.CardManager.MoveCardToArea(bats, other));
            Assert.AreEqual(origin, bats.ZoneDetailId);
            Assert.IsTrue(game.CardManager.MoveCardToArea(enemyVampire, other));
            Assert.AreEqual(other, bats.ZoneDetailId);
            Assert.AreEqual(enemyVampire, bats.AttachedTo);
            Assert.AreEqual(CardZone.AttachedZone, bats.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount, "随宿主移动不重新发动蝙蝠群的独立移动触发");
            enemyVampire.SetTapped(true);
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(BtFixture.Hand(game, "WM007_tianguozhihuo", 1), enemyVampire));
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(BtFixture.Hand(game, "WM007_tianguozhihuo", 2), enemyVampire),
                "敌方事务牌按蝙蝠群控制者判断，宿主操控者并未改变");
        }

        [Scenario("SCN-BQ026-DECLINE-ATTACH-AND-ENEMY-SORCERY-ONLY")]
        public void TestBQ026_结附可放弃_宿主仅免敌方事务指定()
        {
            var game = BtFixture.Game();
            var vampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq026-protected-vampire", "吸血鬼"));
            var bats = BtFixture.Hand(game, "BQ026_xixuebianfuqun");
            var decline = TestGateway.InstallAny(game, new PendingGateway { DeclineTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.PlayCard(1, bats.UID, targetUid: vampire.ZoneDetailId));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, bats.CurrentZone);
            Assert.AreEqual(null, bats.AttachedTo);
            Assert.AreEqual(0, decline.PendingCount);

            game.ZoneManager.AttachAndRegister(bats, vampire);
            var enemyGuard = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC003_weimuhuwei"), 2);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(enemyGuard,
                BtFixture.Effect(enemyGuard, "JC003_1_Tap"), vampire), "敌方非事务能力仍可指定宿主");
            JzWmFixture.Settle(game);
            Assert.IsTrue(vampire.IsTapped);
            var ownSpell = BtFixture.Hand(game, "WM007_tianguozhihuo", 1);
            var enemySpell = BtFixture.Hand(game, "WM007_tianguozhihuo", 2);
            Assert.IsTrue(game.BuildSnapshotFor(1).View.PlayTargets.Single(entry => entry.SourceUid == ownSpell.UID)
                .TargetUids.Contains(vampire.UID));
            Assert.IsFalse(game.BuildSnapshotFor(2).View.PlayTargets.Single(entry => entry.SourceUid == enemySpell.UID)
                .TargetUids.Contains(vampire.UID));

            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.PlayCard(2, enemySpell.UID, targetCardUid: vampire.UID));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, ownSpell.UID, targetCardUid: vampire.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(4, vampire.Damage);
            game.ZoneManager.MoveToGraveyard(bats, 1);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, enemySpell.UID, targetCardUid: vampire.UID));
        }
    }
}
