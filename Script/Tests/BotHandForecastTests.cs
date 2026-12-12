using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game;
using Script.IO;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotHandForecastTests : TestRunner
    {
        private static GameSnapshot Snapshot(int mana = 5) => new()
        {
            TurnCount = 3, FirstPlayerId = 1, PriorityPlayerId = 1, CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
            Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = mana }, new PlayerSnapshot { PlayerId = 2 } },
            View = new GameViewSnap { ViewerPlayerId = 1 },
            AreaCards = { new ZoneCardRef { Uid = "area", ZoneDetailId = "1" } },
        };

        private static ZoneCardRef Add(GameSnapshot snapshot, string uid, PlayerCardData card, CardZone zone)
        {
            if (card != null) CardTemplateLookup.RegisterTemplate(card);
            var row = new ZoneCardRef { Uid = uid, Zone = zone, ZoneOwnerId = 1, ControllerId = 1,
                TemplateUid = card?.UID, CurrentDefense = card?.Defense ?? 2,
                ZoneDetailId = zone == CardZone.AreaZone ? "area" : null };
            snapshot.Zones.Add(row);
            return row;
        }

        public void TestGraveDuelDirectArrivalIsReservedEvenWhenItIsTheOnlyMaterial()
        {
            var snapshot = Snapshot();
            snapshot.Players[0].EstablishAssetCount = 1;
            var monster = JzWmFixture.Load("CQ", "CQ031_shishaguaike");
            var card = Add(snapshot, "monster", monster, CardZone.Hand);
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = card.Uid, NormalPlayBlocked = true });
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snapshot, 1, costOf: _ => monster.Cost,
                context: new BotBrain.ActionContext { Archetype = "black-purple-criminals", CanEstablish = _ => true }).Value;
            var tactics = new BotTactics(snapshot, 1, "black-purple-criminals");
            Assert.AreEqual(140.0, tactics.AssetCommitmentPenalty(card, 5, null));
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind);
            Assert.AreEqual(1, tactics.EndHandForecast(1).Projected);
            card.PrintedEffectsSuppressed = true;
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, Decide().Kind);
            Assert.AreEqual(0, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
        }

        public void TestHardAcquisitionPrefersExpendableMaterialWithoutBanningTheGraveRole()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.TurnCount = 3;
            foreach (var card in game.ZoneManager.GetZoneCards(CardZone.Hand, 1).ToArray())
                game.ZoneManager.MoveToExiled(card);
            var future = JzWmFixture.Probe("future_grave_role");
            future.Cost = 1;
            future.Strength = 1;
            future.EffectDataList.Add(new EffectData { Scope = ZoneScope.Graveyard, Timing = EffectTiming.OnSecretDuelWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Actions = { new EffectAction { Verb = ActionVerb.MoveToZone, Args = { "自身", "争夺区" } } } });
            var spare = JzWmFixture.Probe("future_spare");
            spare.Cost = 1;
            var deck = game.DeckManager.GetDeckPlayer1();
            deck.Clear();
            var native = game.CardManager.CreateCardInstance(future, 1);
            var material = game.CardManager.CreateCardInstance(spare, 1);
            deck.AddRange(new[] { native, material });
            HardBotLibraryPolicy.Attach(game, 1, "future-deck");
            game.DeckManager.PrepareBotDeck(1, BotLibraryPurpose.Draw);
            Assert.AreEqual(material, deck[0], "手牌紧缺时应取可消耗的材料");
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(JzWmFixture.Probe("hold-" + i), 1), 1);
            game.DeckManager.PrepareBotDeck(1, BotLibraryPurpose.Draw);
            Assert.AreEqual(native, deck[0], "无需材料加分时仍按角色本身的战力取牌");
        }

        private static GameSnapshot CastWindow(int spells, int stock)
        {
            var snapshot = Snapshot(spells);
            var spell = new PlayerCardData { UID = "forecast_spell", Cost = 1, CategoryFlag = CardCategory.Sorcery,
                SubCategories = { "法术" }, EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast,
                    Actions = { new EffectAction { Verb = ActionVerb.DealDamage, Args = { "1", "目标" } } } } } };
            for (int i = 0; i < spells; i++) Add(snapshot, "cast-" + i, spell, CardZone.Hand);
            for (int i = 0; i < stock; i++) Add(snapshot, "deck-" + i, null, CardZone.Deck);
            var silver = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe");
            Add(snapshot, "silver-a", silver, CardZone.AreaZone);
            Add(snapshot, "silver-b", silver, CardZone.AreaZone);
            return snapshot;
        }

        public void TestThreeAffordableSpellsCountForRecoveryButAFourthDoesNot()
        {
            var snapshot = CastWindow(3, 30);
            Assert.AreEqual(6, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            snapshot.Players[0].AvailableMana = 2;
            Assert.AreEqual(5, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            Assert.AreEqual(7, new BotTactics(CastWindow(4, 30), 1).EndHandForecast(1).Projected);
        }

        public void TestOptionalRefillsShareOneSafeBudgetAfterQueuedDraws()
        {
            var snapshot = CastWindow(3, 5);
            snapshot.Stack.Add(new StackEntrySnap { ControllerId = 1, P1PendingDraw = 1 });
            var tactics = new BotTactics(snapshot, 1);
            Assert.AreEqual(2, tactics.LibraryBudget());
            Assert.AreEqual(3, tactics.EndHandForecast(1).Projected, "已入栈抓一只预扣一次，三次施法共用剩余两张");

            snapshot = CastWindow(1, 2);
            tactics = new BotTactics(snapshot, 1);
            Assert.AreEqual(0, tactics.LibraryBudget());
            Assert.AreEqual(0, tactics.EndHandForecast(1).Projected);
            snapshot.Stack.Add(new StackEntrySnap { ControllerId = 1, P1PendingDraw = 1 });
            Assert.AreEqual(1, new BotTactics(snapshot, 1).EndHandForecast(1).Projected, "入栈抓牌仍需计入");
        }
    }
}
