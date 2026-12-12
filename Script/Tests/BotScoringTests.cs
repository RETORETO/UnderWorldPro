using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;

namespace Script.Tests
{
    public sealed class BotScoringTests : TestRunner
    {
        private static GameSnapshot Window(int mana = 2)
        {
            var snap = new GameSnapshot
            {
                TurnCount = 2, FirstPlayerId = 1, PriorityPlayerId = 1,
                CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = mana, EstablishAssetCount = 0 },
                    new PlayerSnapshot { PlayerId = 2 } },
                View = new GameViewSnap { ViewerPlayerId = 1 },
            };
            for (int i = 0; i < 10; i++) snap.Zones.Add(new ZoneCardRef
                { Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            return snap;
        }

        private static void Hand(GameSnapshot snap, string uid, PlayerCardData card)
        {
            CardTemplateLookup.RegisterTemplate(card);
            snap.Zones.Add(new ZoneCardRef { Uid = uid, TemplateUid = card.UID, Zone = CardZone.Hand,
                ZoneOwnerId = 1, ControllerId = 1, OwnerId = 1 });
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = uid });
        }

        private static PlannedAction Pick(GameSnapshot snap, BotParameters parameters, List<ScoreTrace> trace)
        {
            trace?.Clear();
            var result = DecideAction(snap, 1, context: new ActionContext
            {
                Parameters = parameters, ObserveScore = trace == null ? null : trace.Add,
                TemplateOf = uid => CardTemplateLookup.ResolveByUid(snap.Zones.Find(c => c.Uid == uid)?.TemplateUid) as PlayerCardData,
            });
            if (trace != null)
                foreach (var row in trace)
                {
                    var c = row.Contributions;
                    Assert.AreEqual(row.BaseScore + (c.AssetBias + c.DrawBias + c.InvestigationBias + c.StrengthBias +
                        c.PowerBias + c.ResponseBias), row.Score);
                    if (parameters == null || parameters == BotParameters.Default)
                        Assert.AreEqual(BotParameters.Default, c);
                }
            return result.Value;
        }

        public void TestAssetParameterChangesTheWinnerWithoutChangingAuthorization()
        {
            var snap = Window(5);
            snap.Players[0].EstablishAssetCount = 1;
            foreach (string uid in new[] { "first", "spare" })
                snap.Zones.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.Hand, ControllerId = 1, ZoneOwnerId = 1 });
            var trace = new List<ScoreTrace>();
            string Decide(double bias)
            {
                trace.Clear();
                return DecideAction(snap, 1, _ => 5, context: new ActionContext
                {
                    Parameters = new(AssetBias: bias), ObserveScore = trace.Add, CanEstablish = _ => true,
                })?.Key;
            }
            Assert.AreEqual("play:first", Decide(0));
            Assert.AreEqual("asset:first", Decide(12));
            Assert.AreEqual(12d, trace.Single(row => row.Key == "asset:first").Contributions.AssetBias);
            Assert.AreEqual("play:first", Decide(0));
            snap.Players[0].EstablishAssetCount = 0;
            Assert.AreEqual("play:first", Decide(12));
            snap.PriorityPlayerId = 2;
            Assert.IsNull(Decide(12));
            Assert.AreEqual(0, trace.Count);
            snap.PriorityPlayerId = 1;
            snap.View.ViewerPlayerId = 2;
            Assert.IsNull(Decide(12));
            Assert.AreEqual(0, trace.Count);
        }

        public void TestDrawContributionUsesTheControllerAndLibraryBudget()
        {
            var snap = Window();
            Hand(snap, "cheap", new PlayerCardData { UID = "probe_weight_cheap", Cost = 1, CategoryFlag = CardCategory.Sorcery });
            Hand(snap, "draw", new PlayerCardData { UID = "probe_weight_draw", Cost = 2, CategoryFlag = CardCategory.Sorcery,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast,
                    Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "2", "自己" } } } } } });
            var trace = new List<ScoreTrace>();
            var bias = new BotParameters(DrawBias: 6);
            Assert.AreEqual("play:cheap", Pick(snap, null, null).Key);
            Assert.AreEqual("play:draw", Pick(snap, bias, trace).Key);
            Assert.AreEqual(12d, trace.Single(t => t.SourceUid == "draw").Contributions.DrawBias);
            Assert.AreEqual("play:cheap", Pick(snap, new(), trace).Key);
            snap.Players[0].DrawEffectsBlocked = true;
            Assert.AreEqual("play:cheap", Pick(snap, bias, trace).Key);
            Assert.IsFalse(trace.Any(t => t.SourceUid == "draw"), "权重不得恢复被规则过滤的候选");
            snap.Players[0].DrawEffectsBlocked = false;
            snap.Zones.RemoveAll(c => c.Zone == CardZone.Deck);
            Assert.AreEqual("play:cheap", Pick(snap, bias, trace).Key);
            Assert.AreEqual(0d, trace.Single(t => t.SourceUid == "draw").Contributions.DrawBias);
        }

        public void TestEachContestParameterChangesAreaChoiceAndResets()
        {
            foreach (var weights in new[] { new BotParameters(InvestigationBias: 6), new BotParameters(StrengthBias: 6),
                new BotParameters(PowerBias: 6) })
            {
                var snap = Window();
                snap.AreaCards.Add(new ZoneCardRef { Uid = "open" });
                snap.AreaCards.Add(new ZoneCardRef { Uid = "behind" });
                int eye = weights.InvestigationBias != 0 ? 1 : 0;
                int blade = weights.StrengthBias != 0 ? 1 : 0;
                int star = weights.PowerBias != 0 ? 1 : 0;
                Hand(snap, "role", new PlayerCardData { UID = $"probe_weight_{eye}_{blade}_{star}",
                    CategoryFlag = CardCategory.Character, Cost = 1, Defense = 3,
                    Investigation = 2 * eye, Strength = 2 * blade, Power = 2 * star });
                snap.Zones.Add(new ZoneCardRef { Uid = "opposition", ControllerId = 2, OwnerId = 2,
                    Zone = CardZone.AreaZone, ZoneDetailId = "behind", CurrentDefense = 3,
                    CurrentInvestigation = eye, CurrentStrength = blade, CurrentPower = star });
                var trace = new List<ScoreTrace>();
                string initial = Pick(snap, null, null).Key;
                Assert.AreEqual("play:role@behind", Pick(snap, weights, trace).Key);
                var delta = trace.Single(t => t.Key == "play:role@behind").Contributions;
                Assert.AreEqual(12d * eye, delta.InvestigationBias);
                Assert.AreEqual(12d * blade, delta.StrengthBias);
                Assert.AreEqual(12d * star, delta.PowerBias);
                Assert.AreEqual("play:role@open", Pick(snap, new(InvestigationBias: -6 * eye,
                    StrengthBias: -6 * blade, PowerBias: -6 * star), trace).Key);
                Assert.AreEqual(initial, Pick(snap, new(), trace).Key);
            }
        }

        public void TestResponseContributionDistinguishesPaymentVariantsAndResets()
        {
            var counter = JzWmFixture.Load("WM", "WM008_niuqumingyun");
            var snap = Window(counter.Cost);
            snap.Players[1].AvailableMana = 5;
            snap.Zones.Add(new ZoneCardRef { Uid = "unknown", Zone = CardZone.Hand, ZoneOwnerId = 2, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "asset", Zone = CardZone.AssetZone, ControllerId = 1,
                ZoneOwnerId = 1, TemplateUid = "XG001_yinyaotanqiuzhe" });
            Hand(snap, "counter", counter);
            Hand(snap, "spend", new PlayerCardData { UID = "probe_weight_spend", CategoryFlag = CardCategory.Sorcery, Cost = counter.Cost });
            var trace = new List<ScoreTrace>();
            Assert.AreEqual("pass", Pick(snap, null, null).Key);
            Assert.AreEqual("play:spend", Pick(snap, new(ResponseBias: -6), trace).Key);
            Assert.AreEqual(18d, trace.Single(t => t.SourceUid == "spend").Contributions.ResponseBias);
            Assert.AreEqual("pass", Pick(snap, new(), trace).Key);
            snap.View.PlayTargets.Find(play => play.SourceUid == "spend").NormalPlayBlocked = true;
            snap.Zones.Add(new ZoneCardRef { Uid = "source", Zone = CardZone.CouncilZone, ControllerId = 1, ZoneOwnerId = 1 });
            snap.View.ActivationAbilities.Add(new ActivationAbilitySnap
            {
                SourceUid = "source", EffectId = "discard", ManaPayment = 0,
                PaymentOptions = new() { new(ActivationCostSlot.Cards, 1, false, false,
                    new() { new("counter", ActionVerb.Discard), new("spend", ActionVerb.Discard) }) },
            });
            var chosen = Pick(snap, new(ResponseBias: 6), trace);
            Assert.AreEqual("spend", chosen.ActivationMaterials[ActivationCostSlot.Cards].Single().Uid);
            var rows = trace.Where(t => t.Key == "act:source:discard").ToDictionary(t =>
                t.ActivationMaterials[ActivationCostSlot.Cards].Single().Uid);
            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual(-18d, rows["counter"].Contributions.ResponseBias);
            Assert.AreEqual(0d, rows["spend"].Contributions.ResponseBias);
        }
    }
}
