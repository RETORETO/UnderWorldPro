using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Script.Game;
using Script.Net;

namespace Script.Tests
{
    // Bounded, file-fed training worker. Each input.json is published by atomic rename last.
    // All files stay beside the manifest, separate from evaluation and exploration logs.
    internal sealed class BotSimulationWorker
    {
        private sealed record Settings(int Count, bool Compact, bool Probe, int IdleMs, bool Direct = false, bool Evaluation = false);
        private readonly string _folder;
        private readonly Settings _settings;
        internal bool Direct => _settings.Direct;
        internal bool Compact => _settings.Compact;
        internal string Control => File.Exists(Path.Combine(_folder, "branch.json"))
            ? Path.Combine(_folder, "branch.json") : null;
        internal string Report => Path.Combine(_folder, "match.json");
        internal object Summary;
        private string _saved;
        private double _serializeMs, _copyMs;
        private double _buildMs;
        private int _at;
        private object _probe;
        private BotSimulationWorker(string folder, Settings settings) => (_folder, _settings) = (folder, settings);

        internal void Capture(GameInitializer game, int actions)
        {
            if (!_settings.Probe || _saved != null || actions < 80) return;
            var watch = Stopwatch.StartNew();
            var state = game.BuildSnapshot();
            _buildMs = watch.Elapsed.TotalMilliseconds;
            _at = actions;
            watch.Restart();
            _saved = SnapshotSerializer.Serialize(state);
            _serializeMs = watch.Elapsed.TotalMilliseconds;
            var view = game.BuildSnapshotFor(1);
            const int n = 32;
            watch.Restart();
            for (int i = 0; i < n; i++) GC.KeepAlive(view.CopyForLocal());
            _copyMs = watch.Elapsed.TotalMilliseconds / n;
        }

        // Destructive diagnostic only after the final result is detached, never resume play.
        internal void ProbeAfterGame(GameInitializer game)
        {
            if (_saved == null) return;
            var json = _saved;
            var watch = Stopwatch.StartNew();
            var restored = SnapshotSerializer.Deserialize(json);
            double decodeMs = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            bool ok = game.RestoreFromSnapshot(restored);
            double restoreMs = watch.Elapsed.TotalMilliseconds;
            string after = SnapshotSerializer.Serialize(game.BuildSnapshot());
            int a = game.RandomSource.Next(int.MaxValue);
            game.RestoreFromSnapshot(SnapshotSerializer.Deserialize(json));
            int b = game.RandomSource.Next(int.MaxValue);
            using var left = JsonDocument.Parse(json);
            using var right = JsonDocument.Parse(after);
            var diff = left.RootElement.EnumerateObject().Where(p =>
                !right.RootElement.TryGetProperty(p.Name, out var value) ||
                p.Value.GetRawText() != value.GetRawText()).Select(p => p.Name).ToArray();
            _probe = new { _at, _buildMs, copyMs = _copyMs, serializeMs = _serializeMs, decodeMs, restoreMs, ok,
                bytes = System.Text.Encoding.UTF8.GetByteCount(json), diff, rngRepeat = a == b };
        }

        internal static void RequireTraining(BotExperiment job, bool evaluation = false)
        {
            if (job.Purpose != (evaluation ? "evaluation" : "training") || !job.Full || job.ExploreCard != null ||
                job.Seats.Any(s => s.Difficulty != Script.Net.Godot.BotDifficulty.Medium))
                throw new InvalidDataException("Expected full medium games for the selected partition");
        }

        internal static void Run(string manifest)
        {
            var path = BotExperiment.AbsolutePath(manifest);
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
            if (settings == null || settings.Count is < 1 or > 128 || settings.IdleMs is < 0 or > 60000)
                throw new InvalidDataException("Invalid simulation worker bounds");
            foreach (var key in new[] { "UW_NN_COMPARE_DIR", "UW_NN_TRACE_DIR", "UW_WIN_BRANCH" })
                if (Environment.GetEnvironmentVariable(key) != null)
                    throw new InvalidDataException("Worker refuses inherited " + key);
            var previous = SeededRandomSource.SeedOverride;
            try
            {
                for (int i = 0; i < settings.Count; i++)
                {
                    var folder = Path.Combine(Path.GetDirectoryName(path), i.ToString("D3"));
                    var input = Path.Combine(folder, "input.json");
                    var timer = Stopwatch.StartNew();
                    while (!File.Exists(input) && timer.ElapsedMilliseconds < settings.IdleMs)
                        System.Threading.Thread.Sleep(5);
                    var result = Path.Combine(folder, "receipt.json");
                    if (File.Exists(result)) throw new InvalidDataException("Worker requires fresh job folders");
                    var job = BotExperiment.Load(input);
                    RequireTraining(job, settings.Evaluation);
                    if (settings.Evaluation && File.Exists(Path.Combine(folder, "branch.json")))
                    {
                        using var control = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "branch.json")));
                        if (control.RootElement.GetProperty("Mode").GetString() != "policy")
                            throw new InvalidDataException("Evaluation only accepts frozen policies");
                    }
                    SeededRandomSource.SeedOverride = job.Seed;
                    var worker = new BotSimulationWorker(folder, settings);
                    timer.Restart();
                    string error = SeededBotMatchTests.RunExperiment(job, worker);
                    if (error != null) throw new InvalidDataException(error);
                    if ((i + 1) % 8 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                    var record = new { job.Seed, job.SourceSha256, settings.Direct, settings.Compact, worker.Summary, probe = worker._probe,
                        elapsedMs = timer.Elapsed.TotalMilliseconds, managed = GC.GetTotalMemory(false),
                        objects = Godot.Performance.GetMonitor(Godot.Performance.Monitor.ObjectCount) };
                    File.WriteAllText(result + ".tmp", JsonSerializer.Serialize(record));
                    File.Move(result + ".tmp", result);
                }
            }
            finally { SeededRandomSource.SeedOverride = previous; }
        }
    }
}
