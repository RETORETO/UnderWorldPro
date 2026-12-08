using System.Linq;
using Script.Enums;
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
    }
}
