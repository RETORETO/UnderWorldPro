using System.Linq;
using System.Threading.Tasks;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotUpstreamParityTests : TestRunner
    {
        private const string BakuEffect = "MSJC010_3_UnsealCharacterToArea";

        private static GameSnapshot Snapshot() => new GameSnapshot
        {
            TurnCount = 3, FirstPlayerId = 1, PriorityPlayerId = 1, CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
            Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = 5 }, new PlayerSnapshot { PlayerId = 2 } },
            View = new GameViewSnap { ViewerPlayerId = 1 },
        };

        private static ZoneCardRef Add(GameSnapshot snapshot, string uid, PlayerCardData template, CardZone zone, int seat = 1)
        {
            if (template != null) CardTemplateLookup.RegisterTemplate(template);
            var row = new ZoneCardRef { Uid = uid, Zone = zone, ZoneOwnerId = seat, ControllerId = seat,
                TemplateUid = template?.UID, CurrentPower = template?.Power ?? 0, CurrentDefense = template?.Defense ?? 2,
                ZoneDetailId = zone == CardZone.AreaZone ? "area" : null };
            snapshot.Zones.Add(row);
            return row;
        }

        public void TestBakuBindsAuthorityQuotedRegionMaterialsAndPayload()
        {
            var game = JzWmFixture.Game();
            var template = CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JC/MSJC010_mozu.tres");
            Assert.IsNotNull(template);
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, template));
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).First(row => row.CouncilTemplate?.UID == template.UID);
            for (int i = 0; i < 5; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            foreach (var data in new[] { JzWmFixture.Load("BQ", "BQ005_duozhongmengjingmigong"),
                new PlayerCardData { UID = "audit_baku_material_a", CategoryFlag = CardCategory.Sorcery },
                new PlayerCardData { UID = "audit_baku_material_b", CategoryFlag = CardCategory.Sorcery } })
            {
                var card = game.CardManager.CreateCardInstance(data, 1);
                Assert.IsTrue(game.TurnManager.SealCard(card, council));
            }
            var snapshot = game.BuildSnapshotFor(1);
            var quote = snapshot.View.ActivationAbilities.Single(row => row.SourceUid == council.UID && row.EffectId == BakuEffect);
            Assert.IsTrue(quote.Activatable, quote.BlockReason);
            Assert.AreEqual(3, quote.PaymentOptions.Single(row => row.Slot == ActivationCostSlot.Cards).Candidates.Count);
            Assert.IsTrue(BotBrain.CanPlanAction(snapshot, 1));
            snapshot.View.ActivationAbilities.RemoveAll(row => row != quote);
            snapshot.Zones.RemoveAll(row => row.Zone == CardZone.Hand);
            var effect = template.ActivationOptions.SelectMany(option => option.EffectDataList).Single(row => row.EffectId == BakuEffect);
            foreach (var area in quote.LegalAreaUids) Assert.IsTrue(snapshot.AreaCards.Any(row => row.Uid == area));
            var tactics = new BotTactics(snapshot, 1, "yellow-purple-baku");
            Assert.IsTrue(quote.LegalAreaUids.Count > 0);
            var scored = quote.LegalAreaUids.Select(area => tactics.BakuUnsealPlan(quote, area)).ToArray();
            Assert.IsTrue(scored.Any(plan => plan.Value > 0),
                $"plans={string.Join(",", scored.Select(plan => plan.Value))} seals={string.Join(",", snapshot.Zones
                    .Where(row => row.Zone == CardZone.SealedZone).Select(row => $"{row.TemplateUid}:{row.SealedByUid}"))}");
            var action = BotBrain.DecideAction(snapshot, 1, abilityIsSafe: (_, _) => false, context: new BotBrain.ActionContext
            {
                Archetype = "yellow-purple-baku", Difficulty = BotDifficulty.Hard,
                TemplateOf = uid => game.CardManager.GetInstance(uid)?.PlayerTemplate,
                AbilityOf = (uid, id) => uid == council.UID && id == BakuEffect ? effect : null,
                AbilityCost = (uid, id) => id == BakuEffect ? 4 : 0,
                CanPayScoredAbilityCost = (uid, id) => uid == council.UID && id == BakuEffect,
            }).Value;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, action.Kind);
            var materials = action.ActivationMaterials[ActivationCostSlot.Cards].Select(row => row.Uid).ToList();
            Assert.AreEqual(2, materials.Count);
            Assert.IsTrue(quote.LegalAreaUids.Contains(action.ActivationArea));
            Assert.AreEqual("BQ005_duozhongmengjingmigong", game.CardManager.GetInstance(action.ActivationPayload).PlayerTemplate.UID);
            var request = new ChoiceRequest { SourceUid = council.UID, SourceEffectId = BakuEffect,
                RequestKind = ChoiceRequest.Kind.SelectTarget, OptionUids = quote.LegalAreaUids };
            Assert.AreEqual(action.ActivationArea, SmartBotClient.PlannedActivationAnswer(request, action).SelectedUid);
            request.ActivationCost = ActivationCostSlot.Cards;
            request.OptionUids = quote.PaymentOptions.Single(row => row.Slot == ActivationCostSlot.Cards)
                .Candidates.Select(row => row.Uid).ToList();
            Assert.IsTrue(materials.SequenceEqual(SmartBotClient.PlannedActivationAnswer(request, action).SelectedUids));
            request.ActivationCost = ActivationCostSlot.None;
            request.RequestKind = ChoiceRequest.Kind.SelectZoneCard;
            request.OptionUids = new() { action.ActivationPayload };
            Assert.AreEqual(action.ActivationPayload, SmartBotClient.PlannedActivationAnswer(request, action).SelectedUid);
            request.OptionUids.Clear();
            Assert.IsTrue(SmartBotClient.PlannedActivationAnswer(request, action) == null);

            var gateway = new PlannedUnsealGateway(action);
            game.TurnManager.InputGateway = gateway;
            game.EffectEngine.InputGateway = gateway;
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, BakuEffect, null, -1)
                .GetAwaiter().GetResult());
            Assert.AreEqual(action.ActivationArea, game.StackManager.Top.TargetAreaId);
            JzWmFixture.Settle(game);
            var returned = game.CardManager.GetInstance(action.ActivationPayload);
            Assert.AreEqual(CardZone.AreaZone, returned.CurrentZone);
            Assert.AreEqual(action.ActivationArea, returned.ZoneDetailId);
            Assert.IsTrue(gateway.ReturnedPayload);
            Assert.IsTrue(materials.All(uid => game.CardManager.GetInstance(uid).CurrentZone == CardZone.Deck));
        }

        private sealed class PlannedUnsealGateway(BotBrain.PlannedAction action) : IInputGateway
        {
            internal bool ReturnedPayload;

            public Task<ChoiceResult> RequestChoice(int seat, ChoiceRequest request)
            {
                var answer = SmartBotClient.PlannedActivationAnswer(request, action);
                if (request.RequestKind == ChoiceRequest.Kind.SelectZoneCard && request.SourceEffectId == BakuEffect)
                    ReturnedPayload = answer?.SelectedUid == action.ActivationPayload;
                return Task.FromResult(answer ?? new ChoiceResult { RequestId = request.RequestId, Cancelled = true });
            }
        }

        public void TestPublicArrivalUsesStructuredAndCompoundTargetFilters()
        {
            var snap = Snapshot();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" });
            var weak = JzWmFixture.Probe("audit_target_weak", "人类");
            Add(snap, "current", weak, CardZone.AreaZone, 2);
            var incoming = JzWmFixture.Probe("audit_target_incoming", "人类");
            incoming.Power = 8; incoming.Strength = 8;
            CardTemplateLookup.RegisterTemplate(incoming);
            snap.Stack.Add(new StackEntrySnap { SourceUid = "incoming", SourceTemplateUid = incoming.UID, ControllerId = 2, OwnerId = 2,
                BoardArrival = new StackArrivalSnap("area", null, false, false) });
            var tap = new EffectData { Target = new TargetSpec { Kind = TargetKind.Character },
                Actions = { new EffectAction { Verb = ActionVerb.Tap, Args = { "目标" } } } };
            double Score() => new BotTactics(snap, 1).FastRemovalTiming("current", "response", tap, false, new[] { "current" });
            var simple = Score();
            tap.Target.StructuredFilter = true;
            tap.Target.Filter = "子类别:人类";
            Assert.IsTrue(DeckSearchFilter.Matches(tap.Target.Filter, new Script.Game.Entities.CardInstance(incoming, "incoming")));
            var filtered = Score();
            Assert.IsTrue(simple < 0);
            Assert.AreEqual(simple, filtered);
            tap.Target.Filter = "子类别:吸血鬼";
            Assert.AreEqual(0.0, Score());
            tap.Target.SpecAlt = new TargetSpec { Kind = TargetKind.Character, StructuredFilter = true, Filter = "子类别:人类" };
            Assert.AreEqual(simple, Score());
        }

        public void TestEndHandForecastCountsOnlyEligibleCastDrawTriggers()
        {
            var snap = Snapshot();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" });
            var spell = new PlayerCardData { UID = "audit_refill_spell", Cost = 1, CategoryFlag = CardCategory.Sorcery,
                SubCategories = { "法术" }, EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast,
                    Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "2", "自己" } } } } } };
            Add(snap, "spell", spell, CardZone.Hand);
            for (int i = 0; i < 8; i++) Add(snap, "deck-" + i, null, CardZone.Deck);
            int Before() => new BotTactics(snap, 1).EndHandForecast(1).Projected;
            Assert.AreEqual(2, Before());
            var silver = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe");
            Assert.IsTrue(silver.EffectDataList.Any(effect => effect.EffectId == "XG001_1_DrawOnSorcery" &&
                effect.EventCardFilter.Contains("法术")));
            var engine = Add(snap, "silver", silver, CardZone.AreaZone);
            Add(snap, "their-silver", silver, CardZone.AreaZone, 2);
            Assert.AreEqual(3, Before());
            engine.PrintedEffectsSuppressed = true;
            Assert.AreEqual(2, Before());
        }

        public void TestTimeFlowKeepsTheDiscountFollowupWithAComparableAlternativeBid()
        {
            var snap = Snapshot();
            var follow = JzWmFixture.Load("XG", "XG014_xiumiezhe");
            var substitute = JzWmFixture.Load("JZ", "JZ042_morizhongjianglin");
            Add(snap, "discount-payoff", follow, CardZone.Hand);
            Add(snap, "other-bid", substitute, CardZone.Hand);
            var req = new ChoiceRequest { RequestId = "audit-duel", PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.SelectHandCard, SourceEffectId = "BH024_2_DuelTimeMarkersAndDestroyArea",
                OptionUids = new() { "discount-payoff", "other-bid" }, SecretDuelScores = new() { 9, 8 } };
            var result = BotBrain.DecideChoice(req, snap, 1, uid => uid == "discount-payoff" ? follow.Cost : substitute.Cost,
                uid => uid == "discount-payoff" ? follow : substitute, null, null, BotDifficulty.Normal, "red-monastery", null);
            Assert.AreEqual("other-bid", result.SelectedUid);
            req.SecretDuelScores[1] = 1;
            result = BotBrain.DecideChoice(req, snap, 1, uid => uid == "discount-payoff" ? follow.Cost : substitute.Cost,
                uid => uid == "discount-payoff" ? follow : substitute, null, null, BotDifficulty.Normal, "red-monastery", null);
            Assert.AreEqual("discount-payoff", result.SelectedUid);
        }

        public void TestHardRedDrawRechecksWhatTheSwitchedCouncilCanCast()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.TurnCount = 2;
            var doom = CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JZ/MSJZ03_morizhong.tres");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, doom));
            for (int i = 0; i < 7; i++) JzWmFixture.Asset(game, 1, CardColor.Red);
            for (int i = 0; i < 4; i++) JzWmFixture.Asset(game, 2, CardColor.Green);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            var hunter = JzWmFixture.Load("XG", "XG036_baoliudilieren");
            var disaster = JzWmFixture.Load("BQ", "BQ047_mieshimo");
            var tactics = new BotTactics(game.BuildSnapshotFor(1), 1, "red-monastery");
            Assert.IsTrue(tactics.DoomBlocks(hunter));
            Assert.IsFalse(tactics.DoomBlocks(disaster));
            var deck = game.DeckManager.GetDeckPlayer1();
            deck.Clear();
            deck.Add(game.CardManager.CreateCardInstance(disaster, 1));
            deck.Add(game.CardManager.CreateCardInstance(hunter, 1));
            HardBotLibraryPolicy.Attach(game, 1, "red-monastery");
            game.DeckManager.PrepareBotDeck(1, Script.Game.BotLibraryPurpose.Draw);
            Assert.AreEqual(disaster.UID, deck[0].PlayerTemplate.UID);
        }
        public void TestBlueBloodServantSpendsItselfForImmediateRefill()
        {
            const string effectId = "JC028_A_ReturnAsBloodAttachment";
            var game = JzWmFixture.Game();
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            var servant = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC028_xianxuenupu"));
            var host = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ030_caidingguan"));
            var snapshot = game.BuildSnapshotFor(1);
            Assert.IsTrue(BotBrain.CanPlanAction(snapshot, 1));
            var quote = snapshot.View.ActivationAbilities.Single(row => row.SourceUid == servant.UID && row.EffectId == effectId);
            Assert.IsTrue(quote.Activatable, quote.BlockReason);
            Assert.IsTrue(snapshot.View.AbilityTargets.Single(row => row.SourceUid == servant.UID && row.EffectId == effectId).TargetUids.Contains(host.UID));
            snapshot.View.ActivationAbilities.RemoveAll(row => row != quote);
            snapshot.Zones.RemoveAll(row => row.Zone == CardZone.Hand);
            var effect = servant.PlayerTemplate.EffectDataList.Single(row => row.EffectId == effectId);
            Assert.IsTrue(effect.ActivateCondition.Contains("牺牲本"));
            var context = new BotBrain.ActionContext
            {
                Archetype = "blue-dragon-feast", Difficulty = BotDifficulty.Hard,
                TemplateOf = uid => game.CardManager.GetInstance(uid)?.PlayerTemplate,
                AbilityOf = (uid, id) => uid == servant.UID && id == effectId ? effect : null,
                CanPayScoredAbilityCost = (_, _) => true,
            };
            var decision = BotBrain.DecideAction(snapshot, 1, abilityIsSafe: (_, _) => false, context: context).Value;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, decision.Kind);
            Assert.AreEqual(host.UID, decision.Args[2]);
            snapshot.Zones.Find(row => row.Uid == host.UID).PrintedEffectsSuppressed = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass,
                BotBrain.DecideAction(snapshot, 1, abilityIsSafe: (_, _) => false, context: context).Value.Kind);
        }

        public void TestRewardAccountsForProjectedHandOverflow()
        {
            var snapshot = Snapshot();
            var ours = Add(snapshot, "ours", null, CardZone.CouncilZone);
            var theirs = Add(snapshot, "theirs", null, CardZone.CouncilZone, 2);
            ours.Counters[CouncilMarks.Secret] = 2;
            theirs.Counters[CouncilMarks.Secret] = 1;
            for (int i = 0; i < 9; i++) Add(snapshot, "hand-" + i, null, CardZone.Hand);
            for (int i = 0; i < 7; i++) Add(snapshot, "foe-" + i, null, CardZone.Hand, 2);
            var request = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTarget,
                OptionUids = new() { SecretDuelRule.OwnSecretOption, SecretDuelRule.ExposeOpponentOption } };
            var policy = new BotChoicePolicy(request, snapshot, 1, null, null, null, null, BotDifficulty.Normal,
                new BotTactics(snapshot, 1), null, "blue-dragon-feast");
            Assert.AreEqual(SecretDuelRule.OwnSecretOption, policy.SecretDuelReward("blue-dragon-feast"));
            snapshot.Zones.RemoveAll(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == 1);
            policy = new BotChoicePolicy(request, snapshot, 1, null, null, null, null, BotDifficulty.Normal,
                new BotTactics(snapshot, 1), null, "blue-dragon-feast");
            Assert.AreEqual(SecretDuelRule.ExposeOpponentOption, policy.SecretDuelReward("blue-dragon-feast"));
        }

        public void TestAssetActionKeepsANativeGraveReturnCard()
        {
            var snapshot = Snapshot();
            snapshot.Players[0].EstablishAssetCount = 1;
            var grave = JzWmFixture.Probe("native-duel-return");
            grave.Cost = 8;
            grave.EffectDataList.Add(new EffectData { Scope = ZoneScope.Graveyard, Timing = EffectTiming.OnSecretDuelWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Actions = { new EffectAction { Verb = ActionVerb.MoveToZone, Args = { "自身", "手牌" } } } });
            var material = JzWmFixture.Probe("spare-material");
            Add(snapshot, "grave", grave, CardZone.Hand);
            Add(snapshot, "spare", material, CardZone.Hand);
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spare", NormalPlayBlocked = true });
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "grave", NormalPlayBlocked = true });
            var move = BotBrain.DecideAction(snapshot, 1, costOf: uid => uid == "grave" ? 8 : 0,
                context: new BotBrain.ActionContext { CanEstablish = _ => true }).Value;
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, move.Kind);
            Assert.AreEqual("spare", move.Args[0]);
        }

        public void TestWindowsCannotShareOneCostCardOrOverspendRenown()
        {
            var payment = new[] { new ActivationPaymentSnap("material", ActionVerb.Sacrifice) };
            var options = new[]
            {
                new BotTactics.WindowSpend("one", "stack", 1, 36, Materials: payment, Renown: 1),
                new BotTactics.WindowSpend("two", "battle", 1, 34, Materials: payment),
                new BotTactics.WindowSpend("material", "tie", 1, 30),
                new BotTactics.WindowSpend("three", "claim", 1, 29, Renown: 1),
            };
            Assert.AreEqual(new BotTactics.WindowBudget(2, 63), BotTactics.PlanWindowBudget(options, 3, renown: 1));
            Assert.AreEqual(new BotTactics.WindowBudget(2, 65), BotTactics.PlanWindowBudget(options, 3, renown: 2));
        }
        public void TestHandForecastUsesLegalQuoteAndSpendsSingleUseDiscountOnlyOnce()
        {
            var snapshot = Snapshot();
            snapshot.Players[0].AvailableMana = 2;
            var area = new ZoneCardRef { Uid = "area", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" };
            snapshot.AreaCards.Add(area);
            var spell = new PlayerCardData
            {
                UID = "audit_targeted_discount", Cost = 4, CategoryFlag = CardCategory.Sorcery,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast,
                    Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                    Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "2" } } } } },
            };
            Add(snapshot, "spell-one", spell, CardZone.Hand);
            Add(snapshot, "spell-two", spell, CardZone.Hand);
            Add(snapshot, "target", JzWmFixture.Probe("legal-target"), CardZone.AreaZone, 2);
            for (int i = 0; i < 8; i++) Add(snapshot, "stock-" + i, null, CardZone.Deck);
            snapshot.CostMods.Add(new CostModSnap { PlayerId = 1, Amount = 3, ConsumeOnce = true });
            Assert.AreEqual(2, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell-one", TargetUids = { "target" } });
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell-two", TargetUids = { "target" } });
            Assert.AreEqual(3, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            snapshot.CostMods[0].ConsumeOnce = false;
            Assert.AreEqual(4, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
        }

        public void TestHardMillUsesDeclaredBatchFilterAndPreservesTheWheel()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.TurnCount = 3;
            var witness = JzWmFixture.Probe("grave-witness");
            witness.EffectDataList.Add(new EffectData
            {
                Timing = EffectTiming.OnDeckCardsEnteredGraveyard, Scope = ZoneScope.AreaZone,
                EventCardRelation = "本方", EventCardFilter = "子类别:人类",
                Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "1" } } },
            });
            JzWmFixture.Field(game, witness);
            var wheel = JzWmFixture.Load("XQ", "XQ002_lunhuimiyi");
            var deck = game.DeckManager.GetDeckPlayer1();
            deck.Clear();
            var reserve = game.CardManager.CreateCardInstance(wheel, 1);
            deck.Add(reserve);
            var human = JzWmFixture.Probe("wanted-human", "人类");
            human.Cost = 2;
            var preferred = game.CardManager.CreateCardInstance(human, 1);
            for (int i = 0; i < 4; i++) deck.Add(game.CardManager.CreateCardInstance(JzWmFixture.Probe("other-" + i, "异怪"), 1));
            deck.Add(preferred);
            HardBotLibraryPolicy.Attach(game, 1, "yellow-white-spells");
            game.DeckManager.PrepareBotDeck(1, Script.Game.BotLibraryPurpose.Graveyard);
            Assert.AreEqual(preferred, deck[0]);
            Assert.AreEqual(reserve, deck[^1]);
        }
        public void TestFilteredSweepProjectsTwoPublicActionsInTheDeclaredOrder()
        {
            var game = JzWmFixture.Game();
            var caster = JzWmFixture.Field(game, JzWmFixture.Probe("public-sweep-source"));
            var area = JzWmFixture.Area(game);
            var effect = new EffectData
            {
                EffectId = "public-sweep",
                Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea,
                    CanTargetSelf = true, Filter = "子类别:人类" },
                Actions =
                {
                    new EffectAction { Verb = ActionVerb.Tap, Args = { "目标" } },
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = { "1", "目标" }, ThenDependent = true },
                },
            };
            game.StackManager.Push(new Script.Game.Entities.StackEntry(1, caster.UID)
                { SourceCard = caster, EffectDataEffect = effect, TargetAreaId = area });
            var entry = game.StackManager.ToSnapshot().Single();
            var sweep = entry.BoardSteps.Single().Change.Sweep;
            Assert.AreEqual(2, sweep.Actions.Count);
            Assert.AreEqual(ActionVerb.Tap, sweep.Actions[0].Verb);
            Assert.AreEqual(ActionVerb.DealDamage, sweep.Actions[1].Verb);
            Assert.IsTrue(sweep.Actions[1].DependsOnPrior);
            var snapshot = Snapshot();
            snapshot.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            snapshot.AreaCards.Add(new ZoneCardRef { Uid = area, ZoneDetailId = "1" });
            Add(snapshot, "human", JzWmFixture.Probe("human-investigator", "人类"), CardZone.AreaZone).ZoneDetailId = area;
            Add(snapshot, "monster", JzWmFixture.Probe("enemy-investigator", "异怪"), CardZone.AreaZone, 2).ZoneDetailId = area;
            snapshot.Zones.Find(card => card.Uid == "human").CurrentInvestigation = 4;
            snapshot.Zones.Find(card => card.Uid == "monster").CurrentInvestigation = 2;
            Add(snapshot, "stock", null, CardZone.Deck);
            Assert.AreEqual(1, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            snapshot.Stack.Add(entry);
            Assert.AreEqual(0, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
        }

        public void TestPublicDeathActivatesADeclaredGraveyardThreshold()
        {
            var snapshot = Snapshot();
            snapshot.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            snapshot.AreaCards.Add(new ZoneCardRef { Uid = "area", ZoneDetailId = "1" });
            var lifeline = JzWmFixture.Load("CQ", "CQ026_mutianshiliruier");
            Add(snapshot, "watch", lifeline, CardZone.AreaZone).CurrentInvestigation = 0;
            var victim = Add(snapshot, "victim", JzWmFixture.Probe("grave-victim"), CardZone.AreaZone);
            victim.OwnerId = 1;
            for (int i = 0; i < 6; i++) Add(snapshot, "grave-" + i, null, CardZone.Graveyard);
            Add(snapshot, "stock", null, CardZone.Deck);
            Assert.AreEqual(0, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
            snapshot.Stack.Add(new StackEntrySnap { ControllerId = 2,
                BoardChange = new StackBoardChangeSnap(ActionVerb.Destroy, victim.Uid, null, false, false) });
            Assert.AreEqual(1, new BotTactics(snapshot, 1).EndHandForecast(1).Projected);
        }
    }
}
