using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;

namespace Script.Tests
{
    public sealed class BotTrainingGateTests : TestRunner
    {
        internal string InputPath { get; set; }
        private sealed record Pair(ExperimentSeat Subject, ExperimentSeat Candidate);
        private sealed record Check(string Name, bool Passed, string Error);

        public void TestCandidateGate()
        {
            Cards.Effects.AllEffects.RegisterAll();
            byte[] raw = InputPath == null ? null : File.ReadAllBytes(BotExperiment.AbsolutePath(InputPath));
            var seat = new ExperimentSeat { Id = "white-anglican" };
            var input = raw == null ? new Pair(seat, seat with { ParameterVersion = "trial", Parameters = new(4, 1, -1, 1, 2, 1) }) :
                JsonSerializer.Deserialize<Pair>(raw, new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
            var a = input.Subject.Resolve();
            var b = input.Candidate.Resolve();
            var checks = new List<Check>();
            void Verify(string name, Action test)
            {
                try { test(); checks.Add(new Check(name, true, null)); }
                catch (Exception error) { checks.Add(new Check(name, false, error.Message)); }
            }
            var trace = new List<ScoreTrace>();
            PlannedAction? Pick(ExperimentSeat profile, int priority = 1, bool establish = true, string secret = "unknown")
            {
                var snap = new GameSnapshot
                {
                    TurnCount = 2, FirstPlayerId = 1, PriorityPlayerId = priority,
                    CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                    Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = 5, EstablishAssetCount = 1 },
                        new PlayerSnapshot { PlayerId = 2 } },
                    View = new GameViewSnap { ViewerPlayerId = 1 },
                };
                foreach (string uid in new[] { "first", "spare" })
                    snap.Zones.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.Hand, ControllerId = 1, ZoneOwnerId = 1 });
                snap.Zones.Add(new ZoneCardRef { Uid = "hidden", Zone = CardZone.Hand, ControllerId = 2, ZoneOwnerId = 2, IsHidden = true, TemplateUid = secret });
                snap.Zones.Add(new ZoneCardRef { Uid = "deck", Zone = CardZone.Deck, ControllerId = 1,
                    ZoneOwnerId = 1, IsHidden = true, TemplateUid = secret });
                var visible = BotOpponentInfo.Visible(snap, 1, profile.Difficulty);
                Assert.IsTrue(visible == null || (visible.Hand.Count == 0 && visible.OwnDeck.Count == 0 &&
                    visible.OpponentDeck.Count == 0 && !visible.ControlsOwnLibrary));
                trace.Clear();
                return DecideAction(snap, 1, _ => 5, context: new ActionContext
                {
                    Parameters = profile.Parameters, Archetype = profile.Archetype, Difficulty = profile.Difficulty,
                    Opponent = visible, ObserveScore = trace.Add, CanEstablish = _ => establish,
                });
            }
            var original = Pick(a)?.Key;
            Verify("seat-isolation", () =>
            {
                Assert.IsTrue((a with { ParameterVersion = b.ParameterVersion, Parameters = b.Parameters }) == b,
                    "仅允许调整同一受测席的参数和版本");
                Assert.IsTrue(BotRelease.InRange(a.Parameters) && BotRelease.InRange(b.Parameters));
            });
            Verify("priority", () =>
            {
                Assert.IsTrue(Pick(b, 2) == null && trace.Count == 0);
                new LocalMatchFlowTests().TestAuthorityRejectsCovertDeploymentInOpponentsActionStep();
            });
            Verify("legal-actions", () =>
            {
                var decision = Pick(b, establish: false);
                Assert.IsTrue(decision.HasValue && decision.Value.Kind != PlayerIntent.Kind.EstablishAsset);
                Assert.IsTrue(trace.All(t => t.Kind != "EstablishAsset"));
                new BotBrainTests().TestJz019DoesNotSpendWithOnlyAnAreaAndNoCharacter();
            });
            Verify("score-contributions", () =>
            {
                Assert.IsTrue(Pick(b).HasValue && trace.Count > 0);
                var p = b.Parameters;
                foreach (var t in trace)
                {
                    var f = t.Features;
                    var delta = f.AssetBias * p.AssetBias + f.DrawBias * p.DrawBias + f.StrengthBias * p.StrengthBias +
                        f.InvestigationBias * p.InvestigationBias + f.PowerBias * p.PowerBias + f.ResponseBias * p.ResponseBias;
                    Assert.IsTrue(double.IsFinite(t.Score) && Math.Abs(t.BaseScore + delta - t.Score) < 1e-7);
                }
                Assert.IsTrue(trace.Any(t => t.Kind == "EstablishAsset" && t.Contributions.AssetBias == p.AssetBias));
            });
            Verify("private-view", () =>
            {
                foreach (var level in Enum.GetValues<BotDifficulty>())
                {
                    var tested = b with { Difficulty = level };
                    var key = Pick(tested, secret: "first-secret")?.Key;
                    var scores = trace.Select(t => (t.Key, t.Score)).ToArray();
                    Assert.IsTrue(key != null && key == Pick(tested, secret: "other-secret")?.Key);
                    Assert.IsTrue(scores.SequenceEqual(trace.Select(t => (t.Key, t.Score))));
                }
                new SeededBotMatchTests().TestSmartBotOnlyReadsPlanningViewsWhenItCanActOrMustAnswer();
                Assert.IsTrue(trace.All(t => !t.Args.Contains("hidden")));
                new BotBrainTests().TestVisibleStackProjectionIsSerializedAndHiddenEntriesAreRedacted();
                new BotExplorationTests().TestPublicCovertBackIsTargetableOnlyWhenQuoted();
            });
            Verify("reserve-and-combo", () =>
            {
                new BotPaymentReserveTests().TestResponseLossIncludesTapSacrificeRenownAndSubstitutes();
                new BotPaymentReserveTests().TestMaterialChoiceKeepsOnlyCounterEvenWhenManaCostIsZero();
                new BotArchetypePolicyTests().TestGreenOpeningPrioritizesBoxerAndKeepsPoetWithAnOpener();
                new BotBrainTests().TestCriminalTriggerOrdersDiscardAboveMurderAndPreservesRevival();
            });
            Verify("reset-baseline", () => Assert.IsTrue(original != null && Pick(a)?.Key == original));
            if (raw != null)
                File.WriteAllText(BotExperiment.AbsolutePath(InputPath) + ".result.json", JsonSerializer.Serialize(new
                {
                    InputSha256 = BotExperiment.Hash(raw), Assembly = GetType().Assembly.ManifestModule.ModuleVersionId,
                    AssemblySha256 = SeededBotMatchTests.BinaryHash.Value, Checks = checks,
                }));
            Assert.IsTrue(checks.All(c => c.Passed), string.Join(" / ", checks.Where(c => !c.Passed).Select(c => c.Name + " " + c.Error)));
        }
    }
}
