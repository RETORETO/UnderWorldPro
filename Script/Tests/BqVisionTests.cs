using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BqVisionTests : TestRunner
    {
        private const string VisionUid = "BQ015_yuanjing";

        [Scenario("SCN-BQ015-UNIQUE-DECK-LIMIT")]
        public void TestBQ015_构筑可带一张愿景而不可带两张()
        {
            int minimum = GameDeckValidator.MinDeckCardCount;
            var deck = new DeckList { DeckName = "愿景构筑" };
            var filler = new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres",
                Copies = minimum - 1,
            };
            var vision = new DeckList.DeckEntry
            {
                TemplatePath = $"res://Cards/Data/PlayerCards/BQ/{VisionUid}.tres",
                Copies = 1,
            };
            deck.Cards.Add(filler);
            deck.Cards.Add(vision);
            deck.Councils.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/CouncilCards/CQ/MSCQ01_shuiyue.tres",
                Copies = 1,
            });
            var validator = new GameDeckValidator();
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _,
                out int count, out string error), $"一张愿景应通过：{error}");
            Assert.AreEqual(minimum, count);

            filler.Copies--;
            vision.Copies++;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _,
                out count, out error), "两张愿景应因唯一被拒绝");
            Assert.AreEqual(minimum, count);
            Assert.IsTrue(error?.Contains("愿景") == true && error.Contains("唯一"), error);
        }

        [Scenario("SCN-BQ015-NONRESPONSIVE-AND-SEAL-DECK")]
        public void TestBQ015_不能被响应且整副牌库封印到本方秘社()
        {
            var game = GameWithVision(out var vision);
            var alliedCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var ownDeck = game.TurnManager.GetDeckOf(1).ToArray();
            var enemyDeck = game.TurnManager.GetDeckOf(2).ToArray();
            Assert.IsTrue(ownDeck.Length > 1 && enemyDeck.Length > 0);
            int hand = game.TurnManager.GetHandOf(1).Count;
            var response = AddPayableHandCard(game, 2, "XQ", "XQ004_mochuxianshi");
            var covert = AddPayableHandCard(game, 2, "CQ", "CQ005_huanshenglingmakeximu");
            covert.SetCovert(true);
            game.ZoneManager.MoveToArea(covert, JzWmFixture.Area(game), 2);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, vision.UID));
            Assert.AreEqual(vision.UID, game.StackManager.Top?.SourceCardUid);
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(), "愿景入栈开启不能响应门禁");
            game.TurnManager.Pass(1);
            Assert.AreEqual(2, game.TurnManager.PriorityPlayerId, "对方先获得真实响应优先权");
            Assert.IsFalse(game.PlayerActionService.PlayCard(2, response.UID, targetCardUid: vision.UID));
            Assert.IsTrue(game.TurnManager.LastPlayDenyReason.Contains("不能被响应"), "拒绝应来自愿景的堆叠门禁");
            Assert.AreEqual(CardZone.Hand, response.CurrentZone);
            int responseMana = game.PlayerManager.GetAvailableMana(2);
            Assert.IsFalse(game.PlayerActionService.RevealCovert(2, covert.UID), "付费现身作为打出也不能响应愿景");
            Assert.AreEqual(responseMana, game.PlayerManager.GetAvailableMana(2));
            Assert.IsTrue(covert.IsCovert);
            Assert.IsTrue(game.TurnManager.GetDeckOf(1).SequenceEqual(ownDeck), "响应窗期间尚未封印");

            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, vision.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(), "处理完愿景即解除响应限制");
            Assert.AreEqual(0, game.TurnManager.GetDeckOf(1).Count);
            Assert.IsTrue(alliedCouncil.SealedCards.SequenceEqual(ownDeck), "真牌库所有牌都落到本方秘社且没有重复");
            Assert.IsTrue(ownDeck.All(card => card.CurrentZone == CardZone.SealedZone && card.SealedBy == alliedCouncil));
            Assert.AreEqual(0, enemyCouncil.SealedCards.Count);
            Assert.IsTrue(game.TurnManager.GetDeckOf(2).SequenceEqual(enemyDeck));
            Assert.AreEqual(hand - 1, game.TurnManager.GetHandOf(1).Count);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.RevealCovert(2, covert.UID), "愿景结算清理后可正常付费现身");
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-BQ015-MATCH-DRAW-LOCK")]
        public void TestBQ015_持续禁止本方抓牌_不导致空库判负也不触发替代()
        {
            var game = GameWithVision(out var vision);
            var replacement = AddPayableHandCard(game, 1, "BQ", "BQ076_xinnaoxitongzhongsushiyanshi");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, replacement.UID, targetUid: JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, replacement.CurrentZone);
            var sealedCard = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"), 1);
            game.ZoneManager.MoveToHand(sealedCard, 1);
            Assert.IsTrue(game.TurnManager.SealCard(sealedCard, replacement));
            var pending = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.TurnManager.HasDrawReplacementChoice(1, 1), "前置：脑叶替代可用");

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, vision.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, game.TurnManager.GetDeckOf(1).Count);
            var enemyTop = game.TurnManager.PeekDeckOf(2, 1).Single();
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartDraw);
            Assert.IsFalse(game.PlayerManager.IsGameOver, "禁抓时空库也不判抓牌失败");
            Assert.AreEqual(CardZone.Hand, enemyTop.CurrentZone, "对手在正常抓牌步骤照常抓牌");
            Assert.AreEqual(0, pending.PendingCount, "被禁止的抓牌不会开启抓牌替代窗");
            Assert.AreEqual(CardZone.SealedZone, sealedCard.CurrentZone);

            var returned = CouncilMarks.GetCouncil(game.ZoneManager, 1).SealedCards[0];
            game.TurnManager.ReturnCardToDeck(returned, 1, toTop: true);
            game.ZoneManager.MoveToHand(vision, 1);
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(0, game.TurnManager.DrawCardsForPlayer(1, 1));
            Assert.AreEqual(0, game.TurnManager.DrawFromBottomForPlayer(1, 1));
            Assert.AreEqual(CardZone.Deck, returned.CurrentZone, "源牌变区且回合结束后仍不能抽取回到牌库的牌");
            Assert.AreEqual(1, game.TurnManager.DrawFromBottomForPlayer(1, 1, countAsDraw: false));
            Assert.AreEqual(CardZone.Hand, returned.CurrentZone, "不计抓牌的区域搬运继续可用");

            game.SetInputGateway(null);
            game.ResetMatch();
            var newTop = game.TurnManager.PeekDeckOf(1, 1).Single();
            Assert.AreEqual(1, game.TurnManager.DrawCardsForPlayer(1, 1), "同一个权威实例重开后可再次抓牌");
            Assert.AreEqual(CardZone.Hand, newTop.CurrentZone);
        }

        [Scenario("SCN-BQ015-FAMOUS-NONASSET")]
        public void TestBQ015_真实非资产及法术磨入墓地触发传闻()
        {
            var game = GameWithVision(out var vision);
            Assert.IsTrue(vision.PlayerTemplate.IsUnique, "资源声明唯一");
            Assert.IsFalse(game.PlayerActionService.EstablishAsset(1, vision.UID), "实际建立资产入口拒绝愿景");
            Assert.AreEqual(CardZone.Hand, vision.CurrentZone);

            var host = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"), 1, 0);
            var mill = AddPayableHandCard(game, 2, "WM", "WM061_tuguitu");
            game.ZoneManager.MoveToDeckTop(vision, 1, toTop: true);
            var pending = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.PlayCard(2, mill.UID), "对手真实土归土将愿景从牌库磨入墓地");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, vision.CurrentZone);
            var target = pending.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind, "传闻收集实际选择宿主");
            Assert.IsTrue(target.OptionUids.Contains(host.UID));
            pending.AnswerAt(0, host.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, vision.CurrentZone);
            Assert.AreEqual(host, vision.SealedBy);
        }

        private static GameInitializer GameWithVision(out CardInstance vision)
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            vision = AddPayableHandCard(game, 1, "BQ", VisionUid);
            return game;
        }

        private static CardInstance AddPayableHandCard(GameInitializer game, int player, string pack, string uid)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            foreach (var req in card.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, player, req.Color);
            foreach (var req in card.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, player, (CardColor)0, req.Domain);
            game.PlayerManager.GrantTemporaryMana(player, card.PlayerTemplate.Cost + 2);
            return card;
        }
    }
}
