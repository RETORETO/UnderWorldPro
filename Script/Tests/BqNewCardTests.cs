using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class BqNewCardTests : TestRunner
    {
        private const string DreadGazeUid = "BQ039_donghezhitong";
        private const string FundCenterUid = "BQ092_bahamaqundaojijinzhongxin";
        private const string VortexUid = "BQ101_xuanwotizhi";

        [Scenario("SCN-BQ039-PLAY-AND-HOST-COMBAT-DISCARD")]
        public void TestBQ039_指定角色结附_宿主参与获胜后由目标敌方玩家弃牌()
        {
            var game = ReadyGame();
            JzWmFixture.Asset(game, 1, CardColor.Blue);
            JzWmFixture.Asset(game, 1, CardColor.Blue);
            var hostTemplate = JzWmFixture.Probe("宿主");
            hostTemplate.Strength = 2;
            var host = JzWmFixture.Field(game, hostTemplate);
            var allyTemplate = JzWmFixture.Probe("协同角色");
            allyTemplate.Strength = 3;
            JzWmFixture.Field(game, allyTemplate);
            JzWmFixture.Field(game, allyTemplate, area: 1);
            var gaze = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", DreadGazeUid), 1);
            game.ZoneManager.MoveToHand(gaze, 1);
            int availableBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, gaze.UID, JzWmFixture.Area(game, 0)), "地区不是合法宿主");
            Assert.AreEqual(CardZone.Hand, gaze.CurrentZone);
            Assert.AreEqual(availableBefore, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsTrue(game.TurnManager.PlayCard(1, gaze.UID, targetCardUid: host.UID), "应可支付费用结附到角色上");
            JzWmFixture.Settle(game);
            Assert.IsTrue(ReferenceEquals(host, gaze.AttachedTo));

            var kept = game.CardManager.CreateCardInstance(JzWmFixture.Probe("保留的手牌"), 2);
            var discarded = game.CardManager.CreateCardInstance(JzWmFixture.Probe("选弃的手牌"), 2);
            game.ZoneManager.MoveToHand(kept, 2);
            game.ZoneManager.MoveToHand(discarded, 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            game.CombatManager.InputGateway = gateway;

            game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Strength, JzWmFixture.Area(game, 1), 2)
                .GetAwaiter().GetResult();
            Assert.AreEqual(0, gateway.PendingCount, "在另一地区获胜不触发");
            host.SetTapped(true);
            game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Strength, JzWmFixture.Area(game, 0), 1)
                .GetAwaiter().GetResult();
            Assert.AreEqual(0, gateway.PendingCount, "宿主已横置，即使本方在该地区获胜也不触发");
            host.SetTapped(false);

            game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Strength, JzWmFixture.Area(game, 0), 1)
                .GetAwaiter().GetResult();
            var targetRequest = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, targetRequest?.RequestKind);
            Assert.AreEqual(1, targetRequest.PlayerId);
            Assert.IsTrue(targetRequest.OptionPlayerIds.SequenceEqual(new[] { 2 }));
            gateway.AnswerPlayerAt(0, 2);
            JzWmFixture.Settle(game);

            var discardRequest = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discardRequest?.RequestKind);
            Assert.AreEqual(2, discardRequest.PlayerId);
            Assert.IsTrue(discardRequest.OptionUids.Contains(discarded.UID));
            Assert.IsTrue(discardRequest.OptionUids.Contains(kept.UID));
            gateway.AnswerAt(0, discarded.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone);
            Assert.AreEqual(CardZone.Hand, kept.CurrentZone);
        }

        [Scenario("SCN-BQ092-PLAY-AND-TWO-DISTINCT-TAPS")]
        public void TestBQ092_真实打出到地区_横置自身与本方秘社附属后获得本步骤临时费用()
        {
            var game = ReadyGame();
            JzWmFixture.Asset(game, 1, CardColor.Black);
            var center = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", FundCenterUid), 1);
            game.ZoneManager.MoveToHand(center, 1);
            var friendlyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(center, friendlyCouncil));
            string area = JzWmFixture.Area(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, center.UID, area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, center.CurrentZone);
            Assert.AreEqual(area, center.ZoneDetailId);

            var first = AddScarabAttachment(game, 1, null, JzWmFixture.Area(game, 1));
            var chosen = AddScarabAttachment(game, 1, friendlyCouncil);
            var enemy = AddScarabAttachment(game, 2, enemyCouncil);
            var tapped = AddScarabAttachment(game, 1, friendlyCouncil);
            tapped.SetTapped(true);
            var wrongTemplate = JzWmFixture.Probe("副名不符的附属");
            wrongTemplate.CategoryFlag = CardCategory.Attachment;
            var wrong = game.CardManager.CreateCardInstance(wrongTemplate, 1);
            game.ZoneManager.AttachAndRegister(wrong, friendlyCouncil);

            const string effectId = "BQ092_2_TapWithScarabForTemporaryMana";
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.PriorityPlayerId = 1;
            var pending = game.TurnManager.ActivateAbilityWithChoicesAsync(1, center.UID, effectId, null, -1);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request?.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { first.UID, chosen.UID }));
            Assert.IsFalse(request.OptionUids.Contains(center.UID));
            Assert.IsFalse(request.OptionUids.Contains(enemy.UID));
            Assert.IsFalse(request.OptionUids.Contains(tapped.UID));
            Assert.IsFalse(request.OptionUids.Contains(wrong.UID));
            Assert.IsFalse(center.IsTapped);
            Assert.IsFalse(chosen.IsTapped);
            int before = game.PlayerManager.GetTemporaryMana(1);
            gateway.AnswerAt(0, chosen.UID);
            Assert.IsTrue(pending.GetAwaiter().GetResult());
            Assert.IsTrue(center.IsTapped);
            Assert.IsTrue(chosen.IsTapped);
            Assert.IsFalse(first.IsTapped);
            Assert.AreEqual(before, game.PlayerManager.GetTemporaryMana(1), "入堆叠时只支付横置费用");
            JzWmFixture.Settle(game);
            Assert.AreEqual(before + 1, game.PlayerManager.GetTemporaryMana(1));
            game.TurnManager.EnterPhase(global::TurnManager.TurnPhase.ActionSecond);
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
        }

        [Scenario("SCN-BQ092-STALE-OR-CANCELLED-COST-LEAVES-SOURCE-UNTAPPED")]
        public void TestBQ092_代价选择取消或换版时两份横置均不支付()
        {
            const string effectId = "BQ092_2_TapWithScarabForTemporaryMana";
            var game = ReadyGame();
            string costArea = JzWmFixture.Area(game, 1);
            var center = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", FundCenterUid), 1);
            game.ZoneManager.AttachAndRegister(center, null, JzWmFixture.Area(game));
            // BQ091 符合代价限制，反复结附时不会另行收集进场触发。
            var chosen = AddScarabAttachment(game, 1, null, costArea);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            var pending = game.TurnManager.ActivateAbilityWithChoicesAsync(1, center.UID, effectId, null, -1);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);
            Assert.IsFalse(pending.GetAwaiter().GetResult());
            Assert.IsFalse(center.IsTapped);
            Assert.IsFalse(chosen.IsTapped);

            pending = game.TurnManager.ActivateAbilityWithChoicesAsync(1, center.UID, effectId, null, -1);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
            int oldVersion = chosen.VersionId;
            game.ZoneManager.MoveToHand(chosen, 1);
            game.ZoneManager.AttachAndRegister(chosen, null, costArea);
            Assert.IsTrue(oldVersion != chosen.VersionId);
            gateway.AnswerAt(0, chosen.UID);
            Assert.IsFalse(pending.GetAwaiter().GetResult());
            Assert.IsFalse(center.IsTapped);
            Assert.IsFalse(chosen.IsTapped);
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ039-HAND-GAMBIT")]
        [Scenario("SCN-BQ092-HAND-GAMBIT")]
        public void TestBQ039与BQ092_附属牌手牌博弈支付二费且弃自身_两席各自选牌()
        {
            foreach (var (uid, prefix) in new[] { (DreadGazeUid, "BQ039"), (FundCenterUid, "BQ092") })
            {
                var game = ReadyGame();
                game.PlayerManager.GrantTemporaryMana(1, 2);
                var source = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", uid), 1);
                game.ZoneManager.MoveToHand(source, 1);
                var high = JzWmFixture.Probe("P1展示牌");
                high.Cost = 7;
                var viewedByFirst = game.CardManager.CreateCardInstance(high, 1);
                var viewedBySecond = game.CardManager.CreateCardInstance(JzWmFixture.Probe("P2展示牌"), 2);
                foreach (int seat in new[] { 1, 2 })
                    game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(JzWmFixture.Probe($"P{seat}未选牌"), seat), seat);
                game.ZoneManager.MoveToHand(viewedByFirst, 1);
                game.ZoneManager.MoveToHand(viewedBySecond, 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());

                Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, $"{prefix}_3_MysticGambit2", null, -1)
                    .GetAwaiter().GetResult());
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                JzWmFixture.Settle(game);

                foreach (var (seat, own, other) in new[] { (1, viewedByFirst, viewedBySecond), (2, viewedBySecond, viewedByFirst) })
                {
                    var select = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, select?.RequestKind);
                    Assert.AreEqual(seat, select.PlayerId);
                    Assert.IsTrue(select.OptionUids.Contains(own.UID));
                    Assert.IsFalse(select.OptionUids.Contains(other.UID));
                    gateway.AnswerAt(0, own.UID);
                }

                var reward = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                Assert.AreEqual(1, reward.PlayerId);
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(viewedByFirst, game.TurnManager.GetDeckOf(1).Last());
                Assert.AreEqual(viewedBySecond, game.TurnManager.GetDeckOf(2).Last());
            }
        }

        [Scenario("SCN-BQ101-PLAY-FRIENDLY-HOST")]
        public void TestBQ101_只能打到本方角色上()
        {
            var game = ReadyGame();
            JzWmFixture.Asset(game, 1, CardColor.Purple);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("本方角色"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("敌方角色"), 2);
            var covert = JzWmFixture.Field(game, JzWmFixture.Probe("本方暗藏者"));
            covert.SetCovert(true);
            var vortex = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", VortexUid), 1);
            game.ZoneManager.MoveToHand(vortex, 1);

            Assert.AreEqual(4, vortex.PlayerTemplate.SecretValue);
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(vortex, covert));
            Assert.IsFalse(game.TurnManager.PlayCard(1, vortex.UID, targetCardUid: enemy.UID));
            Assert.AreEqual(CardZone.Hand, vortex.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsTrue(game.TurnManager.PlayCard(1, vortex.UID, targetCardUid: ally.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, vortex.CurrentZone);
            Assert.IsTrue(ReferenceEquals(ally, vortex.AttachedTo));
        }

        private static GameInitializer ReadyGame()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.FirstPlayerId = 1;
            game.PlayerManager.SetFirstPlayer(1);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static CardInstance AddScarabAttachment(GameInitializer game, int seat, CardInstance host, string area = null)
        {
            string realCard = host == null ? "BQ091_feiqishourongsuo" : "BQ095_shengjiachongyaoyejituanzongbu";
            var scarab = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", realCard), seat);
            game.ZoneManager.AttachAndRegister(scarab, host, area);
            return scarab;
        }

        [Scenario("SCN-BQ101-HOST-DEATH-UNSEAL-CHOICE")]
        public void TestBQ101_仅宿主死亡后从本方秘社选择角色并置于死亡地区()
        {
            var game = JzWmFixture.Game();
            var (vortex, host) = AttachVortex(game);
            var other = JzWmFixture.Field(game, JzWmFixture.Probe("其他角色"));
            var substituteHost = JzWmFixture.Field(game, JzWmFixture.Probe("其他封印宿主"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var otherCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var first = Seal(game, council, "第一张角色");
            var chosen = Seal(game, council, "第二张角色", faceDown: true);
            var spell = Seal(game, council, "非角色", CardCategory.Sorcery);
            var enemySeal = Seal(game, otherCouncil, "敌方秘社角色");
            var otherSeal = Seal(game, substituteHost, "其他宿主角色");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            Assert.IsTrue(game.CardManager.DestroyInstance(other, 2));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount, "其他同地区或外地区角色死亡均不应打开封印选择");

            Assert.IsTrue(game.CardManager.DestroyInstance(host, 2));
            JzWmFixture.Settle(game);
            var request = gateway.PendingRequestAt(0);
            Assert.IsNotNull(request);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.IsFalse(request.ForceChoice);
            Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { first.UID, chosen.UID }));
            Assert.IsTrue(request.OptionCardRefs.Any(reference => reference.Uid == chosen.UID));
            Assert.AreEqual(CardZone.Graveyard, vortex.CurrentZone, "宿主死后附属已入墓，能力仍能结算");
            Assert.AreEqual(CardZone.SealedZone, chosen.CurrentZone, "窗口挂起期间牌仍在原区");

            gateway.AnswerAt(0, chosen.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, chosen.CurrentZone);
            Assert.AreEqual(JzWmFixture.Area(game, 1), chosen.ZoneDetailId);
            Assert.IsFalse(chosen.IsCovert);
            Assert.IsFalse(chosen.IsSealedFaceDown);
            Assert.IsNull(chosen.SealedBy);
            Assert.IsFalse(council.SealedCards.Contains(chosen));
            foreach (var card in new[] { first, spell, enemySeal, otherSeal })
                Assert.AreEqual(CardZone.SealedZone, card.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ101-UNSEAL-DECLINE-OR-STALE")]
        public void TestBQ101_取消非法回包与选牌期间换版均不会解封()
        {
            foreach (var response in new[] { "取消", "非法", "换版" })
            {
                var game = JzWmFixture.Game();
                var (_, host) = AttachVortex(game);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var otherCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                var first = Seal(game, council, "首项");
                var chosen = Seal(game, council, "待选项");
                var ineligible = Seal(game, otherCouncil, "非本方秘社");
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.CardManager.DestroyInstance(host, 2));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);

                if (response == "换版")
                {
                    var version = chosen.VersionId;
                    game.ZoneManager.MoveToHand(chosen, 1);
                    Assert.IsTrue(game.TurnManager.SealCard(chosen, council));
                    Assert.IsTrue(chosen.VersionId != version);
                    gateway.AnswerAt(0, chosen.UID);
                }
                else if (response == "非法")
                    gateway.AnswerAt(0, ineligible.UID);
                else
                    gateway.CancelAt(0);

                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.SealedZone, first.CurrentZone, response);
                Assert.AreEqual(CardZone.SealedZone, chosen.CurrentZone, response);
                Assert.IsTrue(ReferenceEquals(council, chosen.SealedBy), response);
                Assert.IsTrue(ReferenceEquals(otherCouncil, ineligible.SealedBy), response);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        private static (CardInstance Attachment, CardInstance Host) AttachVortex(GameInitializer game)
        {
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("触发宿主"), area: 1);
            var vortex = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", VortexUid), 1);
            game.ZoneManager.AttachAndRegister(vortex, host);
            return (vortex, host);
        }

        private static CardInstance Seal(GameInitializer game, CardInstance host, string name,
            CardCategory category = CardCategory.Character, bool faceDown = false)
        {
            var template = JzWmFixture.Probe(name);
            template.CategoryFlag = category;
            var card = game.CardManager.CreateCardInstance(template, host.ControllerId);
            Assert.IsTrue(game.TurnManager.SealCard(card, host, faceDown));
            return card;
        }
    }
}
