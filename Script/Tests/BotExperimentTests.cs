using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BotExperimentTests : TestRunner
    {
        private const string Baseline = """
            {"Purpose":"training","Seed":71,"FirstPlayer":1,"Full":true,
             "Seats":[{"Id":"white-anglican"},{"Id":"green-black-renown"}]}
            """;

        public void TestSimulationWorkerOnlyAcceptsCompetitiveTraining()
        {
            string medium = Baseline.Replace("{\"Id\"", "{\"Difficulty\":\"Medium\",\"Id\"");
            BotSimulationWorker.RequireTraining(BotExperiment.Parse(medium));
            BotSimulationWorker.RequireTraining(BotExperiment.Parse(medium.Replace("training", "evaluation")), evaluation: true);
            foreach (var invalid in new[] { Baseline, medium.Replace("training", "evaluation"),
                         medium.Replace("training", "regression"), medium.Replace("Medium", "Hard") })
            {
                var job = BotExperiment.Parse(invalid);
                bool rejected = false;
                try { BotSimulationWorker.RequireTraining(job); }
                catch (InvalidDataException) { rejected = true; }
                Assert.IsTrue(rejected);
            }
        }

        public void TestLibraryChallengeRequiresHardSeatAndFullMatch()
        {
            var normal = Baseline.Replace("training", "challenge");
            var hard = normal.Replace("white-anglican", "white-anglican\",\"Difficulty\":\"Hard");
            Assert.AreEqual("challenge", BotExperiment.Parse(hard).Purpose);
            foreach (var json in new[] { normal, hard.Replace("true", "false") })
            {
                bool rejected = false;
                try { BotExperiment.Parse(json); }
                catch (InvalidDataException) { rejected = true; }
                Assert.IsTrue(rejected);
            }
        }

        public void TestIndependentSeatParametersAndFrozenDecks()
        {
            var first = BotExperiment.Parse(Baseline);
            var other = BotExperiment.Parse(Baseline.Replace("\"white-anglican\"",
                "\"white-anglican\",\"Difficulty\":\"Medium\",\"ParameterVersion\":\"b\",\"Parameters\":{\"AssetBias\":3}"));
            Assert.AreEqual(0d, first.Seats[0].Parameters.AssetBias);
            Assert.AreEqual(3d, other.Seats[0].Parameters.AssetBias);
            Assert.AreEqual("b", other.Seats[0].ParameterVersion);
            Assert.AreEqual(BotDifficulty.Medium, other.Seats[0].Difficulty);
            Assert.AreEqual(first.Seats[1], other.Seats[1]);
            Assert.AreEqual(first.Seats[0].DeckJson, other.Seats[0].DeckJson);
            var replay = BotExperiment.Parse(JsonSerializer.Serialize(other.Frozen()));
            Assert.AreEqual(other.Frozen().Seats[0], replay.Seats[0]);
            Assert.AreEqual(other.Frozen().Seats[1], replay.Seats[1]);
        }

        public void TestUnlistedProfileUsesGenericWithoutChangingRoster()
        {
            var seat = new ExperimentSeat { Id = "fixture-1", Name = "名单外", DeckPath = BotDeckCatalog.DefaultDeckPath }.Resolve();
            Assert.AreEqual("generic", seat.Archetype);
            Assert.AreEqual("名单外", seat.Name);
            Assert.IsFalse(BotDeckCatalog.Profiles.Any(p => p.Id == seat.Id));
            Assert.AreEqual(17, BotDeckCatalog.Profiles.Count);
        }

        public void TestAssetBiasChangesOnlyTheDecisionAtAnAuthorizedWindow()
        {
            var snap = new GameSnapshot
            {
                FirstPlayerId = 1, PriorityPlayerId = 1, TurnCount = 2,
                CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                Players = new() { new PlayerSnapshot { PlayerId = 1, EstablishAssetCount = 1 },
                    new PlayerSnapshot { PlayerId = 2 } },
                View = new GameViewSnap { ViewerPlayerId = 1 },
                Zones = new() { new ZoneCardRef { Uid = "source", TemplateUid = "JC112_heimao",
                    Zone = CardZone.Hand, OwnerId = 1, ZoneOwnerId = 1, ControllerId = 1 } },
            };
            var available = new List<string>();
            string Decide(double bias) => BotBrain.DecideAction(snap, 1, _ => 9, context: new BotBrain.ActionContext
            {
                AssetBias = bias, CanEstablish = _ => true, ObserveOpportunity = action => available.Add(action.Key)
            })?.Key;
            Assert.AreEqual("asset:source", Decide(0));
            available.Clear();
            Assert.AreEqual("pass", Decide(-1000));
            Assert.IsTrue(available.Contains("asset:source"));
            Assert.AreEqual("asset:source", Decide(0));
            available.Clear();
            snap.PriorityPlayerId = 2;
            Assert.AreEqual(null, Decide(1000));
            Assert.AreEqual(0, available.Count);
        }

        public void TestRejectInvalidDeckInputsBeforeRunning()
        {
            var validator = new GameDeckValidator();
            string Reject(DeckList deck)
            {
                Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out var error));
                return error;
            }
            var deck = DeckListLoader.Load(BotDeckCatalog.DefaultDeckPath);
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = "res://Cards/Data/PlayerCards/TK/TK001_xingshi.tres" });
            Assert.IsTrue(Reject(deck).Contains("TK001"));
            deck.Cards[^1].TemplatePath = "res://Cards/Data/PlayerCards/WM/ZHWM026_guniweier.tres";
            Assert.IsTrue(Reject(deck).Contains("ZHWM026"));
            deck = DeckListLoader.Load(BotDeckCatalog.DefaultDeckPath);
            deck.Cards[0].Copies = 4;
            Assert.IsTrue(Reject(deck).Contains("同名"));
            deck.Cards[0].Copies = 1;
            Assert.IsTrue(Reject(deck).Contains("不足"));
            var shoggoth = DeckListLoader.Load(BotDeckCatalog.Profiles.Single(p => p.Id == "shoggoth-locking").DeckPath);
            shoggoth.Councils = deck.Councils;
            Assert.IsTrue(Reject(shoggoth).Length > 0);
        }

        public void TestExperimentCannotMixCalibrationExplorationOrMissingSeats()
        {
            foreach (string flag in new[] { "--seed=7", "--bot-full", "--bot-calibration", "--bot-difficulty=hard",
                "--bot-first-player=2", "--bot-pair=white-anglican,green-black-renown" })
                Assert.IsNotNull(TestRunOptions.Parse(new[] { "--bot-experiment=config.json", flag }).Error);
            foreach (var invalid in new[]
            {
                Baseline.Replace("true", "false"),
                Baseline.Replace("true", "false").Replace("training", "evaluation"),
                Baseline.Replace("training", "exploration"),
                Baseline.Replace("training", "calibration"),
                Baseline.Replace("\"Full\"", "\"ExploreCard\":\"WM008\",\"Full\""),
                Baseline.Replace("\"Full\"", "\"Unknown\":42,\"Full\""),
                Baseline.Replace("\"green-black-renown\"", "\"no-deck\""),
                Baseline.Replace("\"green-black-renown\"", "\"green-black-renown\",\"Archetype\":\"typo\""),
                Baseline.Replace("{\"Id\":\"green-black-renown\"}", "null"),
            })
            {
                bool rejected = false;
                try { BotExperiment.Parse(invalid); }
                catch (InvalidDataException) { rejected = true; }
                catch (JsonException) { rejected = true; }
                Assert.IsTrue(rejected, invalid);
            }
        }

        public void TestChoiceSeatAndOutOfOrderRepeat()
        {
            var answered = new HashSet<string>();
            var first = new ChoiceRequest { PlayerId = 1, RequestId = "a" };
            var second = new ChoiceRequest { PlayerId = 1, RequestId = "b" };
            Assert.IsFalse(SmartBotClient.ClaimChoice(first, 2, answered));
            Assert.IsTrue(SmartBotClient.ClaimChoice(first, 1, answered));
            Assert.IsTrue(SmartBotClient.ClaimChoice(second, 1, answered));
            Assert.IsFalse(SmartBotClient.ClaimChoice(first, 1, answered));
            Assert.IsFalse(SmartBotClient.ClaimChoice(new ChoiceRequest { RequestId = "c" }, 1, answered));
        }
    }
}
