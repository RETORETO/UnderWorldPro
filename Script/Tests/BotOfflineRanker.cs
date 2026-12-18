using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Script.Net.Godot;

namespace Script.Tests
{
    // Test-only local file exchange, never started by the game client.
    internal static class BotOfflineRanker
    {
        internal static BotBrain.OfflineRank Create(BotExperiment input, bool calibration, int seat)
        {
            var root = Environment.GetEnvironmentVariable("UW_NN_COMPARE_DIR");
            if (string.IsNullOrWhiteSpace(root) || input == null) return null;
            if (!input.Full || input.Purpose is not ("regression" or "training" or "evaluation") || calibration || input.ExploreCard != null ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UW_NN_TRACE_DIR")) ||
                !Path.IsPathFullyQualified(root) || input.Seats.Any(x => x.Difficulty != BotDifficulty.Medium))
                throw new InvalidDataException("Invalid offline ranking match.");
            var folder = Path.Combine(root, input.SourceSha256);
            if (!File.Exists(Path.Combine(folder, $"seat-{seat}"))) return null;
            int serial = 0;
            return (snapshot, original, options) =>
            {
                var path = Path.Combine(folder, (++serial).ToString());
                var packet = new
                {
                    frame = BotNeuralTrace.Encode(snapshot, seat, 0, false),
                    original = original.Key,
                    options = options.Select(a => new { Kind = a.Kind.ToString(), a.Key, a.Args })
                };
                File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(packet));
                File.Move(path + ".tmp", path + ".request");
                long deadline = Environment.TickCount64 + 5000;
                // On Windows the atomic rename can be visible just before its handle closes.
                string answer = null;
                while (answer == null)
                {
                    if (Environment.TickCount64 >= deadline)
                        throw new TimeoutException("Offline scoring unavailable. Reject this sample.");
                    if (File.Exists(path + ".reply"))
                        try { answer = File.ReadAllText(path + ".reply"); }
                        catch (IOException) { /* bounded retry while the writer releases its handle */ }
                    if (answer == null) Thread.Sleep(1);
                }
                int index = int.Parse(answer);
                if (index < -1 || index >= options.Length) throw new InvalidDataException("Bad ranking index.");
                return index;
            };
        }
    }
}
