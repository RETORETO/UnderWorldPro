using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BqArmoryTests : TestRunner
    {
        [Scenario("SCN-BQ023-FRIENDLY-COUNCIL-AND-QUICK-EQUIPMENT")]
        public void TestBQ023_限本方秘社_装备可响应_附属离场即撤回许可()
        {
            var game = BtFixture.Game();
            var armory = BtFixture.Hand(game, "BQ023_sirenjunxieku");
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var enemyCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2).Single();
            var equipment = BtFixture.Hand(game, "JC020_yinbidefeidao");
            var unequippedFacility = BtFixture.Hand(game, "JC009_yuandongliuhaokeyansuo");
            var host = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));

            Assert.IsFalse(game.TurnManager.PlayCard(1, armory.UID, targetCardUid: enemyCouncil.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, armory.UID, targetCardUid: ownCouncil.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(ownCouncil, armory.AttachedTo);

            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var dossier = BtFixture.Hand(game, "JC062_diaochadangan", 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, dossier.UID,
                multiChoices: new[] { TargetChoice.Empty, TargetChoice.Empty }));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.PlayCard(1, unequippedFacility.UID, targetCardUid: ownCouncil.UID),
                "其他附属不能借用这条许可");
            using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            void Sync() => client.ApplySnapshot(SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(1))));
            Sync();
            Assert.IsTrue(client.ClientTurnManager.CheckPlayCardGate(1, equipment.UID, out _, out _, fullAuthority: false));
            Assert.IsFalse(client.ClientTurnManager.CheckPlayCardGate(1, unequippedFacility.UID, out _, out _, fullAuthority: false));
            Assert.IsTrue(game.TurnManager.PlayCard(1, equipment.UID, targetCardUid: host.UID), "装备可真实响应打出");
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, equipment.AttachedTo);

            game.TurnManager.PriorityPlayerId = 1;
            var spare = BtFixture.Hand(game, "BQ022_hejinzhihu");
            Sync();
            Assert.IsTrue(client.ClientTurnManager.CheckPlayCardGate(1, spare.UID, out _, out _, fullAuthority: false));
            game.ZoneManager.MoveToGraveyard(armory, 1);
            Assert.IsTrue(client.ClientTurnManager.CheckPlayCardGate(1, spare.UID, out _, out _, fullAuthority: false),
                "未收到新快照时客户端只读自己上次收到的许可");
            Sync();
            Assert.IsFalse(client.ClientTurnManager.CheckPlayCardGate(1, spare.UID, out _, out _, fullAuthority: false));
            Assert.IsFalse(game.TurnManager.PlayCard(1, spare.UID, targetCardUid: host.UID));
        }

        [Scenario("SCN-BQ023-SEARCH-EQUIPMENT-REVEAL-AND-TAKE")]
        public void TestBQ023_行动横置付三只检索装备和武器并展示后入手()
        {
            var game = BtFixture.Game();
            var armory = BtFixture.Hand(game, "BQ023_sirenjunxieku");
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            Assert.IsTrue(game.TurnManager.PlayCard(1, armory.UID, targetCardUid: council.UID));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var found = BtFixture.Hand(game, "BQ022_hejinzhihu");
            var facility = BtFixture.Hand(game, "JC009_yuandongliuhaokeyansuo");
            game.ZoneManager.MoveToDeckTop(found, 1);
            game.ZoneManager.MoveToDeckTop(facility, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            int mana = game.PlayerManager.GetAvailableMana(1);

            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, armory.UID,
                "BQ023_3_SearchEquipmentOrWeapon", null, -1);
            Assert.IsTrue(activation.GetAwaiter().GetResult());
            Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(armory.IsTapped);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var search = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
            Assert.IsTrue(search.OptionUids.Contains(found.UID));
            Assert.IsFalse(search.OptionUids.Contains(facility.UID));
            gateway.AnswerAt(0, found.UID);
            Assert.AreEqual(CardZone.Deck, found.CurrentZone, "确认公开展示前仍在牌库");
            Assert.AreEqual(ChoiceRequest.Kind.InspectCards, gateway.PendingRequestAt(0)?.RequestKind);
            for (int i = 0; i < 2 && gateway.PendingRequestAt(0)?.RequestKind == ChoiceRequest.Kind.InspectCards; i++)
                gateway.AnswerManyAt(0);
            Assert.AreEqual(CardZone.Hand, found.CurrentZone);
        }
    }
}
