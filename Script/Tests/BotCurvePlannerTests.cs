using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests : TestRunner
    {
        private sealed class Position
        {
            internal readonly GameSnapshot Snap = new()
            {
                PriorityPlayerId = 1, FirstPlayerId = 1, CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                TurnCount = 2, View = new GameViewSnap { ViewerPlayerId = 1 },
                Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = 2, EstablishAssetCount = 1 },
                                  new PlayerSnapshot { PlayerId = 2 } },
                AreaCards = new() { new ZoneCardRef { Uid = "a" }, new ZoneCardRef { Uid = "b" } }
            };
            private readonly Dictionary<string, PlayerCardData> _templates = new();
            internal List<ZoneCardRef> Hand => Snap.Zones.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == 1).ToList();
            internal BotBrain.ActionContext Context => new()
            {
                PlanCurve = true, TemplateOf = uid => _templates[uid], Difficulty = BotDifficulty.Hard, CanEstablish = _ => true
            };
            internal BotCurvePlanner Plan(int mana) => new(Snap, 1, Hand, Context, mana);
            internal ZoneCardRef Add(string id, string code, CardZone zone = CardZone.Hand, int seat = 1, string area = null)
            {
                var template = ChoiceSpecTextSource.LoadByCardId(code);
                _templates[id] = template;
                var card = new ZoneCardRef { Uid = id, TemplateUid = template.UID, Zone = zone, ZoneOwnerId = seat,
                    ZoneDetailId = area, ControllerId = seat, OwnerId = seat, CurrentDefense = template.Defense,
                    CurrentPower = template.Power, CurrentInvestigation = template.Investigation };
                Snap.Zones.Add(card);
                return card;
            }
        }

        public void TestDeployEyeChecksSeparateAssetForNextRound()
        {
            var p = new Position();
            p.Add("eye", "XQ028");
            p.Add("first", "XQ029", CardZone.AssetZone);
            BotCurvePlanner Plan() => new(p.Snap, 1, p.Hand, new BotBrain.ActionContext
            {
                TemplateOf = p.Context.TemplateOf, CanEstablish = _ => true, Difficulty = BotDifficulty.Medium,
                PlanOptions = BotCurvePlanner.Options("curve-open-eye")
            }, 1);
            Assert.IsTrue(Plan().DeploymentLoss("eye") > 0);
            p.Add("spare", "JC076");
            Assert.AreEqual(0d, Plan().DeploymentLoss("eye"));
            Assert.IsTrue(Plan().Commitment("eye") > 0);
        }

        private static Position RefillPosition()
        {
            var p = new Position();
            p.Snap.AreaCards[0].ZoneDetailId = "1";
            p.Snap.AreaCards[1].ZoneDetailId = "2";
            p.Add("spell", "JC049");
            p.Add("low", "JC043", CardZone.AreaZone, area: "a");
            p.Add("eye", "JC044", CardZone.AreaZone, area: "b");
            for (int i = 0; i < 8; ++i) p.Add("deck" + i, "JC042", CardZone.Deck);
            p.Snap.View.QuickPlayUids = new() { "spell" };
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell" });
            return p;
        }

        public void TestWhisperNeedsFaceUpPaymentAndWaitsWithFullHand()
        {
            var p = RefillPosition();
            bool Offered(string strategy)
            {
                bool seen = false;
                BotBrain.DecideAction(p.Snap, 1, context: new BotBrain.ActionContext
                {
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options(strategy),
                    Difficulty = BotDifficulty.Medium, TemplateOf = p.Context.TemplateOf,
                    ObserveCandidate = action => seen |= action.Key == "play:spell"
                });
                return seen;
            }
            Assert.IsTrue(Offered("curve-patient"));
            p.Add("x", "JC052");
            p.Add("y", "JC094");
            Assert.IsTrue(Offered("curve-host"));
            Assert.IsTrue(!Offered("curve-patient"));
            foreach (var c in p.Snap.Zones.Where(c => c.Zone == CardZone.AreaZone)) c.IsCovert = true;
            p.Add("skull", "JZ040", CardZone.AttachedZone, area: "a");
            Assert.IsTrue(!Offered("curve-host"));
        }

        public void TestReleasedBellWaitsForInvestigationBeforeSacrificingHerald()
        {
            foreach (var level in System.Enum.GetValues<BotDifficulty>())
            {
                var deck = Script.IO.BotDeckCatalog.Profiles.First(d => d.Id == "red-black-bell");
                var release = BotRelease.Resolve(deck.DeckPath, level);
                var p = RefillPosition();
                p.Snap.TurnCount = 5;
                p.Snap.CombatAreaNo = 2;
                p.Snap.Zones.First(c => c.Uid == "low").Zone = CardZone.Graveyard;
                var eye = p.Snap.Zones.First(c => c.Uid == "eye");
                eye.CurrentStrength = 1;
                p.Add("enemy", "JC086", CardZone.AreaZone, 2, "b").CurrentStrength = 2;
                p.Add("other1", "JC052");
                p.Add("other2", "JC094");
                bool UsesWhisper(TurnManager.TurnPhase phase)
                {
                    p.Snap.CurrentPhase = (int)phase;
                    bool offered = false;
                    var choice = BotBrain.DecideAction(p.Snap, 1, context: new BotBrain.ActionContext
                    {
                        PlanCurve = BotCurvePlanner.IsCurve(release.Strategy),
                        PlanOptions = BotCurvePlanner.Options(release.Strategy), Archetype = deck.Id,
                        Difficulty = level, TemplateOf = p.Context.TemplateOf,
                        ObserveCandidate = a => offered |= a.Key == "play:spell"
                    });
                    return phase == TurnManager.TurnPhase.ActionFirst ? offered : choice?.Key == "play:spell";
                }
                Assert.IsTrue(!UsesWhisper(TurnManager.TurnPhase.ActionFirst), $"{level} should keep the eye");
                foreach (var c in p.Hand.Where(c => c.Uid != "spell")) c.Zone = CardZone.Graveyard;
                Assert.IsTrue(!UsesWhisper(TurnManager.TurnPhase.ActionFirst), $"{level} last card is not a reason to lose the eye");
                Assert.IsTrue(UsesWhisper(TurnManager.TurnPhase.CombatInvestigation), $"{level} should use the lethal window");
                eye.HasDamageShield = true;
                Assert.IsTrue(!UsesWhisper(TurnManager.TurnPhase.CombatInvestigation));
                p.Add("walker", "JC085", CardZone.AreaZone, area: "a");
                Assert.IsTrue(UsesWhisper(TurnManager.TurnPhase.ActionFirst));
                var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTarget, ForceChoice = true,
                    SourceUid = "spell", OptionUids = new() { "eye", "walker" } };
                var payment = BotBrain.DecideChoice(req, p.Snap, 1, null, p.Context.TemplateOf, null, null,
                    level, deck.Id, null, paymentOptions: BotCurvePlanner.Options(release.Strategy));
                Assert.AreEqual("walker", payment.SelectedUid);
            }
        }

        public void TestPatientRefillAtLastContestAndCleanup()
        {
            var p = RefillPosition();
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            p.Snap.CombatAreaNo = 1;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, "curve-patient").Kind);
            p.Snap.CombatAreaNo = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-patient").Kind);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.EndCleanup;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-patient").Kind);
            Assert.AreEqual("low", new BotTactics(p.Snap, 1).RefillVictim(new[] { "eye", "low" }, true));
            p.Add("x", "JC052");
            p.Add("y", "JC094");
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, "curve-patient").Kind);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(Choose(p, "curve-patient").Key != "play:spell");
        }

        public void TestQueuedClaimSelectsReturningCharacterFromLegalOptions()
        {
            var p = RefillPosition();
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            p.Snap.Stack.Add(new StackEntrySnap { WonAreaUid = "b" });
            var walk = p.Add("walk", "JC087", CardZone.AreaZone, area: "b");
            Assert.IsTrue(!new BotTactics(p.Snap, 1).LastUse(walk));
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-patient").Kind);
            var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTarget, ForceChoice = true,
                SourceUid = "spell", OptionUids = new() { "low", "walk", "eye" } };
            var choice = BotBrain.DecideChoice(req, p.Snap, 1, null, p.Context.TemplateOf, null, null,
                BotDifficulty.Medium, null, null, paymentOptions: BotCurvePlanner.Options("curve-patient"));
            Assert.AreEqual("eye", choice.SelectedUid);
            Assert.IsTrue(new BotTactics(p.Snap, 1).RefillVictim(new[] { "low", "walk" }, true) == null);
        }

        public void TestLastUseOnlyAfterInvestigationWithForcedLethal()
        {
            var p = new Position();
            p.Snap.AreaCards[0].ZoneDetailId = "1";
            p.Snap.CombatAreaNo = 1;
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            var eye = p.Add("eye", "JC044", CardZone.AreaZone, area: "a");
            eye.CurrentStrength = 1;
            var rival = p.Add("rival", "JC086", CardZone.AreaZone, 2, "a");
            rival.CurrentStrength = 2;
            p.Add("spell", "JC049");
            for (int i = 0; i < 8; ++i) p.Add("deck" + i, "JC042", CardZone.Deck);
            p.Snap.View.QuickPlayUids = new() { "spell" };
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell" });
            bool AtRisk() => new BotTactics(p.Snap, 1).LastUse(eye);
            Assert.IsTrue(AtRisk());
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, "curve-host").Kind);
            // The dying character cannot break a later influence tie.
            p.Snap.Players[0].RemainingTieBreaks = 1;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-recycle").Kind);
            eye.HasDamageShield = true;
            Assert.IsTrue(!AtRisk());
            eye.HasDamageShield = false;
            rival.CurrentStrength = 1;
            Assert.IsTrue(!AtRisk());
            rival.CurrentStrength = 2;
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(!AtRisk());
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            p.Snap.SkippedAreaContests = new() { ["a"] = 2 };
            Assert.IsTrue(!AtRisk());
            p.Snap.SkippedAreaContests.Clear();
            p.Add("other", "JC085", CardZone.AreaZone, area: "a");
            Assert.IsTrue(!AtRisk());
        }

        public void TestOpeningFundsRetainedEyeAndDoesNotSpendItTwice()
        {
            var p = new Position();
            p.Add("speed", "JC042");
            p.Add("eye", "JC045");
            p.Add("red", "JC049");
            p.Add("red2", "JC050");
            p.Add("other", "JC085");
            var returned = BotCurvePlanner.Mulligan(p.Snap, 1, p.Hand, p.Context);
            Assert.IsTrue(returned.SequenceEqual(new[] { "other" }));
            Assert.IsTrue(p.Plan(0).Asset("red") > p.Plan(0).Asset("eye"));
        }

        public void TestDiscountNeedsReachableFollowUpAndServerPlacement()
        {
            var p = new Position();
            p.Add("speed", "JC042", CardZone.AreaZone, area: "a");
            p.Add("eye", "JC045");
            p.Add("first", "JC049", CardZone.AssetZone);
            var quote = new PlayTargetSnap { SourceUid = "eye" };
            p.Snap.View.PlayTargets.Add(quote);
            Assert.IsTrue(p.Plan(2).Discount() < 0);
            p.Add("second", "JC050", CardZone.AssetZone);
            Assert.IsTrue(p.Plan(2).Discount() >= 35);
            Assert.IsTrue(p.Plan(1).Discount() < 0 && p.Plan(4).Discount() < 0);
            quote.NormalPlayBlocked = true;
            Assert.IsTrue(p.Plan(2).Discount() < 0);
            quote.NormalPlayBlocked = false;
            quote.LegalAreaUids = new();
            Assert.IsTrue(p.Plan(2).Discount() < 0);
        }

        public void TestSharedDeadlinesPreferThirdBlackThenFourthRed()
        {
            var p = new Position();
            for (int i = 0; i < 5; i++) p.Add("asset" + i, i < 3 ? "JC049" : "JC085", CardZone.AssetZone);
            p.Add("black", "JC086");
            p.Add("red", "JC050");
            p.Add("six", "JC094");
            p.Add("seven", "JC052");
            var t6 = p.Plan(5);
            Assert.IsTrue(t6.Asset("black") > t6.Asset("red") && t6.Asset("black") > t6.Asset("six"));
            Assert.IsTrue(t6.EarlySpend(1) > 0);
            p.Snap.Zones.Find(c => c.Uid == "black").Zone = CardZone.AssetZone;
            p.Snap.Zones.Find(c => c.Uid == "six").Zone = CardZone.AreaZone;
            p.Add("spare", "JC089");
            var t7 = p.Plan(6);
            Assert.IsTrue(t7.Asset("red") > t7.Asset("spare") && t7.Asset("red") > t7.Asset("seven"));
        }

        public void TestSacrificeUsesOfferedLocalAllyAcrossDistricts()
        {
            var p = new Position();
            p.Add("source", "JC094", CardZone.AreaZone, area: "a");
            p.Add("remote", "JC085", CardZone.AreaZone, area: "b");
            p.Add("local", "JC085", CardZone.AreaZone, area: "a");
            p.Add("enemy", "JC045", CardZone.AreaZone, 2, "b");
            const string effect = "JC094_1_SacrificeAllyDestroyTarget";
            var options = new List<ActivationPaymentSnap> { new("remote", ActionVerb.Sacrifice) };
            p.Snap.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = "source", EffectId = effect,
                Activatable = true, PaymentOptions = new() { new(ActivationCostSlot.Sacrifice, 1, false, true, options) } });
            var tactics = new BotTactics(p.Snap, 1, "generic");
            Assert.IsTrue(tactics.PaidActionMaterials("source", effect, "enemy") == null);
            options.Add(new("local", ActionVerb.Sacrifice));
            var payment = tactics.PaidActionMaterials("source", effect, "enemy");
            Assert.AreEqual("local", payment[ActivationCostSlot.Sacrifice].Single().Uid);
            Assert.IsTrue(tactics.PaidActionBonus("source", effect, "local", 4) < 0);
        }

        public void TestPriestPreservesOneEyeWithoutSurrenderingPowerOrLethal()
        {
            var p = new Position();
            p.Snap.AreaCards[0].TemplateUid = "DQ001_chenmodefeixu";
            p.Snap.AreaCards[0].ZoneDetailId = "1";
            p.Snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "a", P1 = 2, P2 = 1 });
            for (int i = 0; i < 12; i++)
                p.Snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var priest = p.Add("priest", "JC045", CardZone.AreaZone, area: "a");
            priest.CurrentPower = 2;
            priest.Counters = new() { [GameMarkers.Time] = 2 };
            var curb = p.Add("curb", "JC044", CardZone.AreaZone, area: "b");
            curb.Counters = new() { [GameMarkers.Time] = 1 };
            const string effect = "JC044_B_RemoveTimeMarkerToCurb";
            p.Snap.View.ActivationAbilities.Add(new ActivationAbilitySnap
                { SourceUid = "curb", EffectId = effect, Activatable = true });
            BotTactics Policy() => new(p.Snap, 1) { PlanOptions = BotPlanOptions.PreserveDraw };
            string Pay(BotTactics bot) =>
                bot.PaidActionMaterials("curb", effect, null)[ActivationCostSlot.Markers].Single().Uid;
            Assert.AreEqual("curb", Pay(new BotTactics(p.Snap, 1)));
            Assert.AreEqual("priest", Pay(Policy()));
            priest.CurrentPower = 1;
            Assert.AreEqual("curb", Pay(Policy()));
            Assert.IsTrue(Policy().EarlyClaimPenalty("a", 1) > 0);
            p.Snap.Players[0].ScoreTotal = p.Snap.Players[0].VictoryThreshold - 4;
            Assert.AreEqual(0d, Policy().EarlyClaimPenalty("a", 1));
            priest.CurrentPower = 2;
            Assert.AreEqual("curb", Pay(Policy()));
            p.Snap.Players[0].ScoreTotal = 0;
            var foe = p.Add("foe", "JC044", CardZone.AreaZone, 2, "a");
            Assert.AreEqual("curb", Pay(Policy()));
            foe.CurrentInvestigation = 0;
            foe.CurrentPower = 2;
            Assert.AreEqual("curb", Pay(Policy()));
        }

        public void TestCovertRequiresSeparateDeploymentAndRevealBudgets()
        {
            var p = new Position();
            p.Add("skuld", "JC052");
            for (int i = 0; i < 5; i++) p.Add("asset" + i, i < 3 ? "JC049" : "JC085", CardZone.AssetZone);
            Assert.AreEqual(-1, p.Plan(5).RevealHorizon("skuld", 1));
            p.Add("red", "JC050");
            p.Add("black", "JC086");
            Assert.AreEqual(2, p.Plan(5).RevealHorizon("skuld", 1));
            p.Snap.Zones.Find(c => c.Uid == "red").Zone = CardZone.AssetZone;
            Assert.AreEqual(1, p.Plan(6).RevealHorizon("skuld", 1));
            Assert.AreEqual(-1, p.Plan(7).RevealHorizon("skuld", 1));
            Assert.AreEqual(0, p.Plan(8).RevealHorizon("skuld", 1));
            Assert.AreEqual(-1, p.Plan(8).RevealHorizon("skuld", 2));
        }

        public void TestCovertWaitsForCombatAndUsesOnlyPublicOpposingBack()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = new Position();
            p.Snap.AreaCards[0].ZoneDetailId = "1";
            var secret = p.Add("skuld", "JC052", CardZone.AreaZone, area: "a");
            secret.IsCovert = true;
            var body = p.Context.TemplateOf(secret.Uid);
            var hidden = p.Add("hidden", "JC043", CardZone.AreaZone, 2, "a");
            hidden.IsHidden = hidden.IsCovert = true;
            p.Add("enemy", "JC044", CardZone.AreaZone, 2, "a");
            p.Snap.View.PayableRevealUids = new() { "skuld" };
            p.Snap.View.BasicPaidRevealQuotes["skuld"] = 7;
            p.Snap.Players[0].AvailableMana = 7;
            BotTactics Policy() => new(p.Snap, 1) { PlanOptions = BotPlanOptions.CombatReveal };
            Assert.AreEqual(7, Policy().AmbushReserve("other"));
            Assert.AreEqual(0, Policy().AmbushReserve("skuld"));
            Assert.IsTrue(Policy().AmbushTiming(secret, body, false) <= BotArchetypePolicy.Hold);
            Assert.IsTrue(Policy().AmbushTiming(secret, body, true) == null);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            double? value = Policy().AmbushTiming(secret, body, false);
            Assert.IsTrue(value > 38);
            hidden.TemplateUid = "JC052_zhongyandeshikoudi";
            Assert.IsTrue(value == Policy().AmbushTiming(secret, body, false));
            p.Snap.View.PayableRevealUids.Clear();
            Assert.AreEqual(0, Policy().AmbushReserve("other"));
        }

        private static Position RacePosition()
        {
            var p = new Position();
            for (int i = 0; i < 2; i++)
            {
                p.Snap.AreaCards[i].TemplateUid = "DQ001_chenmodefeixu";
                p.Snap.AreaCards[i].ZoneDetailId = (i + 1).ToString();
            }
            for (int i = 0; i < 12; i++)
                p.Snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            p.Snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "a", P1 = 2, P2 = 1 });
            p.Snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "b" });
            return p;
        }

        public void TestDrawDelayRequiresScarcityAndNoOtherEngine()
        {
            var p = RacePosition();
            var priest = p.Add("priest", "JC045", CardZone.AreaZone, area: "a");
            priest.CurrentPower = 2;
            priest.Counters = new() { [GameMarkers.Time] = 2 };
            BotTactics Policy(string name = "curve-race") => new(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options(name) };
            Assert.IsTrue(Policy().TimePaymentValue("priest") > 0);
            var spare = p.Add("other", "JC044", CardZone.AreaZone, area: "b");
            Assert.IsTrue(Policy().TimePaymentValue("priest") < 0);
            spare.Zone = CardZone.Hand;
            p.Add("two", "JC085");
            p.Add("three", "JC086");
            Assert.IsTrue(Policy().TimePaymentValue("priest") < 0);
            Assert.IsTrue(Policy("curve-tenure").TimePaymentValue("priest") > 0);
            Assert.IsTrue(Policy("curve-ambush").TimePaymentValue("priest") < 0);
        }

        public void TestRaceLooksAheadAtOtherDistrictWithoutDoubleCounting()
        {
            var p = RacePosition();
            var priest = p.Add("priest", "JC045", CardZone.AreaZone, area: "a");
            priest.CurrentPower = 2;
            priest.Counters = new() { [GameMarkers.Time] = 2 };
            var other = p.Add("other", "JC085", CardZone.AreaZone, area: "b");
            other.CurrentInvestigation = 0;
            BotTactics Policy() => new(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options("curve-v2") };
            other.CurrentPower = 1;
            Assert.IsTrue(Policy().TimePaymentValue("priest") > 0);
            other.CurrentPower = 2;
            Assert.IsTrue(Policy().TimePaymentValue("priest") < 0);
            other.ControllerId = 2;
            p.Snap.Players[1].ScoreTotal = p.Snap.Players[1].VictoryThreshold - 4;
            Assert.IsTrue(Policy().TimePaymentValue("priest") < 0);
            p.Snap.AreaMarks[1].P2 = 2;
            Assert.IsTrue(Policy().RacePlacement("b", null, true) >= 42);
        }

        public void TestRaceValuesNewInvestigationOnlyWhenRunningLow()
        {
            var p = RacePosition();
            p.Add("eye", "JC044");
            var eye = p.Context.TemplateOf("eye");
            double Score() => new BotTactics(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options("curve-race") }
                .RacePlacement("a", eye);
            Assert.IsTrue(Score() > 0);
            p.Add("second", "JC085");
            p.Add("third", "JC086");
            Assert.AreEqual(0d, Score());
        }

        public void TestAmbushAssetMustMeetBothCostAndLoyaltyAndRecheckTarget()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = RacePosition();
            p.Snap.Players[0].AvailableMana = 6;
            for (int i = 0; i < 6; i++) p.Add("asset" + i, i < 3 ? "JC049" : "JC085", CardZone.AssetZone);
            var source = p.Add("secret", "JC052", CardZone.AreaZone, area: "a");
            source.IsCovert = true;
            var foe = p.Add("enemy", "JC044", CardZone.AreaZone, 2, "a");
            var red = p.Add("red", "JC050");
            p.Add("black", "JC086");
            p.Snap.View.BasicPaidRevealQuotes["secret"] = -1;
            BotTactics Policy() => new(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options("curve-ambush") };
            var curve = p.Plan(6);
            Assert.IsTrue(Policy().AmbushFollowUp(curve, "red", null, false, true) > 0);
            Assert.IsTrue(Policy().AmbushFollowUp(curve, "black", null, false, true) < 0);
            Assert.IsTrue(Policy().AmbushFollowUp(curve, "red", "b", true, false) < 0);
            Assert.AreEqual(0, Policy().AmbushReserve("other"));
            red.Zone = CardZone.AssetZone;
            p.Snap.Players[0].AvailableMana = 7;
            p.Snap.View.BasicPaidRevealQuotes["secret"] = 7;
            p.Snap.View.PayableRevealUids = new() { "secret" };
            Assert.AreEqual(7, Policy().AmbushReserve("other"));
            Assert.AreEqual(0, Policy().AmbushReserve("secret"));
            Assert.IsTrue(Policy().AmbushFollowUp(p.Plan(7), "black", "a", true, false) < 0);
            foe.ZoneDetailId = "b";
            Assert.AreEqual(0, Policy().AmbushReserve("other"));
            Assert.AreEqual(0d, Policy().AmbushFollowUp(p.Plan(7), "black", "a", true, false));
        }

        public void TestAmbushUsesPriorAreaWindowAndCanAbandonBadSweep()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = RacePosition();
            var source = p.Add("secret", "JC052", CardZone.AreaZone, area: "b");
            source.IsCovert = true;
            var back = p.Add("back", "JC044", CardZone.AreaZone, 2, "b");
            back.IsCovert = back.IsHidden = true;
            double? Score(bool threatened = false) => new BotTactics(p.Snap, 1)
                { PlanOptions = BotCurvePlanner.Options("curve-ambush") }
                .AmbushTiming(source, p.Context.TemplateOf("secret"), threatened);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(Score() <= BotArchetypePolicy.Hold && Score(true) == null);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            p.Snap.CombatAreaNo = 1;
            double? timing = Score();
            Assert.IsTrue(timing > 0);
            back.TemplateUid = "JC052_zhongyandeshikoudi";
            Assert.IsTrue(Score() == timing);
            back.ZoneDetailId = "a";
            p.Add("ally", "JC045", CardZone.AreaZone, area: "b");
            Assert.IsTrue(Score() <= BotArchetypePolicy.Hold);
        }

        public void TestSweepOnlyLeavesOrdinaryCharacterTimingAndReserveAlone()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = RacePosition();
            var priest = p.Add("priest", "JC045", CardZone.AreaZone, area: "a");
            priest.IsCovert = true;
            var foe = p.Add("enemy", "JC044", CardZone.AreaZone, 2, "a");
            foe.CurrentStrength = 1;
            p.Snap.Players[0].AvailableMana = 7;
            p.Snap.View.PayableRevealUids = new() { "priest" };
            p.Snap.View.BasicPaidRevealQuotes["priest"] = 4;
            BotTactics Policy(string name) => new(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options(name) };
            var narrow = Policy("curve-sweep");
            Assert.IsTrue(narrow.PlannedAmbush);
            Assert.AreEqual(4, Policy("curve-ambush").AmbushReserve("other"));
            Assert.AreEqual(0, narrow.AmbushReserve("other"));
            Assert.IsTrue(narrow.AmbushTiming(priest, p.Context.TemplateOf("priest"), false) == null);
            var source = p.Add("secret", "JC052", CardZone.AreaZone, area: "b");
            source.IsCovert = true;
            p.Add("foe", "JC044", CardZone.AreaZone, 2, "b");
            p.Snap.View.BasicPaidRevealQuotes["secret"] = 7;
            p.Snap.View.PayableRevealUids.Add("secret");
            Assert.AreEqual(7, Policy("curve-sweep").AmbushReserve("other"));
        }

        public void TestAmbushRejectsEarlyLossOfAreaAndMissingFunding()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = RacePosition();
            for (int i = 0; i < 5; i++) p.Add("asset" + i, i < 3 ? "JC049" : "JC085", CardZone.AssetZone);
            var source = p.Add("secret", "JC052");
            var body = p.Context.TemplateOf("secret");
            p.Add("enemy", "JC044", CardZone.AreaZone, 2, "b");
            p.Add("red", "JC050");
            double Score() => new BotTactics(p.Snap, 1) { PlanOptions = BotCurvePlanner.Options("curve-ambush") }
                .ConcealOpportunity(source, body, "b", 1, p.Plan(5), 5);
            Assert.IsTrue(Score() < 0);
            p.Add("other", "JC086");
            Assert.IsTrue(Score() > 0);
            p.Snap.AreaMarks[1].P2 = 4;
            Assert.IsTrue(Score() < 0);
        }

        private static Position SurplusPosition()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var p = RacePosition();
            p.Snap.TurnCount = 5;
            p.Snap.AreaCards.RemoveAt(1);
            p.Snap.Players[0].AvailableMana = 5;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Snap.Players[0].DeployCovertCount = 1;
            p.Snap.View.DeployCosts = new() { ["a"] = 1 };
            p.Add("body", "JC044");
            for (int i = 0; i < 5; i++) p.Add("asset" + i, "JC049", CardZone.AssetZone);
            return p;
        }

        private static BotBrain.PlannedAction Choose(Position p, string version = "curve-spare",
            BotBrain.SpareDeployment delayed = null, string exclude = null)
        {
            var action = BotBrain.DecideAction(p.Snap, 1, excluded: exclude == null ? null : new[] { exclude },
                context: new BotBrain.ActionContext
                {
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options(version),
                    DelayedPlay = delayed, Difficulty = BotDifficulty.Hard, TemplateOf = p.Context.TemplateOf,
                    CanDeploy = _ => true, CanEstablish = _ => true,
                    RevealCost = uid => p.Snap.View.BasicPaidRevealQuotes.GetValueOrDefault(uid, -1)
                });
            return action.Value;
        }

        public void TestFiveManaFirstCurbUsesSpareAndRevealsBeforeInvestigation()
        {
            var p = SurplusPosition();
            var direct = Choose(p, "curve-v1");
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, direct.Kind);
            var deploy = Choose(p);
            Assert.AreEqual(PlayerIntent.Kind.DeployCovert, deploy.Kind);
            Assert.AreEqual(direct.Args[1], deploy.Args[1]);
            var plan = deploy.DelayedPlay;
            Assert.IsTrue(plan != null && plan.Turn == 5 && plan.Uid == "body");
            Assert.AreEqual("play:body@a", Choose(p, exclude: deploy.Key).Key);
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).DelayedReserve(plan));
            var card = p.Hand.Single();
            card.IsCovert = true;
            card.Zone = CardZone.AreaZone;
            card.ZoneDetailId = "a";
            p.Snap.Players[0].AvailableMana = 4;
            p.Snap.View.PayableRevealUids = new() { "body" };
            p.Snap.View.BasicPaidRevealQuotes["body"] = 3;
            Assert.AreEqual(4, new BotTactics(p.Snap, 1).DelayedReserve(plan));
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, delayed: plan).Kind);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, delayed: plan).Kind);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Choose(p, delayed: plan).Kind);
            p.Snap.View.PayableRevealUids.Clear();
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, delayed: plan).Kind);
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).DelayedReserve(plan));
        }

        public void TestSurplusRejectsTaxTemporaryFundsDiscountAndSecondSeat()
        {
            var p = SurplusPosition();
            p.Snap.View.DeployCosts["a"] = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p).Kind);
            p.Snap.View.DeployCosts["a"] = 1;
            p.Snap.Players[0].TemporaryMana = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p).Kind);
            p.Snap.Players[0].TemporaryMana = 0;
            p.Snap.Players[0].AvailableMana = 4;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p).Kind);
            p.Snap.Players[0].RemainingTieBreaks = 0;
            Assert.AreEqual(PlayerIntent.Kind.DeployCovert, Choose(p, "curve-v3").Kind);
            p.Snap.Players[0].AvailableMana = 5;
            p.Snap.FirstPlayerId = 2;
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p).Kind);
            p.Snap.FirstPlayerId = 1;
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var choice = BotBrain.DecideAction(p.Snap, 1, context: new BotBrain.ActionContext
            {
                PlanCurve = true, PlanOptions = BotPlanOptions.Spare, TemplateOf = p.Context.TemplateOf,
                CanDeploy = _ => true, PlayCost = _ => 1
            });
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, choice.Value.Kind);
        }

        public void TestAreaActionAndUnrelatedStackCannotConsumeRevealFunds()
        {
            var p = SurplusPosition();
            var plan = Choose(p).DelayedPlay;
            p.Snap.AreaCards[0].TemplateUid = "DQ014_guchengwalaita";
            var card = p.Hand.Single();
            card.Zone = CardZone.AreaZone;
            card.ZoneDetailId = "a";
            card.IsCovert = true;
            p.Snap.Players[0].AvailableMana = 4;
            p.Snap.View.PayableRevealUids = new() { "body" };
            p.Snap.View.BasicPaidRevealQuotes["body"] = 3;
            const string effect = "DQ014_A_AreaActionSecretDuel";
            p.Snap.View.AreaAbilities.Add(new AreaAbilitySnap { AreaUid = "a", EffectId = effect, Activatable = true });
            Assert.AreEqual(1, new BotTactics(p.Snap, 1).AreaAbilityCost("a", effect));
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, delayed: plan).Kind);
            p.Snap.Players[0].AvailableMana = 5;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAreaAbility, Choose(p, delayed: plan).Kind);
            p.Snap.Stack = new() { new StackEntrySnap { OwnerId = 2, ControllerId = 2, SourceUid = "other" } };
            Assert.AreEqual(4, new BotTactics(p.Snap, 1).DelayedReserve(plan));
        }

        public void TestSurplusLeavesFundingForAnotherLegalPlay()
        {
            var p = SurplusPosition();
            p.Add("next", "JC043");
            var action = Choose(p);
            Assert.IsTrue(action.DelayedPlay == null);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Kind);
            p.Snap.Players[0].DeployCovertBlocked = true;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-v3").Kind);
        }

        public void TestSurplusTracksOnlyActualDeploymentAndWindow()
        {
            var p = SurplusPosition();
            var card = p.Hand.Single();
            var plan = Choose(p).DelayedPlay;
            card.IsCovert = true;
            card.Zone = CardZone.AreaZone;
            card.ZoneDetailId = "a";
            p.Snap.View.PayableRevealUids = new() { "body" };
            p.Snap.View.BasicPaidRevealQuotes["body"] = 3;
            p.Snap.AreaCards[0].ZoneDetailId = "2";
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Choose(p, delayed: plan).Kind);
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            p.Snap.CombatAreaNo = 1;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Choose(p, delayed: plan).Kind);
            card.ZoneDetailId = "b";
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).DelayedReserve(plan));
            card.ZoneDetailId = "a";
            p.Snap.TurnCount++;
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).DelayedReserve(plan));
        }

        public void TestAccessKeepsOneLaterGoalOnlyWithOpeningFunded()
        {
            var p = new Position();
            p.Add("speed", "JC042");
            p.Add("eye", "JC045");
            p.Add("red", "JC049");
            p.Add("second", "JC050");
            p.Add("six", "JC094");
            p.Add("seven", "JC052");
            var ctx = new BotBrain.ActionContext { PlanCurve = true, PlanOptions = BotPlanOptions.Access,
                TemplateOf = p.Context.TemplateOf, CanEstablish = _ => true };
            Assert.IsTrue(BotCurvePlanner.Mulligan(p.Snap, 1, p.Hand, ctx).SequenceEqual(new[] { "seven" }));
            var planner = new BotCurvePlanner(p.Snap, 1, p.Hand, ctx, 1);
            Assert.IsTrue(planner.RouteLoss("six", true) > 0 && planner.RouteLoss("seven", false) > 0);
            p.Add("copy", "JC094");
            Assert.AreEqual(0d, new BotCurvePlanner(p.Snap, 1, p.Hand, ctx, 1).RouteLoss("six", true));
            Assert.AreEqual(0d, p.Plan(1).RouteLoss("seven", false));
        }

        public void TestAccessRedrawDependsOnSubmittedList()
        {
            var p = new Position();
            p.Add("red", "JC049");
            p.Add("eye", "JC044");
            p.Add("other", "JC085");
            string[] Returns(string code) => BotCurvePlanner.Mulligan(p.Snap, 1, p.Hand,
                new BotBrain.ActionContext { PlanCurve = true, PlanOptions = BotPlanOptions.Access,
                    TemplateOf = p.Context.TemplateOf, CanEstablish = _ => true,
                    SubmittedDeck = "{\"deckName\":\"test\",\"cards\":[{\"templatePath\":\"res://Cards/Data/PlayerCards/JC/" +
                        code + ".tres\",\"copies\":3}],\"councils\":[]}" });
            Assert.AreEqual(1, Returns("JC049_shenyuanxiyu").Length);
            Assert.IsTrue(Returns("JC042_morixintu").SequenceEqual(new[] { "red", "other" }));
        }

        private static BotCurvePlanner Variant(Position p, int mana, string name = "curve-tempo") =>
            new(p.Snap, 1, p.Hand, new BotBrain.ActionContext
            {
                PlanCurve = true, PlanOptions = BotCurvePlanner.Options(name), TemplateOf = p.Context.TemplateOf,
                Difficulty = BotDifficulty.Hard, CanEstablish = _ => true
            }, mana);

        public void TestIndependentOptionsKeepOldAccessCombination()
        {
            var versions = new[] { "curve-redraw", "curve-keep", "curve-asset", "curve-star" };
            var union = BotPlanOptions.None;
            foreach (var name in versions)
            {
                var option = BotCurvePlanner.Options(name);
                Assert.IsTrue(option != BotPlanOptions.None && (union & option) == 0);
                union |= option;
            }
            Assert.AreEqual(BotCurvePlanner.Options("curve-access"), union);
            Assert.AreEqual(BotCurvePlanner.Options("curve-v3"), union | BotPlanOptions.Spare);
            Assert.IsTrue((union & BotPlanOptions.Tempo) == 0);
            var p = new Position();
            p.Add("six", "JC094");
            p.Add("other", "JC085");
            var star = Variant(p, 1, "curve-star");
            var asset = Variant(p, 1, "curve-asset");
            Assert.IsTrue(asset.RouteLoss("six", true) > 0 && asset.RouteLoss("six", false) == 0);
            Assert.IsTrue(star.RouteLoss("six", false) > 0 && star.RouteLoss("six", true) == 0);
        }

        public void TestMidgameUsesOnlyReachableDrawAndLegalArea()
        {
            var p = RacePosition();
            p.Add("eye", "JC044");
            p.Add("core", "JC052");
            p.Add("red", "JC049", CardZone.AssetZone);
            p.Add("black", "JC085", CardZone.AssetZone);
            var quote = new PlayTargetSnap { SourceUid = "eye", LegalAreaUids = new() { "a" } };
            p.Snap.View.PlayTargets.Add(quote);
            double Bonus(string uid) => Variant(p, 2).Asset(uid) - p.Plan(2).Asset(uid);
            Assert.AreEqual(0d, Bonus("core"));
            p.Snap.TurnCount = 3;
            Assert.IsTrue(Bonus("core") > 0 && Bonus("eye") < 0);
            quote.NormalPlayBlocked = true;
            Assert.AreEqual(0d, Bonus("core"));
            quote.NormalPlayBlocked = false;
            quote.LegalAreaUids.Clear();
            Assert.AreEqual(0d, Bonus("eye"));
            quote.LegalAreaUids.Add("a");
            var other = p.Add("other", "JC044", CardZone.AreaZone, 2, "a");
            Assert.AreEqual(0d, Bonus("core"));
            other.IsTapped = true;
            Assert.IsTrue(Bonus("core") > 0);
            p.Snap.TurnCount = 6;
            Assert.AreEqual(0d, Bonus("core"));
        }

        public void TestMidgamePrefersNewLeadOnlyWhenSupplyIsMissing()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 4;
            var eye = ChoiceSpecTextSource.LoadByCardId("JC044");
            var source = p.Add("first", "JC044", CardZone.AreaZone, area: "b");
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("a", eye));
            var rival = p.Add("other", "JC044", CardZone.AreaZone, 2, "b");
            Assert.IsTrue(Variant(p, 4).MidEyeValue("b", eye) > 0);
            rival.CurrentInvestigation = 2;
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("b", eye));
            rival.CurrentInvestigation = 0;
            rival.CurrentStrength = 3;
            Assert.IsTrue(Variant(p, 4).MidEyeValue("a", eye) > 0);
            source.HasDamageShield = true;
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("a", eye));
            source.IsTapped = true;
            Assert.IsTrue(Variant(p, 4).MidEyeValue("a", eye) > 0);
            p.Snap.Zones.RemoveAll(c => c.Zone == CardZone.Deck);
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("a", eye));
        }

        public void TestMidgameCanFundDistrictEyeBeforeProtectingDistantCore()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 4;
            p.Add("skull", "JZ040");
            p.Add("core", "JC094");
            for (int i = 0; i < 3; i++) p.Add("red" + i, "JC049", CardZone.AssetZone);
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "skull", LegalAreaUids = new() { "b" } });
            Assert.IsTrue(Variant(p, 3).Asset("core") > p.Plan(3).Asset("core"));
            Assert.IsTrue(Variant(p, 3).Asset("skull") < p.Plan(3).Asset("skull"));
            p.Snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.AreEqual(p.Plan(3).Asset("core"), Variant(p, 3).Asset("core"));
        }

        public void TestMidgameIncludesPublicAttachmentsWithoutDefense()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 4;
            var skull = p.Add("skull", "JZ040", CardZone.AttachedZone, area: "b");
            var eye = ChoiceSpecTextSource.LoadByCardId("JC044");
            Assert.IsTrue(skull.CurrentDefense < 0 && skull.CurrentInvestigation > 0);
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("a", eye));
            skull.IsTapped = true;
            Assert.IsTrue(Variant(p, 4).MidEyeValue("a", eye) > 0);
            skull.IsTapped = false;
            skull.ControllerId = 2;
            Assert.AreEqual(0d, Variant(p, 4).MidEyeValue("b", eye));
            Assert.IsTrue(Variant(p, 4).MidEyeValue("a", eye) > 0);
            skull.IsHidden = true;
            skull.IsCovert = true;
            Assert.IsTrue(Variant(p, 4).MidEyeValue("b", eye) > 0);
        }

        public void TestMidgameCoreNeedsTwoDistinctPaymentsAndSpareStar()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 5;
            var source = p.Add("first", "JC044", CardZone.AreaZone, area: "b");
            p.Add("core", "JC094");
            for (int i = 0; i < 4; i++)
                p.Add("asset" + i, i == 0 ? "JC085" : "JC049", CardZone.AssetZone);
            p.Add("one", "JC085");
            Assert.AreEqual(0d, Variant(p, 6).MidDeployLoss("core", "a"));
            p.Add("wrong", "JC049");
            Assert.AreEqual(0d, Variant(p, 4).MidDeployLoss("core", "a"));
            p.Add("two", "JC085");
            Assert.IsTrue(Variant(p, 4).MidDeployLoss("core", "a") > 0);
            Assert.IsTrue(Variant(p, 4).Asset("core") < p.Plan(4).Asset("core"));
            source.IsTapped = true;
            Assert.AreEqual(0d, Variant(p, 4).MidDeployLoss("core", "a"));
            source.IsTapped = false;
            var foe = p.Add("foe", "JC044", CardZone.AreaZone, 2, "a");
            Assert.AreEqual(0d, Variant(p, 4).MidDeployLoss("core", "a"));
            foe.IsTapped = true;
            p.Add("duplicate", "JC094");
            Assert.AreEqual(0d, Variant(p, 4).MidDeployLoss("core", "a"));
            Assert.AreEqual(p.Plan(4).Asset("core"), Variant(p, 4).Asset("core"));
        }

        public void TestNoPlanningWithoutPriorityOrWithLockOrForeignView()
        {
            var p = new Position();
            p.Add("eye", "JC044");
            p.Snap.TurnCount = 4;
            var guard = new BotBrain.ActionContext { PlanCurve = true, PlanOptions = BotCurvePlanner.Options("curve-v2") | BotPlanOptions.Tempo,
                TemplateOf = _ => throw new Exception("不得推演") };
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(BotBrain.DecideAction(p.Snap, 1, context: guard) == null);
            p.Snap.PriorityPlayerId = 1;
            p.Snap.ActionWindowLocked = true;
            Assert.IsTrue(BotBrain.DecideAction(p.Snap, 1, context: guard) == null);
            p.Snap.ActionWindowLocked = false;
            p.Snap.View.ViewerPlayerId = 2;
            Assert.IsTrue(BotBrain.DecideAction(p.Snap, 1, context: guard) == null);
        }
    }
}
