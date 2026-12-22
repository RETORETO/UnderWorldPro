using System;
using System.Text.Json;
using Godot;
using Script.IO;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BotReleaseTests : TestRunner
    {
        public void TestEveryBoundDeckAndLevelIsFrozen()
        {
            Assert.IsTrue(FileAccess.FileExists(BotRelease.FileName));
            int expected = 0;
            foreach (var deck in BotDeckCatalog.Profiles)
                foreach (var level in Enum.GetValues<BotDifficulty>())
                {
                    var row = BotRelease.Resolve(deck.DeckPath, level);
                    Assert.IsNull(row.Fallback, $"{deck.Id} {level} {row.Fallback}");
                    Assert.IsTrue(BotRelease.InRange(row.Parameters));
                    if (deck.Id == "red-black-bell")
                        Assert.AreEqual(level == BotDifficulty.Normal ? "curve-basic-patient" : "curve-patient-eye",
                            row.Strategy);
                    else if (deck.Id == "white-anglican") Assert.AreEqual(
                        level == BotDifficulty.Medium ? "angel-pivot" : "angel-tenure", row.Strategy);
                    else if (deck.Id == "yellow-white-spells") Assert.AreEqual("spell-force-window", row.Strategy);
                    else if (deck.Id == "green-black-renown") Assert.AreEqual("renown-victory", row.Strategy);
                    else Assert.AreEqual(BotRelease.ChallengeStrategy(deck.Id) ?? "baseline", row.Strategy);
                    if (row.Strategy != "baseline" && BotRelease.ChallengeStrategy(deck.Id) == null)
                        Assert.IsTrue(BotCurvePlanner.IsCurve(row.Strategy));
                    expected++;
                }
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(BotRelease.FileName));
            Assert.AreEqual(expected, doc.RootElement.GetProperty("Data").GetProperty("Profiles").GetArrayLength());
            Assert.AreEqual("custom-deck", BotRelease.Resolve("user://non-roster.json", 0).Fallback);
        }

        public void TestInvalidReleaseCannotChangeSeatOrDifficulty()
        {
            string deck = new string('A', 64);
            string Table(int bias = 5, int schema = 1)
            {
                var payload = JsonSerializer.Serialize(new { Schema = schema, StrategyVersion = "baseline",
                    Profiles = new[] { new { Id = "a", Difficulty = "Hard", DeckSha256 = deck, Archetype = "a",
                        ParameterVersion = "candidate", Parameters = new BotParameters(bias), Rollback = "baseline" } } });
                return "{\"Data\":" + payload + ",\"Sha256\":\"" + BotRelease.Digest(payload) + "\"}";
            }
            string text = Table();
            Assert.AreEqual(5d, BotRelease.Parse(text, "a", BotDifficulty.Hard, deck).Parameters.AssetBias);
            foreach (var bad in new[] { "", null, "{", Table(13), Table(4, 2), text.Replace("candidate", "stale") })
            {
                var row = BotRelease.Parse(bad, "a", BotDifficulty.Hard, deck);
                Assert.IsNotNull(row.Fallback);
                Assert.AreEqual(BotParameters.Default, row.Parameters);
            }
            Assert.IsNotNull(BotRelease.Parse(text, "b", BotDifficulty.Hard, deck).Fallback);
            Assert.IsNotNull(BotRelease.Parse(text, "a", BotDifficulty.Medium, deck).Fallback);
            Assert.IsNotNull(BotRelease.Parse(text, "a", BotDifficulty.Hard, new string('B', 64)).Fallback);
        }
    }
}
