using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BqHeadquartersTests : TestRunner
    {
        [Scenario("SCN-BQ095-R48-R52-GRAVEYARD-REPLACED-AND-FRIENDLY-ACCESS")]
        public void TestBQ095_真实结附建立总部_迁移既有牌_自己可取而敌方不能指定()
        {
            var game = BtFixture.Game();
            var first = BtFixture.Hand(game, "JC125_wuzhiluren", 1);
            var second = BtFixture.Hand(game, "BQ079_wanghaoshishigui", 1);
            var unrelated = BtFixture.Hand(game, "JC125_wuzhiluren", 2);
            game.ZoneManager.MoveToGraveyard(first, 1);
            game.ZoneManager.MoveToGraveyard(second, 1);
            game.ZoneManager.MoveToGraveyard(unrelated, 2);
            int before = first.VersionId;

            var headquarters = BuildHeadquarters(game);
            Assert.IsTrue(first.VersionId != before, "老墓地牌确实成为新区域里的新版本");
            Assert.AreEqual(CardZone.HeadquartersZone, first.CurrentZone);
            Assert.AreEqual(first.CurrentZone, second.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, unrelated.CurrentZone);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count);
            foreach (int seat in new[] { 1, 2 })
            {
                var snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(seat)));
                using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
                client.ApplySnapshot(snapshot);
                Assert.IsTrue(client.ClientZoneManager.HasHeadquarters(1));
                Assert.IsFalse(client.ClientZoneManager.HasHeadquarters(2));
                Assert.AreEqual(CardZone.HeadquartersZone, client.ClientCardManager.GetInstance(first.UID).CurrentZone);
                Assert.AreEqual(2, client.ClientZoneManager.GetZoneCards(CardZone.HeadquartersZone, 1).Count);
            }

            var friendly = AttachShrine(game, 1);
            var enemy = AttachShrine(game, 2);
            var spec = friendly.PlayerTemplate.EffectDataList.Single(effect => effect.Target?.Kind == TargetKind.Graveyard).Target;
            var enemySpec = enemy.PlayerTemplate.EffectDataList.Single(effect => effect.Target?.Kind == TargetKind.Graveyard);
            var friendlyCandidates = TargetZonePool.Collect(spec, 1, game.ZoneManager).Select(card => card.UID).ToHashSet();
            Assert.IsTrue(friendlyCandidates.Contains(first.UID));
            Assert.IsTrue(friendlyCandidates.Contains(unrelated.UID));
            var enemyCandidates = TargetZonePool.Collect(spec, 2, game.ZoneManager).Select(card => card.UID).ToHashSet();
            Assert.IsFalse(enemyCandidates.Contains(first.UID));
            Assert.IsTrue(enemyCandidates.Contains(unrelated.UID));
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(enemy, enemySpec, first), "旧 UID 不能绕过总部目标门禁");
            Assert.IsTrue(game.StackManager.IsEmpty);

            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(friendly,
                friendly.PlayerTemplate.EffectDataList.Single(effect => effect.Target == spec), second));
            JzWmFixture.Settle(game);
            Assert.AreEqual(second, game.TurnManager.GetDeckOf(1).Last(), "己方既有墓地能力实际搬运总部中的牌");
            game.CardManager.DestroyInstance(headquarters, 2);
            Assert.AreEqual(CardZone.HeadquartersZone, headquarters.CurrentZone, "总部区在本局持续，建筑离场也重定向");
            game.ResetMatch();
            Assert.IsFalse(game.ZoneManager.HasHeadquarters(1), "下一局回到普通墓地");
        }

        [Scenario("SCN-BQ095-R48-ENEMY-MILL-FAILS-AND-RULE-DEPARTURE-REDIRECTS")]
        public void TestBQ095_敌方以本方墓地为去向的实卡磨牌不动牌库_普通死去及事务仍进总部()
        {
            foreach (int selectedSeat in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                BuildHeadquarters(game);
                var victim = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1);
                var caster = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
                var chosen = game.TurnManager.GetDeckOf(selectedSeat).Take(4).ToArray();
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = 2;
                var cleaner = BtFixture.Hand(game, "BQ078_zhuanyeqingliyuan", 2);
                Assert.IsTrue(game.PlayerActionService.PlayCard(2, cleaner.UID, JzWmFixture.Area(game)));
                JzWmFixture.Settle(game);
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, choose?.RequestKind);
                Assert.IsTrue(choose.OptionPlayerIds.Contains(selectedSeat));
                gateway.AnswerPlayerAt(0, selectedSeat);
                JzWmFixture.Settle(game);
                if (selectedSeat == 1)
                    Assert.IsTrue(game.TurnManager.GetDeckOf(1).Take(4).SequenceEqual(chosen));
                else
                    Assert.IsTrue(chosen.All(card => card.CurrentZone == CardZone.Graveyard));

                game.CardManager.DestroyInstance(victim, 2);
                Assert.AreEqual(CardZone.HeadquartersZone, victim.CurrentZone);
                BtFixture.Action(game);
                caster.SetTapped(true);
                var spell = BtFixture.Hand(game, "WM007_tianguozhihuo", 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: caster.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(victim.CurrentZone, spell.CurrentZone, "事务结算后按游戏规则进入总部");
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ095-R52-BQ079-LISTENS-TO-OWN-HEADQUARTERS")]
        public void TestBQ095_亡嚎食尸鬼继续监听本方入总部并可从总部置牌库底()
        {
            var game = BtFixture.Game();
            var ghoul = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ079_wanghaoshishigui"));
            var corpse = BtFixture.Hand(game, "XQ046_wumingshiti");
            BuildHeadquarters(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            var enemy = BtFixture.Hand(game, "XQ046_wumingshiti", 2);
            game.ZoneManager.MoveToGraveyard(enemy, 2);
            Assert.AreEqual(0, gateway.PendingCount);
            game.ZoneManager.MoveToGraveyard(corpse, 1);
            Assert.AreEqual(CardZone.HeadquartersZone, corpse.CurrentZone);
            Assert.AreEqual(ghoul.UID, gateway.PendingRequestAt(0)?.OptionUids.Single());
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.IconBlade]);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.Defense]);

            game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            var ready = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, ready?.RequestKind);
            int ghoulTrigger = ready.OptionUids.IndexOf(ghoul.UID);
            Assert.IsTrue(ghoulTrigger >= 0 && ready.OptionForced[ghoulTrigger]);
            gateway.AnswerOrderAt(0, ghoulTrigger);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);   // 放弃同一时机剩余的总部区可选能力。
            JzWmFixture.Settle(game);
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, pick?.RequestKind);
            Assert.AreEqual(corpse.UID, pick.OptionUids.Single());
            Assert.AreEqual(CardZone.HeadquartersZone, pick.OptionCardRefs.Single().Zone);
            gateway.AnswerAt(0, corpse.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(corpse, game.TurnManager.GetDeckOf(1).Last());
            Assert.AreEqual(CardZone.AreaZone, ghoul.CurrentZone);
            Assert.IsTrue(game.ZoneManager.CharacterLeftGraveyardThisTurn(1));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ095-PREPARE-DRAWS-TWO-THEN-DISCARDS-INTO-HEADQUARTERS")]
        public void TestBQ095_准备步骤实际抓两张后才从手牌弃一张入总部()
        {
            var game = BtFixture.Game();
            var headquarters = BuildHeadquarters(game);
            var first = BtFixture.Hand(game, "JC125_wuzhiluren");
            var second = BtFixture.Hand(game, "BQ009_jingshenmaodian");
            game.ZoneManager.MoveToDeckTop(second, 1);
            game.ZoneManager.MoveToDeckTop(first, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(headquarters.UID, order.OptionUids.Single());
            Assert.IsFalse(order.OptionForced[0]);
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, first.CurrentZone);
            Assert.AreEqual(CardZone.Hand, second.CurrentZone);
            var discard = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard?.RequestKind);
            Assert.IsTrue(discard.OptionUids.Contains(second.UID));
            gateway.AnswerAt(0, second.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, first.CurrentZone);
            Assert.AreEqual(CardZone.HeadquartersZone, second.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ095-BOTH-HEADQUARTERS-PERSIST-AND-BLOCK-ENEMY-ACCESS")]
        public void TestBQ095_双方总部各自生效且离场后仍阻止对方操作()
        {
            var game = BtFixture.Game();
            var first = BtFixture.Hand(game, "JC125_wuzhiluren", 1);
            var second = BtFixture.Hand(game, "JC125_wuzhiluren", 2);
            game.ZoneManager.MoveToGraveyard(first, 1);
            game.ZoneManager.MoveToGraveyard(second, 2);

            var firstHeadquarters = BuildHeadquarters(game, 1);
            Assert.AreEqual(CardZone.HeadquartersZone, first.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
            var secondHeadquarters = BuildHeadquarters(game, 2);
            Assert.AreEqual(CardZone.HeadquartersZone, second.CurrentZone);
            Assert.IsTrue(game.CardManager.DestroyInstance(firstHeadquarters, 2));
            Assert.IsTrue(game.CardManager.DestroyInstance(secondHeadquarters, 1));
            Assert.AreEqual(CardZone.HeadquartersZone, firstHeadquarters.CurrentZone);
            Assert.AreEqual(CardZone.HeadquartersZone, secondHeadquarters.CurrentZone);

            var ownCards = new[] { first, second };
            var shrines = new[] { AttachShrine(game, 1), AttachShrine(game, 2) };
            for (int seat = 1; seat <= 2; seat++)
            {
                var snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(seat)));
                Assert.IsTrue(snapshot.HeadquartersPlayers.SequenceEqual(new[] { 1, 2 }));
                var own = ownCards[seat - 1];
                var opposing = ownCards[2 - seat];
                var shrine = shrines[seat - 1];
                var effect = BtFixture.Effect(shrine, "WM054_3_GraveCharacterToBottom");
                ChooseActionSeat(game, seat);
                Assert.IsTrue(TargetZonePool.Collect(effect.Target, seat, game.ZoneManager).SequenceEqual(new[] { own }));
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(shrine, effect, opposing));
                Assert.IsFalse(shrine.IsTapped);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
            for (int seat = 1; seat <= 2; seat++)
            {
                var own = ownCards[seat - 1];
                var shrine = shrines[seat - 1];
                var effect = BtFixture.Effect(shrine, "WM054_3_GraveCharacterToBottom");
                ChooseActionSeat(game, seat);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(shrine, effect, own));
                JzWmFixture.Settle(game);
                Assert.AreEqual(own, game.TurnManager.GetDeckOf(seat).Last());
            }

            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            for (int seat = 1; seat <= 2; seat++)
            {
                int opponent = 3 - seat;
                var deck = game.TurnManager.GetDeckOf(opponent).ToArray();
                ChooseActionSeat(game, seat);
                game.PlayerManager.GrantTemporaryMana(seat, 4);
                var cleaner = BtFixture.Hand(game, "BQ078_zhuanyeqingliyuan", seat);
                Assert.IsTrue(game.PlayerActionService.PlayCard(seat, cleaner.UID, JzWmFixture.Area(game)));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerPlayerAt(0, opponent);
                JzWmFixture.Settle(game);
                Assert.IsTrue(game.TurnManager.GetDeckOf(opponent).SequenceEqual(deck));
            }
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ095-STOLEN-BQ068-USES-CONTROLLER-HEADQUARTERS")]
        public void TestBQ095_被夺控的祭司从当前操控者的总部支付代价()
        {
            var game = BtFixture.Game();
            game.PlayerManager.GrantTemporaryMana(1, 4);
            BuildHeadquarters(game, 1);
            BuildHeadquarters(game, 2);
            var first = BtFixture.Hand(game, "JC125_wuzhiluren", 1);
            var second = BtFixture.Hand(game, "JC125_wuzhiluren", 2);
            game.ZoneManager.MoveToGraveyard(first, 1);
            game.ZoneManager.MoveToGraveyard(second, 2);
            Assert.AreEqual(CardZone.HeadquartersZone, first.CurrentZone);
            Assert.AreEqual(CardZone.HeadquartersZone, second.CurrentZone);

            var priest = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ068_yiluokuiyizujisi"), 2);
            var steal = BtFixture.Hand(game, "JC129_caokongxinzhi");
            ChooseActionSeat(game, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, steal.UID, targetCardUid: priest.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, priest.OwnerId);
            Assert.AreEqual(1, priest.EffectiveControllerId);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var router = new GodotIntentRouter(game.PlayerActionService, game.CardManager);
            const string effectId = "BQ068_2_QuickTapGraveToBottomDuelBonus";
            ChooseActionSeat(game, 1);
            router.ActivateAbility(priest.UID, effectId, null, 1);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request?.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.AreEqual(first.UID, request.OptionUids.Single());
            Assert.AreEqual(CardZone.HeadquartersZone, request.OptionCardRefs.Single().Zone);
            gateway.AnswerAt(0, first.UID);
            Assert.IsTrue(priest.IsTapped);
            Assert.AreEqual(first, game.TurnManager.GetDeckOf(1).Last());
            Assert.AreEqual(CardZone.HeadquartersZone, second.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount);
        }

        internal static CardInstance BuildHeadquarters(GameInitializer game, int seat = 1)
        {
            ChooseActionSeat(game, seat);
            var headquarters = BtFixture.Hand(game, "BQ095_shengjiachongyaoyejituanzongbu", seat);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, seat);
            var opposingCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 3 - seat);
            int mana = game.PlayerManager.GetAvailableMana(seat);
            Assert.IsFalse(game.PlayerActionService.PlayCard(seat, headquarters.UID, targetCardUid: opposingCouncil.UID));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(seat), "错误归属的秘社在付费前被拒绝");
            Assert.AreEqual(CardZone.Hand, headquarters.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsTrue(game.PlayerActionService.PlayCard(seat, headquarters.UID, targetCardUid: council.UID),
                game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, headquarters.AttachedTo);
            return headquarters;
        }

        private static void ChooseActionSeat(GameInitializer game, int seat)
        {
            game.TurnManager.CurrentPhase = seat == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = seat;
        }

        private static CardInstance AttachShrine(GameInitializer game, int player)
        {
            var shrine = BtFixture.Hand(game, "WM054_zongci", player);
            game.ZoneManager.AttachAndRegister(shrine, CouncilMarks.GetCouncil(game.ZoneManager, player));
            return shrine;
        }
    }
}
