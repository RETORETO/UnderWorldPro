using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using Script.Enums;
using Script.Game;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    public class SeededBotMatchTests : TestRunner
    {
        public void TestBotReportFastWriterPreservesCoverageAndChineseText()
        {
            var cards = new[] { new BotMatchPlayStatistics.CardCount("test", "冥想者", 2, 1) };
            var coverage = new BotMatchPlayStatistics.CoverageReport(1,
                new[] { new BotDecisionStatistics.CardUsage(1, "test") { Draws = 3 } },
                new[] { new BotDecisionStatistics.ActionUsage(1, "test", "Hand", "play", null) },
                new[] { new BotDecisionStatistics.ChoiceUsage(1, "test", null, "target", null) { Confirmed = 1 } },
                new[] { new BotEffectStatistics.EffectCount(1, "test", "id", "trigger", 1, 1, 0, 1, 0, 0, 0, 0,
                    new[] { new BotEffectStatistics.ModeCount("1", 1) },
                    new[] { new BotEffectStatistics.ActionCount("id", "draw", 1) }) });
            var report = new BotMatchPlayStatistics.MatchReport("interrupted", null, "电台", "乙", 2, 1,
                cards, coverage, new[] { new BotMatchPlayStatistics.AreaCount(1, "01", "area", "地区", cards) },
                new[] { new BotMatchPlayStatistics.PositionCount(1, 2, 1) });
            var bytes = BotMatchPlayStatistics.EncodeReport(report);
            Assert.IsTrue(System.Text.Encoding.UTF8.GetString(bytes).Contains("冥想者"));
            Assert.IsTrue(System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse(bytes), JsonSerializer.SerializeToNode(report)));
        }

        private const string DeckA = "res://Decks/中立卡全量测试.json";
        private const string DeckB = "res://Script/Tests/Fixtures/seeded-bot-scarab.json";
        private const string ShoggothDeck = "res://Script/Tests/Fixtures/seeded-bot-shoggoth.json";
        private const string GasStationUid = "BH058_huangjiaojiayouzhan";
        private const int DefaultSeed = 71;
        // 完整竞技训练、评测和普通回归共用双方有效操作预算，含选择与让过。
        private const int ActionLimit = 4000;
        // 完整探索局会主动等待配合条件，选择回包及双方让过也各占一步。
        // 探索预算独立，停滞及硬超时保护不变。
        private const int FullExplorationActionLimit = 4000;
        private const int ScreeningActionLimit = 70;
        private const int StallMs = 5000;
        private const int HardLimitMs = 240000;
        private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };
        protected override bool CollectBetweenCases => true;

        // 原冒烟覆盖 WebSocket。这里两条真实 ClientSession 通过有序回环收发相同协议：
        // 每次只递交一个上行，双方收完这一批下行再递交下一个上行，避免套接字到达时序影响调度顺序。
        private sealed record ActionDecision(int Seat, int Turn, int Phase, int AreaSlot, string SelectedKey,
            string SelectedKind, string[] SelectedArguments, BotBrain.CandidateTrace[] Candidates,
            IReadOnlyDictionary<ActivationCostSlot, ActivationPaymentSnap[]> ActivationMaterials, int? VariableMana);
        private sealed record ChoiceDecision(int Seat, int? Turn, int? Phase, int? AreaSlot, string RequestId,
            string Kind, string Source, string Effect, string[] Options, string[] AreaOptions, int[] PlayerOptions,
            int[] ModeOptions, string[] Labels, int SlotIndex, int SlotCount, bool SlotOptional, ChoiceReply Result,
            ActivationCostSlot ActivationCost, int[] OptionMaxAmounts, int NumberMin, int NumberMax,
            bool ForceChoice, int SelectCount, bool[] OptionDisabled);
        private sealed record ChoiceReply(bool Cancelled, bool Confirmed, bool Pay, string SelectedUid, int SelectedPlayerId,
            string[] SelectedUids, string[] SelectedAreaUids, string[] BottomUids, int[] SelectedIndices,
            int[] SelectedAmounts, int[] SelectedTraumaAmounts);
        private sealed record Opportunity(int DecisionIndex, int Seat, string Kind, string Key, string[] Args,
            string[] SacrificeUids, int SacrificePrice, int? Mana, int? CoreRenown,
            IReadOnlyDictionary<ActivationCostSlot, ActivationPaymentSnap[]> Materials, string Area, string Payload);
        private sealed record Timing(int Seat, int Count, double TotalMs, double P95Ms, double[] SamplesMs)
        {
            internal static Timing Measure(int seat, List<double> samples)
            {
                samples.Sort();
                return new Timing(seat, samples.Count, samples.Sum(),
                    samples.Count == 0 ? 0 : samples[(int)Math.Ceiling(samples.Count * 0.95) - 1], samples.ToArray());
            }
        }

        internal static readonly Lazy<string> BinaryHash = new(() =>
        {
            string path = typeof(SeededBotMatchTests).Assembly.Location;
            if (!File.Exists(path)) path = ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/UWPro.dll");
            return File.Exists(path) ? BotExperiment.Hash(File.ReadAllBytes(path)) : null;
        });

        private sealed class Endpoint : INetTransport
        {
            private readonly LoopbackTransport _bus;
            private readonly string _id;
            private readonly Action<string> _submit;
            private readonly Queue<(string Message, GameSnapshot View)> _inbox = new();
            internal ClientSession Client;
            internal void EnqueueView(GameSnapshot view) => _inbox.Enqueue((null, view));
            private Action<string, string> _receive;

            public Endpoint(LoopbackTransport bus, string id, Action<string> submit, Action<string> observe)
            {
                _bus = bus;
                _id = id;
                _submit = submit;
                bus.RegisterSession(id, msg => { observe(msg); _inbox.Enqueue((msg, null)); });
            }

            public void Poll()
            {
                while (_inbox.TryDequeue(out var item))
                {
                    if (item.View == null) _receive(_id, item.Message);
                    else
                    {
                        if (item.View.View?.ViewerPlayerId != Client.MySeat)
                            throw new InvalidDataException("Unfiltered or wrong-seat simulation view");
                        Client.MatchView.SetLocalSeat(Client.MySeat);
                        Client.MatchView.ApplySnapshot(item.View);
                    }
                }
            }
            public void SendToServer(string message) => _submit(message);
            public void OnSessionMessage(Action<string, string> handler) => _receive = handler;
            public bool IsSessionConnected(string id) => _bus.IsSessionConnected(_id);
            public int ConnectedSessionCount => IsSessionConnected(_id) ? 1 : 0;
            public void Stop() => _bus.UnregisterSession(_id);
            public void Start() { }
            public void SendToSession(string id, string message) => throw new NotSupportedException();
            public void OnSessionConnected(Action<string> handler) => throw new NotSupportedException();
            public void OnSessionDisconnected(Action<string> handler) => throw new NotSupportedException();
        }

        private sealed record PublicResult(int Winner, string LobbyMessage, int Turn, int Score1, int Score2);
        private sealed record SilverBefore(string Uid, int Version, int Controller, string Area, int Turn,
            string Phase, int CombatSlot, int Mana, int UntappedAssets, string[] HeldResponses, long HistorySequence);
        private sealed record SilverTransition(int Turn, string Phase, int CombatSlot, string SilverUid, string Area, string Cause,
            string Action, string SourceTemplateUid, int SourceController, string Destination, int Controller,
            int RemainingEngines, int Mana, int UntappedAssets, string[] HeldResponses, string[] PublicResults);
        private sealed class Run
        {
            public string Suite { get; init; }
            public string Case { get; init; }
            public string Transport { get; init; } = "LoopbackTransport / ClientSession / SmartBotClient";
            public string Assembly => typeof(SeededBotMatchTests).Assembly.ManifestModule.ModuleVersionId.ToString();
            public string AssemblySha256 => BinaryHash.Value;
            public BotExperiment Experiment { get; init; }
            public Dictionary<string, string> BuiltinDeckPaths => Experiment == null ? null :
                BotDeckCatalog.Profiles.ToDictionary(profile => profile.Id, profile => profile.DeckPath);
            public string ExperimentSha256 => Experiment?.SourceSha256;
            public bool FairPlay { get; set; }
            public string Purpose => Experiment?.Purpose ?? (EvaluationPolicy == "exploration-only" ? "exploration" : "regression");
            public Timing[] DecisionTiming { get; set; }
            public List<Opportunity> Opportunities { get; init; }
            public int Seed { get; init; }
            public string[] Decks { get; init; }
            public string[] Difficulties { get; init; }
            public string EvaluationPolicy { get; init; }
            public int? RequestedFirstPlayer { get; init; }
            public int[] HardDeckReorders { get; set; }
            public string[] DeckSha256 { get; } = new string[2];
            public int InitialAreas => 3;
            public string FirstPlayerPolicy => RequestedFirstPlayer.HasValue ? "fixed after mulligan" : "production seeded roll after both mulligan reports";
            public int FirstPlayer { get; set; }
            public int Limit { get; init; }
            public int StallTimeoutMs => StallMs;
            public int HardTimeoutMs => HardLimitMs;
            public long ElapsedMs { get; set; }
            public string Outcome { get; set; }
            public string Detail { get; set; }
            public List<string> Actions { get; } = new();
            public List<ActionDecision> ActionDecisions { get; } = new();
            public List<BotBrain.ScoreTrace> ScoreTraces { get; init; }
            public List<ChoiceDecision> ChoiceDecisions { get; } = new();
            public string DecisionsSha256 => BotExperiment.Hash(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Actions = ActionDecisions.Select(d => new { d.Seat, d.Turn, d.Phase, d.AreaSlot, d.SelectedKey,
                    d.SelectedKind, d.SelectedArguments, d.ActivationMaterials, d.VariableMana }),
                Choices = ChoiceDecisions.Select(c => c with { RequestId = null }),
            }));
            public string ActionsSha256 => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", Actions))));
            public int Rejections { get; set; }
            public int AcknowledgedNoOps { get; set; }
            public string LastRejection { get; set; }
            public Dictionary<string, int> RejectionsByReason { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, int> ActionsByKind { get; } = new(StringComparer.Ordinal);
            public string ReproduceArgs { get; set; }
            public string FailureAuthoritySnapshotPath { get; set; }
            internal GameSnapshot AuthoritySnapshot { get; set; }
            public PublicResult Result { get; set; }
            public string TerminalEvidence { get; set; }
            public List<string> ShoggothPlayEvidence { get; } = new();
            public int ShoggothTaskWins { get; set; }
            public BotMatchPlayStatistics.CardCount[] CardPlays { get; set; }
            public BotMatchPlayStatistics.CoverageReport Coverage { get; set; }
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public BotExplorationAudit.Report Exploration { get; set; }
            public BotMatchPlayStatistics.AreaCount[] CharacterPlaysByArea { get; set; }
            public List<SilverTransition> SilverTransitions { get; } = new();
            public List<BotEngineAudit.Event> EngineEvents { get; set; }
            public List<BotEngineAudit.Sample> PhaseSamples { get; set; }
            public BotEngineAudit.SeatMetrics[] EvaluationMetrics { get; set; }
            public string[] LastSeatStates { get; } = new string[2];
            internal GameSnapshot[] Snapshots { get; } = new GameSnapshot[2];
            public string[] FailureSnapshotPaths { get; } = new string[2];
            public string ReportPath { get; init; }

            public void Save()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                if (Experiment != null)
                {
                    string inputs = Path.Combine(Path.GetDirectoryName(ReportPath), "inputs");
                    Directory.CreateDirectory(inputs);
                    string file = Path.Combine(inputs, Path.GetFileName(ReportPath));
                    File.WriteAllText(file, JsonSerializer.Serialize(Experiment.Frozen(), ReportJson));
                    ReproduceArgs = $"--only=BotBugScreenTests \"--bot-experiment={file}\"";
                }
                if (Outcome is not ("terminal" or "checkpoint"))
                {
                    if (AuthoritySnapshot != null)
                    {
                        FailureAuthoritySnapshotPath = Path.ChangeExtension(ReportPath, "authority.json");
                        File.WriteAllText(FailureAuthoritySnapshotPath, SnapshotSerializer.Serialize(AuthoritySnapshot));
                    }
                    for (int i = 0; i < Snapshots.Length; i++)
                    {
                        if (Snapshots[i] == null) continue;
                        FailureSnapshotPaths[i] = Path.ChangeExtension(ReportPath, $"p{i + 1}.json");
                        File.WriteAllText(FailureSnapshotPaths[i], SnapshotSerializer.Serialize(Snapshots[i]));
                    }
                }
                File.WriteAllText(ReportPath, JsonSerializer.Serialize(this, ReportJson));
                GD.Print($"[SeededBotMatch] {Outcome} seed={Seed} actions={Actions.Count} {ReportPath}");
            }
        }

        public void TestSameSeedProducesSameAcceptedActionsAndTerminalResult()
        {
            var first = Play("original", DeckA, DeckB, ActionLimit);
            var repeat = Play("repeat", DeckA, DeckB, ActionLimit);
            RequireTerminal(first);
            RequireTerminal(repeat);
            foreach (var run in new[] { first, repeat })
            {
                Assert.AreEqual(4000, run.Limit, "完整对局应使用统一的有效操作预算");
                Assert.IsTrue(run.Coverage.Effects.Length > 0);
                Assert.AreEqual(null, CoverageMismatch(run));
            }
            Assert.AreEqual(JsonSerializer.Serialize(first.Coverage), JsonSerializer.Serialize(repeat.Coverage),
                "相同种子的两局应独立统计，同一动作轨迹的覆盖计数应一致");
            int i = 0;
            while (i < first.Actions.Count && i < repeat.Actions.Count && first.Actions[i] == repeat.Actions[i]) i++;
            if (i != first.Actions.Count || i != repeat.Actions.Count || first.Result != repeat.Result
                || first.FirstPlayer != repeat.FirstPlayer)
            {
                repeat.Outcome = "assertion-failed";
                repeat.Detail = $"First differing action (1-based) {i + 1}: original={first.Actions.ElementAtOrDefault(i)}, repeat={repeat.Actions.ElementAtOrDefault(i)}; original result={first.Result}, repeat={repeat.Result}; original file={first.ReportPath}";
                repeat.Save();
                Assert.IsTrue(false, repeat.Detail);
            }
        }

        public void TestReversedDeckSeatsReachAgreedTerminalResult()
            => RequireTerminal(Play("reversed", DeckB, DeckA, ActionLimit));

        public void TestSmartBotOnlyReadsPlanningViewsWhenItCanActOrMustAnswer()
        {
            var bus = new LoopbackTransport();
            bus.Start();
            var endpoint = new Endpoint(bus, "bot", _ => { }, _ => { });
            using var session = new ClientSession(endpoint, "Bot");
            int reads = 0;
            var bot = new SmartBotClient(session, isHost: false, autoLobby: false)
            {
                Difficulty = BotDifficulty.Hard,
                ObservePlanningView = _ => reads++,
            };
            bus.SendToSession("bot", NetEnvelope.Wrap(NetEnvelope.Types.RoomState, LobbySerializer.Serialize(
                new RoomState { ViewerSeat = 2, Phase = RoomPhase.InMatch })));
            bot.Poll(0);

            var snapshot = new GameSnapshot { FirstPlayerId = 1, PriorityPlayerId = 1,
                CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst, View = new GameViewSnap { ViewerPlayerId = 2 } };
            void Publish()
            {
                bus.SendToSession("bot", SnapshotSerializer.SnapPrefix + SnapshotSerializer.Serialize(snapshot));
                bot.Poll(0);
            }

            Publish();
            Assert.AreEqual(0, reads);
            Assert.AreEqual(0, bot.ActionsSent);

            snapshot.PendingInput = new ChoiceRequest { RequestId = "off-turn", PlayerId = 2,
                RequestKind = ChoiceRequest.Kind.SelectTarget };
            Publish();
            bot.Poll(0);
            Assert.AreEqual(1, bot.ChoicesAnswered);
            Assert.AreEqual(1, reads);
            Assert.AreEqual(0, bot.ActionsSent);

            snapshot.PendingInput = null;
            snapshot.PriorityPlayerId = 2;
            snapshot.ActionWindowLocked = true;
            Publish();
            Assert.AreEqual(1, reads);
            snapshot.ActionWindowLocked = false;
            Publish();
            Assert.AreEqual(2, reads);
            Assert.AreEqual(1, bot.PassesSent);
        }

        internal static void VerifySeed71ShoggothPlaysCoreAndTaskAndReachesTerminal()
        {
            var previous = SeededRandomSource.SeedOverride;
            try
            {
                SeededRandomSource.SeedOverride = DefaultSeed;
                RequireTerminal(Play("shoggoth", ShoggothDeck, DeckB, ActionLimit, verifyShoggoth: true));
            }
            finally { SeededRandomSource.SeedOverride = previous; }
        }

        public void TestActionLimitWritesReproduction()
        {
            var run = Play("action-limit", DeckA, DeckB, 1);
            using var file = JsonDocument.Parse(File.ReadAllText(run.ReportPath));
            var saved = file.RootElement;
            Assert.AreEqual("action-limit", saved.GetProperty("Outcome").GetString(), run.Detail);
            Assert.AreEqual(1, saved.GetProperty("Actions").GetArrayLength(), "上限按有效回执精确截断");
            Assert.IsTrue(saved.GetProperty("ActionDecisions").GetArrayLength() > 0, "复现文件必须保留 BOT 决策");
            Assert.AreEqual(run.Seed, saved.GetProperty("Seed").GetInt32(), "复现文件必须保留实际种子");
            Assert.AreEqual(DeckA, saved.GetProperty("Decks")[0].GetString(), "复现必须保留座位牌组");
            Assert.IsTrue(saved.GetProperty("LastSeatStates")[1].GetString()?.Length > 0, "保留最近座位投影");
            var projection = SnapshotSerializer.Deserialize(File.ReadAllText(saved.GetProperty("FailureSnapshotPaths")[1].GetString()));
            Assert.AreEqual(2, projection.Players.Count, "复现附件能还原真实座位快照");
        }

        private static void RequireTerminal(Run run)
            => Assert.AreEqual("terminal", run.Outcome, $"{run.Detail}；复现 {run.ReportPath}");

        private static string CoverageMismatch(Run run)
        {
            var audit = run.Coverage;
            if (audit == null) return "缺少覆盖统计";
            if (audit.Actions.Sum(a => a.Selected) != run.ActionDecisions.Count) return "行动提交总数不符";
            if (audit.Choices.Sum(c => c.Replies) != run.ChoiceDecisions.Count) return "选择回包总数不符";
            var action = audit.Actions.FirstOrDefault(a => a.Unacknowledged != 0 || a.UnofferedOpportunities < 0 ||
                a.Selected > a.CandidateWindows || a.CandidateWindows > a.CandidateVariants);
            if (action != null) return $"候选或回执不符 {action}";
            var choice = audit.Choices.FirstOrDefault(c => c.Replies != c.Accepted + c.Rejected);
            if (choice != null) return $"选择回执不符 {choice}";
            var pending = audit.Effects.FirstOrDefault(e => e.Pending != 0);
            return pending == null ? null : $"终局堆叠计数未闭合 {pending}";
        }

        internal static void VerifySeed71AreaWin()
        {
            // 固定复现种子。BOT 策略变化后，仍以真实归位决策和解锁推进作为通过条件。
            var previous = SeededRandomSource.SeedOverride;
            try
            {
                SeededRandomSource.SeedOverride = DefaultSeed;
                var run = Play("area-win-71", "res://Decks/圣公会BOT.json", "res://Decks/default_deck.json", ActionLimit, areaWinCheckpoint: true);
                Assert.AreEqual("checkpoint", run.Outcome, $"{run.Detail}；复现 {run.ReportPath}");
            }
            finally { SeededRandomSource.SeedOverride = previous; }
        }

        internal static void VerifyRosterPair(BotDeckCatalog.Profile first, BotDeckCatalog.Profile second)
        {
            var run = Play($"roster-{first.Id}-{second.Id}", first.DeckPath, second.DeckPath, 120,
                rosterCheckpoint: true);
            Assert.AreEqual("checkpoint", run.Outcome, $"{first.Name} / {second.Name}：{run.Detail}；复现 {run.ReportPath}");
        }

        internal static string ScreenPair(BotDeckCatalog.Profile first, BotDeckCatalog.Profile second, bool full,
            bool calibration = false, BotDifficulty[] difficulties = null, int? openingFirstPlayer = null)
        {
            var run = Play($"screen-{first.Id}-{second.Id}", first.DeckPath, second.DeckPath,
                full ? ActionLimit : ScreeningActionLimit, screenPair: $"{first.Id},{second.Id}", screenToEnd: full,
                calibration: calibration, difficulties: difficulties ?? (calibration ? new[] { BotDifficulty.Hard, BotDifficulty.Medium } : null),
                openingFirstPlayer: openingFirstPlayer);
            if (openingFirstPlayer.HasValue && run.FirstPlayer != openingFirstPlayer.Value)
                return $"{first.Name} / {second.Name}，先手应为 P{openingFirstPlayer}，实际为 P{run.FirstPlayer}\n{run.ReportPath}";
            if (run.Outcome == "terminal" && CoverageMismatch(run) is string mismatch)
                return $"{first.Name} / {second.Name}，{mismatch}\n{run.ReportPath}\n{run.ReproduceArgs}";
            if (run.Outcome == "terminal" || (!full && run.Outcome == "checkpoint")) return null;
            return $"{first.Name} / {second.Name}，{run.Outcome}，{run.Detail}\n{run.ReportPath}\n{run.ReproduceArgs}";
        }

        internal static void VerifyHardPolicyMatch()
        {
            var first = BotDeckCatalog.Profiles.Single(profile => profile.Id == "grey-white-exposure");
            var second = BotDeckCatalog.Profiles.Single(profile => profile.Id == "white-anglican");
            var run = Play("hard-vs-medium", first.DeckPath, second.DeckPath, ActionLimit,
                screenPair: $"{first.Id},{second.Id}", screenToEnd: true,
                difficulties: new[] { BotDifficulty.Hard, BotDifficulty.Medium });
            Assert.AreEqual("terminal", run.Outcome, $"困难 / 中等对局应正常结算：{run.Detail}，{run.ReportPath}");
            Assert.IsTrue(run.FairPlay && run.HardDeckReorders[0] == 0, "困难档不得改变牌库顺序");
            Assert.AreEqual(0, run.HardDeckReorders[1], "中等档不得改变牌库顺序");
        }

        internal static string Explore(BotDeckCatalog.Profile first, BotDeckCatalog.Profile second, string code,
            int seat, int? openingFirstPlayer, bool full)
        {
            var run = Play($"explore-{code}-p{seat}-{first.Id}-{second.Id}", first.DeckPath, second.DeckPath,
                full ? FullExplorationActionLimit : 420, screenPair: $"{first.Id},{second.Id}", screenToEnd: full,
                openingFirstPlayer: openingFirstPlayer, exploreCode: code, exploreSeat: seat);
            if (run.Outcome is not ("terminal" or "checkpoint") || run.Rejections != 0 || run.AcknowledgedNoOps != 0 ||
                run.Exploration == null || run.Exploration.FirstDifference != null ||
                openingFirstPlayer.HasValue && run.FirstPlayer != openingFirstPlayer.Value)
                return $"{run.Detail} {run.LastRejection} {run.Exploration?.FirstDifference} {run.ReportPath}";
            return null;
        }

        internal static string RunExperiment(BotExperiment experiment, BotSimulationWorker worker = null)
        {
            var a = experiment.Seats[0];
            var b = experiment.Seats[1];
            string code = experiment.ExploreCard;
            string name = code == null ? $"{experiment.Purpose}-{a.Id}-{b.Id}" :
                $"explore-{code}-p{experiment.ExploreSeat}-{a.Id}-{b.Id}";
            int limit = code != null
                ? (experiment.Full ? FullExplorationActionLimit : 420)
                : (experiment.Full ? ActionLimit : ScreeningActionLimit);
            // Combo-control games can spend thousands of priority passes resolving triggers.
            // This opt-in is diagnostic only. Training, evaluation and stall timers stay unchanged.
            if (code == null && experiment.Full && experiment.Purpose == "regression" &&
                System.Environment.GetEnvironmentVariable("UW_BOT_LONG_REGRESSION") == "1")
                limit = 6000;
            var run = Play(name, a.DeckPath ?? a.Id, b.DeckPath ?? b.Id, limit,
                screenPair: $"{a.Id},{b.Id}", screenToEnd: experiment.Full,
                difficulties: new[] { a.Difficulty, b.Difficulty }, openingFirstPlayer: experiment.FirstPlayer,
                exploreCode: code, exploreSeat: experiment.ExploreSeat, experiment: experiment, worker: worker);
            if (worker != null)
            {
                if (!run.FairPlay || run.HardDeckReorders?.Any(n => n != 0) == true || run.Result?.Winner is not (1 or 2))
                    return "Invalid competitive outcome";
                worker.Summary = new { run.AssemblySha256, run.DeckSha256, run.ActionsSha256, run.DecisionsSha256,
                    run.Outcome, run.Result, run.FirstPlayer, run.ElapsedMs, run.FairPlay, run.Rejections,
                    run.AcknowledgedNoOps, run.HardDeckReorders, actions = run.Actions.Count,
                    branchActions = worker.Compact && worker.Control != null ? run.Actions : null,
                    decisions = run.ActionDecisions.Count, choices = run.ChoiceDecisions.Count,
                    candidates = run.ActionDecisions.Count(d => d.Candidates?.Length > 1),
                    thinkMs = run.DecisionTiming.Sum(t => t.TotalMs) };
            }
            if (run.Outcome == "terminal" && CoverageMismatch(run) is string mismatch)
                return $"{mismatch} {run.ReportPath}";
            if ((run.Outcome != "terminal" && (experiment.Full || run.Outcome != "checkpoint")) ||
                run.Rejections != 0 || run.AcknowledgedNoOps != 0 || run.FirstPlayer != experiment.FirstPlayer ||
                code != null && (run.Exploration == null || run.Exploration.FirstDifference != null))
                return $"{run.Outcome} {run.Detail} {run.LastRejection} {run.Exploration?.FirstDifference} {run.ReportPath}";
            return null;
        }

        private static Run Play(string name, string deck1, string deck2, int limit, bool areaWinCheckpoint = false,
            bool verifyShoggoth = false, bool rosterCheckpoint = false, string screenPair = null, bool screenToEnd = false,
            BotDifficulty[] difficulties = null, bool calibration = false, int? openingFirstPlayer = null,
            string exploreCode = null, int exploreSeat = 1, BotExperiment experiment = null, BotSimulationWorker worker = null)
        {
            int seed = experiment?.Seed ?? SeededRandomSource.SeedOverride ?? DefaultSeed;
            bool parityFixture = name == "hard-vs-medium";
            string botArgs = difficulties == null ? "" : $" --bot-difficulty={string.Join(",", difficulties).ToLowerInvariant()}";
            if (openingFirstPlayer.HasValue) botArgs += $" --bot-first-player={openingFirstPlayer}";
            bool exploring = exploreCode != null;
            if (exploring) botArgs += $" --bot-explore={exploreCode} --bot-explore-seat={exploreSeat}";
            var subject = exploring ? new BotExplorationPolicy(exploreCode, true, experiment?.ExploreEffect,
                experiment?.ExploreZone, experiment?.ExploreBranch, experiment?.ExploreSetup) : null;
            var support = exploring ? new BotExplorationPolicy(exploreCode, false, experiment?.ExploreEffect,
                experiment?.ExploreZone, experiment?.ExploreBranch, experiment?.ExploreSetup) : null;
            BotExplorationAudit audit = null;
            string reportFolder = experiment?.Purpose == "challenge" ? "bot-challenges" : exploring ? "bot-exploration" : experiment != null ? "bot-experiments" : "bot-matches";
            var reportDirectory = ProjectSettings.GlobalizePath($"res://logs/{reportFolder}");
            if ((experiment?.Purpose is "training" or "evaluation") && !exploring &&
                System.Environment.GetEnvironmentVariable("UW_TIMING_REPORT_DIR") is { Length: > 0 } staging &&
                Path.IsPathFullyQualified(staging))
                reportDirectory = staging;
            var timings = new[] { new List<double>(), new List<double>() };
            var run = new Run
            {
                Suite = verifyShoggoth ? nameof(SeededBotShoggothMatchTests)
                    : rosterCheckpoint ? nameof(BotRosterMatchTests)
                    : parityFixture ? nameof(HardBotParityMatchTests)
                    : screenPair != null ? nameof(BotBugScreenTests)
                    : areaWinCheckpoint ? nameof(SeededBotAreaWinRegressionTests) : nameof(SeededBotMatchTests),
                Case = name, Decks = new[] { deck1, deck2 }, Seed = seed, Limit = limit,
                Experiment = experiment,
                Transport = worker?.Direct == true ? "Filtered local loopback / ClientSession / SmartBotClient"
                    : "LoopbackTransport / ClientSession / SmartBotClient",
                ScoreTraces = experiment?.Purpose is "training" or "evaluation" or "regression" ? new() : null,
                Opportunities = experiment != null || exploring ? new() : null,
                Difficulties = exploring ? new[] { "Normal", "Normal" } : difficulties?.Select(difficulty => difficulty.ToString()).ToArray(),
                EvaluationPolicy = exploring ? "exploration-only" : calibration ? "disable-new-anglican-action" : null,
                RequestedFirstPlayer = openingFirstPlayer,
                ReproduceArgs = parityFixture ? $"--only=HardBotParityMatchTests --seed={seed}" : screenPair == null ? null :
                    $"--only=BotBugScreenTests --seed={seed} --bot-pair={screenPair}{(screenToEnd ? " --bot-full" : "")}{(calibration ? " --bot-calibration" : "")}{botArgs}",
                ReportPath = worker?.Report ?? Path.Combine(reportDirectory, $"{name}-{seed}-{Guid.NewGuid():N}.json"),
            };
            var winBranch = BotWinBranchPolicy.Open(experiment, () => run.ActionDecisions.Count, worker?.Control);
            using var neural = BotNeuralTrace.Open(experiment, calibration);
            var bus = new LoopbackTransport();
            var cfg = new ServerConfig();
            var factory = new ServerMatchFactory(null, bus) { MatchSeed = seed };
            MatchHost match = null;
            BotEngineAudit engineAudit = null;
            BotMatchPlayStatistics playStatistics = null;
            int priorityChanges = 0;
            int areaReturnTurn = -1;
            var coreDeclarations = new HashSet<string>();
            var taskDeclarations = new HashSet<string>();
            var resolvedCorePlays = new HashSet<string>();
            var resolvedTaskPlays = new HashSet<string>();
            var endpoints = worker?.Direct == true ? new Dictionary<string, Endpoint>() : null;
            var lobby = new LobbyServer(cfg, new GameDeckValidator(), room =>
            {
                match = (MatchHost)factory.Create(room);
                if (endpoints != null)
                    match.LocalSeatSink = (id, view) => endpoints[id].EnqueueView(view);
                match.Game.TurnManager.OpeningFirstPlayerOverride = openingFirstPlayer;
                engineAudit = new BotEngineAudit(match.Game);
                run.FairPlay = !exploring && !calibration && experiment?.Purpose != "challenge";
                if (experiment?.Purpose == "challenge")
                    for (int i = 0; i < 2; i++)
                        if (experiment.Seats[i].Difficulty == BotDifficulty.Hard)
                            HardBotLibraryPolicy.Attach(match.Game, i + 1, experiment.Seats[i].Archetype);
                playStatistics = new BotMatchPlayStatistics(match, room);
                if (exploring) audit = new BotExplorationAudit(match, exploreCode, exploreSeat, subject, support);
                match.Game.TurnManager.OnPriorityChanged += _ => priorityChanges++;
                if (verifyShoggoth)
                {
                    match.Game.TurnManager.OnCardPlayed += (seat, uid, _) =>
                    {
                        if (seat != 1) return;
                        var game = match.Game;
                        var card = game.CardManager.GetInstance(uid);
                        if (ReferenceEquals(game.ZoneManager.GetCoreCharacter(1), card)) coreDeclarations.Add(uid);
                        if (card?.PlayerTemplate?.UID == GasStationUid) taskDeclarations.Add(uid);
                    };
                    match.Game.AreaManager.OnTaskAreaWonResolved += (_, winner) =>
                    {
                        if (winner == 1) run.ShoggothTaskWins++;
                    };
                }
                return match;
            })
            {
                OnRoomClosed = factory.Destroy,
                OnMatchAssemblyReleased = factory.Destroy,
            };
            var host = new ServerHost(bus, cfg, lobby, lobby);
            lobby.Host = host;
            var sessions = new ClientSession[2];
            var bots = new SmartBotClient[2];
            var uplinks = new Queue<(int Seat, string Message)>();
            string activeId = null, rejection = null;
            bool accepted = false;
            var clock = Stopwatch.StartNew();
            long lastChange = 0;
            string lastProgress = null;
            var mulliganSeats = new HashSet<int>();
            var idleSilver = Array.Empty<SilverBefore>();
            Script.Game.Entities.StackEntry idleResolution = null;
            try
            {
                host.Start();
                for (int i = 0; i < 2; i++)
                {
                    int seat = i + 1;
                    var profile = experiment?.Seats[i];
                    run.DeckSha256[i] = BotExperiment.Hash(profile == null
                        ? File.ReadAllBytes(ProjectSettings.GlobalizePath(run.Decks[i]))
                        : System.Text.Encoding.UTF8.GetBytes(profile.DeckJson));
                    var endpoint = new Endpoint(bus, $"p{seat}", msg => uplinks.Enqueue((seat, msg)), reply =>
                    {
                        if (activeId == null || !NetEnvelope.TryUnwrap(reply, out var kind, out var payload)) return;
                        if (kind == NetEnvelope.Types.IntentResult)
                        {
                            var result = IntentSerializer.DeserializeResult(payload);
                            if (result.IntentId == activeId) { accepted = result.Success; rejection = result.Error; }
                        }
                        if (kind == NetEnvelope.Types.ChoiceAck)
                        {
                            var ack = ChoiceSerializer.DeserializeAck(payload);
                            if (ack.RequestId == activeId) { accepted = ack.Ok; rejection = ack.Ok ? null : ack.Reason; }
                        }
                    });
                    sessions[i] = new ClientSession(endpoint, $"SeedBot{seat}");
                    if (endpoints != null)
                    {
                        endpoint.Client = sessions[i];
                        endpoints.Add($"p{seat}", endpoint);
                    }
                    var difficulty = difficulties?[i] ?? BotDifficulty.Normal;
                    bots[i] = new SmartBotClient(sessions[i], isHost: seat == 1, deckPath: run.Decks[i])
                    {
                        Difficulty = difficulty,
                        DeckJson = profile?.DeckJson,
                        Archetype = BotTactics.DecisionStyle(profile?.StrategyVersion,
                            profile?.Archetype ?? BotDeckCatalog.ProfileIdOf(run.Decks[i])),
                        Throne = BotTactics.UsesThrone(profile?.StrategyVersion),
                        PlanCurve = BotCurvePlanner.IsCurve(profile?.StrategyVersion),
                        PlanOptions = BotCurvePlanner.Options(profile?.StrategyVersion),
                        Survival = BotCurvePlanner.SurvivalOptions(profile?.StrategyVersion),
                        CurveGoals = BotCurvePlanner.IsCurve(profile?.StrategyVersion)
                            ? BotCurvePlanner.PrintedGoals(profile.DeckJson) : null,
                        Parameters = profile?.Parameters,
                        ObserveScore = run.ScoreTraces == null ? null :
                            trace => run.ScoreTraces.Add(trace with { DecisionIndex = run.ActionDecisions.Count }),
                        RankOffline = winBranch == null ? BotOfflineRanker.Create(experiment, calibration, seat) : null,
                        ReadRemainingShields = winBranch is { TimingTrial: false } && profile?.Archetype == "white-anglican" ? snap =>
                            snap.View?.ViewerPlayerId == seat && match?.Game?.TurnManager is { } turn &&
                            snap.TurnCount == turn.TurnCount && snap.CurrentPhase == (int)turn.CurrentPhase &&
                            snap.PriorityPlayerId == turn.PriorityPlayerId
                                ? match.Game.ZoneManager.GetZoneCards(CardZone.Deck, seat)
                                    .Count(card => card.PlayerTemplate?.UID == "JC078_guangnengdun")
                                : null : null,
                        ObserveDecisionMs = timings[i].Add,
                        ObserveOpportunity = run.Opportunities == null ? null : action =>
                            run.Opportunities.Add(new Opportunity(run.ActionDecisions.Count, seat,
                                action.Kind.ToString(), action.Key, action.Args, action.SacrificeUids, action.SacrificePrice,
                                action.VariableMana, action.CoreRenown, action.ActivationMaterials, action.ActivationArea,
                                action.ActivationPayload)),
                        CalibrationRules = calibration,
                        ReadStatistics = () => playStatistics?.Decisions,
                        Exploration = winBranch?.ForSeat(seat) ?? (seat == exploreSeat ? subject : support),
                        ExplorationInventory = exploring ? snap => BotTactics.ReadOwnLibrary(match?.Game, snap, seat) : null,
                        ObserveDecision = (snap, decision, candidates) =>
                        {
                            neural?.Write(snap, seat, run.ActionDecisions.Count, false);
                            run.ActionDecisions.Add(new ActionDecision(seat,
                                snap.TurnCount, snap.CurrentPhase, snap.CombatAreaNo, decision.Key, decision.Kind.ToString(),
                                decision.Args, candidates, decision.ActivationMaterials, decision.VariableMana));
                        },
                        ObserveChoice = (snap, request, result) =>
                        {
                            if (neural != null && request.PlayerId != seat)
                                throw new System.IO.InvalidDataException("Choice addressed to another seat.");
                            neural?.Write(snap, seat, run.ChoiceDecisions.Count, true);
                            run.ChoiceDecisions.Add(new ChoiceDecision(seat,
                                snap?.TurnCount, snap?.CurrentPhase, snap?.CombatAreaNo, request.RequestId,
                                request.RequestKind.ToString(), request.SourceUid, request.SourceEffectId,
                                request.OptionUids?.ToArray(), request.OptionAreaUids?.ToArray(), request.OptionPlayerIds?.ToArray(),
                                request.ModeOptionIndices?.ToArray(), request.OptionLabels?.ToArray(),
                                request.SlotIndex, request.SlotCount, request.SlotOptional,
                                new ChoiceReply(result.Cancelled, result.Confirmed, result.Pay, result.SelectedUid,
                                    result.SelectedPlayerId, result.SelectedUids?.ToArray(), result.SelectedAreaUids?.ToArray(),
                                    result.BottomUids?.ToArray(), result.SelectedIndices?.ToArray(),
                                    result.SelectedAmounts?.ToArray(), result.SelectedTraumaAmounts?.ToArray()),
                                request.ActivationCost, request.OptionMaxAmounts?.ToArray(), request.NumberMin, request.NumberMax,
                                request.ForceChoice, request.SelectCount, request.OptionDisabled?.ToArray()));
                        },
                    };
                    if (verifyShoggoth && seat == 1) bots[i].Archetype = "shoggoth-locking";
                }

                while (run.Outcome == null)
                {
                    if (worker != null && match != null) worker.Capture(match.Game, run.Actions.Count);
                    if (run.FairPlay && match != null && (match.Game.DeckManager.BotLibrary.CanReorder(1)
                        || match.Game.DeckManager.BotLibrary.CanReorder(2)))
                    {
                        run.FairPlay = false;
                        run.Outcome = "invariant-failed";
                        run.Detail = "Unexpected BOT library control";
                        break;
                    }
                    if (audit != null)
                    {
                        audit.Poll();
                        if (audit.Failure != null)
                        {
                            run.Outcome = "assertion-failed";
                            run.Detail = audit.Failure;
                            break;
                        }
                        if (audit.Done && !screenToEnd && !match.IsOver && uplinks.Count == 0)
                        {
                            run.Outcome = "checkpoint";
                            run.Detail = "探索分支已收尾，观察结果见 Exploration";
                            break;
                        }
                    }
                    foreach (var bot in bots) bot.Poll(0.05);
                    if (match != null && idleSilver.Length > 0 && AuditSilver(run, match.Game, idleSilver,
                            "AsynchronousSettlement", idleResolution))
                        idleSilver = CaptureSilver(match.Game);
                    idleResolution = match?.Game.StackManager.Resolving;
                    if (screenPair != null && match != null && FindInvariantViolation(match) is { } violation)
                    {
                        run.Outcome = "invariant-failed";
                        run.Detail = violation;
                        break;
                    }
                    if (rosterCheckpoint && bots.All(bot => bot.LastSnapshot?.TurnCount >= 2))
                    {
                        run.Outcome = "checkpoint";
                        run.Detail = "两个 BOT 都已自动推进到第二回合";
                        break;
                    }
                    if (verifyShoggoth && match?.Game is { } game)
                    {
                        foreach (string uid in coreDeclarations)
                            if (game.CardManager.GetInstance(uid)?.CurrentZone == Script.Enums.CardZone.AreaZone
                                && resolvedCorePlays.Add(uid))
                                run.ShoggothPlayEvidence.Add($"core {uid} established during turn {game.TurnManager.TurnCount}");
                        foreach (string uid in taskDeclarations)
                            if (game.AreaManager.GetAreaInstance(uid)?.PlayerTemplate?.UID == GasStationUid
                                && resolvedTaskPlays.Add(uid))
                                run.ShoggothPlayEvidence.Add($"task {uid} registered during turn {game.TurnManager.TurnCount}");
                    }
                    if (areaReturnTurn >= 0 && match.Game.TurnManager.TurnCount > areaReturnTurn
                        && !match.Game.TurnManager.IsAtomicLocked && match.Gateway.PendingCount() == 0
                        && sessions.All(s => s.MatchView.LastSnapshot?.TurnCount > areaReturnTurn))
                    {
                        run.Outcome = "checkpoint";
                        run.Detail = $"Accepted a multi-card area return order on turn {areaReturnTurn}; both seats advanced and the settlement lock cleared";
                        break;
                    }
                    if (bots.Any(b => b.GaveUp))
                    {
                        run.Outcome = "initialization-failed";
                        run.Detail = $"大厅重试已达上限，两席阶段 {bots[0].LastStage}/{bots[1].LastStage}";
                        break;
                    }
                    if (match?.IsOver == true && sessions.All(s => s.CurrentRoom?.Phase == RoomPhase.Finished)
                        && sessions.All(s => s.MatchView.LastSnapshot?.Players?.Count == 2
                            && s.MatchView.LastSnapshot.Players.All(p => p.IsGameOver)))
                    {
                        CheckTerminal(run, match, sessions, lobby.GetRoom(match.MatchId).Summary,
                            verifyFixtureVictory: screenPair == null);
                        if (verifyShoggoth && run.Outcome == "terminal"
                            && (resolvedCorePlays.Count == 0 || resolvedTaskPlays.Count == 0))
                        {
                            run.Outcome = "assertion-failed";
                            run.Detail = $"Missing accepted and resolved plays (core declarations/resolved {coreDeclarations.Count}/{resolvedCorePlays.Count}; task {taskDeclarations.Count}/{resolvedTaskPlays.Count})";
                        }
                        break;
                    }
                    if (run.Actions.Count >= limit)
                    {
                        if (screenPair != null && !screenToEnd && bots.All(bot => bot.LastSnapshot?.TurnCount >= 2))
                        {
                            run.Outcome = "checkpoint";
                            run.Detail = $"双方已同步进入第二回合或以后，达到 {limit} 次有效操作的开局筛查预算";
                            break;
                        }
                        run.Outcome = "action-limit";
                        run.Detail = screenPair != null && !screenToEnd
                            ? $"达到 {limit} 次有效操作，双方尚未同步进入第二回合"
                            : $"Reached {limit} accepted actions before terminal agreement";
                        break;
                    }
                    if (uplinks.TryDequeue(out var next))
                    {
                        string action = null;
                        var tm = match?.Game.TurnManager;
                        int previousPriorityChanges = priorityChanges;
                        var previousPhase = tm?.CurrentPhase;
                        int previousFirst = tm?.FirstPlayerId ?? 0;
                        int previousPriority = tm?.PriorityPlayerId ?? 0;
                        bool previousLock = tm?.IsAtomicLocked == true;
                        bool previousStackEmpty = match?.Game.StackManager.IsEmpty == true;
                        var previousTop = match?.Game.StackManager.Top;
                        var previousResolution = match?.Game.StackManager.Resolving;
                        var previousSilver = CaptureSilver(match?.Game);
                        string previousRequests = Pending(match);
                        PlayerIntent.Kind? intentKind = null;
                        string actionKind = null;
                        ChoiceRequest choiceRequest = null;
                        bool areaReturnAnswered = false;
                        activeId = rejection = null;
                        accepted = false;
                        NetEnvelope.TryUnwrap(next.Message, out var kind, out var payload);
                        if (kind == NetEnvelope.Types.Intent)
                        {
                            var intent = IntentSerializer.DeserializeIntent(payload);
                            audit?.Before(next.Seat, intent);
                            activeId = intent.IntentId;
                            intentKind = intent.IntentKind;
                            actionKind = intent.IntentKind.ToString();
                            action = $"{intent.IntentKind} {JsonSerializer.Serialize(intent.Args)}";
                        }
                        else if (kind == NetEnvelope.Types.ChoiceResult)
                        {
                            var answer = ChoiceSerializer.DeserializeResult(payload);
                            activeId = answer.RequestId;
                            var req = choiceRequest = match.Gateway.PeekPendingRequest(next.Seat);
                            audit?.BeforeChoice(next.Seat, req, answer);
                            actionKind = "Choice/" + req?.RequestKind;
                            areaReturnAnswered = req?.RequestKind == ChoiceRequest.Kind.DeckBottomOrder &&
                                req.OptionUids.Count > 1 && !answer.Cancelled && answer.SelectedUids.Count == req.OptionUids.Count;
                            answer.RequestId = null;  // 临时相关 ID 仅用于核对回执；保留有序选项和完整答案。
                            action = $"choice {req?.RequestKind} options={JsonSerializer.Serialize(req?.OptionUids)} {ChoiceSerializer.SerializeResult(answer)}";
                        }
                        var auditBefore = action == null ? null : engineAudit?.Capture(choiceRequest, intentKind == PlayerIntent.Kind.Pass);
                        bus.ClientReply($"p{next.Seat}", next.Message);
                        audit?.After(accepted, rejection);
                        if (accepted) engineAudit?.Observe(auditBefore);
                        if (match != null && previousSilver.Length > 0)
                            AuditSilver(run, match.Game, previousSilver, actionKind,
                                previousResolution ?? (intentKind == PlayerIntent.Kind.Pass ? previousTop : null));
                        if (match != null)
                        {
                            idleSilver = CaptureSilver(match.Game);
                            idleResolution = match.Game.StackManager.Resolving;
                        }
                        if (areaWinCheckpoint && areaReturnTurn < 0 && accepted && areaReturnAnswered)
                            areaReturnTurn = tm.TurnCount;
                        // Pass / MulliganReport 的路由是 void，成功回执也可能只是吞掉无效输入。
                        // 让过须观察权威行动权通知、结算栈/窗口变化或终局；调度每个座位只计首次有效上报。
                        bool effective = accepted;
                        if (accepted && intentKind == PlayerIntent.Kind.Pass)
                            effective = priorityChanges != previousPriorityChanges || tm.CurrentPhase != previousPhase
                                || match.Game.StackManager.Top != previousTop || Pending(match) != previousRequests || match.IsOver;
                        if (accepted && intentKind == PlayerIntent.Kind.MulliganReport)
                            effective = previousPhase == TurnManager.TurnPhase.Mulligan && mulliganSeats.Add(next.Seat);
                        if (effective && intentKind is PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.RevealCovert or
                            PlayerIntent.Kind.ActivateAbility && (previousPriority != next.Seat || previousLock))
                        {
                            run.Outcome = "invariant-failed";
                            run.Detail = $"接受了无优先权或结算锁内的操作：P{next.Seat} {actionKind}，阶段 {previousPhase}，优先权 P{previousPriority}，结算锁 {previousLock}";
                            break;
                        }
                        if (effective && intentKind is PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.AdvancePlan)
                        {
                            var expected = next.Seat == previousFirst ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                            if (previousPhase != expected || previousPriority != next.Seat || previousLock || !previousStackEmpty)
                            {
                                run.Outcome = "invariant-failed";
                                run.Detail = $"接受了不在本方空栈行动步骤的操作：P{next.Seat} {actionKind}，阶段 {previousPhase}，优先权 P{previousPriority}，结算锁 {previousLock}";
                                break;
                            }
                        }
                        if (effective)
                        {
                            run.Actions.Add($"P{next.Seat} {action} -> {tm.TurnCount}/{tm.CurrentPhase}/{tm.PriorityPlayerId}");
                            if (actionKind != null) Increment(run.ActionsByKind, actionKind);
                            if (run.FirstPlayer == 0 && tm.TurnCount > 0) run.FirstPlayer = tm.FirstPlayerId;
                        }
                        else if (accepted) run.AcknowledgedNoOps++;
                        else if (action != null && rejection != null)
                        {
                            run.Rejections++;
                            run.LastRejection = $"P{next.Seat} {action}: {rejection}";
                            Increment(run.RejectionsByReason, $"{actionKind}: {rejection}");
                        }
                        activeId = null;
                    }
                    var turn = match?.Game.TurnManager;
                    string progress = $"{run.Actions.Count}/{turn?.TurnCount}/{turn?.CurrentPhase}/{turn?.PriorityPlayerId}/atomic={turn?.IsAtomicLocked}/requests={Pending(match)}/{bots[0].Room?.Phase}/{bots[1].Room?.Phase}";
                    if (progress != lastProgress) { lastProgress = progress; lastChange = clock.ElapsedMilliseconds; }
                    if (clock.ElapsedMilliseconds - lastChange > StallMs || clock.ElapsedMilliseconds > HardLimitMs)
                    {
                        run.Outcome = match == null ? "initialization-failed" :
                            clock.ElapsedMilliseconds > HardLimitMs ? "timeout" : "stalled";
                        run.Detail = $"Last progress {progress}; lobby {bots[0].LastStage}/{bots[1].LastStage}";
                    }
                }
            }
            catch (Exception ex)
            {
                run.Outcome = match == null ? "initialization-failed" : "engine-exception";
                run.Detail = ex.ToString();
            }
            finally
            {
                if (screenPair != null && match != null && run.Outcome is not ("terminal" or "checkpoint"))
                {
                    try { run.AuthoritySnapshot = match.Game.BuildSnapshot(); }
                    catch (Exception error) { run.Detail += $"；权威快照保存失败：{error.Message}"; }
                }
                run.CardPlays = playStatistics?.Snapshot();
                run.Coverage = playStatistics?.Coverage();
                if (audit != null)
                {
                    run.Exploration = audit.Snapshot(run.Coverage);
                    audit.Dispose();
                }
                if (difficulties != null && match?.Game.DeckManager.BotLibrary is { } library)
                    run.HardDeckReorders = new[] { library.Reorders(1), library.Reorders(2) };
                run.CharacterPlaysByArea = playStatistics?.AreaSnapshot();
                playStatistics?.Dispose();
                run.EngineEvents = engineAudit?.Events;
                run.PhaseSamples = engineAudit?.Samples;
                run.EvaluationMetrics = engineAudit?.Metrics;
                engineAudit?.Dispose();
                run.ElapsedMs = clock.ElapsedMilliseconds;
                run.DecisionTiming = timings.Select((samples, index) => Timing.Measure(index + 1, samples)).ToArray();
                for (int i = 0; i < sessions.Length; i++)
                {
                    var s = sessions[i]?.MatchView?.LastSnapshot;
                    run.Snapshots[i] = s;
                    if (s != null)
                        run.LastSeatStates[i] = $"turn={s.TurnCount},phase={s.CurrentPhase},priority={s.PriorityPlayerId},stack={s.Stack?.Count},pending={s.PendingInput?.RequestKind},scores={string.Join(",", s.Players.Select(p => p.ScoreTotal))},zones={s.Zones?.Count},winner={sessions[i].CurrentRoom?.MatchSummary?.WinnerSeat},message={sessions[i].CurrentRoom?.MatchSummary?.Reason}";
                }
                try
                {
                    winBranch?.Save();
                    if (worker?.Compact != true || run.Outcome != "terminal") run.Save();
                    if (match != null && run.Outcome == "terminal") worker?.ProbeAfterGame(match.Game);
                }
                finally
                {
                    var room = match == null ? null : lobby.GetRoom(match.MatchId);
                    host.Stop();
                    foreach (var session in sessions) session?.Dispose();
                    factory.Destroy(room);
                }
            }
            return run;
        }

        private static bool IsLiveSilver(Script.Game.Entities.CardInstance card) =>
            card?.PlayerTemplate?.UID?.StartsWith("XG001_", StringComparison.Ordinal) == true &&
            card.CurrentZone == CardZone.AreaZone && !card.IsCovert;

        private static SilverBefore[] CaptureSilver(GameInitializer game) =>
            game?.CardManager?.GetAllInstances().Where(IsLiveSilver).Select(card =>
            {
                int controller = card.EffectiveControllerId;
                var responses = game.ZoneManager.GetZoneCards(CardZone.Hand, controller).Select(c => c.PlayerTemplate?.UID)
                    .Where(uid => uid != null && new[] { "JZ005_", "JC078_", "XQ004_", "WM008_", "JC006_" }
                        .Any(code => uid.StartsWith(code, StringComparison.Ordinal))).ToArray();
                int assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, controller).Count(c => !c.IsTapped);
                var turn = game.TurnManager;
                return new SilverBefore(card.UID, card.VersionId, controller, card.ZoneDetailId,
                    turn.TurnCount, turn.CurrentPhase.ToString(), turn.CurrentCombatAreaNo,
                    game.PlayerManager.GetAvailableMana(controller), assets, responses, turn.PublicHistory.LastOrDefault()?.Seq ?? 0);
            }).ToArray() ?? Array.Empty<SilverBefore>();

        private static bool AuditSilver(Run run, GameInitializer game, SilverBefore[] before, string action,
            Script.Game.Entities.StackEntry prior)
        {
            var source = prior?.SourceCard ?? prior?.StackEffect?.Source;
            bool changed = false;
            foreach (var old in before)
            {
                var now = game.CardManager.GetInstance(old.Uid);
                bool stillLive = IsLiveSilver(now);
                if (stillLive && now.EffectiveControllerId == old.Controller && now.VersionId == old.Version) continue;
                string cause = stillLive ? (now.EffectiveControllerId == old.Controller ? "flicker" : "control-change")
                    : now?.IsCovert == true ? "concealed"
                    : action == "Choice/CombatStrength" ? "combat-damage"
                    : action == "Choice/DeckBottomOrder" ? "region-return"
                    : now?.CurrentZone == CardZone.Hand ? "returned-to-hand" : now?.CurrentZone.ToString() ?? "removed";
                int remaining = game.ZoneManager.GetZoneCards(CardZone.AreaZone, old.Controller)
                    .Count(c => IsLiveSilver(c) && c.EffectiveControllerId == old.Controller);
                var results = game.TurnManager.PublicHistory.Where(row => row.Seq > old.HistorySequence && row.ResultText != null)
                    .Select(row => row.ResultText).ToArray();
                run.SilverTransitions.Add(new SilverTransition(old.Turn, old.Phase, old.CombatSlot,
                    old.Uid, old.Area, cause, action,
                    source?.PlayerTemplate?.UID, prior?.ControllerId ?? 0, now?.CurrentZone.ToString(),
                    now?.EffectiveControllerId ?? 0, remaining, old.Mana, old.UntappedAssets, old.HeldResponses, results));
                changed = true;
            }
            return changed;
        }

        private static string Pending(MatchHost match)
            => $"{match?.Gateway?.PeekPendingRequest(1)?.RequestId}|{match?.Gateway?.PeekPendingRequest(2)?.RequestId}";

        private static void Increment(Dictionary<string, int> counts, string key)
            => counts[key] = counts.GetValueOrDefault(key) + 1;

        private static string FindInvariantViolation(MatchHost match)
        {
            int priority = match.Game.TurnManager.PriorityPlayerId;
            if (priority is < 0 or > 2) return $"行动权座位无效：{priority}";
            var gateway = match.Gateway;
            if (gateway == null) return null;
            var one = gateway.PeekPendingRequest(1);
            var two = gateway.PeekPendingRequest(2);
            if (one != null && one.PlayerId != 1 || two != null && two.PlayerId != 2)
                return "待决请求的座位与网关队列不一致";
            if (one != null && two != null && one.RequestId == two.RequestId)
                return $"两个座位共享了同一个待决请求 {one.RequestId}";
            int unreachable = gateway.PendingCount() - gateway.PendingCount(1) - gateway.PendingCount(2);
            if (unreachable == 0) return null;
            var request = gateway.PeekPendingRequest(0);
            return $"存在 {unreachable} 条目标座位无效的待决请求；首条待决：{request?.RequestId} {request?.RequestKind}，座位 {request?.PlayerId}，来源 {request?.SourceUid}，效果 {request?.SourceEffectId}";
        }

        private static void CheckTerminal(Run run, MatchHost match, ClientSession[] sessions, MatchSummary summary,
            bool verifyFixtureVictory)
        {
            var gm = match.Game;
            var winner = match.WinnerSeat;
            var pm = gm.PlayerManager;
            run.Result = new PublicResult(winner, summary?.Reason, gm.TurnManager.TurnCount, pm.GetScoreTotal(1), pm.GetScoreTotal(2));
            int t1 = pm.GetVictoryThreshold(1), t2 = pm.GetVictoryThreshold(2);
            bool win1 = run.Result.Score1 >= t1, win2 = run.Result.Score2 >= t2;
            bool valid = winner is >= 0 and <= 2 && summary?.WinnerSeat == winner && run.FirstPlayer is 1 or 2
                && !string.IsNullOrEmpty(run.Result.LobbyMessage) && ((SeededRandomSource)gm.RandomSource).Seed == run.Seed
                && gm.StackManager.IsEmpty && match.Gateway.PendingCount() == 0;
            var council = winner is 1 or 2 ? Script.Manager.CouncilMarks.GetCouncil(gm.ZoneManager, winner)?.CouncilTemplate : null;
            int taskWins = winner is 1 or 2 ? gm.AreaManager.GetTaskAreaWinCount(winner) : 0;
            int destroyed = winner is 1 or 2 ? pm.GetScoreZoneDestroyMarks(winner) : 0;
            if (pm.TerminalDrawFailures is { } failed)
            {
                int expected = failed.Seat1 && failed.Seat2
                    ? run.Result.Score1.CompareTo(run.Result.Score2) switch { > 0 => 1, < 0 => 2, _ => 0 }
                    : failed.Seat1 ? 2 : 1;
                valid &= winner == expected && (!failed.Seat1 || pm.IsDeckEmpty(1)) && (!failed.Seat2 || pm.IsDeckEmpty(2));
                run.TerminalEvidence = $"Terminal draw batch failed for P1={failed.Seat1}, P2={failed.Seat2}; expected winner={expected}";
            }
            else if (council?.DestroyMarksToWin > 0 && destroyed >= council.DestroyMarksToWin)
                run.TerminalEvidence = $"Doomsday Clock captured {destroyed} destruction marks";
            else if (council?.UID?.StartsWith("MSBQ02_", StringComparison.Ordinal) == true && taskWins >= 3)
                run.TerminalEvidence = $"Shoggoth won {taskWins} task areas";
            else if (win1 || win2)
            {
                // 规则 15.6：单方达标直接胜；双方均达标时高分者胜，同分继续。
                int expected = win1 && win2 ? Math.Sign(run.Result.Score1 - run.Result.Score2) : win1 ? 1 : -1;
                valid &= expected != 0 && winner == (expected > 0 ? 1 : 2);
                run.TerminalEvidence = $"Score threshold P1={t1}, P2={t2}; final scores {run.Result.Score1}/{run.Result.Score2}";
            }
            else if (verifyFixtureVictory)
            {
                valid = false;
                run.TerminalEvidence = "Authority ended below score threshold without a recognized terminal condition";
            }
            else run.TerminalEvidence = $"Authority reported winner {winner}: {summary?.Reason}";
            foreach (var session in sessions)
            {
                var result = session.CurrentRoom.MatchSummary;
                var snap = session.MatchView.LastSnapshot;
                valid &= result?.WinnerSeat == winner && result.Reason == run.Result.LobbyMessage
                    && snap.TurnCount == run.Result.Turn
                    && snap.Stack.Count == 0 && snap.PendingInput == null
                    && snap.Players.Single(p => p.PlayerId == 1).ScoreTotal == run.Result.Score1
                    && snap.Players.Single(p => p.PlayerId == 2).ScoreTotal == run.Result.Score2;
            }
            run.Outcome = valid ? "terminal" : "assertion-failed";
            if (!valid) run.Detail = $"Terminal result mismatch: authority {run.Result}; {run.TerminalEvidence}; stack empty={gm.StackManager.IsEmpty}; pending={match.Gateway.PendingCount()}; first player={run.FirstPlayer}";
        }
    }

    public class SeededBotAreaWinRegressionTests : TestRunner
    {
        public void TestSeed71ContinuesAfterAreaReturnOrder()
            => SeededBotMatchTests.VerifySeed71AreaWin();
    }

    public class BotRosterMatchTests : TestRunner
    {
        public void TestAllBoundDecksTakeTurnsWithoutHumanInput()
        {
            var profiles = BotDeckCatalog.Profiles;
            for (int i = 0; i < profiles.Count; i += 2)
                SeededBotMatchTests.VerifyRosterPair(profiles[i], profiles[(i + 1) % profiles.Count]);
        }
    }

    public class HardBotParityMatchTests : TestRunner
    {
        public void TestHardVersusMediumMatchCompletes() => SeededBotMatchTests.VerifyHardPolicyMatch();
    }

    public class BotBugScreenTests : TestRunner
    {
        private string[] _pair;
        private bool _full;
        private bool _calibration;
        private BotDifficulty[] _difficulties;
        private int? _openingFirstPlayer;
        private string _exploreCard;
        private int _exploreSeat;
        private string _experimentPath;

        internal void Configure(string[] pair, bool full, bool calibration, BotDifficulty[] difficulties, int? openingFirstPlayer,
            string exploreCard = null, int exploreSeat = 1, string experimentPath = null)
        {
            _experimentPath = experimentPath;
            _exploreCard = exploreCard;
            _exploreSeat = exploreSeat;
            _pair = pair;
            _full = full;
            _calibration = calibration;
            _difficulties = difficulties;
            _openingFirstPlayer = openingFirstPlayer;
        }

        public void TestBotMatchesForStallsAndAuthorityErrors()
        {
            if (_experimentPath != null)
            {
                if (_experimentPath.EndsWith(".sim.json", StringComparison.Ordinal))
                {
                    BotSimulationWorker.Run(_experimentPath);
                    return;
                }
                bool grouped = _experimentPath.EndsWith(".batch.json", StringComparison.Ordinal);
                var paths = grouped
                    ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(BotExperiment.AbsolutePath(_experimentPath)))
                    : new[] { _experimentPath };
                if (paths is not { Length: >= 1 and <= 16 })
                    throw new InvalidDataException("探索组须有 1 到 16 局");
                var previous = SeededRandomSource.SeedOverride;
                try
                {
                    foreach (var path in paths)
                    {
                        var input = BotExperiment.Load(path);
                        if (grouped && input.Purpose != "exploration")
                            throw new InvalidDataException("仅探索对局可共用测试进程");
                        SeededRandomSource.SeedOverride = input.Seed;
                        var error = SeededBotMatchTests.RunExperiment(input);
                        Assert.IsTrue(error == null, error);
                    }
                }
                finally { SeededRandomSource.SeedOverride = previous; }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GD.Print($"[BotExperiment] after disposal: objects={Performance.GetMonitor(Performance.Monitor.ObjectCount)} managedBytes={GC.GetTotalMemory(false)}");
                return;
            }
            var profiles = BotDeckCatalog.Profiles;
            if (_pair != null)
            {
                var first = profiles.Single(profile => profile.Id == _pair[0]);
                var second = profiles.Single(profile => profile.Id == _pair[1]);
                var failure = _exploreCard == null
                    ? SeededBotMatchTests.ScreenPair(first, second, _full, _calibration, _difficulties, _openingFirstPlayer)
                    : SeededBotMatchTests.Explore(first, second, _exploreCard, _exploreSeat, _openingFirstPlayer, _full);
                Assert.IsTrue(failure == null, failure);
                return;
            }

            var failures = new List<string>();
            for (int i = 0; i < profiles.Count; i++)
            {
                var failure = SeededBotMatchTests.ScreenPair(profiles[i], profiles[(i + 1) % profiles.Count], _full,
                    _calibration, _difficulties, _openingFirstPlayer);
                if (failure != null) failures.Add(failure);
            }
            Assert.AreEqual(0, failures.Count, string.Join("\n\n", failures));
        }
    }

    public class SeededBotShoggothMatchTests : TestRunner
    {
        [Scenario("SCN-BOT-SEED71-SHOGGOTH-CORE-TASK-TERMINAL")]
        public void TestSeed71ShoggothPlaysCoreAndTaskAndReachesTerminal()
            => SeededBotMatchTests.VerifySeed71ShoggothPlaysCoreAndTaskAndReachesTerminal();
    }
}
