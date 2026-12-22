using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    /// <summary>
    /// 【对战自动机 · 路线B】**整局真跑**：内嵌服务端 + 真实 WebSocket 会话 + <see cref="SmartBotClient"/>。
    ///
    /// 验证目标（只验"自动机真的能把一局推起来"，不验逐卡规则正确性——那是逐卡套件的职责）：
    ///   ① Bot 能走完大厅：建房 / 入房 / 提交卡组 / 准备 / 开局；
    ///   ② 真正进入对局，并且**打出过手牌**（不是"只会 Pass"的木桩，也不是"只会建立资产"的半木桩）；
    ///   ③ 意图被服务端拒绝后能自愈（拉黑换招并成功出手），而不是卡在原地死等。
    ///
    /// 【为什么不再用固定墙钟】此前三条用例各写"循环 30/45 秒"，机器被其它套件压满时，
    /// 同样的真实时间只推进了更少的对局步数 ⇒ 断言在"明明没问题"的情况下随机变红
    /// （2026-11-06 实测：全量下 `TestBotSeatDrivesMatchWhileHumanIdle` 出牌=0/资产=1/回合=1，
    ///  而单跑 3/3 通过）。现在改为：
    ///   · **目标达成即停**（回合数 + 出牌数），不靠猜时长；
    ///   · **只有"连续 N 秒毫无进展"才判定卡死**（进展＝回合推进或任一 Bot 发出意图）；
    ///   · 另有硬上限兜底（120s），正常运行远达不到。
    /// 这样机器快就早停、机器慢就多跑，判据只跟"对局有没有往前走"有关。
    ///
    /// 端口：两条 Bot 自跑 18993 / 人机 18920 / 双 Bot 18922
    /// （与 18990/18991/18995/18997/18981 等既有套件错开）。
    /// 本套件每个用例都起真实 socket + 多条会话 → 与 `LocalMatchFlowTests` 同款，开启用例间回收防终结竞态。
    /// </summary>
    public class SmartBotMatchTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private const ushort DirectTwoBotPort = 18993;
        private const ushort HumanVsBotPort = 18920;
        private const ushort BotVsBotPort = 18922;

        private const string DeckPath = "res://Decks/default_deck.json";
        /// <summary>UWM「纯白圣公会（Bot）」译本的卡组文件（低费多，适合验证"双方都能出牌"）。</summary>
        private const string BotDeckPath = "res://Decks/圣公会BOT.json";

        // ==================== 用例 1：两条会话全由 Bot 自己跑（开发期验证大脑）====================

        public void TestTwoBotsPlayRealMatchAcrossTurns()
        {
            LocalHostServer.StopIfRunning();
            ClientSession s1 = null, s2 = null;
            try
            {
                Assert.IsTrue(LocalHostServer.Start(out var err, DirectTwoBotPort), $"内嵌服务端应启动：{err}");
                ushort port = LocalHostServer.Port;

                s1 = ClientSession.Connect("127.0.0.1", port, "bot-host");
                s2 = ClientSession.Connect("127.0.0.1", port, "bot-join");
                var host = new SmartBotClient(s1, true, DeckPath) { Verbose = true, Tag = "H" };
                var join = new SmartBotClient(s2, false, DeckPath) { Verbose = true, Tag = "J" };

                var bots = new List<SmartBotClient> { host, join };
                int maxTurn = 0;
                bool finished = false;

                PumpUntil(
                    goal: () => (maxTurn >= 2 && host.CardsPlayed + join.CardsPlayed > 0) || finished,
                    signature: () =>
                    {
                        foreach (var b in bots) Observe(b, ref maxTurn, ref finished);
                        return maxTurn * 1000 + host.ActionsSent + join.ActionsSent + (finished ? 7 : 0);
                    },
                    pumpFrame: () =>
                    {
                        LocalHostServer.Host?._Process(0.05);
                        host.Poll(0.05);
                        join.Poll(0.05);
                    },
                    out long elapsedMs, out bool stalled);

                Assert.IsTrue(host.InMatch || join.InMatch,
                    $"应进入对局（H={host.LastStage}/{host.Room?.Phase} J={join.LastStage}/{join.Room?.Phase}，已跑 {elapsedMs}ms）");
                Assert.IsFalse(host.GaveUp || join.GaveUp, "两 Bot 都不应放弃重试");
                Assert.IsTrue(host.ActionsSent + join.ActionsSent > 0,
                    $"Bot 应实际发出过意图（H={host.ActionsSent} J={join.ActionsSent}，已跑 {elapsedMs}ms）");
                Assert.IsTrue(host.CardsPlayed + join.CardsPlayed > 0,
                    $"Bot 必须真的打出过手牌，而不是只会建立资产（H出牌={host.CardsPlayed} J出牌={join.CardsPlayed}，" +
                    $"资产 H={host.AssetsEstablished}/J={join.AssetsEstablished}，回合={maxTurn}，已跑 {elapsedMs}ms）");
                Assert.IsTrue(maxTurn >= 2 || finished,
                    $"对局应推进到第 2 回合（或已分出胜负）：maxTurn={maxTurn} finished={finished} 已跑={elapsedMs}ms");
                Assert.IsFalse(stalled,
                    $"对局不应卡死（连续 {StallMs}ms 既无回合推进也无新意图）：maxTurn={maxTurn}，" +
                    $"H={Describe(host)} J={Describe(join)}");
            }
            finally
            {
                try { s1?.Dispose(); } catch { /* 收尾忽略 */ }
                try { s2?.Dispose(); } catch { /* 收尾忽略 */ }
                LocalHostServer.StopIfRunning();
            }
        }

        // ==================== 用例 2：人机（座位2 = Bot，走真实启动器路径）====================

        public void TestLocalHumanDemoRecordsOnlyPlayerView() => RunDemo(1);
        public void TestLocalHumanDemoSecondSeat() => RunDemo(2);

        private void RunDemo(int seat)
        {
            bool old = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            LocalMatchLauncher.StopIfRunning();
            try
            {
                var launcher = StartLauncher();
                var human = BotDeckCatalog.Profiles[2];
                string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "UWPro-demo-tests", Guid.NewGuid().ToString("N"));
                launcher.DemoTestFolder = folder;
                string first = seat == 1 ? human.DeckPath : BotDeckPath;
                string second = seat == 2 ? human.DeckPath : BotDeckPath;
                SubmitDecks(launcher, first, second);
                launcher.Seat1IsBot = seat == 2;
                launcher.Seat2IsBot = seat == 1;
                launcher.Seat1BotDifficulty = launcher.Seat2BotDifficulty = BotDifficulty.Medium;
                var client = seat == 1 ? launcher.Seat1 : launcher.Seat2;
                var driver = new SmartBotClient(client, seat == 1, autoLobby: false, autoPoll: false)
                    { Archetype = human.Id, Difficulty = BotDifficulty.Medium };
                Assert.IsTrue(launcher.BeginMatch(first, second, out var error), error);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000));
                if (seat == 2)
                {
                    Assert.IsTrue(PumpUntil(() => client.MatchView.LastSnapshot != null, 10000));
                    string uid = client.MatchView.LastSnapshot.Zones.Find(c => c.Zone == Script.Enums.CardZone.Hand &&
                        c.ZoneOwnerId == seat).Uid;
                    client.SendMatchIntent(PlayerIntent.Kind.DebugCommand, "snapmark");
                    client.SendMatchIntent(PlayerIntent.Kind.DebugCommand, $"move {seat} {uid} grave");
                    Assert.IsTrue(PumpUntil(() => client.MatchView.LastSnapshot.Zones.Exists(c =>
                        c.Uid == uid && c.Zone == Script.Enums.CardZone.Graveyard), 10000));
                    client.SendMatchIntent(PlayerIntent.Kind.DebugCommand, "snaprestore");
                    Assert.IsTrue(PumpUntil(() => client.MatchView.LastSnapshot.Zones.Exists(c =>
                        c.Uid == uid && c.Zone == Script.Enums.CardZone.Hand), 10000));
                }
                var timer = Stopwatch.StartNew();
                while ((driver.LastSnapshot?.TurnCount ?? 0) < 5 && timer.ElapsedMilliseconds < 30000)
                {
                    driver.Poll(0.05);
                    launcher.PumpOnce(0.05);
                    Thread.Sleep(1);
                }
                Assert.IsTrue(driver.ActionsSent > 0);
                client.SendMatchIntent(PlayerIntent.Kind.Concede);
                Assert.IsTrue(PumpUntil(() => client.MatchView.Demonstration == null, 10000));
                var files = System.IO.Directory.GetFiles(folder, "*.jsonl");
                Assert.AreEqual(1, files.Length);
                int initialHand = -1;
                int attempts = 0, accepted = 0, frames = 0, plans = 0, combats = 0, pm = 0, projections = 0;
                bool ended = false, opening = false, pass = false;
                foreach (string line in System.IO.File.ReadLines(files[0]))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    switch (r.GetProperty("type").GetString())
                    {
                        case "header":
                            Assert.AreEqual(seat, r.GetProperty("seat").GetInt32());
                            Assert.AreEqual("integration-test", r.GetProperty("purpose").GetString());
                            Assert.AreEqual("yellow-white-spells", r.GetProperty("profile").GetString());
                            break;
                        case "frame":
                            frames++;
                            if (r.GetProperty("followsPm").ValueKind == System.Text.Json.JsonValueKind.Array)
                            {
                                foreach (var pending in r.GetProperty("followsPm").EnumerateArray())
                                {
                                    projections++;
                                    int hand = r.GetProperty("state").GetProperty("seats")[seat - 1].GetProperty("hand").GetInt32();
                                    if (projections == 1) initialHand = hand;
                                    Assert.AreEqual(initialHand - (projections == 2 ? 1 : 0), hand);
                                }
                            }
                            foreach (var c in r.GetProperty("state").GetProperty("cards").EnumerateArray())
                            {
                                string zone = c.GetProperty("zone").GetString();
                                Assert.IsFalse(zone == "Deck" || zone == "Hand" && c.GetProperty("owner").GetInt32() != seat);
                                if (c.GetProperty("IsCovert").GetBoolean() && c.GetProperty("player").GetInt32() != seat)
                                    Assert.IsTrue(c.GetProperty("card").ValueKind == System.Text.Json.JsonValueKind.Null);
                            }
                            break;
                        case "intent":
                            attempts++;
                            if (r.GetProperty("suggestion").ValueKind == System.Text.Json.JsonValueKind.Object) plans++;
                            opening |= r.GetProperty("kind").GetString() == "MulliganReport";
                            pass |= r.GetProperty("kind").GetString() == "Pass";
                            break;
                        case "pm":
                            pm++;
                            Assert.IsFalse(r.TryGetProperty("suggestion", out _));
                            break;
                        case "combat":
                            combats++;
                            break;
                        case "ack":
                            if (r.GetProperty("ok").GetBoolean()) accepted++;
                            break;
                        case "end":
                            ended = r.GetProperty("completed").GetBoolean();
                            Assert.AreEqual(0, r.GetProperty("reviewErrors").GetInt32());
                            break;
                    }
                }
                Assert.AreEqual(seat == 2 ? 3 : 0, pm);
                Assert.AreEqual(pm, projections);
                Assert.IsTrue(ended && combats > 0 && opening && pass && frames > 1 && attempts > 1 && accepted > 1 && plans > 1);
                GD.Print("[HumanDemoTest] " + files[0]);
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = old;
            }
        }

        /// <summary>
        /// 【人机对战】**走玩家真正会走的那条路**：`LocalMatchLauncher` 代跑大厅 → 座位2 挂 Bot → 座位1 交给"玩家"。
        ///
        /// 玩家只做两件最低限度的事（上报调度、有行动权时让过），**一切实质动作（出牌 / 建立资产 / 回决策）
        /// 都由 Bot 完成**。三条只要有一条不成立就红：
        ///   ① 卡组能过服务端校验（否则根本开不了局）；
        ///   ② Bot 接得住发给座位2 的决策请求（调度等），不会把对局卡死在"等某人回答"上；
        ///   ③ Bot 的意图走真实协议、被服务端接受，且**真的打出过手牌**。
        /// </summary>
        public void TestBotSeatDrivesMatchWhileHumanIdle() => RunHumanVsBot(BotDifficulty.Normal);

        public void TestHardBotControlsOnlyOwnLibrary() => RunHumanVsBot(BotDifficulty.Hard);

        private static void AssertLibraryMode(MatchHost authority, bool hardSecond)
        {
            // 只检查 BOT 专属重排，不限制正式卡效允许的检索、堆墓和牌序调整。
            var library = authority.Game.DeckManager.BotLibrary;
            for (int seat = 1; seat <= 2; seat++)
            {
                bool enabled = seat == 2 && hardSecond;
                Assert.AreEqual(enabled, library.CanReorder(seat), $"座位{seat}牌库权限错误");
                if (!enabled) Assert.AreEqual(0, library.Reorders(seat), $"座位{seat}不应重排");
            }
        }

        public void TestChallengeRosterLoadsAllThreeLevels()
        {
            var expected = new Dictionary<string, string>
            {
                ["red-black-modern"] = BotTactics.ModernBell, ["white-anglican"] = "white-anglican",
                ["yellow-white-spells"] = "yellow-white-spells", ["green-black-renown"] = "green-black-renown",
                ["blue-black-throne"] = BotTactics.StreetLane, ["bell-mages"] = BotTactics.SilencerVersion,
                ["radio-luoteren"] = BotTactics.NightmareVersion, ["revival"] = BotTactics.RevivalEndStyle
            };
            bool previous = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            LocalMatchLauncher.StopIfRunning();
            try
            {
                for (int index = 0; index < 8; index++)
                {
                    var rival = SoloChallenge.Rivals[index];
                    var path = rival.Deck.DeckPath;
                    Assert.IsTrue(expected.Remove(rival.Id, out string style), rival.Id);
                    foreach (var difficulty in Enum.GetValues<BotDifficulty>())
                    {
                        var launcher = StartLauncher();
                        // Exercise locked tiers through the same local launcher without writing player progress.
                        if (difficulty == BotDifficulty.Normal) launcher.Challenge = rival;
                        SubmitDecks(launcher, path, path);
                        launcher.Seat2IsBot = true;
                        launcher.Seat2BotDifficulty = difficulty;
                        Assert.IsTrue(launcher.BeginMatch(path, path, out var error), error);
                        Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), rival.Id);
                        Assert.AreEqual(difficulty, launcher.Bot.Difficulty);
                        Assert.IsNull(launcher.Bot.Release.Fallback, rival.Id);
                        Assert.AreEqual(style, launcher.Bot.Archetype, rival.Id);
                        Assert.AreEqual(rival.Id == "blue-black-throne", launcher.Bot.Throne);
                        AssertLibraryMode((MatchHost)launcher.Host.Lobby.GetRoom(launcher.RoomId).Match,
                            difficulty == BotDifficulty.Hard);
                        LocalMatchLauncher.StopIfRunning();
                    }
                }
                Assert.AreEqual(0, expected.Count);
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = previous;
            }
        }

        private void RunHumanVsBot(BotDifficulty difficulty)
        {
            bool prevAutoArena = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;   // 单测不能真的切场景（会拆掉 TestsRunner 自己）
            LocalMatchLauncher.StopIfRunning();
            try
            {
                var launcher = StartLauncher();
                string humanDeck = DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(humanDeck), "应能解析出一份默认卡组（座位1）");
                SubmitDecks(launcher, humanDeck, BotDeckPath);

                launcher.Seat2IsBot = true;
                launcher.Seat2BotDifficulty = difficulty;
                Assert.IsTrue(launcher.BeginMatch(humanDeck, BotDeckPath, out var beginError),
                    $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应进入对局（当前：{DescribeStage(launcher)}）");
                Assert.IsNotNull(launcher.Bot, "座位2 应挂着 Bot（人机对战）");
                Assert.AreEqual(difficulty, launcher.Bot.Difficulty);
                var authority = launcher.Host.Lobby.GetRoom(launcher.RoomId)?.Match as MatchHost;
                Assert.IsNotNull(authority);
                AssertLibraryMode(authority, difficulty == BotDifficulty.Hard);

                // 人类座位（1）由本用例扮演，只上报调度 + 轮到自己就让过。
                var seat1 = launcher.Seat1;
                Assert.IsNotNull(seat1, "座位1 会话应存在");
                seat1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);

                int maxTurn = 0;
                bool finished = false;

                // 人类座位的"让过"节流：**不能用 `回合:阶段` 去重**——堆叠结算后行动权会回到同一
                // 回合同一阶段（同一个 `Turn:Phase`），用窗口键去重就会在第二次轮到时不再让过，
                // 对局直接卡死（2026-11-06 实测：停在 `1:3:1` 二十秒无进展）。
                // 改用时间节流：只要轮到我、且没有待我决策，就隔一小段发一次（多发的会被服务端按
                // "不是你的优先权"忽略，无害）。
                var humanPassGate = Stopwatch.StartNew();
                humanPassGate.Restart();

                PumpUntil(
                    goal: () => (maxTurn >= 2 && launcher.Bot.CardsPlayed > 0) || finished,
                    signature: () =>
                    {
                        var snap = launcher.Bot?.LastSnapshot;
                        if (snap != null)
                        {
                            if (snap.TurnCount > maxTurn) maxTurn = snap.TurnCount;
                            if (snap.Players != null && snap.Players.Exists(p => p != null && p.IsGameOver)) finished = true;

                            // 人类座位"让过"：轮到它、且没有待它决策时发（时间节流，见上）
                            if ((TurnManager.TurnPhase)snap.CurrentPhase != TurnManager.TurnPhase.Mulligan
                                && snap.PriorityPlayerId == 1 && snap.PendingInput == null
                                && humanPassGate.ElapsedMilliseconds >= 200)
                            {
                                humanPassGate.Restart();
                                seat1.SendMatchIntent(PlayerIntent.Kind.Pass);
                            }
                        }
                        if (launcher.Bot?.Room != null && launcher.Bot.Room.Phase == RoomPhase.Finished) finished = true;
                        return maxTurn * 1000 + launcher.Bot.ActionsSent + (finished ? 7 : 0);
                    },
                    pumpFrame: () =>
                    {
                        launcher.PumpOnce(0.05);
                    },
                    out long elapsedMs, out bool stalled);

                var bot = launcher.Bot;
                Assert.IsNotNull(bot, "座位2 应仍挂着 Bot");
                AssertLibraryMode(authority, difficulty == BotDifficulty.Hard);
                Assert.IsFalse(bot.GaveUp, "Bot 不应放弃");
                Assert.IsTrue(bot.ActionsSent > 0, "Bot 应实际发出过意图（人类座位只让过、不出牌）");
                Assert.IsTrue(bot.CardsPlayed > 0,
                    $"Bot 必须真的打出过手牌，而不是只会建立资产（{Describe(bot)}，回合={maxTurn}，" +
                    $"费用={DescribeMana(bot)}，已跑 {elapsedMs}ms）");
                // 【被拒的口径】服务端有些判定客户端拿不到结论（最典型是"忠诚不足"：投影只给合法卡目标，
                // 不含颜色/领域忠诚是否满足），Bot 必然会撞一次再换牌。所以这里不要求"零被拒"，
                // 只要求"少量，且撞完能自愈"（上面 `CardsPlayed > 0` 就是自愈的证据）。
                Assert.IsTrue(bot.IntentRejections <= 3,
                    $"被拒次数应很少（服务端独有判定撞一次即换牌）：{bot.IntentRejections} 次，{Describe(bot)}");
                Assert.IsTrue(maxTurn >= 2 || finished,
                    $"对局应推进到第 2 回合（或已分出胜负）：maxTurn={maxTurn} finished={finished} 已跑={elapsedMs}ms");
                Assert.IsFalse(stalled,
                    $"对局不应卡死（连续 {StallMs}ms 无进展）：{Describe(bot)} 回合={maxTurn}");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoArena;
            }
        }

        // ==================== 用例 3：双 Bot 观战（两个座位都由电脑操作）====================

        /// <summary>
        /// 【双 Bot 对战】**两个座位都交给 Bot，玩家零输入**。
        ///
        /// 为什么这条必须单独存在：人机模式里玩家的"让过"节奏参与推进，会掩盖 Bot 自己的推进能力；
        /// 只有双方都由 Bot 驾驶，才能回答"Bot 能不能把一局正常打下去"——这正是调 Bot 决策时最需要看的。
        ///
        /// 判据（比人机更严）：**双方都要出过牌**。只测出"有一方会打"不够——
        /// 后手曾因"在 `ActionFirst` 出牌必被拒"整局只会建立资产（2026-11-06 修），
        /// 这条用例就是那个缺陷的端到端哨兵。
        /// </summary>
        public void TestBothSeatBotsPlayFullMatch()
        {
            bool prevAutoArena = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            LocalMatchLauncher.StopIfRunning();
            try
            {
                var launcher = StartLauncher();
                var anglican = BotDeckCatalog.Profiles[0];
                var renown = BotDeckCatalog.Profiles[1];
                SubmitDecks(launcher, anglican.DeckPath, renown.DeckPath);

                launcher.Seat1IsBot = true;
                launcher.Seat2IsBot = true;
                launcher.Seat1BotDifficulty = BotDifficulty.Medium;
                launcher.Seat2BotDifficulty = BotDifficulty.Hard;
                Assert.IsTrue(launcher.BeginMatch(anglican.DeckPath, renown.DeckPath, out var beginError),
                    $"双 Bot 应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应进入对局（当前：{DescribeStage(launcher)}）");
                Assert.IsNotNull(launcher.Seat1Bot, "座位1 应挂着 Bot");
                Assert.IsNotNull(launcher.Bot, "座位2 应挂着 Bot");
                Assert.AreEqual(BotDifficulty.Medium, launcher.Seat1Bot.Difficulty);
                Assert.AreEqual(BotDifficulty.Hard, launcher.Bot.Difficulty);
                var authority = launcher.Host.Lobby.GetRoom(launcher.RoomId)?.Match as MatchHost;
                Assert.IsNotNull(authority);
                AssertLibraryMode(authority, true);
                Assert.AreEqual(anglican.Id, launcher.Seat1Bot.Archetype, "座位1 使用卡组绑定策略");
                Assert.AreEqual(renown.Id, launcher.Bot.Archetype, "座位2 使用卡组绑定策略");

                int maxTurn = 0;
                bool finished = false;

                // 玩家**全程不做任何输入**：调度、出牌、让过都由两个 Bot 自己完成。
                PumpUntil(
                    goal: () => (maxTurn >= 2 && launcher.ConfirmedBotPlays(1) > 0 && launcher.ConfirmedBotPlays(2) > 0
                                && launcher.ConfirmedBotCharacterPlays > 0)
                                || finished,
                    signature: () =>
                    {
                        foreach (var b in new[] { launcher.Seat1Bot, launcher.Bot })
                        {
                            var snap = b?.LastSnapshot;
                            if (snap == null) continue;
                            if (snap.TurnCount > maxTurn) maxTurn = snap.TurnCount;
                            if (snap.Players != null && snap.Players.Exists(p => p != null && p.IsGameOver)) finished = true;
                            if (b.Room != null && b.Room.Phase == RoomPhase.Finished) finished = true;
                        }
                        return maxTurn * 1000
                               + (launcher.Seat1Bot?.ActionsSent ?? 0) + (launcher.Bot?.ActionsSent ?? 0)
                               + (finished ? 7 : 0);
                    },
                    pumpFrame: () =>
                    {
                        launcher.PumpOnce(0.05);
                    },
                    out long elapsedMs, out bool stalled);

                var b1 = launcher.Seat1Bot;
                var b2 = launcher.Bot;
                AssertLibraryMode(authority, true);
                Assert.IsFalse(b1.GaveUp || b2.GaveUp, "两个 Bot 都不应放弃");
                Assert.IsTrue(maxTurn >= 2 || finished,
                    $"双 Bot 对局应推进到第 2 回合（或已分出胜负）：maxTurn={maxTurn} finished={finished} 已跑={elapsedMs}ms");
                Assert.IsFalse(stalled,
                    $"双 Bot 对局不应卡死（连续 {StallMs}ms 无进展）：{Describe(b1)} / {Describe(b2)}");

                if (!finished) launcher.Seat1.SendMatchIntent(PlayerIntent.Kind.Concede);
                Assert.IsTrue(PumpUntil(() => launcher.BotPlayReportPath != null, 10000),
                    "双 BOT 对局结算时应自动导出统计");
                string reportPath = launcher.BotPlayReportPath;
                Assert.IsTrue(System.IO.File.Exists(reportPath), "应能读取本局统计文件");
                using var report = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(reportPath));
                var root = report.RootElement;
                Assert.AreEqual("finished", root.GetProperty("Status").GetString());
                Assert.AreEqual(anglican.Name, root.GetProperty("Seat1Deck").GetString());
                Assert.AreEqual(renown.Name, root.GetProperty("Seat2Deck").GetString());
                Assert.IsTrue(root.GetProperty("Seat1Total").GetInt32() > 0, "座位1应记录权威出牌");
                Assert.IsTrue(root.GetProperty("Seat2Total").GetInt32() > 0, "座位2应记录权威出牌");
                int total = 0;
                bool hasUnplayedCard = false;
                foreach (var card in root.GetProperty("Cards").EnumerateArray())
                {
                    int count = card.GetProperty("Total").GetInt32();
                    total += count;
                    hasUnplayedCard |= count == 0;
                }
                Assert.AreEqual(root.GetProperty("Seat1Total").GetInt32() + root.GetProperty("Seat2Total").GetInt32(), total);
                Assert.IsTrue(hasUnplayedCard, "报告应保留卡组中未打出的牌");
                int areaTotal = 0;
                foreach (var area in root.GetProperty("CharacterPlaysByArea").EnumerateArray())
                {
                    Assert.IsTrue(area.GetProperty("Position").GetInt32() > 0, "应保留地区位置编号");
                    Assert.IsFalse(string.IsNullOrEmpty(area.GetProperty("AreaCardNumber").GetString()), "应保留地区卡片编号");
                    int characterTotal = 0;
                    foreach (var character in area.GetProperty("Characters").EnumerateArray())
                        characterTotal += character.GetProperty("Total").GetInt32();
                    Assert.AreEqual(area.GetProperty("Total").GetInt32(), characterTotal);
                    areaTotal += characterTotal;
                }
                int positionTotal = 0;
                foreach (var position in root.GetProperty("CharacterPlaysByPosition").EnumerateArray())
                    positionTotal += position.GetProperty("Total").GetInt32();
                Assert.IsTrue(areaTotal > 0 && areaTotal <= total, "地区只累计有落点的角色出牌");
                Assert.AreEqual(areaTotal, positionTotal, "地区卡明细和位置汇总必须一致");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoArena;
            }
        }

        // ==================== 用例 4：房间页开关（纯 UI 装配，不占端口）====================

        /// <summary>
        /// 【人机 / 双 Bot 入口】单机房间页必须真的长出两个「由电脑操作」勾选框（座位1、座位2），
        /// 且默认都不勾（＝双人热座）。
        ///
        /// 为什么这条也要测：这是玩家**唯一**能把座位交给 Bot 的入口，而它们是在代码里程序化
        /// 创建的（不在 `.tscn` 里）——场景改版/节点改名都可能让它静默消失，玩家就再也开不出人机/观战。
        /// 本用例不需要启动器：页面在"启动器不存在"时也会先把勾选框建好。
        /// </summary>
        public void TestLocalRoomPageHasBotSeatToggle()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/LocalRoomOl.tscn");
            Assert.IsNotNull(scene, "LocalRoomOl.tscn 应可加载");
            var page = scene.Instantiate<Control>();
            Assert.IsNotNull(page, "单机房间页应可实例化");

            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsTrue(tree != null, "应有 SceneTree（headless 也在）");
            try
            {
                // 挂到已 ready 的 autoload 下（`Root` 此刻正在装配子节点，`AddChild` 会报 "Parent node is busy"）
                var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                    ? (Node)GameManager.Instance
                    : tree.Root;
                host.AddChild(page);

                var seat2 = page.GetNodeOrNull<CheckBox>("Panel/Seat2Panel/Seat2BotCheck");
                Assert.IsNotNull(seat2, "座位2 面板里应有「由电脑操作」勾选框（Seat2BotCheck）");
                Assert.IsTrue(seat2.Text.Contains("电脑"), $"座位2 勾选框文案应说明是电脑操作：{seat2.Text}");
                Assert.IsFalse(seat2.ButtonPressed, "座位2 默认应为双人热座（不勾）");

                var seat1 = page.GetNodeOrNull<CheckBox>("Panel/Seat1Panel/Seat1BotCheck");
                Assert.IsNotNull(seat1, "座位1 面板里应有「也由电脑操作」勾选框（Seat1BotCheck，双 Bot 观战的入口）");
                Assert.IsTrue(seat1.Text.Contains("电脑"), $"座位1 勾选框文案应说明是电脑操作：{seat1.Text}");
                Assert.IsFalse(seat1.ButtonPressed, "座位1 默认应为双人热座（不勾）");
            }
            finally
            {
                if (GodotObject.IsInstanceValid(page))
                {
                    var parent = page.GetParent();
                    if (parent != null) parent.RemoveChild(page);
                    page.Free();
                }
            }
        }

        // ==================== 泵：目标驱动 + 连续无进展判卡死 ====================

        /// <summary>连续多久"既没有回合推进、也没有新意图"就判定卡死。取值要大于一次慢 RTT 的量级。</summary>
        private const int StallMs = 20000;
        /// <summary>硬上限（兜底）：正常运行会在目标达成时立刻退出，跑满只是防御性止损。</summary>
        private const int HardCapMs = 120000;

        /// <summary>
        /// 推进对局直到目标达成 / 判定卡死 / 触到硬上限。
        ///
        /// `signature` 除了返回"进展指纹"，还负责刷新调用方的观测变量（回合数、是否结束）——
        /// 因为这些值本来就要从每帧快照里读，分成两个委托只会多扫一遍。
        /// </summary>
        private static void PumpUntil(Func<bool> goal, Func<int> signature, Action pumpFrame,
            out long elapsedMs, out bool stalled)
        {
            var sw = Stopwatch.StartNew();
            int lastSig = int.MinValue;
            long lastChangeMs = 0;
            stalled = false;

            while (sw.ElapsedMilliseconds < HardCapMs)
            {
                pumpFrame();

                int sig = signature != null ? signature() : 0;
                if (sig != lastSig) { lastSig = sig; lastChangeMs = sw.ElapsedMilliseconds; }

                if (goal != null && goal()) break;
                if (sw.ElapsedMilliseconds - lastChangeMs > StallMs) { stalled = true; break; }
                Thread.Sleep(3);
            }

            elapsedMs = sw.ElapsedMilliseconds;
        }

        // ==================== 夹具 ====================

        /// <summary>启动本地对局并提交两副卡组（走真实大厅：建房 → 入房 → 双方提交 → 都过校验）。</summary>
        private static LocalMatchLauncher StartLauncher()
        {
            Assert.IsTrue(LocalMatchLauncher.Start(out var startError),
                $"本地对局应启动成功：{startError}");
            var launcher = LocalMatchLauncher.Instance;
            Assert.IsNotNull(launcher, "启动后应存在启动器实例");
            Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                $"双方应入房并停在选卡组阶段（当前：{DescribeStage(launcher)}）");
            return launcher;
        }

        private static void SubmitDecks(LocalMatchLauncher launcher, string deck1, string deck2)
        {
            Assert.IsTrue(launcher.SubmitDeckForSeat(1, deck1, out var e1), $"座位1 提交卡组应成功：{e1}");
            Assert.IsTrue(launcher.SubmitDeckForSeat(2, deck2, out var e2), $"座位2 提交卡组应成功：{e2}");
            Assert.IsTrue(PumpUntil(() => launcher.BothDecksReady, 20000),
                $"两副卡组都应过服务端校验（座位1：{launcher.DeckStateOfSeat(1)?.DeckError}；" +
                $"座位2：{launcher.DeckStateOfSeat(2)?.DeckError}）");
            Assert.IsTrue(launcher.DeckStateOfSeat(1)?.DeckValid == true,
                $"座位1 卡组必须合法：{launcher.DeckStateOfSeat(1)?.DeckError}");
            Assert.IsTrue(launcher.DeckStateOfSeat(2)?.DeckValid == true,
                $"座位2 卡组必须合法：{launcher.DeckStateOfSeat(2)?.DeckError}");
        }

        /// <summary>把一条 Bot 的观测值并进回合数/结束标记（`signature` 里逐帧调用）。</summary>
        private static void Observe(SmartBotClient bot, ref int maxTurn, ref bool finished)
        {
            var snap = bot?.LastSnapshot;
            if (snap != null)
            {
                if (snap.TurnCount > maxTurn) maxTurn = snap.TurnCount;
                if (snap.Players != null && snap.Players.Exists(p => p != null && p.IsGameOver)) finished = true;
            }
            if (bot?.Room != null && bot.Room.Phase == RoomPhase.Finished) finished = true;
        }

        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(3);
            }
            return until == null || until();
        }

        /// <summary>诊断串：一条 Bot 的动作计数（断言失败时用来判断"卡在哪一环"）。</summary>
        private static string Describe(SmartBotClient bot)
        {
            if (bot == null) return "Bot=null";
            return $"出牌={bot.CardsPlayed} 资产={bot.AssetsEstablished} 能力={bot.AbilitiesActivated} " +
                   $"让过={bot.PassesSent} 决策={bot.ChoicesAnswered} 被拒={bot.IntentRejections}";
        }

        /// <summary>诊断串：Bot 座位当前可用费用（判断"是不是没钱才不出牌"）。</summary>
        private static string DescribeMana(SmartBotClient bot)
        {
            var snap = bot?.LastSnapshot;
            int seat = bot?.MySeat ?? 0;
            if (snap?.Players != null)
                foreach (var p in snap.Players)
                    if (p != null && p.PlayerId == seat) return p.AvailableMana.ToString();
            return "?";
        }

        private static string DescribeStage(LocalMatchLauncher launcher)
        {
            if (launcher == null) return "启动器不存在";
            if (!string.IsNullOrEmpty(launcher.LastError)) return launcher.LastError;
            return $"阶段「{launcher.StageName}」";
        }
    }
}
