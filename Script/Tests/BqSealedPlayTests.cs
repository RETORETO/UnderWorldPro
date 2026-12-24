using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Tests
{
    public class BqSealedPlayTests : TestRunner
    {
        [Scenario("SCN-BQ098-SEALED-HOST-ALLOWLIST-AND-ACTION-PLAY")]
        public void TestBQ098_可从角色附属或本方秘社封印区正面打出_直接封地区和敌方秘社均禁止()
        {
            var game = BtFixture.Game();
            var darkha = BtFixture.Hand(game, "BQ098_dakeha");
            string area = JzWmFixture.Area(game);
            var role = JzWmFixture.Field(game, JzWmFixture.Probe("bq098-enemy-host"), 2);
            var attachment = BtFixture.Hand(game, "JC020_yinbidefeidao", 2);
            game.ZoneManager.AttachAndRegister(attachment, role);
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var enemyCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2).Single();

            Assert.IsTrue(game.TurnManager.SealCardToArea(darkha, area));
            Assert.IsFalse(game.TurnManager.PlayCard(1, darkha.UID, targetUid: area));
            Assert.IsTrue(game.TurnManager.SealCard(darkha, enemyCouncil));
            Assert.IsFalse(game.TurnManager.PlayCard(1, darkha.UID, targetUid: area));
            foreach (var host in new[] { role, attachment, ownCouncil })
            {
                Assert.IsTrue(game.TurnManager.SealCard(darkha, host, faceDown: true));
                Assert.IsTrue(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(darkha.UID));
                Assert.IsFalse(game.BuildSnapshotFor(2).View.SealedPlayUids.Contains(darkha.UID));
            }
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartPrepare;
            Assert.IsFalse(game.TurnManager.PlayCard(1, darkha.UID, targetUid: area), "封印许可仍受正常行动步骤限制");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, darkha.UID, targetUid: area));
            Assert.AreEqual(mana - darkha.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, darkha.CurrentZone);
            Assert.IsFalse(darkha.IsCovert);
            Assert.IsFalse(ownCouncil.SealedCards.Contains(darkha));
        }

        [Scenario("SCN-BQ098-END-STEP-COUNCIL-SEAL-HISTORY-AND-ENEMY-MINUS-ONE")]
        public void TestBQ098_结束步骤认本回合本方秘社曾收到的封印_对手展示减一打破同分()
        {
            var game = BtFixture.Game();
            JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ098_dakeha"));
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var enemyCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2).Single();
            var sealedCard = BtFixture.Hand(game, "BQ022_hejinzhihu");
            Assert.IsTrue(game.TurnManager.SealCard(sealedCard, enemyCouncil));
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.EndCleanup;
            JzWmFixture.Invoke(game, "DoCleanup");
            Assert.IsTrue(game.StackManager.IsEmpty, "单有敌方秘社封印不触发");

            Assert.IsTrue(game.TurnManager.SealCard(sealedCard, ownCouncil));
            game.ZoneManager.MoveToHand(sealedCard, 1);
            Assert.AreEqual(0, ownCouncil.SealedCards.Count);
            foreach (int seat in new[] { 1, 2 })
            {
                foreach (var card in game.ZoneManager.GetZoneCards(CardZone.Hand, seat))
                    game.ZoneManager.MoveToExiled(card);
                BtFixture.Hand(game, "WM004_xiangweizhuanhuashi", seat);
            }
            JzWmFixture.Invoke(game, "DoCleanup");
            Assert.AreEqual("BQ098_1_EndStepDuelAfterCouncilSeal", game.StackManager.Top?.EffectDataEffect?.EffectId);
            JzWmFixture.Settle(game);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1), "两边展示同印刷值，只有对手减一");
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(2));

            game.TurnManager.NextTurn();
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.EndCleanup;
            JzWmFixture.Invoke(game, "DoCleanup");
            Assert.IsTrue(game.StackManager.IsEmpty, "上一回合的封印不再满足触发");
        }

        [Scenario("SCN-BQ100-OWNED-SEALED-PLAY-ONCE-PER-TURN-AND-COUNCIL-DISCOUNT")]
        public void TestBQ100_秘社封印降费用_拥有者能从合适宿主打出一张且回合刷新()
        {
            var game = BtFixture.Game();
            var palace = BtFixture.Hand(game, "BQ100_wuyingongdian");
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var enemyCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2).Single();
            var enemyRole = JzWmFixture.Field(game, JzWmFixture.Probe("bq100-enemy-role"), 2);
            var enemyAttachment = BtFixture.Hand(game, "JC020_yinbidefeidao", 2);
            game.ZoneManager.AttachAndRegister(enemyAttachment, enemyRole);
            var otherSeatCovert = BtFixture.Hand(game, "JC125_wuzhiluren");
            game.ZoneManager.MoveToHand(otherSeatCovert, 2);
            Assert.AreEqual(1, otherSeatCovert.OwnerId);
            Assert.AreEqual(2, otherSeatCovert.ControllerId);
            Assert.IsTrue(game.TurnManager.SealCard(otherSeatCovert, enemyAttachment, faceDown: true));
            var ownCouncilRole = BtFixture.Hand(game, "JC125_wuzhiluren");
            var spell = BtFixture.Hand(game, "WM007_tianguozhihuo");
            var wrongHost = BtFixture.Hand(game, "JC125_wuzhiluren");
            var wrongOwner = BtFixture.Hand(game, "JC125_wuzhiluren", 2);
            Assert.IsTrue(game.TurnManager.SealCard(ownCouncilRole, ownCouncil));
            Assert.IsTrue(game.TurnManager.SealCard(spell, ownCouncil));
            Assert.IsTrue(game.TurnManager.SealCard(wrongHost, enemyCouncil));
            Assert.IsTrue(game.TurnManager.SealCard(wrongOwner, enemyRole));

            string area = JzWmFixture.Area(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, palace.UID, targetUid: area));
            Assert.AreEqual(before - (palace.PlayerTemplate.Cost - 2), game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.IsTrue(palace.HasActiveKeyword("灵体"));

            var ownView = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(1)));
            Assert.IsTrue(ownView.View.ActionCues.ContainsKey(otherSeatCovert.UID));
            Assert.IsFalse(game.BuildSnapshotFor(2).View.ActionCues?.ContainsKey(otherSeatCovert.UID) == true);
            Assert.IsFalse(ownView.View.ActionCues.ContainsKey(wrongOwner.UID));
            Assert.IsTrue(ownView.View.SealedPlayUids.Contains(otherSeatCovert.UID));
            Assert.AreEqual(otherSeatCovert.PlayerTemplate.UID,
                ownView.Zones.Single(card => card.Uid == otherSeatCovert.UID).TemplateUid);
            Assert.IsTrue(ownView.View.SealedPlayUids.Contains(ownCouncilRole.UID));
            Assert.IsFalse(ownView.View.SealedPlayUids.Contains(spell.UID), "只允许以角色牌作为打出来源");
            Assert.IsFalse(ownView.View.SealedPlayUids.Contains(wrongOwner.UID), "不能打出敌人拥有的封印牌");
            Assert.IsFalse(ownView.View.SealedPlayUids.Contains(wrongHost.UID), "敌方秘社不能作为宿主");
            Assert.IsFalse(game.BuildSnapshotFor(2).View.SealedPlayUids.Contains(otherSeatCovert.UID), "使用权仅投影给拥有者");

            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.PlayCard(2, otherSeatCovert.UID, targetUid: area), "非拥有者不可打出");
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, otherSeatCovert.UID, targetUid: area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, otherSeatCovert.ControllerId);
            Assert.AreEqual(CardZone.AreaZone, otherSeatCovert.CurrentZone);
            Assert.IsFalse(game.TurnManager.PlayCard(1, ownCouncilRole.UID, targetUid: area), "本回合授予的名额已用完");

            var darkha = BtFixture.Hand(game, "BQ098_dakeha");
            Assert.IsTrue(game.TurnManager.SealCard(darkha, ownCouncil));
            Assert.IsTrue(game.TurnManager.PlayCard(1, darkha.UID, targetUid: area), "达｀克哈自身的行动许可独立于宫殿次数");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, darkha.CurrentZone);

            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, ownCouncilRole.UID, targetUid: area));
        }

        [Scenario("SCN-BQ100-EACH-IN-PLAY-PALACE-GRANTS-ONE-PLAY-PER-TURN")]
        public void TestBQ100_同席两座宫殿各允许一次且真实换回合分别刷新()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            var firstPalace = BtFixture.Hand(game, "BQ100_wuyingongdian");
            var secondPalace = BtFixture.Hand(game, "BQ100_wuyingongdian");
            var own = Enumerable.Range(0, 5).Select(_ => SealRoleOnOwnCouncil(game, 1)).ToArray();
            var enemy = SealRoleOnOwnCouncil(game, 2);
            game.PlayerManager.GrantTemporaryMana(1, 24);
            PlayToArea(game, firstPalace, area);
            PlayToArea(game, secondPalace, area);

            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.PlayerActionService.PlayCard(2, own[0].UID, targetUid: area), "敌方不能借用本方两座宫殿");
            Assert.IsFalse(game.PlayerActionService.PlayCard(2, enemy.UID, targetUid: area), "敌方合法封印也需要自己的宫殿");
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, enemy.UID, targetUid: area), "不能借宫殿打出敌人拥有的角色");
            PlayToArea(game, own[0], area);
            Assert.IsTrue(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(own[1].UID), "第一座用罄后第二座仍提供额度");
            PlayToArea(game, own[1], area);
            Assert.IsFalse(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(own[2].UID));
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[2].UID, targetUid: area), "两座各使用一次后，没有第三次许可");
            Assert.AreEqual(CardZone.SealedZone, own[2].CurrentZone);

            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            PlayToArea(game, own[2], area);
            PlayToArea(game, own[3], area);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[4].UID, targetUid: area), "新回合两座照样只能各用一次");
        }

        [Scenario("SCN-BQ100-LEFT-PALACE-EXPIRES-UNUSED-GRANT-AND-REENTRY-CREATES-ONE")]
        public void TestBQ100_离场取消未用次数_重进只提供一个新次数()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            string otherArea = JzWmFixture.Area(game, 1);
            var palace = BtFixture.Hand(game, "BQ100_wuyingongdian");
            var own = Enumerable.Range(0, 3).Select(_ => SealRoleOnOwnCouncil(game, 1)).ToArray();
            game.PlayerManager.GrantTemporaryMana(1, 24);
            PlayToArea(game, palace, area);
            int turn = game.TurnManager.TurnCount;

            Assert.IsTrue(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(own[0].UID));
            int oldVersion = palace.VersionId;
            game.ZoneManager.MoveToHand(palace, 1);
            Assert.AreNotEqual(oldVersion, palace.VersionId);
            Assert.IsFalse(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(own[0].UID));
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[0].UID, targetUid: area), "未用旧额度随离场失效");
            int handVersion = palace.VersionId;
            PlayToArea(game, palace, otherArea);
            Assert.AreNotEqual(handVersion, palace.VersionId);
            PlayToArea(game, own[0], area);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[1].UID, targetUid: area), "旧额度不能和新额度相加");

            game.ZoneManager.MoveToHand(palace, 1);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[1].UID, targetUid: area));
            PlayToArea(game, palace, area);
            PlayToArea(game, own[1], area);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, own[2].UID, targetUid: area), "已经使用的旧版本同样不能累积");
            Assert.AreEqual(turn, game.TurnManager.TurnCount, "重进与重新取得许可均发生在同一个回合");
        }

        private static CardInstance SealRoleOnOwnCouncil(GameInitializer game, int seat)
        {
            var role = BtFixture.Hand(game, "JC125_wuzhiluren", seat);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, seat).Single();
            Assert.IsTrue(game.TurnManager.SealCard(role, council, faceDown: true));
            return role;
        }

        private static void PlayToArea(GameInitializer game, CardInstance card, string area)
        {
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone);
            Assert.AreEqual(area, card.ZoneDetailId);
        }
    }
}
