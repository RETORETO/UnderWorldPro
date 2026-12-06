using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Godot;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【决策窗生命周期 · 档 A（2026-10-29）】把"前端决策窗口"纳入机器核查范围。
    ///
    /// 背景：以往验收只看服务端输出（"状态对不对"），前端只验到"窗口弹了没有"。
    /// 结果是一类缺陷永远抓不到：**窗口的服务端没有被任何断言观察**——
    /// 什么时候弹、点了之后回包到没到服务端、什么时候该关，全靠人工点。
    ///
    /// 本套件把"正确"拆成四条可断言契约（时钟＝真实网络链路，不是模拟）：
    ///   P1 弹出时机：服务端未下发请求前**不得**存在面板；下发后必须随即出现。
    ///   P2 弹出内容：标题与候选文案必须来自服务端 `Prompt`/`OptionLabels`（客户端不得自拟）。
    ///   P3 回包落地：点击后服务端该座位**未决请求数归零**，且收到的 `SelectedUid` 与点击一致。
    ///   P4′ 关窗与结果可见：连续请求必须换新面板（旧窗的释放不能带走新窗）；
    ///                  关窗**不等 ack**（乐观 UI，手感不变），但回执必须到、被拒必须可见。
    ///                  2026-10-29 由旧 P4（"未消费前不得关窗"）改口径——旧口径要求等 ack，会伤点击手感。
    ///
    /// 与卡文的联系（机制层只做一半，另一半留给每张卡的用例）：
    ///   · 机制层保证"面板只能由服务端请求驱动"，所以卡文时机对不对＝**服务端何时发请求**，
    ///     这件事由该卡自己的效果用例断言（`expectOpenAfter` = 卡文写明的时机事件）；
    ///   · 卡用例里再断言"请求的 Kind/候选/强制标记"与卡文一致（P2 的卡级版本）。
    ///
    /// 为什么必须用 `LocalMatchLauncher` 而不是 `ScriptedGateway`：
    ///   桩网关测的是"服务端逻辑"，本套件测的是**网络 + 客户端投影 + 面板**这一段。
    ///   单机已不是热座（`Arena` 全族已删），玩家点的就是内嵌服务端 + 两条真实会话，
    ///   所以这条链路就是生产链路。
    /// </summary>
    public class ChoiceLifecycleTests : TestRunner
    {
        /// <summary>
        /// 每个用例都会起"内嵌服务端 + 两条真实 WebSocket 会话 + 整套战场 UI"，
        /// 用例结束不主动排空 RefCounted 终结就会命中 Godot 终结竞态（偶发原生崩溃、报告来不及落盘）。
        /// 理由与 `LocalMatchFlowTests` 同（那边实测连跑 4 次崩 2 次）。
        /// </summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>测试端口：与 18950（默认）、18991（LocalMatchFlow）、18995（LobbyFlow）、18997（LocalHost）错开。</summary>
        private const ushort BasePort = 18981;

        // ==================== 装配 ====================

        /// <summary>一局的完整装配：启动器 + 战场 + 服务端对局宿主（用来下发真实决策请求）。</summary>
        private sealed class Rig
        {
            public LocalMatchLauncher Launcher;
            public ArenaOl Arena;
            public MatchHost Host;
            public bool PrevAutoEnterArena;

            public void Dispose()
            {
                if (Arena != null && GodotObject.IsInstanceValid(Arena))
                {
                    Arena.DetachLauncher();          // 先反订阅，再立即释放（不进帧末队列）
                    var parent = Arena.GetParent();
                    if (parent != null) parent.RemoveChild(Arena);
                    Arena.Free();
                }
                LocalMatchLauncher.StopIfRunning();
                LocalHostServer.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = PrevAutoEnterArena;
            }
        }

        private static Rig StartRig(ushort port)
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            // 单测不能真的切场景（会拆掉 TestsRunner 自己）
            LocalMatchLauncher.AutoEnterArena = false;

            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error, null, port),
                    $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;
                Assert.IsTrue(rig.Launcher != null, "启动后应存在启动器实例");

                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    $"双方应入房并停在「选择卡组」阶段（当前：{DescribeStage(rig.Launcher)}）");

                string deck = DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(deck), "应能解析出一份默认卡组");
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, deck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验后 BothDecksReady 应为 true");

                Assert.IsTrue(rig.Launcher.BeginMatch(deck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应进入对局（当前：{DescribeStage(rig.Launcher)}）");

                // 战场：必须挂到已 ready 的 autoload 下（`Root` 此刻正在装配子节点，AddChild 会失败）
                var tree = Engine.GetMainLoop() as SceneTree;
                Assert.IsTrue(tree != null, "应有 SceneTree（headless 也在）");
                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
                Assert.IsTrue(scene != null, "ArenaOl.tscn 应可加载");
                rig.Arena = scene.Instantiate<ArenaOl>();
                Assert.IsTrue(rig.Arena != null, "ArenaOl 应可实例化");
                var hostNode = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                    ? (Node)GameManager.Instance
                    : tree.Root;
                hostNode.AddChild(rig.Arena);
                rig.Arena.AttachLocalSeats(rig.Launcher.Seat1, rig.Launcher.Seat2);
                PumpArena(rig.Arena, 300);

                // 服务端对局宿主：大厅房间 → MatchHost（这是"服务端下发决策"的唯一真实入口）
                var room = LocalHostServer.Host?.Lobby?.GetRoom(rig.Launcher.RoomId);
                Assert.IsTrue(room != null, "大厅里应能按房间号找到本局房间");
                Assert.IsTrue(room.Match is MatchHost,
                    "房间的对局宿主应是 MatchHost（本套件要靠它下发真实决策请求）");
                rig.Host = (MatchHost)room.Match;
                // 缩短超时：被抛弃的请求不要挂 30~60 秒（用例结束就没人回答了）
                rig.Host.Gateway.TimeoutProvider = _ => 5;
                return rig;
            }
            catch
            {
                // 半成品装配也要收干净（端口/会话/服务端），否则后面的用例连不上端口
                rig.Dispose();
                throw;
            }
        }

        // ==================== P1 + P2：弹出时机与内容 ====================

        /// <summary>
        /// 【P1】面板只能由服务端请求驱动；【P2】标题/候选必须来自服务端下发。
        ///
        /// 为什么这两条要合在一处：它们共用同一次下发，且都回答"玩家看到的这个窗是不是服务端要的那个窗"。
        /// 单独验"弹了"没有意义——客户端完全可以自己弹一个内容不对的窗。
        /// </summary>
        public void TestPanelAppearsOnlyAfterServerRequestAndShowsServerContent()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                // P1 前半：没有任何请求时，战场上不得有决策面板。
                // 这一条拦的是"客户端凭本地状态自行弹窗"和"上一局的窗没拆干净"两类。
                Assert.IsNull(FindPanel(rig.Arena), "服务端未下发请求前不得存在决策面板（弹窗只能由请求驱动）");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    Prompt = "【契约P1】请选择一个目标",
                    ForceChoice = false,
                };
                req.OptionUids.Add("uid-contract-A");
                req.OptionLabels.Add("选项甲");

                var task = rig.Host.Gateway.RequestChoice(1, req);

                // P1 后半：下发后必须随即出现（超时给足，因为要过 WebSocket + 一次 Poll）
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000),
                    "服务端下发决策请求后，客户端应弹出决策面板");

                var panel = FindPanel(rig.Arena);
                Assert.IsTrue(panel.Visible, "面板应处于可见状态（PopupCentered 之后 Visible 应为 true）");

                // P2：标题与候选文案都必须来自服务端（客户端 `ResolveChoiceLabel` 只是兜底）
                Assert.AreEqual("【契约P1】请选择一个目标", panel.Title,
                    "面板标题应等于服务端下发的 Prompt（客户端不得自拟文案）");
                var buttons = ButtonsOf(panel);
                Assert.IsTrue(buttons.Any(b => b.Text == "选项甲"),
                    $"候选按钮应按服务端 OptionLabels 渲染（实际按钮：{string.Join(" | ", buttons.Select(b => b.Text))}）");

                // 前置自检：这一局确实挂着一个未决请求（否则后面的 P3/P4 用例就是假通过）
                Assert.AreEqual(1, rig.Host.Gateway.PendingCount(1),
                    "下发后服务端该座位应恰好有 1 个未决请求");

                // 不回答，直接结束：请求会按 5 秒超时自行收尾（Rig.Dispose 会在之后再拆会话）
                _ = task;
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== P3：操作到达服务端 ====================

        /// <summary>
        /// 【P3】玩家点击 → 回包经网络到达服务端 → 挂起请求被消费且内容一致。
        ///
        /// 断言的是"服务端收到了什么"，不是"客户端发出了什么"：
        /// `SendChoiceResult` 调用成功但服务端拒绝/丢弃（越权、过期、序列化丢字段）时，
        /// 客户端侧一切正常、服务端也还在等——这正是只看一端会漏掉的形态。
        /// </summary>
        public void TestReplyReachesServerAndConsumesPendingRequest()
        {
            Rig rig = null;
            try
            {
                rig = StartRig((ushort)(BasePort + 1));

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    Prompt = "【契约P3】点我就算回答",
                };
                req.OptionUids.Add("uid-contract-B");
                req.OptionLabels.Add("选中我");

                var task = rig.Host.Gateway.RequestChoice(1, req);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000),
                    "请求应弹出面板");
                Assert.AreEqual(1, rig.Host.Gateway.PendingCount(1), "点击前服务端应有 1 个未决请求");

                var panel = FindPanel(rig.Arena);
                var button = ButtonsOf(panel).FirstOrDefault(b => b.Text == "选中我");
                Assert.IsTrue(button != null,
                    $"应能找到文案为「选中我」的候选按钮（实际：{string.Join(" | ", ButtonsOf(panel).Select(b => b.Text))}）");

                // 真实点击（触发 Button.Pressed → ChoicePromptPanel.Complete → ArenaOl.ReplyChoice → 上行）
                button.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "回包应经网络到达服务端并完成挂起请求（超时说明回包没到或未被匹配）");

                Assert.AreEqual("uid-contract-B", task.Result.SelectedUid,
                    "服务端收到的 SelectedUid 应与玩家点击的候选一致");
                Assert.AreEqual(rig.Host.Gateway.PendingCount(1), 0,
                    "回包被消费后该座位不应再有未决请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== P4-a：连续请求不得复用旧面板 ====================

        /// <summary>
        /// 【P4-a】同一帧内连续两个请求必须给出**新**面板。
        ///
        /// 回归背景（`ArenaOl.OnClientChoiceRequest` 注释记载的 2026-09 事故）：
        /// 旧面板 `QueueFree()` 后实例在同一帧内仍然"有效"，下一个请求若复用它，
        /// 会被紧随其后的释放一起销毁 ⇒ 表现是"第一个框弹了、后面的框不弹"。
        /// 这个缺陷只有在真实链路（本地主机、低延迟、同帧两请求）才会出现。
        /// </summary>
        public void TestConsecutiveRequestsRebuildPanel()
        {
            Rig rig = null;
            try
            {
                rig = StartRig((ushort)(BasePort + 2));

                var req1 = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.ForceChoice, Prompt = "【契约P4】第一个窗" };
                req1.OptionUids.Add("uid-1");
                req1.OptionLabels.Add("第一项");
                var task1 = rig.Host.Gateway.RequestChoice(1, req1);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000), "第一个请求应弹窗");

                var panel1 = FindPanel(rig.Arena);

                var req2 = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.ForceChoice, Prompt = "【契约P4】第二个窗" };
                req2.OptionUids.Add("uid-2");
                req2.OptionLabels.Add("第二项");
                var task2 = rig.Host.Gateway.RequestChoice(1, req2);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindPanel(rig.Arena) != null && !ReferenceEquals(FindPanel(rig.Arena), panel1), 15000),
                    "第二个请求必须给出新面板（复用旧面板会让新窗被旧窗的 QueueFree 带走）");

                var panel2 = FindPanel(rig.Arena);
                Assert.IsTrue(panel2.Visible, "第二个面板应可见（不是刚建出来就被销毁）");
                Assert.AreEqual("【契约P4】第二个窗", panel2.Title, "第二个面板标题应是第二个请求的 Prompt");
                Assert.IsTrue(!GodotObject.IsInstanceValid(panel1) || panel1.IsQueuedForDeletion(),
                    "旧面板应已被请求释放（不能两个窗同时挂着）");

                _ = task1;
                _ = task2;
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== P4′：立即关窗 + 结果可达 ====================

        /// <summary>
        /// 【P4′-a】点完**立即关窗**（手感不变），随后必须收到服务端回执确认回包生效。
        ///
        /// 这条替换了旧的 P4-b（"回包未被消费前不得关窗"）。旧契约要求**等 ack 才关窗**，
        /// 用户 2026-10-29 明确否掉：那样点击反馈会被网络往返拖长，手感明显变差。
        /// 正确形态是**乐观 UI**——关窗照旧立即发生，ack 只用于事后知道结果（《测试规范》§七之三）。
        ///
        /// 断言分两段，顺序不能反：
        ///   ① 点击的同一瞬间窗必须已请求销毁（证明没有偷偷改成"等 ack"）；
        ///   ② 随后（网络往返完成后）必须收到 `Ok = true` 的回执，且待确认表被划掉、服务端未决归零。
        /// 只断言 ② 会漏掉"改成等 ack"的回归，只断言 ① 会漏掉"回包没人认"的老问题。
        /// </summary>
        public void TestPanelClosesImmediatelyAndServerAckConfirmsReply()
        {
            Rig rig = null;
            try
            {
                rig = StartRig((ushort)(BasePort + 3));

                var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.ForceChoice, Prompt = "【契约P4′】关窗与回执" };
                req.OptionUids.Add("uid-ack");
                req.OptionLabels.Add("确认");

                var task = rig.Host.Gateway.RequestChoice(1, req);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000), "请求应弹窗");

                var panel = FindPanel(rig.Arena);
                var button = ButtonsOf(panel).First(b => b.Text == "确认");

                button.EmitSignal(BaseButton.SignalName.Pressed);

                // ① 立即关窗：不是"等 ack 再关"
                Assert.IsTrue(panel.IsQueuedForDeletion(),
                    "点击后决策窗应立即请求销毁（乐观 UI：不等服务端回执；等 ack 会拖长点击反馈）");
                Assert.AreEqual(1, rig.Arena.AwaitingChoiceAckCount,
                    "关窗时应登记一条待确认（否则回执到了也不知道对应哪次点击）");

                // ② 回执必须到，且明确"已接受"
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.LastAck != null, 15000),
                    "点击后应收到服务端回执（收不到 ⇒ 回包是否生效无人知晓，这正是旧缺陷的形态）");

                var ack = rig.Host.Gateway.LastAck;
                Assert.AreEqual(ack.RequestId, req.RequestId, "回执应对应本次请求");
                Assert.IsTrue(ack.Ok, $"回执应为已接受（实际 reason={ack.Reason}）");
                Assert.AreEqual(ChoiceAck.Accepted, ack.Reason, "已接受时 reason 应为 accepted");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AwaitingChoiceAckCount == 0, 15000),
                    "收到回执后应划掉待确认（否则待确认表只增不减）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "回包被接受后服务端不应再有未决请求");
                Assert.AreEqual(0, rig.Arena.ChoiceRejectNoticeCount, "被接受的回包不得弹拒绝提示");

                Assert.IsTrue(task.IsCompleted && !task.Result.Cancelled, "挂起请求应以接受状态完成");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【P4′-b】回包没生效时**必须可见**：同一请求重复回包 ⇒ 第二次是 `stale` ⇒ 玩家看到提示。
        ///
        /// 为什么用"重复回包"造拒绝，而不用越权：越权（`seat_mismatch`）在本地双开里是**正常现象**
        /// （座位2 的会话替座位1 答），拿它断言"提示可见"会把正常流程变成噪声。
        /// 重复提交则是玩家真的会做的事（连点两次），且服务端只认第一包——第二包必然 `stale`。
        ///
        /// 这条守的是旧缺陷的另一半：回包被拒时**静默**。旧实现连 ack 都没有，玩家只能等到 60s 超时，
        /// 而且从界面上看不出自己那次点击已经被丢弃。
        /// </summary>
        public void TestRepeatedReplyIsRejectedAndVisible()
        {
            Rig rig = null;
            try
            {
                rig = StartRig((ushort)(BasePort + 4));

                var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.ForceChoice, Prompt = "【契约P4′】重复回包" };
                req.OptionUids.Add("uid-dup");
                req.OptionLabels.Add("确认");

                var task = rig.Host.Gateway.RequestChoice(1, req);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000), "请求应弹窗");

                var panel = FindPanel(rig.Arena);
                ButtonsOf(panel).First(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "第一次回包应被接受");

                Assert.AreEqual(0, rig.Arena.ChoiceRejectNoticeCount, "第一次回包被接受，不应有拒绝提示");

                // 第二次提交同一个 RequestId（模拟连点 / 客户端重发）：服务端挂起表里已没有它
                rig.Launcher.Seat1.SendChoiceResult(new ChoiceResult
                {
                    RequestId = req.RequestId,
                    SelectedUid = "uid-dup",
                });

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ChoiceRejectNoticeCount > 0, 15000),
                    "重复回包应被服务端拒绝（stale），且拒绝必须对玩家可见——否则就是静默丢操作");
                Assert.AreEqual(ChoiceAck.Stale, rig.Arena.LastChoiceRejectReason,
                    "重复回包的拒绝原因应为 stale（超时后到达/重复提交）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "第二次回包不得复活已完成的请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        [Scenario("SCN-JZ003-NETWORK-PM-FLIP-BEFORE-ORDER")]
        public void TestPmFlipFinishesBeforeTriggerOrder()
        {
            var rig = StartRig((ushort)(BasePort + 5));
            try
            {
                var game = rig.Host.Game;
                var card = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ003"), 1);
                card.SetCovert(true);
                game.ZoneManager.MoveToArea(card, JzWmFixture.Area(game), 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(card.UID) is { VisualFaceUp: false }, 5000));
                PumpArena(rig.Arena, 150);

                // 调用真实 PM 命令。由选择网关发布翻面后的盘面。
                Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"flip {card.UID}", out var error), error);
                bool OrderVisible() => rig.Arena.GetChildren().OfType<OnlineTriggerOrderWindow>().Any(w => w.Visible);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => OrderVisible() || rig.Arena.CardUIForTest(card.UID).IsFlipping, 5000));
                Assert.IsFalse(OrderVisible(), "翻面开始时触发排序还未打开");
                var ui = rig.Arena.CardUIForTest(card.UID);
                ui._Process(CardFlipAnim.Duration * 0.6);
                Assert.IsTrue(ui.VisualFaceUp && ui.IsFlipping, "已经翻到正面，动画尚未结束");
                PumpArena(rig.Arena, 100);
                Assert.IsFalse(OrderVisible(), "动画结束前不打开触发排序");
                ui._Process(CardFlipAnim.Duration);
                Assert.IsTrue(PumpUntilArena(rig.Arena, OrderVisible, 5000));
            }
            finally { rig.Dispose(); }
        }

        [Scenario("SCN-JC130-NETWORK-DRAW-BEFORE-DISCARD")]
        public void TestDrawFinishesBeforeThenDiscardChoice()
        {
            var rig = StartRig((ushort)(BasePort + 6));
            try
            {
                var game = rig.Host.Game;
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC130"), 1);
                var effect = spell.PlayerTemplate.EffectDataList.Single();
                var before = game.BuildSnapshotFor(1).Zones
                    .Where(c => c.Zone == Script.Enums.CardZone.Hand && c.ZoneOwnerId == 1)
                    .Select(c => c.Uid).ToHashSet();
                var settlement = game.EffectEngine.ResolveEffectAsync(effect, spell, null);
                var drawn = game.BuildSnapshotFor(1).Zones
                    .Where(c => c.Zone == Script.Enums.CardZone.Hand && c.ZoneOwnerId == 1 && !before.Contains(c.Uid))
                    .Select(c => c.Uid).ToArray();
                Assert.AreEqual(2, drawn.Length);

                bool ChoiceVisible() => FindPanel(rig.Arena) != null || drawn.Any(
                    uid => rig.Arena.CardUIForTest(uid)?.IsTargetHighlighted == true);
                bool CardsFlying() => drawn.Any(uid => rig.Arena.CardUIForTest(uid)?.MoveZApplied == true);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => ChoiceVisible() || CardsFlying(), 5000));
                Assert.IsTrue(CardsFlying(), "应从牌库播放抓牌动画");
                Assert.IsFalse(ChoiceVisible(), "抓牌刚起飞时不弹弃牌选择");
                PumpArena(rig.Arena, 100);
                Assert.IsFalse(ChoiceVisible(), "抓牌尚未落地时不弹弃牌选择");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => drawn.All(
                    uid => rig.Arena.CardUIForTest(uid)?.IsTargetHighlighted == true), 5000,
                    advancePresentation: true), "落地后应打开弃牌选择，刚抓到的两张牌均可选择");
                Assert.IsFalse(CardsFlying(), "出现弃牌选择时两张牌均已落地");
                Assert.IsFalse(settlement.IsCompleted, "结算仍等待玩家弃牌");
            }
            finally { rig.Dispose(); }
        }

        // ==================== 观测辅助 ====================

        /// <summary>当前挂着的决策面板（已请求销毁的不算）。</summary>
        private static ChoicePromptPanel FindPanel(ArenaOl arena)
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return null;
            foreach (var child in arena.GetChildren())
            {
                if (child is ChoicePromptPanel p && GodotObject.IsInstanceValid(p) && !p.IsQueuedForDeletion())
                    return p;
            }
            return null;
        }

        /// <summary>面板里的全部按钮（文案断言／点击都靠它）。</summary>
        private static List<Button> ButtonsOf(Node root)
        {
            var list = new List<Button>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var n in root.FindChildren("*", "Button", true, false))
                if (n is Button b && GodotObject.IsInstanceValid(b)) list.Add(b);
            return list;
        }

        // ==================== 泵（单测同步执行，引擎不会自己跑帧） ====================

        /// <summary>
        /// 推进一帧：服务端 `_Process` → 启动器 `PumpOnce`（拉会话）→ 战场 `_Process`（应用快照/建 UI）。
        /// 顺序不能反：先服务端再客户端，否则战场拿不到本帧快照。
        /// </summary>
        private static bool PumpUntilArena(ArenaOl arena, Func<bool> until, int timeoutMs,
            bool advancePresentation = false)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalHostServer.Host?._Process(0.05);
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);
                if (until != null && until()) return true;
                if (advancePresentation) AdvancePresentation(arena, 0.05);
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        // 同步用例里 SceneTree 不会替战场推进子节点的动画。
        internal static void AdvancePresentation(ArenaOl arena, double delta)
        {
            foreach (var node in arena.FindChildren("*", "", true, false))
            {
                if (node.IsQueuedForDeletion() || !node.IsProcessing()) continue;
                if (node is CardUI or CouncilCardUI or CardFlyLayer) node._Process(delta);
            }
        }

        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalHostServer.Host?._Process(0.05);
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static void PumpArena(ArenaOl arena, int ms) => PumpUntilArena(arena, null, ms);

        /// <summary>`StartRig` 中途断言失败时，场地还没交给 `Rig`，这里兜底收干净。</summary>
        private static void CleanupStatic()
        {
            LocalMatchLauncher.StopIfRunning();
            LocalHostServer.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }

        private static string DescribeStage(LocalMatchLauncher launcher)
        {
            if (launcher == null) return "启动器已退出（可能已失败）";
            if (!string.IsNullOrEmpty(launcher.LastError)) return launcher.LastError;
            return $"阶段「{launcher.StageName}」";
        }
    }
}
