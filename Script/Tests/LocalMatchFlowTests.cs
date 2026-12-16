using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Godot;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【单机改造 · 批 2】**本地对局启动器自检**：验证"单机 = 内嵌服务端 + 两条真实客户端会话"这条链路。
    ///
    /// 断言范围（只验确定性部分，不重复 `LobbyFlowTests` 的完整对局断言）：
    ///   ① `LocalMatchLauncher.Start` 能起服务端 → 建两条连接 → 自动建房/入房/提交卡组/准备/开局；
    ///   ② 两条会话拿到**不同座位**（1 与 2）——这是 F1/F2 切视角与"空格=行动权玩家让过"的前提；
    ///   ③ 双方都收到初始快照（否则战场会是空的）；
    ///   ④ 源码契约：`ArenaOl` 保留"只登记座位不切视角"的入口、`OnlineArenaEntry` 本地模式**不重复 Poll**。
    ///
    /// 为什么需要它：`ArenaOl` 的座位路由（批 1）在只有一条会话时 `_actingSeat ≡ _viewSeat`，
    /// 语义分叉根本没被触发过。没有本套件，"切视角后决策回包打到错误会话 → 对局卡死"这类问题
    /// 只会在真机手测里暴露。
    /// </summary>
    public class LocalMatchFlowTests : TestRunner
    {
        public void Test昂贵结算的首份快照必须先于下一条上行()
        {
            var transport = new LocalMatchTransport { YieldAfterPublication = true };
            var client = transport.CreateClient();
            var order = new List<string>();
            transport.Start();
            try
            {
                client.Start();
                transport.Poll();
                Assert.IsFalse(transport.DeferTrailingPublication(() => order.Add("outside"), true));
                transport.OnSessionMessage((_, message) =>
                {
                    order.Add(message);
                    if (message != "slow") return;
                    Assert.IsTrue(transport.DeferTrailingPublication(() => order.Add("snapshot"), true));
                    Assert.IsFalse(transport.DeferTrailingPublication(() => order.Add("second"), true));
                });
                client.SendToServer("slow");
                client.SendToServer("next");
                transport.Poll();
                Assert.AreEqual("slow", string.Join(",", order));
                transport.Poll();
                Assert.AreEqual("slow,snapshot", string.Join(",", order));
                transport.Poll();
                Assert.AreEqual("slow,snapshot,next", string.Join(",", order));
            }
            finally { transport.Stop(); }
        }

        public void Test同时选择在分帧模式逐条处理且不伪造快照()
        {
            foreach (bool split in new[] { true, false })
            {
                var transport = new LocalMatchTransport { YieldAfterPublication = split };
                var client = transport.CreateClient();
                var order = new List<string>();
                transport.Start();
                try
                {
                    client.Start();
                    transport.Poll();
                    transport.OnSessionMessage((_, message) =>
                    {
                        order.Add(message);
                        transport.OnChoiceProcessed();
                        Assert.IsFalse(transport.HasPublishedInPoll);
                    });
                    client.SendToServer("1");
                    client.SendToServer("2");
                    transport.Poll();
                    Assert.AreEqual(split ? "1" : "1,2", string.Join(",", order));
                    transport.Poll();
                    Assert.AreEqual("1,2", string.Join(",", order));
                }
                finally { transport.Stop(); }
            }
        }

        public void Test重投递后仅留一帧展示且不抢占待发布快照()
        {
            var budget = new MatchFrameBudget();
            Assert.IsTrue(budget.Begin(.01, 0, out _));
            Assert.IsFalse(budget.ReservePresentation(7999));
            Assert.IsTrue(budget.DeferDelivery(8100));
            Assert.IsFalse(budget.ReservePresentation(9000));
            Assert.IsFalse(budget.Begin(.01, 10000, out _));
            Assert.IsTrue(budget.ReservePresentation(18000));
            Assert.IsFalse(budget.ReservePresentation(19000));
            Assert.IsTrue(budget.ConsumePresentation(.01));
            Assert.IsFalse(budget.ConsumePresentation(.01));
            Assert.IsTrue(budget.Begin(.01, 30000, out var dt));
            Assert.IsTrue(System.Math.Abs(dt - .03) < 1e-8);
        }

        public void TestLocalPublicationYieldsOnlyAfterBothSeats()
        {
            var transport = new LocalMatchTransport { YieldAfterPublication = true };
            var one = transport.CreateClient();
            var two = transport.CreateClient();
            var seats = new List<string>();
            var received = new List<string>();
            transport.OnSessionConnected(seats.Add);
            one.OnSnapshot = snap => received.Add("A" + snap.TurnCount);
            two.OnSnapshot = snap => received.Add("B" + snap.TurnCount);
            transport.Start();
            try
            {
                one.Start();
                two.Start();
                transport.Poll();
                int turn = 0;
                transport.OnSessionMessage((_, message) =>
                {
                    if (message == "noop") return;
                    var snap = new GameSnapshot { TurnCount = ++turn };
                    foreach (string seat in seats) Assert.IsTrue(transport.TrySendSnapshot(seat, snap));
                    transport.Poll(); // Nested polling must not cross the boundary.
                });
                one.SendToServer("noop");
                one.SendToServer("first");
                two.SendToServer("second");
                one.SendToServer("third");
                transport.Poll();
                one.Poll();
                two.Poll();
                Assert.AreEqual("A1,B1", string.Join(",", received));
                transport.YieldAfterPublication = false;
                transport.Poll();
                one.Poll();
                two.Poll();
                Assert.AreEqual("A1,B1,A2,A3,B2,B3", string.Join(",", received));
            }
            finally { transport.Stop(); }
        }

        public void TestLocalPostChoicePublicationPrecedesNextIntent()
        {
            var transport = new LocalMatchTransport { YieldAfterPublication = true };
            var client = transport.CreateClient();
            string id = null;
            var order = new List<string>();
            transport.OnSessionConnected(s => id = s);
            client.OnSnapshot = snap => order.Add("state" + snap.TurnCount);
            client.OnSessionMessage((_, msg) => order.Add(msg));
            void Send(int n) => Assert.IsTrue(transport.TrySendSnapshot(id, new GameSnapshot { TurnCount = n }));
            transport.Start();
            try
            {
                client.Start();
                transport.Poll();
                transport.OnSessionMessage((_, msg) =>
                {
                    Assert.IsFalse(transport.DeferTrailingPublication(() => Send(0)));
                    if (msg == "next") { Send(3); return; }
                    Send(1);
                    transport.SendToSession(id, "choice");
                    Assert.IsTrue(transport.DeferTrailingPublication(() => Send(2)));
                });
                client.SendToServer("play");
                client.SendToServer("next");
                transport.Poll();
                Assert.IsTrue(transport.HasTrailingPublication);
                var budget = new MatchFrameBudget();
                budget.Begin(0.01, 0, out _);
                Assert.IsTrue(budget.DeferDelivery(1, transport.HasTrailingPublication));
                Assert.IsFalse(budget.Begin(0.01, 10000, out _));
                transport.FlushTrailingPublication();
                transport.FlushTrailingPublication();
                client.Poll();
                Assert.AreEqual("state1,choice,state2", string.Join(",", order));
                transport.Poll();
                client.Poll();
                Assert.AreEqual("state1,choice,state2,state3", string.Join(",", order));
                client.SendToServer("play");
                transport.Poll();
                Assert.IsTrue(transport.HasTrailingPublication);
                transport.Stop();
                Assert.IsFalse(transport.HasTrailingPublication);
            }
            finally { transport.Stop(); }
        }

        public void TestHeavyProjectionDefersDeliveryWithoutRepollingHost()
        {
            var budget = new MatchFrameBudget();
            Assert.IsFalse(MatchFrameBudget.YieldBeforeProjection(2499));
            Assert.IsTrue(MatchFrameBudget.YieldBeforeProjection(2500));
            Assert.IsTrue(budget.Begin(.01, 0, out _));
            Assert.IsTrue(budget.DeferDelivery(2500, true));
            Assert.IsFalse(budget.Begin(.01, 10000, out _));
            Assert.IsTrue(budget.YieldAfterProjection(15000));
            Assert.IsFalse(budget.Begin(.01, 20000, out _));
            Assert.IsTrue(budget.Begin(.01, 30000, out var dt) && dt == .03);
        }

        public void TestDeferredMatchFrame()
        {
            var budget = new MatchFrameBudget();
            Assert.IsTrue(budget.Begin(.01, 0, out var dt) && dt == .01);
            Assert.IsTrue(budget.DeferDelivery(5000));
            Assert.IsFalse(budget.Begin(.01, 10000, out dt));
            int a = 0, b = 0;
            Assert.IsTrue(budget.Delivering);
            Assert.IsFalse(budget.AdmitPlan(11000, ref a));
            Assert.AreEqual(1, a);
            Assert.IsTrue(budget.AdmitPlan(11000, ref a));
            Assert.IsFalse(budget.AdmitPlan(11000, ref b));
            Assert.IsTrue(budget.Begin(.01, 20000, out dt) && dt == .02);
            Assert.IsFalse(budget.DeferDelivery(20100));
            budget.Animating = true;
            Assert.IsTrue(budget.AdmitPlan(20101, ref b));
            Assert.IsFalse(budget.AdmitPlan(20102, ref a));
            budget.Begin(.01, 30000, out dt);
            Assert.IsFalse(budget.AdmitPlan(36000, ref a));
            budget.Begin(.01, 40000, out dt);
            Assert.IsTrue(budget.AdmitPlan(46000, ref a));
            Assert.AreEqual(0, a);
        }

        /// <summary>
        /// 本套件会装配内嵌宿主、两个内存会话与战场 UI。
        /// 用例结束时不把 RefCounted 的终结排空，就会被下一个用例的分配点触发，
        /// 命中 Godot 的终结竞态 ⇒ **偶发原生崩溃（退出码 132，报告来不及落盘）**。
        /// 实测（基线版本、未改任何业务代码）：连跑 4 次崩 2 次；开启本开关后应稳定为 0。
        /// </summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>
        /// 驱动内嵌服务端 + 启动器一帧。
        /// 单测在 `TestsRunner._Ready` 里同步跑完，引擎不会调 `_Process`，
        /// 由启动器的 `PumpOnce` 手动推进整局。
        /// </summary>
        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var inst = LocalMatchLauncher.Instance;
                if (inst == null) return until == null || until();
                inst.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        // ==================== 用例 ====================

        /// <summary>
        /// 【2026-10-29 新增】`Start` 必须**停在单机房间页**，不得自己开打。
        ///
        /// 用户口径：进单机模式先进房间、给 P1/P2 各选一份卡组、点「开始对战」才进游戏。
        /// 所以这里锁死三件事：
        ///   ① 只调 `Start` 时阶段必须停在 `WaitingDecks`（**不能**已经是 `InMatch`）；
        ///   ② 两个座位都能拿到**本人视角**的卡组状态（单机的两个座位必须都能显示卡组，
        ///      否则房间页只能显示一个座位的下拉框 = 需求没做到）；
        ///   ③ 卡组仍由**服务端**校验（`SubmitDeckForSeat` 后 `DeckValid` 才为 true）。
        ///
        /// 为什么不能只看"最终能进对局"：原实现也能进对局，问题恰恰是"没停"。
        /// </summary>
        public void TestLocalMatchStopsAtRoomAndWaitsForBegin()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),
                    $"本地对局应启动成功：{error}");
                var launcher = LocalMatchLauncher.Instance;
                Assert.IsTrue(launcher != null, "启动后应存在启动器实例");

                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    $"应停在「选择卡组」阶段（当前：{DescribeStage(launcher)}）");
                Assert.IsFalse(LocalMatchLauncher.IsInLocalMatch, "未点「开始对战」前不得进入对局");
                Assert.IsFalse(string.IsNullOrEmpty(launcher.RoomId), "房间应已建立（房间页要显示房间号）");

                // 两个座位各自的卡组状态都可读（联机 D7 会裁掉对手卡组，单机靠"各读本人视角"绕开）
                Assert.IsTrue(launcher.DeckStateOfSeat(1) != null, "座位1 的卡组状态应可读");
                Assert.IsTrue(launcher.DeckStateOfSeat(2) != null, "座位2 的卡组状态应可读");
                Assert.IsFalse(launcher.BothDecksReady, "还没提交卡组时 BothDecksReady 必须为 false（否则「开始」按钮会提前亮）");

                // 【回归·同类事故】`WaitingDecks` 是**人机交互等待**，不能被启动超时误杀：
                // 玩家在房间页翻卡组/读卡可能耗几分钟，若计入 20s 启动超时，就会像 12.1 的 InMatch 那样
                // 把一局还没开始的对局连同两条会话一起拆掉。
                launcher.PumpOnce(60.0);
                Assert.IsTrue(LocalMatchLauncher.IsWaitingDecks,
                    "在房间页久留（喂 60 秒 delta）后应仍在「选择卡组」阶段（被超时拆掉时 Instance 已置空）");
                Assert.IsNull(launcher.LastError, $"房间页等待不应记录失败原因（实际：{launcher.LastError}）");

                // 逐座位提交：服务端校验通过后该座位才算就绪
                string deck = DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(deck), "应能解析出一份默认卡组用于本用例");
                Assert.IsTrue(launcher.SubmitDeckForSeat(1, deck, out var e1), $"座位1 提交卡组应成功：{e1}");
                Assert.IsTrue(PumpUntil(() => launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000),
                    "座位1 卡组应通过服务端校验");
                Assert.IsFalse(launcher.BothDecksReady, "只有座位1 就绪时不应允许开始");

                Assert.IsTrue(launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => launcher.BothDecksReady, 15000),
                    "两侧都通过校验后 BothDecksReady 应为 true");

                // 阶段不允许乱来：点过「开始」后不再接受换卡组
                Assert.IsTrue(launcher.BeginMatch(deck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"点「开始对战」后应进入对局（当前：{DescribeStage(launcher)}）");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 起本地对局并推进到「单机房间页」阶段（双方已入房、等玩家选卡组）。
        /// 其余用例都要"先过房间页"，故收成一个入口，避免每处重复写泵循环。
        /// </summary>
        private static LocalMatchLauncher StartToRoom()
        {
            Assert.IsTrue(LocalMatchLauncher.Start(out var error),
                $"本地对局应启动成功：{error}");
            var launcher = LocalMatchLauncher.Instance;
            Assert.IsTrue(launcher != null, "启动后应存在启动器实例");
            Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                $"双方应入房并停在「选择卡组」阶段（当前：{DescribeStage(launcher)}）");
            return launcher;
        }

        /// <summary>等价于玩家在房间页点「开始对战」（卡组传 null = 沿用服务端已校验的/解析默认卡组）。</summary>
        private static void BeginWithDefaultDecks(LocalMatchLauncher launcher)
        {
            Assert.IsTrue(launcher != null, "启动器应存在");
            Assert.IsTrue(launcher.BeginMatch(null, null, out var error), $"应可开始对局：{error}");
        }

        public void TestLocalRoomBotSelectionSubmitsBoundDeck()
        {
            var page = GD.Load<PackedScene>("res://Scenes/Net/LocalRoomOl.tscn").Instantiate<Script.UI.Online.LocalRoomOl>();
            try
            {
                var launcher = StartToRoom();
                GameManager.Instance.AddChild(page);
                var panel = page.GetNode<Panel>("Panel/Seat2Panel");
                var picker = panel.GetNode<OptionButton>("Seat2Option");
                var difficulty = panel.GetNode<OptionButton>("Seat2Difficulty");
                var toggle = panel.GetNode<CheckBox>("Seat2BotCheck");
                var filters = panel.GetNode<Control>("DeckPicker");
                var initialDeck = picker.GetSelectedId();
                var preferredDeck = OnlineClientPrefs.LastDeckPath;

                toggle.ButtonPressed = true;
                Assert.IsTrue(launcher.Seat2IsBot, "勾选后座位应由 BOT 操作");
                Assert.IsFalse(filters.Visible, "BOT 选择器无需卡组范围筛选");
                Assert.IsTrue(difficulty.Visible && difficulty.OffsetRight < picker.OffsetLeft, "难度和名称下拉框应并排");
                Assert.AreEqual(3, difficulty.ItemCount, "难度应提供简单、中等、困难");
                Assert.AreEqual((int)BotDifficulty.Normal, difficulty.GetSelectedId());
                int hardIndex = difficulty.GetItemIndex((int)BotDifficulty.Hard);
                difficulty.Select(hardIndex);
                difficulty.EmitSignal(OptionButton.SignalName.ItemSelected, (long)hardIndex);
                Assert.AreEqual(BotDifficulty.Hard, launcher.Seat2BotDifficulty);
                Assert.AreEqual(BotDifficulty.Normal, launcher.Seat1BotDifficulty, "两席难度可以分别选择");
                Assert.AreEqual(BotDeckCatalog.Profiles.Count, picker.ItemCount, "BOT 席位列出内置 BOT 名单");

                int index = 0;
                while (BotDeckCatalog.Profiles[index].Id != "shoggoth-locking") index++;
                var profile = BotDeckCatalog.Profiles[index];
                Assert.AreEqual(profile.Name, picker.GetItemText(index), "下拉项显示 BOT 名称");
                picker.Select(index);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
                Assert.IsTrue(PumpUntil(() => launcher.DeckStateOfSeat(2)?.DeckName == profile.Name
                        && launcher.DeckStateOfSeat(2)?.DeckValid == true, 15000),
                    "房间应收到并校验所选 BOT 绑定的卡组");
                Assert.AreEqual(preferredDeck, OnlineClientPrefs.LastDeckPath, "BOT 选择不得写入玩家卡组偏好");

                toggle.ButtonPressed = false;
                Assert.IsFalse(difficulty.Visible, "玩家席只显示卡组选择");
                Assert.IsTrue(filters.Visible, "切回玩家应恢复卡组选择");
                Assert.AreEqual(initialDeck, picker.GetSelectedId(), "切回玩家应恢复原卡组");
                toggle.ButtonPressed = true;
                Assert.AreEqual(index, picker.GetSelectedId(), "切回 BOT 应恢复所选 BOT");
                Assert.AreEqual((int)BotDifficulty.Hard, difficulty.GetSelectedId(), "切回 BOT 应恢复难度");
            }
            finally
            {
                page.Free();
                LocalMatchLauncher.StopIfRunning();
            }
        }

        public void TestBotRejectionsStayOnBotSession()
        {
            using var human = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            using var bot = new ClientMatchView(new NetClientCardManager(), 2, ownsCardManager: true);
            var arena = GD.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
            try
            {
                var launcher = StartToRoom();
                launcher.Seat2IsBot = true;
                GameManager.Instance.AddChild(arena);
                arena.AttachLocalSeats(human, bot);

                int botRejections = 0;
                int botChoiceAcks = 0;
                bot.OnClientIntentRejected += _ => botRejections++;
                bot.OnClientChoiceAck += _ => botChoiceAcks++;
                string rejection = NetEnvelope.Wrap(NetEnvelope.Types.IntentResult,
                    IntentSerializer.SerializeResult(new IntentResult
                    {
                        IntentId = "rejected-action", Success = false, Error = "行动时机已变化",
                    }));
                string choiceAck = NetEnvelope.Wrap(NetEnvelope.Types.ChoiceAck,
                    ChoiceSerializer.SerializeAck(new ChoiceAck { RequestId = "stale-choice", Ok = false, Reason = ChoiceAck.Stale }));
                bot.HandleMessage(rejection);
                bot.HandleMessage(choiceAck);

                Assert.AreEqual(1, botRejections, "BOT 会话仍应收到动作失败回执");
                Assert.AreEqual(1, botChoiceAcks, "BOT 会话仍应收到决策失败回执");
                Assert.AreEqual(0, arena.ChoiceRejectNoticeCount);
                Assert.IsFalse(arena.GetChildren().OfType<OnlineNoticeWindow>().Any(), "BOT 回执不应弹窗打断玩家");

                human.HandleMessage(rejection);
                var notice = arena.GetChildren().OfType<OnlineNoticeWindow>().SingleOrDefault();
                Assert.IsTrue(notice?.MessageForTest?.Contains("行动时机已变化") == true, "玩家自己的失败仍应提示");
            }
            finally
            {
                arena.Free();
                LocalMatchLauncher.StopIfRunning();
            }
        }

        public void TestAuthorityRejectsCovertDeploymentInOpponentsActionStep()
        {
            var game = JzWmFixture.Game();
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            turn.Pass(1);
            Assert.AreEqual(TurnManager.TurnPhase.ActionFirst, turn.CurrentPhase);
            Assert.AreEqual(2, turn.PriorityPlayerId);
            Assert.IsTrue(game.StackManager.IsEmpty);
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Probe("covert-gate"), 2);
            game.ZoneManager.MoveToHand(card, 2);
            var asset = JzWmFixture.Asset(game, 2, Script.Enums.CardColor.Red);
            var area = JzWmFixture.Area(game);

            Assert.IsFalse(game.PlayerActionService.DeployCovert(2, card.UID, area),
                "蓝方即使拿到响应优先权，也不能在红方的先手步骤派遣");
            Assert.AreEqual(Script.Enums.CardZone.Hand, card.CurrentZone);
            Assert.IsFalse(asset.IsTapped, "被拒不能支付费用");
            Assert.IsTrue(game.PlayerManager.HasDeployCovertCharge(2), "被拒不能消耗次数");

            turn.Pass(2);
            Assert.AreEqual(TurnManager.TurnPhase.ActionSecond, turn.CurrentPhase);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(2, card.UID, area), "蓝方自己的步骤可以正常派遣");
            Assert.IsTrue(card.IsCovert);
        }

        /// <summary>完整装配链：起服务端 → 双会话 → 建房/入房 → 房间页开始 → 双方各拿一个座位并收到快照。</summary>
        public void TestLocalMatchReachesInMatchWithTwoSeats()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;      // 单测不能真的切场景（会拆掉 TestsRunner）
            try
            {
                var launcher = StartToRoom();
                Assert.IsTrue(LocalMatchLauncher.IsActive, "启动后 IsActive 应为 true");

                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应在超时内进入对局（当前阶段停在：{DescribeStage(launcher)}）");

                Assert.IsTrue(launcher.Seat1 != null, "应有座位1 会话");
                Assert.IsTrue(launcher.Seat2 != null, "应有座位2 会话");
                Assert.AreEqual(1, launcher.Seat1.MySeat, "会话甲应拿到座位 1");
                Assert.AreEqual(2, launcher.Seat2.MySeat, "会话乙应拿到座位 2");
                Assert.IsFalse(string.IsNullOrEmpty(launcher.RoomId), "应已建立房间并记录房间号");

                // 开局后服务端会立即推一帧初始快照（否则战场空白）
                Assert.IsTrue(PumpUntil(() => launcher.Seat1.MatchView?.LastSnapshot != null
                                           && launcher.Seat2.MatchView?.LastSnapshot != null, 10000),
                    "双方都应收到初始快照");
                Assert.IsTrue(launcher.Seat1.MatchView.LastSnapshot.Zones.Count > 0, "座位1 快照应包含区域");
                Assert.IsTrue(launcher.Seat2.MatchView.LastSnapshot.Zones.Count > 0, "座位2 快照应包含区域");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 【回归·真机冒烟暴露】进入 InMatch 后**不得**再被"启动超时"误杀。
        ///
        /// 事故现场（2026-10-27 无头真机冒烟，`--wp-auto=local`）：对局已正常开始、战场已按快照重建，
        /// 但第 20 秒启动器自己打印「本地对局启动失败：启动超时（卡在阶段「对局中」）」，
        /// 把一局**正在进行**的对局连同两条会话一起拆掉，随后回首页。
        ///
        /// 根因：`PumpOnce` 对所有阶段一律累计 `_stageElapsed`，而 `InMatch` 是成功终态、
        /// 永远不会再 `Enter()` 到下一阶段 ⇒ 计时器只增不减 ⇒ 必然超时。
        ///
        /// 为什么原有用例抓不到：`TestLocalMatchReachesInMatchWithTwoSeats` 一进 InMatch 就退出循环，
        /// 从未在终态停留超过 20 秒。这里补的就是"终态久留"这一维。
        /// </summary>
        public void TestInMatchIsNotKilledByStartupTimeout()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                var launcher = StartToRoom();
                Assert.IsTrue(LocalMatchLauncher.IsActive, "启动后 IsActive 应为 true");

                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应在超时内进入对局（当前阶段停在：{DescribeStage(launcher)}）");

                // 喂一个**远超**启动超时窗口（20 秒）的 delta：InMatch 是终态，不该再计时。
                launcher.PumpOnce(60.0);
                Assert.IsTrue(LocalMatchLauncher.IsInLocalMatch,
                    "进入对局后应保持 InMatch 阶段（被超时拆掉时 Instance 已置空）");
                Assert.IsNull(launcher.LastError,
                    $"进入对局后不应记录启动失败原因（实际：{launcher.LastError}）");
                Assert.IsTrue(LocalMatchLauncher.IsActive, "进入对局后 IsActive 应保持 true");
                Assert.IsTrue(IsStillRunning(launcher), "进入对局后两条会话应仍然存活");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 【回归 · 重开局崩溃】同一进程内**连开两局单机**不得把进程打死。
        ///
        /// 事故现场（2026-10-29 真机手测 + `uwpro2026-10-29T23.37.56.log`）：
        /// 「单机测试模式 → 投降 → 回主菜单 → 再点单机测试模式」，第二局刚建出客户端对局视图就
        /// `ERROR: FATAL: Condition "gchandle.is_released()" is true.`（`mono_object_disposed_baseref`），
        /// 引擎直接 abort —— C# 侧 try/catch 与日志落盘都来不及，玩家只看到"点单机就闪退"。
        ///
        /// 根因：一局结束 `ClientMatchView.Dispose()` 之后，713 张卡模板 / 100+ 张卡图的 C# 包装在托管堆上
        /// 成了无主垃圾但**终结器还没跑**；下一局重新 `ResourceLoader.Load` 同一批 `res://` 资源时，
        /// Godot 在同一个 native 对象上重建 `CSharpInstance` 并释放旧 gchandle，旧包装随后被 GC
        /// 就撞上 `gchandle.is_released()`。详见 `Script/IO/RefCountedFinalizerGuard.cs`。
        ///
        /// 为什么必须有这个用例：现有用例每个都在 `finally` 里 `Stop()`，**从没有谁开过第二局**，
        /// 所以"套件全绿"与"玩家连点两次就闪退"可以同时成立（本机实测：去掉修复后本用例第 2 轮必崩）。
        ///
        /// 跑 **3 轮**（而非 2 轮）：原修复只防"第二轮"，但快速重开局下 GC 时序窗口在第三轮仍可能漏，
        /// 多压一轮能把"首轮同步 Drain 没收到、要靠延迟/循环兜底"的那批残留也逼出来。
        ///
        /// 注意：这里刻意**不挂 `ArenaOl`**。挂了战场后每轮会多出大量分配，GC 反而会提前把旧包装收掉，
        /// 崩溃窗口被掩盖（实测：带战场版本在**没有修复**时也能连过 3 轮）。不含 UI 的版本才是灵敏探针。
        /// </summary>
        public void TestRepeatedLocalMatchDoesNotCrashOnSecondStart()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                for (int round = 1; round <= 3; round++)
                {
                    var launcher = StartToRoom();
                    BeginWithDefaultDecks(launcher);
                    Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                        $"第 {round} 轮应进入对局");
                    Assert.IsTrue(PumpUntil(() => launcher.Seat1?.MatchView?.LastSnapshot != null, 15000),
                        $"第 {round} 轮座位1 应收到快照");
                    // 走到"卡模板库已就绪"（713 张全部 Load 过）才算真正压到崩溃路径
                    Assert.IsTrue(launcher.Seat1.MatchView.ClientCardManager != null,
                        $"第 {round} 轮客户端 CardManager 应已建立");

                    LocalMatchLauncher.StopIfRunning();
                    Assert.IsTrue(LocalMatchLauncher.Instance == null, $"第 {round} 轮停止后不应残留启动器");
                }
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 【回归 · 确定性契约】重开局防崩的两个必须成立的前提。
        ///
        /// 为什么不能只靠"连开两局不崩"来回归：那个崩溃是**概率性**的（取决于 GC 恰好落在
        /// 第二次 `ResourceLoader.Load` 之前还是之后；本机 headless 约 1/3 概率，真机手测必现）。
        /// 用它当唯一探针，会出现"删掉修复后测试仍然全绿"的假通过。
        ///
        /// 这里锁死三件事（任何一件被删，真机就会回到"连点两次单机就闪退"）：
        ///   ① 一局结束、`ClientMatchView.Dispose()` 必须**登记**"待排空"（`MarkPending`）；
        ///   ② 下一局 `Start()` 必须在任何 `ResourceLoader.Load` 之前把它**排干净**（`Drain`）；
        ///   ③ `DrainNow` 必须**无条件**兜底，不依赖 `_pending` 门控（防 `EnsureTemplateIndex` /
        ///      `Start` 延迟兜底把 `DrainNow` 误改回被门控的 `Drain` 后契约回退）。
        /// ①② 保证"同步 Drain 能收的残留"被收干净；③ 保证"首轮同步 Drain 没收到、要靠延迟/循环兜底"的
        /// 那批残留（战场子树帧末释放的包装）也有确定性的收口时机。
        /// </summary>
        public void TestRefCountedFinalizerGuardContract()
        {
            RefCountedFinalizerGuard.Drain();                       // 清场
            Assert.IsFalse(RefCountedFinalizerGuard.HasPending, "起始不应有待排空标记");

            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                var launcher = StartToRoom();
                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");
                LocalMatchLauncher.StopIfRunning();

                // ① Dispose 必须登记
                Assert.IsTrue(RefCountedFinalizerGuard.HasPending,
                    "一局结束（ClientMatchView.Dispose）必须登记待排空；"
                    + "否则下一局重新 Load 713 张模板时会撞 gchandle.is_released() FATAL");

                // ② 下一局 Start 必须排干净（且发生在 Load 之前）
                Assert.IsTrue(LocalMatchLauncher.Start(out var e2),
                    $"应可再开一局：{e2}");
                Assert.IsFalse(RefCountedFinalizerGuard.HasPending,
                    "Start() 必须在 Load 之前把待排空的终结器排干净（见 RefCountedFinalizerGuard）");

                // ③ 【2026-11-04 加固】`DrainNow` 必须**无条件**兜底：即便 `_pending` 已被 ② 的 `Start`
                // 清掉，真正二次 Load 的时刻（如 `EnsureTemplateIndex` 加载 713 张模板、或 `Start` 的延迟兜底）
                // 仍要能排空。若有人把 `EnsureTemplateIndex` 的 `DrainNow` 误改回被门控的 `Drain`，
                // 这条断言能立刻抓到契约回退（首轮 `Drain` 清掉标记后，`Drain` 会变 no-op）。
                RefCountedFinalizerGuard.MarkPending();
                Assert.IsTrue(RefCountedFinalizerGuard.HasPending,
                    "MarkPending 后应有待排空标记（③ 前置）");
                RefCountedFinalizerGuard.DrainNow();
                Assert.IsFalse(RefCountedFinalizerGuard.HasPending,
                    "DrainNow 必须无视 _pending 门控、把待排空标记清掉（③ 契约）");
                // 即便没有标记也能安全调用（首局 / 兜底路径），内部 try/catch 保证不向外抛。
                RefCountedFinalizerGuard.DrainNow();
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>`Fail()` / `Stop()` 都会把 `_seat1/_seat2` 置空，故用它判断"是否已被拆"。</summary>
        private static bool IsStillRunning(LocalMatchLauncher launcher)
            => launcher != null && launcher.Seat1 != null && launcher.Seat2 != null;

        /// <summary>本地对局退出时释放两条座位会话，并保留独立的桌面联机主机。</summary>
        public void TestLocalMatchStopReleasesEverything()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalHostServer.Start(out var lanError, 18991), $"桌面主机应可启动：{lanError}");
                var lanHost = LocalHostServer.Host;
                var launcher = StartToRoom();
                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");
                Assert.IsTrue(launcher.Seat1.TransportName == "内存回环" && launcher.Seat2.TransportName == "内存回环",
                    "两个座位应使用内存传输");
                Assert.IsTrue(launcher.Seat1.MySessionId != launcher.Seat2.MySessionId, "座位会话应独立");
                var seat1 = launcher.Seat1;
                var seat2 = launcher.Seat2;

                LocalMatchLauncher.StopIfRunning();

                Assert.IsTrue(LocalMatchLauncher.Instance == null, "Stop 后不应残留启动器实例");
                Assert.IsFalse(LocalMatchLauncher.IsActive, "Stop 后 IsActive 应为 false");
                Assert.IsFalse(launcher.Host.Started, "Stop 后本地宿主应已停止");
                Assert.IsFalse(seat1.IsConnected || seat2.IsConnected, "Stop 后应断开两个本地会话");
                Assert.IsTrue(ReferenceEquals(lanHost, LocalHostServer.Host) && LocalHostServer.IsRunning,
                    "退出本地对局不应停止桌面联机主机");

                Assert.IsTrue(LocalMatchLauncher.Start(out var error), $"本地对局应可立即重开：{error}");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalHostServer.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 源码契约守卫（与 `OnlineViewMirrorTests` 同风格，防"改实现时把结构改回去"）：
        ///   ① `ArenaOl` 必须有"只登记座位不切视角"的入口 —— 本地双会话全靠它；
        ///   ② `AttachMatchClient` 必须走 `RegisterSeatClient`，否则两条登记逻辑会各写一份而漂移；
        ///   ③ `OnlineArenaEntry` 本地模式必须**早退**、不 Poll（否则同一 peer 一帧 poll 两次）。
        /// </summary>
        public void TestStructuralContractForLocalSeats()
        {
            string arenaOl = ReadSource("res://Script/UI/ArenaOl.cs");
            Assert.IsTrue(arenaOl.Contains("public void RegisterSeatClient(int seat, IMatchClientView client)", StringComparison.Ordinal),
                "ArenaOl 必须提供 RegisterSeatClient（只登记座位、不切视角）");
            Assert.IsTrue(arenaOl.Contains("public void AttachLocalSeats(", StringComparison.Ordinal),
                "ArenaOl 必须提供 AttachLocalSeats（本地双会话一次挂上）");
            Assert.IsTrue(arenaOl.Contains("RegisterSeatClient(localPlayerId, client);", StringComparison.Ordinal),
                "AttachMatchClient 必须复用 RegisterSeatClient，否则两条登记逻辑会漂移");

            string entry = ReadSource("res://Script/UI/Online/OnlineArenaEntry.cs");
            Assert.IsTrue(entry.Contains("if (_localMode)", StringComparison.Ordinal),
                "OnlineArenaEntry 必须有本地模式分支（Poll 归属不同）");
            Assert.IsTrue(entry.Contains("AttachLocalSeats(", StringComparison.Ordinal),
                "OnlineArenaEntry 本地模式必须把两条会话都交给 ArenaOl");

            string launcher = ReadSource("res://Script/Net/Godot/LocalMatchLauncher.cs");
            // 键盘处理（空格让过 / F1·F2 切视角）必须留在战场节点里：启动器只负责"把两局会话接上"，
            // 一旦它也开始读键，就会出现"两个节点都响应空格"的重复上行。
            // 注意断言串不能取 `PassAsPriority` 之类的标识符——本文件类头注释里就有那个词（字面量守卫的经典坑）。
            Assert.IsTrue(launcher.Contains("_UnhandledKeyInput", StringComparison.Ordinal) == false,
                "启动器不应处理键盘输入（空格让过 / F1·F2 归 ArenaOl）");
            Assert.IsFalse(launcher.Contains("LocalHostServer", StringComparison.Ordinal),
                "单机启动器应独立于桌面联机主机");
        }

        /// <summary>
        /// 【关键用例】战场在**双会话**下真实挂载 + F1/F2 切视角。
        ///
        /// 为什么必须有它：批 1 的 `_viewSeat`/`_actingSeat`/`_seatClients` 拆分在只有一条会话时
        /// `_actingSeat ≡ _viewSeat`，语义分叉**一次都没被执行过**。`SwitchViewSeat` 会做
        /// "换快照订阅 → 用 LastSnapshot 全量补帧 → 前后各清一次瞬态"，任何一步漏了都只在真机才看得出来
        /// （典型症状：切过去空白一屏 / 切过去出两张手牌 / 切完点不动）。
        /// </summary>
        public void TestLocalMatchArenaAttachAndSwitchView()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            ArenaOl arena = null;
            try
            {
                var launcher = StartToRoom();
                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");

                var tree = Engine.GetMainLoop() as SceneTree;
                Assert.IsTrue(tree != null, "应有 SceneTree（headless 也在）");
                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
                Assert.IsTrue(scene != null, "ArenaOl.tscn 应可加载");

                arena = scene.Instantiate<ArenaOl>();
                Assert.IsTrue(arena != null, "ArenaOl 应可实例化");

                // 【为什么挂 GameManager 而不是 tree.Root】单测在 `TestsRunner._Ready` 里同步执行，
                // 此刻 `tree.Root` 正处于 "Parent node is busy setting up children" 状态，
                // 直接 `Root.AddChild` 会失败（Godot 报错并**静默返回**，随后的 `_Ready` 也就不会跑，
                // 表现为 `_areaSlotScene == null` 的 NullReference）。`GameManager` 是早就 ready 的 autoload，
                // 挂它既能触发 `_Ready`，又不需要等帧（单测没有帧）。
                var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                    ? (Node)GameManager.Instance
                    : tree.Root;
                host.AddChild(arena);                       // 触发 _Ready（建容器/绑按钮/铺背景）
                arena.AttachLocalSeats(launcher.Seat1, launcher.Seat2);

                PumpArena(arena, 400);                      // 补帧 + 应用快照
                Assert.IsTrue(arena.SwitchViewSeat(2), "本地对局必须能切到座位2 视角（两条会话都已登记）");
                PumpArena(arena, 400);                      // 切视角后全量重建
                Assert.IsTrue(arena.SwitchViewSeat(1), "必须能切回座位1 视角");
                PumpArena(arena, 400);
            }
            finally
            {
                if (arena != null && GodotObject.IsInstanceValid(arena))
                {
                    arena.DetachLauncher();                 // 先反订阅，再立即释放（不进帧末队列）
                    var parent = arena.GetParent();
                    if (parent != null) parent.RemoveChild(arena);
                    arena.Free();
                }
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>
        /// 【结算回滚 · 真链路验证】`snapmark` / `snaprestore` 走**本地对局**的完整管道：
        /// 客户端 `DebugCommand` 上行 → `MatchHost` → `IntentHub` → 服务端 `PMCommandManager` → 回推快照 → 客户端重建。
        ///
        /// 为什么不能只靠单测 `SnapshotRoundTripTests`：那一套直接 `new GameInitializer` 调
        /// `BuildSnapshot/RestoreFromSnapshot`，**不经过网络、不经过意图路由、不经过快照过滤**。
        /// 而单机现在已不是热座（`Arena` 全族已删），玩家人点的是「单机测试模式」= 内嵌服务端 + 两条真实会话，
        /// GM 命令框里敲的命令是**上行意图**、由服务端权威执行。这条链上任一环断掉，
        /// 单测全绿也照样"命令没反应"——2026-10-21 就踩过一次（改了服务端未部署，客户端把命令发给旧服务端）。
        ///
        /// 断言的不变量是"玩家肉眼能看到的东西"：
        ///   ① `snapmark` 后把一张手牌移进墓地 ⇒ 快照里它离开手牌；
        ///   ② `snaprestore` 后同一张卡回到手牌、手牌张数复原；
        ///   ③ 全程没有被服务端拒绝的意图（否则"没变化"可能只是命令根本没执行）。
        /// </summary>
        public void TestSnapMarkRestoreThroughLocalMatchPipeline()
        {
            bool prevAutoEnter = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                var launcher = StartToRoom();
                BeginWithDefaultDecks(launcher);
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应在超时内进入对局（当前阶段停在：{DescribeStage(launcher)}）");
                Assert.IsTrue(PumpUntil(() => launcher.Seat1.MatchView?.LastSnapshot != null, 10000),
                    "座位1 应收到初始快照");

                // `ClientSession` 对 `IMatchClientView` 是**显式实现**（避免误用未绑定座位的方法），
                // 故这里必须先转接口再取事件与上行方法。
                IMatchClientView seat1 = launcher.Seat1;
                Assert.IsTrue(seat1 != null, "座位1 会话应实现 IMatchClientView");

                // 服务端拒绝的意图要收集起来：否则"状态没变"无法区分是"命令没执行"还是"回滚没生效"
                var rejections = new List<string>();
                seat1.OnClientIntentRejected += r =>
                {
                    if (r != null && !r.Success && !string.IsNullOrEmpty(r.Error)) rejections.Add(r.Error);
                };

                var handBefore = HandUids(seat1.LastSnapshot, 1);
                Assert.IsTrue(handBefore.Count > 0,
                    "座位1 开局手牌应非空（否则造不出状态变化，本用例会假通过）");
                string uid = handBefore[0];
                int countBefore = handBefore.Count;

                // ① 打标记（服务端权威执行；成功后服务端会立即回推一帧快照）
                seat1.SendIntentAs(1, PlayerIntent.Kind.DebugCommand, "snapmark");
                Pump(300);

                // ② 造一个玩家可见的状态变化：该手牌移入墓地
                seat1.SendIntentAs(1, PlayerIntent.Kind.DebugCommand, $"move 1 {uid} grave");
                Assert.IsTrue(PumpUntil(() => !HandUids(seat1.LastSnapshot, 1).Contains(uid), 15000),
                    $"move 之后 {uid} 应离开手牌（服务端拒绝原因：{JoinOrNone(rejections)}）");
                Assert.AreEqual(countBefore - 1, HandUids(seat1.LastSnapshot, 1).Count,
                    "move 之后手牌应正好少一张");

                // ③ 回滚：玩家应该看到那张卡回到原来的手牌位置
                seat1.SendIntentAs(1, PlayerIntent.Kind.DebugCommand, "snaprestore");
                Assert.IsTrue(PumpUntil(() =>
                {
                    var hand = HandUids(seat1.LastSnapshot, 1);
                    return hand.Contains(uid) && hand.Count == countBefore;
                }, 15000),
                    $"snaprestore 之后 {uid} 应回到手牌且手牌恢复到 {countBefore} 张" +
                    $"（当前 {JoinOrNone(HandUids(seat1.LastSnapshot, 1))}；" +
                    $"服务端拒绝原因：{JoinOrNone(rejections)}）");

                Assert.AreEqual(0, rejections.Count,
                    $"整个过程不应有被服务端拒绝的意图：{JoinOrNone(rejections)}");
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = prevAutoEnter;
            }
        }

        /// <summary>从某个座位的快照里取"本方手牌"的 UID 列表（对手手牌是隐藏占位，`IsHidden=true`，不算）。</summary>
        private static List<string> HandUids(GameSnapshot snap, int seat)
        {
            var result = new List<string>();
            if (snap?.Zones == null) return result;
            foreach (var z in snap.Zones)
            {
                if (z == null || z.Zone != CardZone.Hand) continue;
                if (z.ZoneOwnerId != seat) continue;
                if (z.IsHidden) continue;
                if (!string.IsNullOrEmpty(z.Uid)) result.Add(z.Uid);
            }
            return result;
        }

        private static string JoinOrNone(List<string> items)
            => items == null || items.Count == 0 ? "无" : string.Join(" | ", items);

        /// <summary>只推进时间、不做断言（用于"命令已发出但状态不变"的步骤，如 `snapmark`）。</summary>
        private static void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                Thread.Sleep(5);
            }
        }

        /// <summary>
        /// 驱动战场一帧：单测同步执行，引擎不会调 `_Process`，故显式调它（快照应用就在里面）。
        /// 注意必须先 Pump 启动器再 Pump 战场——否则战场拿不到新快照。
        /// </summary>
        private static void PumpArena(ArenaOl arena, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                var inst = LocalMatchLauncher.Instance;
                inst?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);
                Thread.Sleep(5);
            }
        }

        // ==================== 辅助 ====================

        private static string DescribeStage(LocalMatchLauncher launcher)
        {
            if (launcher == null) return "启动器已退出（可能已失败）";
            if (!string.IsNullOrEmpty(launcher.LastError)) return launcher.LastError;
            return $"阶段「{launcher.StageName}」";
        }

        private static string ReadSource(string resPath)
        {
            using var f = Godot.FileAccess.Open(resPath, Godot.FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }
    }
}
