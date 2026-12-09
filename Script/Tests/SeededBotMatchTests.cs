using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using Script.Game;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    public class SeededBotMatchTests : TestRunner
    {
        private const string DeckA = "res://Decks/中立卡全量测试.json";
        private const string DeckB = "res://Script/Tests/Fixtures/seeded-bot-scarab.json";
        private const string ShoggothDeck = "res://Script/Tests/Fixtures/seeded-bot-shoggoth.json";
        private const string GasStationUid = "BH058_huangjiaojiayouzhan";
        private const int DefaultSeed = 71;
        private const int ActionLimit = 2000;
        private const int ScreeningActionLimit = 70;
        private const int StallMs = 5000;
        private const int HardLimitMs = 240000;
        private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };
        protected override bool CollectBetweenCases => true;

        // 原冒烟覆盖 WebSocket。这里两条真实 ClientSession 通过有序回环收发相同协议：
        // 每次只递交一个上行，双方收完这一批下行再递交下一个上行，避免套接字到达时序影响调度顺序。
        private sealed class Endpoint : INetTransport
        {
            private readonly LoopbackTransport _bus;
            private readonly string _id;
            private readonly Action<string> _submit;
            private readonly Queue<string> _inbox = new();
            private Action<string, string> _receive;

            public Endpoint(LoopbackTransport bus, string id, Action<string> submit, Action<string> observe)
            {
                _bus = bus;
                _id = id;
                _submit = submit;
                bus.RegisterSession(id, msg => { observe(msg); _inbox.Enqueue(msg); });
            }

            public void Poll() { while (_inbox.TryDequeue(out var msg)) _receive(_id, msg); }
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
        private sealed class Run
        {
            public string Suite { get; init; }
            public string Case { get; init; }
            public string Transport => "LoopbackTransport / ClientSession / SmartBotClient";
            public string Assembly => typeof(SeededBotMatchTests).Assembly.ManifestModule.ModuleVersionId.ToString();
            public int Seed { get; init; }
            public string[] Decks { get; init; }
            public string[] DeckSha256 { get; } = new string[2];
            public int InitialAreas => 3;
            public string FirstPlayerPolicy => "production seeded roll after both mulligan reports";
            public int FirstPlayer { get; set; }
            public int Limit { get; init; }
            public int StallTimeoutMs => StallMs;
            public int HardTimeoutMs => HardLimitMs;
            public long ElapsedMs { get; set; }
            public string Outcome { get; set; }
            public string Detail { get; set; }
            public List<string> Actions { get; } = new();
            public string ActionsSha256 => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", Actions))));
            public int Rejections { get; set; }
            public int AcknowledgedNoOps { get; set; }
            public string LastRejection { get; set; }
            public Dictionary<string, int> RejectionsByReason { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, int> ActionsByKind { get; } = new(StringComparer.Ordinal);
            public string ReproduceArgs { get; init; }
            public string FailureAuthoritySnapshotPath { get; set; }
            internal GameSnapshot AuthoritySnapshot { get; set; }
            public PublicResult Result { get; set; }
            public string TerminalEvidence { get; set; }
            public List<string> ShoggothPlayEvidence { get; } = new();
            public int ShoggothTaskWins { get; set; }
            public BotMatchPlayStatistics.CardCount[] CardPlays { get; set; }
            public BotMatchPlayStatistics.AreaCount[] CharacterPlaysByArea { get; set; }
            public string[] LastSeatStates { get; } = new string[2];
            internal GameSnapshot[] Snapshots { get; } = new GameSnapshot[2];
            public string[] FailureSnapshotPaths { get; } = new string[2];
            public string ReportPath { get; init; }

            public void Save()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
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
            Assert.AreEqual(run.Seed, saved.GetProperty("Seed").GetInt32(), "复现文件必须保留实际种子");
            Assert.AreEqual(DeckA, saved.GetProperty("Decks")[0].GetString(), "复现必须保留座位牌组");
            Assert.IsTrue(saved.GetProperty("LastSeatStates")[1].GetString()?.Length > 0, "保留最近座位投影");
            var projection = SnapshotSerializer.Deserialize(File.ReadAllText(saved.GetProperty("FailureSnapshotPaths")[1].GetString()));
            Assert.AreEqual(2, projection.Players.Count, "复现附件能还原真实座位快照");
        }

        private static void RequireTerminal(Run run)
            => Assert.AreEqual("terminal", run.Outcome, $"{run.Detail}；复现 {run.ReportPath}");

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

        internal static string ScreenPair(BotDeckCatalog.Profile first, BotDeckCatalog.Profile second, bool full)
        {
            var run = Play($"screen-{first.Id}-{second.Id}", first.DeckPath, second.DeckPath,
                full ? ActionLimit : ScreeningActionLimit, screenPair: $"{first.Id},{second.Id}", screenToEnd: full);
            if (run.Outcome == "terminal" || (!full && run.Outcome == "checkpoint")) return null;
            return $"{first.Name} / {second.Name}，{run.Outcome}，{run.Detail}\n{run.ReportPath}\n{run.ReproduceArgs}";
        }

        private static Run Play(string name, string deck1, string deck2, int limit, bool areaWinCheckpoint = false,
            bool verifyShoggoth = false, bool rosterCheckpoint = false, string screenPair = null, bool screenToEnd = false)
        {
            int seed = SeededRandomSource.SeedOverride ?? DefaultSeed;
            var run = new Run
            {
                Suite = verifyShoggoth ? nameof(SeededBotShoggothMatchTests)
                    : rosterCheckpoint ? nameof(BotRosterMatchTests)
                    : screenPair != null ? nameof(BotBugScreenTests)
                    : areaWinCheckpoint ? nameof(SeededBotAreaWinRegressionTests) : nameof(SeededBotMatchTests),
                Case = name, Decks = new[] { deck1, deck2 }, Seed = seed, Limit = limit,
                ReproduceArgs = screenPair == null ? null :
                    $"--only=BotBugScreenTests --seed={seed} --bot-pair={screenPair}{(screenToEnd ? " --bot-full" : "")}",
                ReportPath = ProjectSettings.GlobalizePath($"res://logs/bot-matches/{name}-{seed}-{Guid.NewGuid():N}.json"),
            };
            var bus = new LoopbackTransport();
            var cfg = new ServerConfig();
            var factory = new ServerMatchFactory(null, bus) { MatchSeed = seed };
            MatchHost match = null;
            BotMatchPlayStatistics playStatistics = null;
            int priorityChanges = 0;
            int areaReturnTurn = -1;
            var coreDeclarations = new HashSet<string>();
            var taskDeclarations = new HashSet<string>();
            var resolvedCorePlays = new HashSet<string>();
            var resolvedTaskPlays = new HashSet<string>();
            var lobby = new LobbyServer(cfg, new GameDeckValidator(), room =>
            {
                match = (MatchHost)factory.Create(room);
                playStatistics = new BotMatchPlayStatistics(match, room);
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
            try
            {
                host.Start();
                for (int i = 0; i < 2; i++)
                {
                    int seat = i + 1;
                    run.DeckSha256[i] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ProjectSettings.GlobalizePath(run.Decks[i]))));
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
                    bots[i] = new SmartBotClient(sessions[i], isHost: seat == 1, deckPath: run.Decks[i]);
                    if (verifyShoggoth && seat == 1) bots[i].Archetype = "shoggoth-locking";
                }

                while (run.Outcome == null)
                {
                    foreach (var bot in bots) bot.Poll(0.05);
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
                        var previousTop = match?.Game.StackManager.Top;
                        string previousRequests = Pending(match);
                        PlayerIntent.Kind? intentKind = null;
                        string actionKind = null;
                        bool areaReturnAnswered = false;
                        activeId = rejection = null;
                        accepted = false;
                        NetEnvelope.TryUnwrap(next.Message, out var kind, out var payload);
                        if (kind == NetEnvelope.Types.Intent)
                        {
                            var intent = IntentSerializer.DeserializeIntent(payload);
                            activeId = intent.IntentId;
                            intentKind = intent.IntentKind;
                            actionKind = intent.IntentKind.ToString();
                            action = $"{intent.IntentKind} {JsonSerializer.Serialize(intent.Args)}";
                        }
                        else if (kind == NetEnvelope.Types.ChoiceResult)
                        {
                            var answer = ChoiceSerializer.DeserializeResult(payload);
                            activeId = answer.RequestId;
                            var req = match.Gateway.PeekPendingRequest(next.Seat);
                            actionKind = "Choice/" + req?.RequestKind;
                            areaReturnAnswered = req?.RequestKind == ChoiceRequest.Kind.DeckBottomOrder &&
                                req.OptionUids.Count > 1 && !answer.Cancelled && answer.SelectedUids.Count == req.OptionUids.Count;
                            answer.RequestId = null;  // 临时相关 ID 仅用于核对回执；保留有序选项和完整答案。
                            action = $"choice {req?.RequestKind} options={JsonSerializer.Serialize(req?.OptionUids)} {ChoiceSerializer.SerializeResult(answer)}";
                        }
                        bus.ClientReply($"p{next.Seat}", next.Message);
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
                run.CharacterPlaysByArea = playStatistics?.AreaSnapshot();
                playStatistics?.Dispose();
                run.ElapsedMs = clock.ElapsedMilliseconds;
                for (int i = 0; i < sessions.Length; i++)
                {
                    var s = sessions[i]?.MatchView?.LastSnapshot;
                    run.Snapshots[i] = s;
                    if (s != null)
                        run.LastSeatStates[i] = $"turn={s.TurnCount},phase={s.CurrentPhase},priority={s.PriorityPlayerId},stack={s.Stack?.Count},pending={s.PendingInput?.RequestKind},scores={string.Join(",", s.Players.Select(p => p.ScoreTotal))},zones={s.Zones?.Count},winner={sessions[i].CurrentRoom?.MatchSummary?.WinnerSeat},message={sessions[i].CurrentRoom?.MatchSummary?.Reason}";
                }
                try { run.Save(); }
                finally
                {
                    host.Stop();
                    foreach (var session in sessions) session?.Dispose();
                }
            }
            return run;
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
            if (win1 || win2)
            {
                // 规则 15.6：单方达标直接胜；双方均达标时高分者胜，同分继续。
                int expected = win1 && win2 ? Math.Sign(run.Result.Score1 - run.Result.Score2) : win1 ? 1 : -1;
                valid &= expected != 0 && winner == (expected > 0 ? 1 : 2);
                run.TerminalEvidence = $"Score threshold P1={t1}, P2={t2}; final scores {run.Result.Score1}/{run.Result.Score2}";
            }
            else if (run.ShoggothTaskWins >= 3 && winner == 1)
            {
                run.TerminalEvidence = $"Shoggoth won {run.ShoggothTaskWins} task areas below score threshold";
            }
            else if (verifyFixtureVictory)
            {
                // 本试点两副秘社没有特殊胜利；抓牌失败的具体批次未随终局摘要公开，不能仅凭空库宣称见证了抓牌失败。
                bool empty1 = pm.IsDeckEmpty(1), empty2 = pm.IsDeckEmpty(2);
                valid &= winner switch { 1 => empty2, 2 => empty1, _ => empty1 && empty2 && run.Result.Score1 == run.Result.Score2 };
                run.TerminalEvidence = $"Authority ended below score threshold; empty libraries P1={empty1}, P2={empty2}; draw failure batch unobserved";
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

    public class BotBugScreenTests : TestRunner
    {
        private string[] _pair;
        private bool _full;

        internal void Configure(string[] pair, bool full)
        {
            _pair = pair;
            _full = full;
        }

        public void TestBotMatchesForStallsAndAuthorityErrors()
        {
            var profiles = BotDeckCatalog.Profiles;
            if (_pair != null)
            {
                var first = profiles.Single(profile => profile.Id == _pair[0]);
                var second = profiles.Single(profile => profile.Id == _pair[1]);
                var failure = SeededBotMatchTests.ScreenPair(first, second, _full);
                Assert.IsTrue(failure == null, failure);
                return;
            }

            var failures = new List<string>();
            for (int i = 0; i < profiles.Count; i++)
            {
                var failure = SeededBotMatchTests.ScreenPair(profiles[i], profiles[(i + 1) % profiles.Count], full: false);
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
