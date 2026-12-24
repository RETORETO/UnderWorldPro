using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    /// <summary>
    /// 【大厅/房间 · 增量 A】**完整流程自检**（不是单元测试）：同进程内起真实 WebSocket 服务端 + 两个真实客户端会话，
    /// 走完 `连接 → Hello → 房间列表 → 建房 → 加入 → 提交卡组 → 准备 → 开始 → 对局（收快照）→ 结束 → 自动回同一房间`。
    ///
    /// 【传输层统一 · 2026-10-15】服务端与客户端**必须同一种传输**：`ClientSession.Connect` 恒用 WebSocket(TCP)，
    /// 所以这里也只能用 `GodotWebSocketTransport` 监听。此前本测试台用 ENet(UDP) 起服务端（客户端已切 WebSocket 后未同步），
    /// 两边一个 UDP 一个 TCP，`ws://127.0.0.1:18995` 永远连不上 —— 表现为本套件 5 例全部在首条断言（"应连上服务端"）失败。
    ///
    /// 目的与定位（用户已明确"大厅/房间不写单测"）：本套件只验证**流程能走通且双方视角一致**，
    /// 不断言内部实现细节；真正的交付验收是"一台机器三进程冒烟"（`NetServer + 2×NetEntry --bot`）。
    /// </summary>
    public class LobbyFlowTests : TestRunner
    {
        private const ushort Port = 18995;   // 与默认 18950 错开，避免与本机其它测试/实例冲突

        // ==================== 测试脚手架 ====================

        private sealed class Rig : IDisposable
        {
            public INetTransport Transport;
            public ServerHost Host;
            public LobbyServer Lobby;
            public ServerMatchFactory Factory;
            public ClientSession Host1;
            public ClientSession Guest2;
            public ClientSession Guest3;

            /// <summary>【掉线重连】临时会话（重连测试要"新人 / 同名新人"多开几条连接）。</summary>
            public readonly List<ClientSession> Extra = new List<ClientSession>();
            /// <summary>额外会话收到的应答（与 `Extra` 顺序无关，测试按内容筛选）。</summary>
            public readonly List<LobbyResponse> ResExtra = new List<LobbyResponse>();

            public readonly List<RoomState> StateH1 = new List<RoomState>();
            public readonly List<RoomState> StateH2 = new List<RoomState>();
            public readonly List<LobbyResponse> ResH1 = new List<LobbyResponse>();
            public readonly List<LobbyResponse> ResH2 = new List<LobbyResponse>();
            public readonly List<string> NoticesH1 = new List<string>();
            public readonly List<string> NoticesH2 = new List<string>();
            public int SnapshotsH1, SnapshotsH2;

            public RoomState Last1 => StateH1.Count == 0 ? null : StateH1[StateH1.Count - 1];
            public RoomState Last2 => StateH2.Count == 0 ? null : StateH2[StateH2.Count - 1];

            public void Dispose()
            {
                // 【2026-10-17】改用 Dispose：Disconnect 只停链，不释放客户端对局视图
                // （每个视图会 new 9 个不入树的投影 Manager Node）。
                Host1?.Dispose();
                Guest2?.Dispose();
                Guest3?.Dispose();
                foreach (var c in Extra) c?.Dispose();
                Host?.Stop();
            }
        }

        /// <param name="accounts">
        /// 【账号 · 2026-11-14】传 null = 不启用账号功能（多数流程用例不需要）。
        /// 要验证"房间内退号被拒 → 离房后可退"这条链就必须给一个真的 `AccountService`。
        /// </param>
        private static Rig StartRig(Func<RoomSession, IRoomMatchHost> factory = null, ServerConfig config = null,
            Script.Net.Account.AccountService accounts = null, LocalMatchTransport localTransport = null, int? matchSeed = null)
        {
            var rig = new Rig();
            var cfg = config ?? new ServerConfig { Port = Port, MaxConnections = 16, MaxRooms = 4, Verbose = false };
            cfg.Port = Port;   // 每个 rig 必须用自己的端口，避免并行/残留实例抢端口
            // 【传输层统一 · 2026-10-15】服务端必须与 `ClientSession.Connect` 的客户端同为 WebSocket。
            // 连接数上限不在这里设：`WebSocketMultiplayerPeer` 没有 maxClients 参数，超限由 `ServerHost`
            // 按 `ServerConfig.MaxConnections` 在会话层拒绝（见 LobbyServerHost.Start 的同款说明）。
            rig.Transport = localTransport is null
                ? new GodotWebSocketTransport(EnetRole.Server) { Port = Port }
                : localTransport;
            rig.Factory = new ServerMatchFactory(null, rig.Transport)
            {
                // 【行动权超时】测试可把时限压到 1 秒来验证"到点判负"整条链路
                ActionTimeoutMs = (cfg.ActionTimeoutSeconds > 0 ? cfg.ActionTimeoutSeconds : 180) * 1000,
                MatchSeed = matchSeed,
            };
            rig.Lobby = new LobbyServer(cfg, new GameDeckValidator(), factory ?? (room => rig.Factory.Create(room)))
            {
                LogHook = _ => { },   // 静音：流程自检只需结果
            };
            rig.Lobby.OnRoomClosed = room => rig.Factory.Destroy(room);
            rig.Lobby.OnMatchAssemblyReleased = room => rig.Factory.Destroy(room);
            rig.Host = new ServerHost(rig.Transport, cfg, rig.Lobby, rig.Lobby, accounts) { LogHook = _ => { } };
            // 【2026-11-14】生产环境由 `LobbyServerHost` 把"会话在哪个房间"接到 `ServerHost.RoomIdOfSession`；
            // 测试台以前没接，于是 `HandleAccountRequest` 的"房间内拒绝账号操作"分支永远走不到 —— 假绿。
            rig.Host.RoomIdOfSession = sessionId => rig.Lobby.RoomOfSession(sessionId);
            rig.Lobby.Host = rig.Host;
            rig.Host.Start();

            rig.Host1 = localTransport is null
                ? ClientSession.Connect("127.0.0.1", Port, "房主甲")
                : ClientSession.ConnectLocal(localTransport, "房主甲");
            rig.Host1.OnLobbyResponse += r => rig.ResH1.Add(r);
            rig.Host1.OnRoomState += s => rig.StateH1.Add(s);
            rig.Host1.OnNotice += n => rig.NoticesH1.Add(n.Text);
            rig.Host1.OnMatchEnvelope += (t, _) => { if (t == "snap") rig.SnapshotsH1++; };

            rig.Guest2 = localTransport is null
                ? ClientSession.Connect("127.0.0.1", Port, "玩家乙")
                : ClientSession.ConnectLocal(localTransport, "玩家乙");
            rig.Guest2.OnLobbyResponse += r => rig.ResH2.Add(r);
            rig.Guest2.OnRoomState += s => rig.StateH2.Add(s);
            rig.Guest2.OnMatchEnvelope += (t, _) => { if (t == "snap") rig.SnapshotsH2++; };
            rig.Guest2.OnNotice += n => rig.NoticesH2.Add(n.Text);

            // 等两条连接完成握手
            Pump(rig, 4000, () => rig.Host1.IsConnected && rig.Guest2.IsConnected);
            return rig;
        }

        /// <summary>驱动服务端与客户端轮询，直到条件满足或超时。</summary>
        private static bool Pump(Rig rig, int timeoutMs, Func<bool> until)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                rig.Host.Poll();
                rig.Lobby.Tick(0.05);
                rig.Host1?.Poll();
                rig.Guest2?.Poll();
                rig.Guest3?.Poll();
                foreach (var c in rig.Extra) c?.Poll();
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static string DeckJson()
        {
            var deck = DeckListLoader.Load("res://Decks/default_deck.json");
            if (deck == null) return null;
            return DeckListLoader.ToJsonText(deck);
        }

        public void TestLocalAndWebSocketMatchAgreeForSeededOpening()
        {
            var socket = TraceSeededOpening(null);
            var memory = TraceSeededOpening(new LocalMatchTransport());
            Assert.AreEqual(socket.Length, memory.Length, "两种传输应产生相同数量的检查点");
            for (int i = 0; i < socket.Length; i++)
                Assert.AreEqual(socket[i], memory[i], $"同一操作在检查点 {i} 的玩家视图或胜负不一致");
        }

        private static string[] TraceSeededOpening(LocalMatchTransport transport)
        {
            using var rig = StartRig(localTransport: transport, matchSeed: 20261210);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Host1.IsHelloAcked && rig.Guest2.IsHelloAcked));
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.ViewerSeat == 1));
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.Last1.RoomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.ViewerSeat == 2));

            var clients = new[] { rig.Host1, rig.Guest2 };
            string deckJson = DeckJson();
            foreach (var client in clients)
            {
                client.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "一致性检查", DeckJson = deckJson });
                client.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            }
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready));
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 4000, () => Array.TrueForAll(clients,
                client => client.MatchView.LastSnapshot?.CurrentPhase == (int)TurnManager.TurnPhase.Mulligan)));

            var checkpoints = new List<string>();
            foreach (var client in clients)
            {
                var snapshot = client.MatchView.LastSnapshot;
                checkpoints.Add(OpeningFacts(snapshot));
                var firstCard = snapshot.Zones.Find(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == client.MySeat);
                Assert.IsNotNull(firstCard);
                client.SendMatchIntent(PlayerIntent.Kind.MulliganReport, firstCard.Uid);
            }
            Assert.IsTrue(Pump(rig, 4000, () => Array.TrueForAll(clients, client => client.MatchView.LastSnapshot?.TurnCount == 1)));
            foreach (var client in clients)
                checkpoints.Add(OpeningFacts(client.MatchView.LastSnapshot));

            rig.Guest2.SendMatchIntent(PlayerIntent.Kind.Concede);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.MatchSummary != null && rig.Last2?.MatchSummary != null));
            checkpoints.Add($"{rig.Last1.MatchSummary.WinnerSeat}/{rig.Last2.MatchSummary.WinnerSeat}");
            return checkpoints.ToArray();
        }

        private static string OpeningFacts(GameSnapshot snapshot)
        {
            var cards = snapshot.Zones.ConvertAll(card => $"{card.Zone}/{card.ZoneOwnerId}/{card.TemplateUid}");
            var areas = snapshot.AreaCards.ConvertAll(card => card.TemplateUid);
            var plays = snapshot.View?.PlayTargets?.ConvertAll(play =>
                $"{play.SourceUid}/{play.NormalPlayBlocked}/{string.Join(",", play.TargetUids)}") ?? new List<string>();
            var abilities = snapshot.View?.ActivationAbilities?.ConvertAll(ability =>
                $"{ability.SourceUid}/{ability.EffectId}/{ability.Activatable}") ?? new List<string>();
            plays.Sort(StringComparer.Ordinal);
            abilities.Sort(StringComparer.Ordinal);
            return $"{snapshot.TurnCount}/{snapshot.CurrentPhase}/{snapshot.FirstPlayerId}/{snapshot.PriorityPlayerId}/"
                + $"{snapshot.PendingInput?.RequestKind}/{string.Join(",", cards)}/{string.Join(",", areas)}/"
                + $"{string.Join(";", plays)}/{string.Join(";", abilities)}";
        }

        // ==================== 流程 1：完整正向流程 ====================

        public void TestFullLobbyFlow()
        {
            using var rig = StartRig();
            Assert.IsTrue(rig.Host1.IsConnected && rig.Guest2.IsConnected, "两个客户端应连上服务端");
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);
            Assert.IsNotNull(rig.Host1.MySessionId, "Hello 应答应回填自身会话 id（房主）");
            Assert.IsNotNull(rig.Guest2.MySessionId, "Hello 应答应回填自身会话 id（加入者）");
            Assert.IsTrue(rig.Host1.MySessionId != rig.Guest2.MySessionId, "两个客户端应是不同会话");

            // ① 房间列表（空）
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Exists(r => r.RoomList != null)), "应收到房间列表应答");
            var list0 = rig.ResH1.Find(r => r.RoomList != null).RoomList;
            Assert.AreEqual(0, list0.Rooms.Count, "初始应无房间");
            Assert.AreEqual(4, list0.MaxRooms, "房间上限应来自服务端配置");

            // ② 建房（房主 → 座位1，房主身份）
            rig.Host1.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.CreateRoom,
                RoomSettings = new RoomSettings { InitialAreaCount = 3 },
            });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应收到房间状态");
            string roomId = rig.Last1.RoomId;
            Assert.IsNotNull(roomId, "房间号应由服务端分配");
            Assert.AreEqual(1, rig.Last1.ViewerSeat, "房主视角应为座位1");
            Assert.AreEqual(RoomPhase.Waiting, rig.Last1.Phase, "仅一名玩家时应为 Waiting");
            Assert.IsTrue(rig.Last1.SeatState(1).Connected, "座位1应显示在线");

            // ③ 列表能看到该房间
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Exists(r => r.RoomList != null)), "加入者应收到房间列表");
            var list1 = rig.ResH2.Find(r => r.RoomList != null).RoomList;
            Assert.AreEqual(1, list1.Rooms.Count, "列表应包含刚创建的房间");
            Assert.AreEqual(1, list1.Rooms[0].PlayerCount, "列表应显示 1 人");

            // ④ 加入（座位2）
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000,
                () => rig.Last2 != null && rig.Last2.SeatState(2)?.PlayerName != null), "加入者应进入座位2");
            Assert.AreEqual(2, rig.Last2.ViewerSeat, "加入者视角应为座位2");
            // 【掉线重连 · 2026-11-05】显示名格式由 `昵称#座位` 改为 `昵称（座位N）`：
            // `#` 已被昵称后缀（`player#1248`）占用，再用 `#座位` 会让玩家把座位号误当成后缀。
            Assert.AreEqual("玩家乙（座位2）", rig.Last2.SeatState(2).DisplayName, "显示名应为 昵称（座位N）");
            Assert.AreEqual("房主甲（座位1）", rig.Last1.SeatState(1).DisplayName, "房主侧同样显示 昵称（座位N）");

            // ⑤ 双方提交卡组（服务端校验，内联 JSON）
            string deckJson = DeckJson();
            Assert.IsNotNull(deckJson, "测试卡组应能加载（res://Decks/default_deck.json）");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "房主卡组", DeckJson = deckJson });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "客人卡组", DeckJson = deckJson });
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.Last1?.SeatState(1)?.DeckValid == true && rig.Last2?.SeatState(2)?.DeckValid == true),
                "双方卡组都应通过服务端校验");

            // D7：对手卡组信息不可见
            var oppView = rig.Last1.SeatState(2);
            Assert.IsFalse(oppView.HasDeck, "D7：对手 HasDeck 不可见");
            Assert.IsNull(oppView.DeckName, "D7：对手卡组名不可见");
            Assert.AreEqual(0, oppView.DeckCardCount, "D7：对手卡组张数不可见");

            // ⑥ 双方准备 → 阶段 Ready
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready), "双方准备后阶段应为 Ready");

            // ⑥b 卡组锁定：已准备后再提交卡组应被权威拒绝（DeckLocked），卡组与准备状态都不变
            int resN = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "偷换的卡组", DeckJson = deckJson });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > resN && !rig.ResH1[rig.ResH1.Count - 1].Ok),
                "已准备后更换卡组应被拒");
            Assert.AreEqual(LobbyErrorCode.DeckLocked, rig.ResH1[rig.ResH1.Count - 1].ErrorCode, "错误码应为 DeckLocked");
            Assert.AreEqual("房主卡组", rig.Last1.SeatState(1).DeckName, "被拒后卡组名不应变化");
            Assert.IsTrue(rig.Last1.SeatState(1).Ready, "被拒后应保持已准备");

            // ⑥c 取消准备 → 锁定解除，可以正常更换卡组；再准备回到 Ready 继续后续步骤
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = false });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(1)?.Ready == false), "应能取消准备（锁定解除）");
            resN = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "房主卡组2", DeckJson = deckJson });
            Assert.IsTrue(Pump(rig, 4000, () => rig.ResH1.Count > resN && rig.ResH1[rig.ResH1.Count - 1].Ok
                && rig.Last1?.SeatState(1)?.DeckName == "房主卡组2"), "取消准备后应能更换卡组");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready), "重新准备后阶段应回到 Ready");

            // ⑦ 房主开始 → Starting/InMatch，双方收到对局快照
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 8000,
                () => rig.Last1?.Phase == RoomPhase.InMatch && rig.SnapshotsH1 > 0 && rig.SnapshotsH2 > 0),
                $"应进入对局且双方收到快照（phase={rig.Last1?.Phase}, snap1={rig.SnapshotsH1}, snap2={rig.SnapshotsH2}）");

            // ⑧ 对局中房间操作应被拒（阶段守卫）
            int resCount = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = false });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > resCount && !rig.ResH1[rig.ResH1.Count - 1].Ok),
                "对局中改变准备状态应被拒（PhaseMismatch）");
            Assert.AreEqual(LobbyErrorCode.PhaseMismatch, rig.ResH1[rig.ResH1.Count - 1].ErrorCode, "错误码应为 PhaseMismatch");

            // ⑨ 结束对局（用服务端权威入口判负，避免依赖完整对局时长）→ Finished + 结果广播
            var room = rig.Lobby.GetRoom(roomId);
            Assert.IsNotNull(room?.Match, "房间应持有对局宿主");
            room.Match.ForfeitSeat(1, "流程自检：模拟座位1离场判负");
            Assert.IsTrue(Pump(rig, 5000, () => rig.Last2?.Phase == RoomPhase.Finished),
                $"判负后房间应为 Finished（实际 {rig.Last2?.Phase}）");
            Assert.AreEqual(2, rig.Last2.MatchSummary?.WinnerSeat, "结果应广播给双方（获胜座位 2）");

            // ⑩ 结果展示结束后**自动**回同一房间（无需任何"再来一局"操作）：
            //    双方未准备、卡组保留、房间号与座位不变、旧对局已关闭、不再保留结果。
            Assert.IsTrue(Pump(rig, 8000,
                () => rig.Last1?.Phase == RoomPhase.Waiting
                      && rig.Last1.SeatState(1).Ready == false
                      && rig.Last1.SeatState(2).Ready == false),
                $"结果展示结束后应自动回到 Waiting 且双方未准备（实际 {rig.Last1?.Phase}）");
            Assert.IsNull(rig.Lobby.GetRoom(roomId)?.Match, "自动回房后旧对局应已关闭");
            Assert.IsTrue(rig.Last1.SeatState(1).DeckValid, "自动回房后卡组应保留（仍有效）");
            Assert.AreEqual(roomId, rig.Last1.RoomId, "应复用原房间（房间号不变）");
            Assert.IsNull(rig.Last1.MatchSummary, "结果只在战场页展示，回到房间后不再保留结果");

            // ⑪ 离开：两人都离开后房间销毁
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            Pump(rig, 2000, () => false);
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Lobby.RoomCount == 0), "两人离开后房间应被销毁");
        }

        // ==================== 流程 2：联机 UI 场景可加载（冒烟） ====================

        /// <summary>
        /// 联机 UI 场景冒烟检查（不是单测）：三个在线场景必须能加载且关键节点存在，
        /// 否则玩家会等到"点联机对战后白屏/报错"才发现。
        /// </summary>
        public void TestOnlineUiScenesLoad()
        {
            var cases = new (string path, string requiredNode)[]
            {
                // 【账号 · 2026-11-13】大厅只留一个「昵称」输入框：服务端地址/端口/连接/登录全部搬到首页登录窗。
                ("res://Scenes/Net/LobbyOl.tscn", "Panel/NameInput"),
                ("res://Scenes/Net/RoomOl.tscn", "Panel/ReadyButton"),
                ("res://Scenes/Net/OnlineArena.tscn", null),
            };
            foreach (var (path, requiredNode) in cases)
            {
                var scene = ResourceLoader.Load<PackedScene>(path);
                Assert.IsNotNull(scene, $"{path} 应可加载（解析无错误）");
                var node = scene.Instantiate();
                Assert.IsNotNull(node, $"{path} 应可实例化");
                if (requiredNode != null)
                    Assert.IsNotNull(node.GetNodeOrNull(requiredNode), $"{path} 应包含节点 {requiredNode}");
                node.Free();
            }
        }

        /// <summary>
        /// 【2026-11-14 口径】房间页四个按钮的排布：**第一行 准备 → 开始对局 → 离开房间**，第二行 加入 BOT。
        ///
        /// 为什么值得钉：这四个按钮原先按"加 BOT / 准备 / 开始 / 离开"铺成一行 + 一行，
        /// 玩家读到的是"加入 BOT 和准备并列"，而它们语义完全不同（一个是补位、一个是自己的状态）。
        /// 改成"三个对局动作一行、补位单独一行"之后，任何人再改回平铺/换序都必须显式改这条用例。
        /// </summary>
        public void Test房间按钮分两行且第一行为准备开始离开()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/RoomOl.tscn");
            Assert.IsNotNull(scene, "RoomOl 场景应可加载");
            var room = scene.Instantiate();
            try
            {
                var ready = room.GetNodeOrNull<Button>("Panel/ReadyButton");
                var start = room.GetNodeOrNull<Button>("Panel/StartButton");
                var leave = room.GetNodeOrNull<Button>("Panel/LeaveButton");
                var bot = room.GetNodeOrNull<Button>("Panel/AddBotButton");
                Assert.IsNotNull(ready, "应有「准备」");
                Assert.IsNotNull(start, "应有「开始对局」");
                Assert.IsNotNull(leave, "应有「离开房间」");
                Assert.IsNotNull(bot, "应有「加入 BOT」");

                // ① 第一行三颗同一 Y（差 1px 内算同一行：手写 offset 难免有半像素）
                Assert.IsTrue(Mathf.Abs(ready.Position.Y - start.Position.Y) <= 1f
                              && Mathf.Abs(start.Position.Y - leave.Position.Y) <= 1f,
                    $"「准备/开始对局/离开房间」必须在同一行（Y={ready.Position.Y}/{start.Position.Y}/{leave.Position.Y}）");

                // ② 第一行从左到右：准备 → 开始对局 → 离开房间
                Assert.IsTrue(ready.Position.X < start.Position.X && start.Position.X < leave.Position.X,
                    $"第一行顺序必须是 准备→开始对局→离开房间（X={ready.Position.X}/{start.Position.X}/{leave.Position.X}）");

                // ③ 加入 BOT 在第二行（更靠下），且不与第一行混排
                Assert.IsTrue(bot.Position.Y > leave.Position.Y + 1f,
                    $"「加入 BOT」必须单独一行且在下方（BOT Y={bot.Position.Y}，第一行 Y={ready.Position.Y}）");

                // ④ 不许压出面板：面板宽 940（`Panel` 的 offset_left=-470…+470）
                float panelW = room.GetNodeOrNull<Control>("Panel")?.Size.X ?? 940f;
                Assert.IsTrue(leave.Position.X + leave.Size.X <= panelW + 0.5f,
                    $"最右的「离开房间」不得超出面板（右边缘 {leave.Position.X + leave.Size.X} > 面板宽 {panelW}）");
                Assert.IsTrue(bot.Position.X + bot.Size.X <= panelW + 0.5f,
                    "「加入 BOT」不得超出面板右边缘");
            }
            finally
            {
                room.Free();
            }
        }

        /// <summary>
        /// 【账号 · 2026-11-13 口径】登录控件必须**在首页**，大厅只剩一个靠左的昵称框。
        ///
        /// 这条守的是"搬了一半"：大厅若还留着地址/端口/连接/登录按钮，玩家会有两个登录入口，
        /// 而首页那个才是新的、状态更准的入口 —— 两边并存必然对不上（上一版"按钮永远显示退出登录"
        /// 就有一半是这样来的：大厅自绘一套账号 UI，和首页各记各的状态）。
        /// </summary>
        public void Test登录控件已在首页且大厅只剩昵称()
        {
            var lobbyScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/LobbyOl.tscn");
            Assert.IsNotNull(lobbyScene, "大厅场景应可加载");
            var lobby = lobbyScene.Instantiate();
            foreach (string gone in new[]
            {
                "Panel/HostInput", "Panel/PortInput", "Panel/ConnectButton",
                "Panel/AccountButton", "Panel/AccountLabel",
            })
            {
                Assert.IsNull(lobby.GetNodeOrNull(gone), $"大厅不应再有 {gone}（连接与登录已搬到首页）");
            }
            var nameInput = lobby.GetNodeOrNull<LineEdit>("Panel/NameInput");
            Assert.IsNotNull(nameInput, "大厅必须保留昵称输入框（这是大厅唯一的输入框）");
            Assert.IsTrue(nameInput.Position.X < 200f, $"昵称框应靠左（实际 X={nameInput.Position.X}）");
            lobby.Free();

            var menuScene = ResourceLoader.Load<PackedScene>("res://Scenes/MainMenu.tscn");
            Assert.IsNotNull(menuScene, "首页场景应可加载");
            var menu = menuScene.Instantiate();
            var acc = menu.GetNodeOrNull<Button>("ButtonContainer/AccountButton");
            Assert.IsNotNull(acc, "首页必须有「登录」按钮");
            Assert.AreEqual("登录", acc.Text, "未登录时按钮文案应为「登录」");
            var quit = menu.GetNodeOrNull<Button>("ButtonContainer/QuitButton");
            Assert.IsNotNull(quit, "首页应有「退出游戏」");
            Assert.IsTrue(acc.GetIndex() < quit.GetIndex(), "登录按钮必须排在「退出游戏」上方");
            Assert.IsNotNull(menu.GetNodeOrNull<Label>("ButtonContainer/AccountLabel"),
                "首页要有身份行（游客 / 已登录 xxx），否则玩家看不出当前身份");
            menu.Free();
        }

        /// <summary>
        /// 【账号 · 2026-11-14 线上报障】**在房间里退号必须被拒，离房后才能退**。
        ///
        /// 这是"玩家点了退出登录却退不掉"的根因之一，而且是**静默**的：
        /// 建房/进房后直接返回首页，服务端仍认为这个会话在房间里（房间还在、座位还占着），
        /// 于是 `HandleAccountRequest` 的"房间内禁止换身份"把 `Logout` 拒成 `PhaseMismatch`。
        /// 客户端只贴了一行小字，按钮毫无变化 ⇒ 玩家只能反复点。
        ///
        /// 三条断言各自守一个点：
        ///  ① 房间内真的被拒（否则"自动离房"那段代码就没有意义）；
        ///  ② 拒绝码必须是 `PhaseMismatch`（客户端按这个码决定自动离房，换成别的码就失效）；
        ///  ③ 离房之后必须真能退成游客（否则修了也白修）。
        /// </summary>
        public void Test退号在房间内会被拒且离房后可退()
        {
            var accounts = new Script.Net.Account.AccountService(
                new Script.Net.Account.InMemoryAccountStore(),
                new Script.Net.Account.AuthTokenService(new byte[32]));

            using var rig = StartRig(accounts: accounts);
            Assert.IsTrue(Pump(rig, 4000, () => rig.Host1.IsConnected && rig.Host1.MySessionId != null),
                "客户端应连上并完成 Hello");

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应建房成功，从而「在房间里」");

            // ① 房间内退号
            int n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Logout });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0), "应收到退号应答");
            var denied = rig.ResH1[rig.ResH1.Count - 1];
            Assert.IsFalse(denied.Ok, "房间内退号必须被拒绝（换身份会让对手看到座位换人）");
            Assert.AreEqual(LobbyErrorCode.PhaseMismatch, denied.ErrorCode,
                "拒绝码必须是 PhaseMismatch —— 客户端靠这个码自动离房重试，改码等于让那个修复失效");

            // ② 离房后重试
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Lobby.RoomOfSession(rig.Host1.MySessionId) == null),
                "离房后服务端不应再把他算在房间里");

            int n1 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Logout });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n1), "离房后应收到退号应答");
            var ok = rig.ResH1[rig.ResH1.Count - 1];
            Assert.IsTrue(ok.Ok, "离房之后退号必须成功");
            Assert.IsNotNull(ok.Account, "退号应答必须带身份视图（客户端据此决定按钮文案）");
            Assert.IsFalse(ok.Account.HasPassword, "退号之后必须是游客身份");
        }

        // ==================== 流程 3：权限与边界 ====================

        public void TestPublicSeedIsHostControlledAndInvalidatesReady()
        {
            using var rig = StartRig();
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null));
            var id = rig.Last1.RoomId;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = id });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.ViewerSeat == 2));
            var deck = DeckJson();
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckJson = deck });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckJson = deck });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Last1.SeatState(1).DeckValid && rig.Last2.SeatState(2).DeckValid));
            void Ready()
            {
                rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
                rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
                Assert.IsTrue(Pump(rig, 3000, () => rig.Last1.Phase == RoomPhase.Ready && rig.Last2.Phase == RoomPhase.Ready));
            }
            static LobbyRequest Set(int? seed) => new()
            {
                Kind = LobbyRequestKind.SetSeed, RoomSettings = new RoomSettings { Seed = seed, InitialAreaCount = 8 }
            };
            Ready();
            var denied = rig.Guest2.Send(Set(-7));
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Exists(r => r.RequestId == denied && r.ErrorCode == LobbyErrorCode.NotHost)));
            Assert.IsTrue(rig.Last1.Settings.Seed == null && rig.Last1.Phase == RoomPhase.Ready);

            rig.Host1.Send(Set(0));
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1.Settings.Seed == 0 && rig.Last2.Settings.Seed == 0));
            Assert.IsFalse(rig.Last1.SeatState(1).Ready || rig.Last1.SeatState(2).Ready);
            Assert.AreEqual(3, rig.Last1.Settings.InitialAreaCount);
            var stale = rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true, RoomSettings = new RoomSettings() });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Exists(r => r.RequestId == stale && !r.Ok)));
            var early = rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Exists(r => r.RequestId == early && !r.Ok)));
            rig.Host1.Send(Set(null));
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1.Settings.Seed == null && rig.Last2.Settings.Seed == null));
            rig.Host1.Send(Set(-7));
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1.Settings.Seed == -7 && rig.Last2.Settings.Seed == -7));
            Ready();
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 6000, () => rig.Last1.Phase == RoomPhase.InMatch && rig.Last2.Phase == RoomPhase.InMatch));
            int actual = Script.Game.SeededRandomSource.SeedOverride ?? -7;
            Assert.IsTrue(rig.Host1.MatchView.LastSnapshot.ExportSeed == actual && rig.Guest2.MatchView.LastSnapshot.ExportSeed == actual);
            Assert.IsFalse(rig.Host1.MatchView.LastSnapshot.UndoEnabled);
            var late = rig.Host1.Send(Set(2));
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Exists(r => r.RequestId == late && r.ErrorCode == LobbyErrorCode.PhaseMismatch)));
            Assert.IsTrue(rig.Last1.Settings.Seed == -7);
        }

        public void TestRoomPermissionFlow()
        {
            using var rig = StartRig();
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应建房成功");
            string roomId = rig.Last1.RoomId;

            // 不在房间时的房间操作应被拒
            int n0 = rig.ResH2.Count;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Count > n0 && !rig.ResH2[rig.ResH2.Count - 1].Ok), "未进房准备应被拒");
            Assert.AreEqual(LobbyErrorCode.NotInRoom, rig.ResH2[rig.ResH2.Count - 1].ErrorCode, "错误码应为 NotInRoom");

            // 加入一个不存在的房间
            n0 = rig.ResH2.Count;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = "r999" });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Count > n0 && rig.ResH2[rig.ResH2.Count - 1].ErrorCode == LobbyErrorCode.RoomNotFound),
                "加入不存在的房间应报 RoomNotFound");

            // 非房主不能开始
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.PlayerName != null), "加入者应就座");

            n0 = rig.ResH2.Count;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Count > n0 && rig.ResH2[rig.ResH2.Count - 1].ErrorCode == LobbyErrorCode.NotHost),
                "非房主开始应报 NotHost");

            // 房主也不能"踢自己"
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Kick, TargetSeat = 1 });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].ErrorCode == LobbyErrorCode.InvalidSeat),
                "踢自己应报 InvalidSeat");

            // 未提交卡组就准备 → 被判卡组违规，准备不生效
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].ErrorCode == LobbyErrorCode.InvalidDeck),
                "未提交卡组就准备应报 InvalidDeck");
            Assert.IsTrue(rig.Last1?.Phase != RoomPhase.Ready, "准备不生效，阶段不应为 Ready");

            // 非法卡组（伪造路径）→ 选卡组被拒，DeckValid 保持 false
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckJson = "{\"deckName\":\"坏卡组\",\"cards\":[{\"templatePath\":\"res://NoSuchCard.tres\",\"copies\":1}]}",
            });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].ErrorCode == LobbyErrorCode.InvalidDeck),
                "不存在的卡牌模板应判卡组违规");
            Assert.IsFalse(rig.Last1.SeatState(1).DeckValid, "违规后 DeckValid 应为 false");

            // 房间满：第三个客户端加入应被拒
            rig.Guest3 = ClientSession.Connect("127.0.0.1", Port, "第三人");
            bool joined3 = Pump(rig, 4000, () => rig.Guest3.MySessionId != null);
            Assert.IsTrue(joined3, "第三个客户端应能连上（服务器允许更多连接）");
            var res3 = new List<LobbyResponse>();
            rig.Guest3.OnLobbyResponse += r => res3.Add(r);
            rig.Guest3.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
            Assert.IsTrue(Pump(rig, 3000, () => res3.Exists(r => r.RoomList != null)), "第三人应能拿到房间列表");
            rig.Guest3.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => res3.Exists(r => !r.Ok && r.ErrorCode == LobbyErrorCode.RoomFull)),
                "满房加入应报 RoomFull");

            // 房主踢人 → 被踢者收到通知、座位释放、房主仍为座位1
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Kick, TargetSeat = 2 });
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.NoticesH2.Count > 0 && rig.Last1?.SeatState(2)?.PlayerName == null),
                "踢人后应通知被踢者并释放座位2");
            Assert.AreEqual(1, rig.Last1.HostSeat, "房主应仍为座位1");

            // 房主离开 → 房间空 → 销毁
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Lobby.RoomCount == 0), "无人后房间应销毁");
        }

        // ==================== 流程 3b：同名张数构筑门禁（房间侧硬拦截）====================

        /// <summary>
        /// 【构筑规则 · 同名张数 · 2026-10-31】房间侧门禁：**违规卡组不能准备、不能开始游戏**。
        ///
        /// 判定本身在 `GameDeckValidator`（与卡组构筑界面共用 `DeckCopyLimit`），本用例只证明
        /// "房间真的拦住了"，且换成合法卡组后能恢复。负例：把 `GameDeckValidator` 里的同名检查删掉
        /// ⇒ ①的 DeckValid=false 与 ②的 InvalidDeck 会立刻变红。
        ///
        /// 与构筑界面的差异（用户定稿）：界面违反只提示、确认后仍可保存；房间内一律硬拦截。
        /// </summary>
        public void TestSameNameOverLimitDeckCannotReady()
        {
            using var rig = StartRig();
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);

            string legal = DeckJson();
            Assert.IsNotNull(legal, "测试卡组应能加载（res://Decks/default_deck.json）");

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应建房成功");
            string roomId = rig.Last1.RoomId;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.PlayerName != null), "加入者应就座");

            // ① 同名超限卡组（默认卡组里把第一种卡加到 4 张）→ 提交即判违规，DeckValid=false
            var bad = DeckListLoader.Load("res://Decks/default_deck.json");
            Assert.IsNotNull(bad, "默认卡组应能加载");
            bad.DeckName = "同名超限卡组";
            bad.Cards[0].Copies += 1;   // 该卡名合计 4 张 > 上限 3 张
            string overLimit = DeckListLoader.ToJsonText(bad);

            int n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "同名超限卡组", DeckJson = overLimit });
            Assert.IsTrue(Pump(rig, 4000, () => rig.ResH1.Count > n0 && !rig.ResH1[rig.ResH1.Count - 1].Ok),
                "同名超限卡组应被服务端拒绝");
            Assert.AreEqual(LobbyErrorCode.InvalidDeck, rig.ResH1[rig.ResH1.Count - 1].ErrorCode,
                "错误码应为 InvalidDeck");
            Assert.IsFalse(rig.Last1.SeatState(1).DeckValid, "违规卡组 DeckValid 应为 false");

            // ② 用违规卡组点准备 → 准备不生效
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000,
                () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].ErrorCode == LobbyErrorCode.InvalidDeck),
                "违规卡组点准备应报 InvalidDeck");
            Assert.IsFalse(rig.Last1.SeatState(1).Ready, "违规卡组的准备不得生效");

            // ③ 座位 1 卡组违规时，即使对手合法且已准备，房主也不能开始对局（开始时会复检）
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "客人卡组", DeckJson = legal });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Last2?.SeatState(2)?.DeckValid == true), "对手合法卡组应通过校验");
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.Ready == true), "对手应能准备");

            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].ErrorCode == LobbyErrorCode.InvalidDeck),
                "存在违规卡组时不得开始对局（应报 InvalidDeck）");
            Assert.IsFalse(rig.Last1.Phase == RoomPhase.InMatch, "不得进入对局");

            // ④ 换成合法卡组 → 校验通过、能准备、能开始（恢复路径，证明拦截只针对违规本身）
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "合法卡组", DeckJson = legal });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Last1?.SeatState(1)?.DeckValid == true), "合法卡组应通过校验");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready), "双方准备后应为 Ready");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 8000, () => rig.Last1?.Phase == RoomPhase.InMatch), "合法卡组应能开始对局");
        }

        [Scenario("SCN-MSCQ01-DECK-FACTION-OR-SUBTYPE")]
        [Scenario("SCN-MSCQ02-DECK-FACTION-OR-SUBTYPE")]
        public void TestCqCouncilsValidateColorAndSubtypeExceptionsOnBothSeats()
        {
            using var rig = StartRig();
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "座位一应创建房间");
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.Last1.RoomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.PlayerName != null), "座位二应加入房间");

            const string waterMoon = "MSCQ01_shuiyue";
            CheckCouncilDeck(rig, 1, waterMoon, "水月", null, true); // 中立
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BH/BH001_xunilangyouzhe", true); // 黄，既非法师也非法术
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BH/BH023_yuguolaolunsi", true); // 红色法师
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BH/BH021_fatiao", false); // 红色非例外角色
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BH/BH024_yuguodeshijianliu", true); // 红色法术
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BQ/BQ048_weigeyapo", false); // 红色非例外事务
            CheckCouncilDeck(rig, 1, waterMoon, "水月", "BH/BH001_xunilangyouzhe", true);

            const string norvi = "MSCQ02_nuoerweiyinxiuhui";
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", null, true); // 中立
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH021_fatiao", true); // 红，未命中例外类别
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BQ/BQ088_shenghuaxielou", true); // 黑色研究、灾难
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BQ/BQ089_shenghuagaizaoshoushu", false); // 黑色研究
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH004_huanmieshizhi", true); // 黄色法术、命运
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH003_magelitedenengliangguanzhu", false); // 黄色非例外法术
            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH026_yuguodesushizhuangzhi", true); // 实卡红色时间

            // 现有玩家卡的「时间」只有红色与中立。复制实卡并换为黄色，单独鉴别「时间」例外。
            var time = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH026_yuguodesushizhuangzhi.tres");
            var offColorTime = (PlayerCardData)time.Duplicate();
            offColorTime.UID = $"TEST_MSCQ02_{Guid.NewGuid():N}";
            offColorTime.Colors = new Godot.Collections.Array<CardColor> { CardColor.Yellow };
            string tempPath = $"user://{offColorTime.UID}.tres";
            try
            {
                Assert.AreEqual(Error.Ok, ResourceSaver.Save(offColorTime, tempPath), "应能保存测试用的异色时间资源");
                CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", tempPath, true);
                CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH006_shuijingqiu", false); // 黄色非例外附属
            }
            finally
            {
                DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(tempPath));
            }

            CheckCouncilDeck(rig, 2, norvi, "诺尔维隐修会", "BH/BH021_fatiao", true);
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1.Phase == RoomPhase.Ready && rig.Last2.Phase == RoomPhase.Ready),
                "两席各自换回符合秘社限制的实卡组后均可准备");
        }

        [Scenario("SCN-MSCQ02-DESTROYED-AREA-BEFORE-BOTH-MULLIGANS")]
        public void TestMSCQ02AreaThreeIsDestroyedBeforeBothClientsMulligan()
        {
            using var rig = StartRig();
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null));
            string roomId = rig.Last1.RoomId;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.PlayerName != null));
            CheckCouncilDeck(rig, 1, "MSCQ01_shuiyue", "水月", null, true);
            CheckCouncilDeck(rig, 2, "MSCQ02_nuoerweiyinxiuhui", "诺尔维隐修会", null, true);
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready));

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            int mulligan = (int)TurnManager.TurnPhase.Mulligan;
            Assert.IsTrue(Pump(rig, 4000, () => rig.Host1.MatchView.LastSnapshot?.CurrentPhase == mulligan
                && rig.Guest2.MatchView.LastSnapshot?.CurrentPhase == mulligan));
            var match = (MatchHost)rig.Lobby.GetRoom(roomId).Match;
            var game = match.Game;
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(3, areas.Count);
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(areas[2]), "调度尚无人提交时服务器已毁灭地区三");
            foreach (var client in new[] { rig.Host1, rig.Guest2 })
            {
                Assert.AreEqual(0, client.MatchView.LastSnapshot.TurnCount);
                Assert.AreEqual(0, client.MatchView.ClientAreaManager.GetDestroyMarkCount(areas[0]));
                Assert.AreEqual(0, client.MatchView.ClientAreaManager.GetDestroyMarkCount(areas[1]));
                Assert.AreEqual(1, client.MatchView.ClientAreaManager.GetDestroyMarkCount(areas[2]));
            }
            var oldCard = rig.Guest2.MatchView.LastSnapshot.Zones.Find(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == 2);
            Assert.IsNotNull(oldCard);
            Assert.IsTrue(match.Clock.IsTiming(2));
            rig.Guest2.SendMatchIntent(PlayerIntent.Kind.MulliganReport, oldCard.Uid);
            Assert.IsTrue(Pump(rig, 3000, () => !match.Clock.IsTiming(2)));
            Assert.IsTrue(game.TurnManager.IsMulliganPhase, "另一席提交之前仍停在调度");
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(areas[2]));
            rig.Host1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Host1.MatchView.LastSnapshot?.TurnCount == 1
                && rig.Guest2.MatchView.LastSnapshot?.TurnCount == 1));
            Assert.IsFalse(rig.Guest2.MatchView.LastSnapshot.Zones.Exists(card => card.Zone == CardZone.Hand && card.Uid == oldCard.Uid));
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(areas[2]), "第一回合不重复放置毁灭标志");
        }

        private static void CheckCouncilDeck(Rig rig, int seat, string council, string councilName, string card, bool legal)
        {
            var deck = new DeckList { DeckName = $"{councilName}：{card ?? "中立"}" };
            int minimum = GameDeckValidator.MinDeckCardCount;
            deck.Cards.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres",
                Copies = card == null ? minimum : minimum - 1,
            });
            if (card != null)
            {
                string path = card.StartsWith("user://", StringComparison.Ordinal)
                    ? card : $"res://Cards/Data/PlayerCards/{card}.tres";
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = path, Copies = 1 });
            }
            deck.Councils.Add(new DeckList.DeckEntry
            {
                TemplatePath = $"res://Cards/Data/CouncilCards/CQ/{council}.tres",
                Copies = 1,
            });

            var client = seat == 1 ? rig.Host1 : rig.Guest2;
            var responses = seat == 1 ? rig.ResH1 : rig.ResH2;
            string requestId = Guid.NewGuid().ToString("N");
            client.Send(new LobbyRequest
            {
                RequestId = requestId,
                Kind = LobbyRequestKind.SelectDeck,
                DeckJson = DeckListLoader.ToJsonText(deck),
            });
            Assert.IsTrue(Pump(rig, 4000, () => responses.Exists(r => r.RequestId == requestId)), $"座位 {seat} 应收到 {deck.DeckName} 的回执");
            var response = responses.Find(r => r.RequestId == requestId);
            var state = response.RoomState.SeatState(seat);
            Assert.AreEqual(legal, response.Ok, $"座位 {seat} 校验 {deck.DeckName}：{response.ErrorText}");
            Assert.AreEqual(legal, state.DeckValid, "房间席位的校验结果应与回执一致");
            if (legal)
            {
                Assert.AreEqual(deck.DeckName, state.DeckName);
                Assert.AreEqual(minimum, state.DeckCardCount);
            }
            else
            {
                Assert.AreEqual(LobbyErrorCode.InvalidDeck, response.ErrorCode);
                Assert.IsTrue(state.DeckError?.Contains($"不符合秘社「{councilName}」的构筑限制") == true, state.DeckError);
                Assert.IsFalse(state.HasDeck);
            }
        }

        // ==================== 流程 4：阶段守卫 / 异常回退 / 关闭通知（H1·H2·M1·M5） ====================

        /// <summary>共用前置：建房 → 加入 → 双方提交卡组 → 双方准备 → 房主开始 → 进入 InMatch。返回房间号。</summary>
        private static void PrepareMatch(Rig rig, out string roomId, bool expectInMatch = true)
        {
            string deckJson = DeckJson();
            Assert.IsNotNull(deckJson, "测试卡组应能加载");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应建房成功");
            roomId = rig.Last1.RoomId;

            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last2?.SeatState(2)?.PlayerName != null), "加入者应就座");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "房主卡组", DeckJson = deckJson });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "客人卡组", DeckJson = deckJson });
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.Last1?.SeatState(1)?.DeckValid == true && rig.Last2?.SeatState(2)?.DeckValid == true),
                "双方卡组都应通过校验");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Ready), "双方准备后应为 Ready");
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            if (expectInMatch)
                Assert.IsTrue(Pump(rig, 8000, () => rig.Last1?.Phase == RoomPhase.InMatch), "房主开始后应进入 InMatch");
        }

        // ==================== 回归：批量断开 / 客户端投影释放 ====================

        /// <summary>
        /// 【2026-10-17】同帧批量断开时，服务端**不得**再向已关闭的 peer 调用 `PutPacket`。
        ///
        /// 背景（源码级根因）：Godot 的 `_poll_server()` 先把本帧所有 `ready_state != OPEN` 的 peer
        /// 收进 `to_remove`，再**逐个** `emit_signal(peer_disconnected)` + `peers_map.erase()`。
        /// 因此处理第 1 个断开时，同帧关闭的其它 peer 仍在传输层字典里、但已非 OPEN；旧代码据此判"在线"
        /// 继续发包 → 原生层打 `ERROR: Condition "ready_state != STATE_OPEN"` + C# 堆栈。
        ///
        /// 原生 ERROR 走 stderr、C# 断言不到，故以"是否真的调用了 PutPacket"为等价判据。
        /// </summary>
        public void TestBatchDisconnectSkipsClosedPeers()
        {
            using var rig = StartRig();
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);
            // 进对局：这样断开时会真的走到 ForfeitSeat → OnMatchGameOver → Broadcast / NoticeRoom，
            // 也就是历史上刷屏最厉害的那条路径。
            PrepareMatch(rig, out _);

            var ws = rig.Transport as GodotWebSocketTransport;
            Assert.IsNotNull(ws, "本套件服务端传输应为 GodotWebSocketTransport");

            // 两个客户端**连续**断开，中间不给服务端 Poll 的机会 → 服务端会在一帧里同时发现两条断开。
            rig.Host1.Disconnect();
            rig.Guest2.Disconnect();

            int attempts0 = ws.PutPacketAttempts;

            Pump(rig, 6000, () => rig.Host.SessionCount == 0);

            Assert.AreEqual(0, rig.Host.SessionCount, "批量断开后两个会话都应被清理");
            Assert.AreEqual(attempts0, ws.PutPacketAttempts,
                $"批量断开窗口内不得向已关闭 peer 调用 PutPacket（实际多调用了 {ws.PutPacketAttempts - attempts0} 次）");
        }

        /// <summary>
        /// 【2026-10-17】`ClientSession.Dispose()` 必须释放客户端对局视图创建的 9 个投影 Manager，
        /// 且释放后**不得**再懒创建（否则等于换个方式继续泄漏）。
        ///
        /// 背景：`ClientMatchView.Assemble()` 用 `new` 造 9 个 Node，既不 AddChild 也不 Free；
        /// 压测 `--load 8`（16 会话）时 16 × 9 = 144，正是退出时
        /// `WARNING: 144 ObjectDB instances were leaked at exit` 的来源。
        /// </summary>
        public void TestClientSessionDisposeFreesProjection()
        {
            var session = new ClientSession(new LoopbackTransport(), "释放自检");
            var view = session.MatchView;
            Assert.IsNotNull(view, "懒创建应产生对局视图");

            var card = view.ClientCardManager;
            var deck = view.ClientDeckManager;
            var zone = view.ClientZoneManager;
            var player = view.ClientPlayerManager;
            var stack = view.ClientStackManager;
            var turn = view.ClientTurnManager;
            var world = view.ClientWorldDeckManager;
            var area = view.ClientAreaManager;
            Assert.IsNotNull(card, "投影 ClientCardManager 应存在");

            session.Dispose();

            Assert.IsFalse(GodotObject.IsInstanceValid(card), "ClientCardManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(deck), "ClientDeckManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(zone), "ClientZoneManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(player), "ClientPlayerManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(stack), "ClientStackManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(turn), "ClientTurnManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(world), "ClientWorldDeckManager 应被释放");
            Assert.IsFalse(GodotObject.IsInstanceValid(area), "ClientAreaManager 应被释放");

            Assert.IsNull(session.MatchView, "Dispose 之后不得再懒创建对局视图（否则继续泄漏 9 个 Node）");

            session.Dispose();   // 二次释放：不得抛异常
            Assert.IsTrue(true, "二次 Dispose 应安全返回");
        }

        /// <summary>
        /// 【H2】对局中踢人必须被拒（否则房主踢掉对手 = 凭空获胜）；
        /// 【M5】对局中对手掉线（走真实 `OnSessionLeft` 链路）→ 判负 → 房间退回 `Waiting` 而不是卡在 `Finished`；
        /// 【M1】服务端停止 → 在座客户端收到 `RoomState(Closed)`。
        /// </summary>
        public void TestMatchGuardsAndRecovery()
        {
            using var rig = StartRig();
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);
            PrepareMatch(rig, out string roomId);

            // H2：对局进行中踢人 → PhaseMismatch，且对局不受影响
            int n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Kick, TargetSeat = 2 });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0), "踢人请求应收到应答");
            Assert.AreEqual(LobbyErrorCode.PhaseMismatch, rig.ResH1[rig.ResH1.Count - 1].ErrorCode,
                "对局中踢人应报 PhaseMismatch");
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "对局不应因踢人被结束");
            Assert.IsNotNull(rig.Last1.SeatState(2).PlayerName, "对手应仍在座");
            Assert.IsNotNull(rig.Lobby.GetRoom(roomId)?.Match, "对局宿主不应被拆掉");

            // 【掉线重连 · 2026-11-05】座位2 掉线（真实链路：`OnSessionLeft` → `LeaveRoomInternal`）
            // 行为已由"立即判负并释放座位"改为"**座位保留、对局继续**"，判负只由"行动权 3 分钟未行动"触发。
            rig.Lobby.OnSessionLeft(rig.Guest2.MySessionId);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(2)?.Connected == false),
                "对手掉线后座位应保留并标记为离线（不判负、不释放）");
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "掉线不应结束对局（改由行动权 3 分钟超时判负）");
            Assert.IsNotNull(rig.Last1.SeatState(2).PlayerName, "掉线后座位仍应保留（等同名玩家重连）");
            Assert.IsNotNull(rig.Lobby.GetRoom(roomId)?.Match, "对局宿主不应被拆掉");
            // 结果只在**战场页**展示：掉线未判负，房间自然也没有结果横幅
            Assert.IsNull(rig.Last1.MatchSummary, "未判负时不应出现结果摘要");

            // M1：服务端停止要关闭全部房间，并把 `Closed` 房间状态下发给在座客户端。
            // 拆成两条断言的原因：`ServerHost.Stop()` 会在关房后紧接着关传输，而本套件是同进程回环测试 ——
            // 客户端在这次调用期间没有机会轮询，"最后一条消息"是否收到取决于传输尾部行为，不适合作为判据；
            // 因此（a）验证 Stop 经 `ILobbyShutdown` 关掉了全部房间，（b）单独验证关房时客户端确实能收到 Closed。
            int n1 = rig.StateH1.Count;
            rig.Lobby.OnServerStopping("流程自检：服务端已停止");
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.StateH1.Count > n1 && rig.StateH1[rig.StateH1.Count - 1].Phase == RoomPhase.Closed),
                "关房时应把 Closed 房间状态下发给在座客户端（客户端据此回大厅）");
            Assert.AreEqual(0, rig.Lobby.RoomCount, "关房后不应残留房间");

            // 重新建一个房间，验证完整 Stop() 的接线：经 ILobbyShutdown 关闭全部房间
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Lobby.RoomCount == 1), "房主应能再建一个房间");
            rig.Host.Stop();
            Assert.AreEqual(0, rig.Lobby.RoomCount, "ServerHost.Stop() 应关闭全部房间（经 ILobbyShutdown）");
        }

        /// <summary>【H1】建局中途抛异常 → 房间退回 `Waiting`（绝不卡在 `Starting`）、取消双方准备、不残留对局宿主。</summary>
        public void TestStartAbortRollsBack()
        {
            using var rig = StartRig(_ => new ThrowingMatchHost());
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);
            PrepareMatch(rig, out string roomId, expectInMatch: false);

            Assert.IsTrue(Pump(rig, 6000, () => rig.NoticesH1.Exists(t => t != null && t.Contains("建局失败"))),
                "建局失败应通知玩家（可读原因）");
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.Phase == RoomPhase.Waiting),
                $"建局失败后应退回 Waiting（实际 {rig.Last1?.Phase}）");
            Assert.IsNull(rig.Lobby.GetRoom(roomId)?.Match, "失败后不应残留对局宿主");
            Assert.IsFalse(rig.Last1.SeatState(1).Ready, "失败后应取消准备");
            Assert.IsFalse(rig.Last1.SeatState(2).Ready, "失败后应取消双方准备");
            Assert.IsTrue(rig.Last1.SeatState(1).DeckValid, "卡组应保留（无需重选）");
        }

        /// <summary>【M4】决策回包必须由该请求对应的座位提交（对手代答/取消应被拒且不影响等待中的请求）。</summary>
        public void TestChoiceResultSeatGuard()
        {
            var transport = new LoopbackTransport();
            transport.Start();
            transport.RegisterSession("p1", _ => { });
            transport.RegisterSession("p2", _ => { });
            var gateway = new NetworkInputGateway(transport, seat => "p" + seat);

            var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTarget };
            var task = gateway.RequestChoice(1, req);
            Assert.IsNotNull(req.RequestId, "网关应回填 RequestId（用于关联回包）");

            string json = NetEnvelope.Wrap(NetEnvelope.Types.ChoiceResult,
                ChoiceSerializer.SerializeResult(new ChoiceResult { RequestId = req.RequestId, Cancelled = true }));

            Assert.IsTrue(gateway.TryHandleResult(json, 2), "越权回包应被受理但拒绝执行（不向上层报未处理）");
            Assert.IsFalse(task.IsCompleted, "座位2 提交的决策回包不应完成座位1 的等待");
            Assert.IsTrue(gateway.TryHandleResult(json, 1), "座位1 的合法回包应被处理");
            Assert.IsTrue(task.IsCompleted, "座位1 的合法回包应完成等待");
        }

        /// <summary>【M7】空闲会话回收：只回收"不在任何房间"的空闲连接，房间内的玩家不受影响。</summary>
        public void TestIdleSessionRecycle()
        {
            var cfg = new ServerConfig { Port = Port, MaxConnections = 16, MaxRooms = 4, SessionIdleTimeoutSeconds = 1 };
            using var rig = StartRig(null, cfg);
            Pump(rig, 4000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1 != null), "房主应建房成功（此后房主在房间里）");

            Thread.Sleep(1300);   // 双方都沉默超过 1s
            // 判据放在**服务端效果**上：回收是"断开连接"，而断开前那条通知在回环测试里同样受传输尾部影响
            // （客户端在 Tick 内没有轮询机会），因此这里断言"不在房间的空闲会话被回收、房间内的不受影响"。
            Assert.IsTrue(Pump(rig, 6000, () => !rig.Host.IsConnected(rig.Guest2.MySessionId)),
                "不在房间里的空闲会话应被回收（断开）");
            Assert.IsTrue(rig.Host.IsConnected(rig.Host1.MySessionId), "房间内的会话不应被空闲回收");
            Assert.IsNotNull(rig.Lobby.GetRoom(rig.Last1.RoomId), "房主所在房间应仍在");
        }

        // ==================== 掉线重连（2026-11-05） ====================

        /// <summary>昵称解析：`主体#后缀` 只影响身份，不影响显示。</summary>
        public void TestNicknameParsing()
        {
            Nickname.Split("player#1248", out string d1, out string s1);
            Assert.AreEqual("player", d1, "主体");
            Assert.AreEqual("1248", s1, "后缀");

            Nickname.Split("player", out string d2, out string s2);
            Assert.AreEqual("player", d2, "无后缀：整体是主体");
            Assert.AreEqual("", s2, "无后缀：后缀为空");

            Nickname.Split("a#b#c", out string d3, out string s3);
            Assert.AreEqual("a#b", d3, "以最后一个 # 为界");
            Assert.AreEqual("c", s3, "最后一段是后缀");

            Assert.AreEqual("player", Nickname.DisplayOf("player#1248"), "显示名不含后缀");
            Assert.AreEqual("玩家甲", Nickname.DisplayOf("玩家甲"), "中文昵称不受影响");

            Assert.IsTrue(Nickname.SameIdentity("player#1248", "player#1248"), "完全一致才算同一身份");
            Assert.IsFalse(Nickname.SameIdentity("player#1248", "player#1249"), "后缀不同不是同一身份");
            Assert.IsFalse(Nickname.SameIdentity("Player#1248", "player#1248"), "大小写不同不算一致");

            Assert.IsTrue(Nickname.IsValid("player#1248", 16), "合法昵称");
            Assert.IsFalse(Nickname.IsValid("", 16), "空昵称非法");
            Assert.IsFalse(Nickname.IsValid("player#1248extra", 12), "超长非法");
        }

        /// <summary>行动权计时器：不累计、只在计时中才被行动重置、到点只报一次、调度阶段双人并行。</summary>
        public void TestActionClockSemantics()
        {
            var clock = new ActionClock(60000);
            clock.Reset(1, 1000);
            Assert.AreEqual(60000, clock.RemainingMs(1, 1000), "刚获得行动权：满时限");
            Assert.AreEqual(-1, clock.RemainingMs(2, 1000), "对方没有在计时");

            // 「不累计」：行动后重置为满时限，而不是"剩余 + 满时限"
            clock.MarkAction(1, 31000);
            Assert.AreEqual(60000, clock.RemainingMs(1, 31000), "行动后重置为满时限（不累计）");

            // 未在计时的座位不会因为"发了条消息"而被开启计时
            clock.MarkAction(2, 31000);
            Assert.IsFalse(clock.IsTiming(2), "未计时的座位不应被行动打点开启计时");

            Assert.AreEqual(0, clock.CheckExpired(50000), "未到点不判");
            Assert.AreEqual(1, clock.CheckExpired(91000), "到点判该座位");
            Assert.AreEqual(0, clock.CheckExpired(91000), "同一条不会被重复判负");

            // 开局调度：双方并行计时，谁上报谁停表
            clock.Reset(1, 0);
            clock.Reset(2, 0);
            Assert.IsTrue(clock.IsTiming(1) && clock.IsTiming(2), "调度阶段双方并行计时");
            clock.ClearSeat(2);
            Assert.IsFalse(clock.IsTiming(2), "上报后该座位停表");
            Assert.IsTrue(clock.IsTiming(1), "未上报的一方继续计时");
        }

        /// <summary>
        /// 加入准入 + 座位保留 + 同名重连（端到端）。
        /// 覆盖需求 4/5：开局后陌生人一律拒绝、两人在线报「两名在线玩家」、
        /// 掉线不判负且座位保留、同名新会话能接回原座位并收到整局快照。
        /// </summary>
        public void TestReconnectAdmission()
        {
            using var rig = StartRig();
            PrepareMatch(rig, out string roomId);
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "前置：应已进入对局");

            // ① 两人都在线 → 陌生人加入被拒（TwoPlayersOnline）
            var stranger = ClientSession.Connect("127.0.0.1", Port, "陌生人丙");
            rig.Extra.Add(stranger);
            stranger.OnLobbyResponse += r => rig.ResExtra.Add(r);
            Assert.IsTrue(Pump(rig, 4000, () => stranger.MySessionId != null), "陌生人应完成登录");

            stranger.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => LastFail(rig.ResExtra) != null), "陌生人加入应被拒");
            Assert.AreEqual(LobbyErrorCode.TwoPlayersOnline, LastFail(rig.ResExtra).ErrorCode,
                "两人都在线时加入应报「房间内已有两名在线玩家」");

            // ② 座位2 掉线 → 不判负、座位保留
            rig.Lobby.OnSessionLeft(rig.Guest2.MySessionId);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(2)?.Connected == false),
                "掉线后座位应标记为离线");
            Assert.IsNotNull(rig.Last1.SeatState(2).PlayerName, "掉线后座位必须保留（等同名玩家重连）");
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1.Phase, "掉线不应结束对局（判负只由行动权 3 分钟超时触发）");

            // ③ 陌生人换不掉线座位 → 名字对不上（ReconnectNameMismatch）
            int mark = rig.ResExtra.Count;
            stranger.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResExtra.Count > mark), "应收到应答");
            Assert.AreEqual(LobbyErrorCode.ReconnectNameMismatch, LastFail(rig.ResExtra).ErrorCode,
                "对局已开始且昵称不符时应报「只有原玩家可以重连」");

            // ④ 同名新会话 → 接回座位2，并补发整局快照
            var back = ClientSession.Connect("127.0.0.1", Port, "玩家乙");
            rig.Extra.Add(back);
            back.OnLobbyResponse += r => rig.ResExtra.Add(r);
            int snaps = 0;
            back.OnMatchEnvelope += (t, _) => { if (t == "snap") snaps++; };

            Assert.IsTrue(Pump(rig, 4000, () => back.MySessionId != null), "同名会话应完成登录");
            back.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 4000, () => back.MySeat == 2), $"同名会话应重连回座位2（实际 {back.MySeat}）");
            Assert.IsTrue(Pump(rig, 3000, () => snaps > 0), "重连后应补发整局快照（战场从零重建）");
            Assert.AreEqual(RoomPhase.InMatch, back.CurrentRoom?.Phase, "重连后应看到对局进行中");
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(2)?.Connected == true),
                "对手侧应看到座位2 重新上线");
        }

        /// <summary>
        /// 【行动权超时】3 分钟未行动 → 判负并结束对局（端到端，时限压到 1 秒）。
        /// 覆盖"计时器真的被房间层驱动"这一整条链路：
        /// `LobbyServer.Tick` → `IRoomMatchHost.Tick` → `ActionClock.CheckExpired` → `ForfeitSeat` → `OnGameOver` → 房间 Finished。
        /// </summary>
        public void TestActionTimeoutForfeit()
        {
            using var rig = StartRig(null, new ServerConfig { ActionTimeoutSeconds = 1 });
            PrepareMatch(rig, out string roomId);
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "前置：应已进入对局（此时开局调度双方各 1 秒）");

            Assert.IsTrue(Pump(rig, 8000, () => rig.Last1?.Phase == RoomPhase.Finished),
                $"有行动权的一方超时未行动应判负并结束对局（实际 {rig.Last1?.Phase}）");
            Assert.IsTrue(rig.Last1?.MatchSummary != null, "结束时应有结果摘要");
            Assert.IsNotNull(rig.Lobby.GetRoom(roomId), "房间不应被销毁（等结果展示结束自动复用）");
        }

        /// <summary>
        /// 【时钟订阅制】没订阅的座位**一条 `action_clock` 都不该收到**；订阅后才会每秒收到。
        ///
        /// 为什么必须有它：时钟最初是无条件下发的，结果在同进程的 `SmartBotMatchTests` 里把机器人搞坏
        /// （每秒两条额外信封 ⇒ 机器人不再出牌，全量回归红）。改成订阅制后这条用例就是守门员：
        ///   · 未订阅 → 0 条（机器人/无 UI 客户端零干扰、零带宽）；
        ///   · 订阅一次 → 有（战场页进度条靠它）；且只发给订阅的那个座位。
        /// </summary>
        public void TestActionClockSubscriptionGating()
        {
            using var rig = StartRig();
            PrepareMatch(rig, out _);
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "前置：应已进入对局（开局调度双方各在计时）");

            int clocks1 = 0, clocks2 = 0;
            rig.Host1.OnActionClock += _ => clocks1++;
            rig.Guest2.OnActionClock += _ => clocks2++;

            // ① 谁都没订阅：一条也不发
            Pump(rig, 3000, () => false);
            Assert.AreEqual(0, clocks1, "未订阅的座位不应收到时钟（否则机器人会被每秒信封干扰）");
            Assert.AreEqual(0, clocks2, "未订阅的座位不应收到时钟");

            // ② 只让座位1 订阅 → 座位1 收到，座位2 仍然 0
            rig.Host1.SendMatchIntent(PlayerIntent.Kind.ClockSync);
            Assert.IsTrue(Pump(rig, 5000, () => clocks1 > 0),
                $"订阅后座位1 应开始收到时钟（实际 {clocks1}）");
            Assert.AreEqual(0, clocks2, "未订阅的座位2 不应因为对方订阅而收到时钟");
        }

        /// <summary>
        /// 【实时昵称 · 2026-11-06】大厅内改名**即刻生效**，不必再点一次「连接服务器」（需求①）。
        ///
        /// 三条边界同时守住：
        ///   · 非法昵称 → `NameInvalid`，且**不**改动已生效身份（否则后续加入/重连都是坏名字）；
        ///   · 房间内改名 → `PhaseMismatch`：昵称是重连身份（`Nickname.SameIdentity` 逐字符比对），
        ///     进房后漂移会让掉线者永远接不回原座位；
        ///   · 建房/列表下发只用主体（`#后缀` 不出现在任何显示名里）。
        /// </summary>
        public void TestLiveNameUpdate()
        {
            using var rig = StartRig();
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Guest2.MySessionId != null);

            // ① 非法昵称 → 拒绝，身份不变
            int n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.UpdateName, PlayerName = "" });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0), "改名应收到应答");
            Assert.AreEqual(LobbyErrorCode.NameInvalid, rig.ResH1[rig.ResH1.Count - 1].ErrorCode,
                "空昵称应报 NameInvalid");
            Assert.AreEqual("房主甲", rig.Host.GetSession(rig.Host1.MySessionId)?.PlayerName,
                "被拒后会话身份不应变化");

            // ② 合法改名 → 服务端会话身份立即更新（这一步就是"不用点连接"的本质）
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.UpdateName, PlayerName = "新名字#9527" });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0 && rig.ResH1[rig.ResH1.Count - 1].Ok),
                "合法改名应成功");
            Assert.AreEqual("新名字#9527", rig.Host.GetSession(rig.Host1.MySessionId)?.PlayerName,
                "服务端会话昵称应已更新（保存完整昵称，含后缀）");

            // ③ 随后建房用新身份；列表里的房主名只带主体
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.RoomId != null), "改名后建房应成功");
            string roomId = rig.Last1.RoomId;

            int n1 = rig.ResH2.Count;
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH2.Count > n1), "应收到房间列表");
            var brief = rig.ResH2[rig.ResH2.Count - 1].RoomList?.Rooms.Find(r => r.RoomId == roomId);
            Assert.IsNotNull(brief, "列表应包含刚建的房间");
            Assert.AreEqual("新名字（座位1）", brief.HostDisplayName, "房主显示名应取改名后的主体（不含 #后缀）");

            // ④ 房间内改名 → 拒绝（昵称在房里锁定）
            n0 = rig.ResH1.Count;
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.UpdateName, PlayerName = "房间里乱改" });
            Assert.IsTrue(Pump(rig, 3000, () => rig.ResH1.Count > n0), "房间内改名应收到应答");
            var res = rig.ResH1[rig.ResH1.Count - 1];
            Assert.IsFalse(res.Ok, "房间内改名应被拒绝");
            Assert.AreEqual(LobbyErrorCode.PhaseMismatch, res.ErrorCode, "房间内改名应报 PhaseMismatch");
            Assert.AreEqual("新名字#9527", rig.Host.GetSession(rig.Host1.MySessionId)?.PlayerName,
                "被拒后身份不应变化（否则重连匹配会漂移）");

            // ⑤ 客户端侧契约：输入框变化即上行；点「加入」前先同步（否则仍用连接时的旧名字判准入）
            string lobby = ReadSource("res://Script/UI/Online/LobbyOl.cs");
            Assert.IsNotNull(lobby, "应能读到 LobbyOl.cs");
            Assert.IsTrue(lobby.Contains("_nameInput.TextChanged += OnNameInputChanged;", StringComparison.Ordinal),
                "昵称输入框必须订阅 TextChanged（实时生效）");
            int iJoin = lobby.IndexOf("private void RequestJoin(string roomId)", StringComparison.Ordinal);
            int iFlush = iJoin < 0 ? -1 : lobby.IndexOf("FlushNameNow();", iJoin, StringComparison.Ordinal);
            Assert.IsTrue(iFlush > iJoin, "点「加入」前必须先同步昵称");
        }

        /// <summary>
        /// 【赛后清座 · 2026-11-06】对方掉线 + 我方投降 → 结果展示结束后回到房间，掉线玩家的座位**已被踢掉**（需求②）。
        ///
        /// 两步契约缺一不可：
        ///   · `Finished` 期间座位仍然保留 —— 投降方要能看完获胜横幅，不能刚结束就被切回房间页；
        ///   · 结果展示结束、真正回到房间（`Waiting`）时座位**已清** —— 否则「1 在线 + 1 掉线保留座」
        ///     会让房间恒为 2 人不可加入，留下的人永远开不了下一局。
        /// 顺带验证被清座者回来点「加入」按普通加入处理（未开局 ⇒ 空位优先）。
        /// </summary>
        public void TestDropOfflineSeatAfterMatch()
        {
            // 结果展示压到 1 秒：本用例只关心"展示结束那一刻发生了什么"
            using var rig = StartRig(null, new ServerConfig { MatchResultDisplaySeconds = 1 });
            PrepareMatch(rig, out string roomId);
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "前置：应已进入对局");

            // 座位2 掉线：座位保留、对局继续（不判负）
            rig.Lobby.OnSessionLeft(rig.Guest2.MySessionId);
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(2)?.Connected == false),
                "对手掉线后座位应保留为离线");
            Assert.AreEqual(RoomPhase.InMatch, rig.Last1?.Phase, "掉线不应结束对局");

            // 座位1（房主）投降 → 对局结束
            rig.Host1.SendMatchIntent(PlayerIntent.Kind.Concede);
            Assert.IsTrue(Pump(rig, 8000, () => rig.Last1?.Phase == RoomPhase.Finished),
                $"投降后对局应结束（实际 {rig.Last1?.Phase}）");
            Assert.IsNotNull(rig.Last1.SeatState(2)?.PlayerName,
                "结果展示期间掉线座位**不能**清掉（投降方要能看完结果）");

            // 结果展示结束 → 自动回房：掉线座位被清，留下的一方仍在位
            Assert.IsTrue(Pump(rig, 8000, () => rig.Last1?.Phase == RoomPhase.Waiting),
                $"展示结束后应自动回到 Waiting（实际 {rig.Last1?.Phase}）");
            Assert.IsNull(rig.Last1.SeatState(2)?.PlayerName, "回到房间时掉线玩家的座位应已被踢掉");
            Assert.IsNotNull(rig.Last1.SeatState(1)?.PlayerName, "留下的一方应仍在座");
            Assert.IsNotNull(rig.Lobby.GetRoom(roomId), "房间不应被销毁（留下的人要能开下一局）");

            // 被清座者回来点「加入」：房间未开局 ⇒ 空位优先，按普通加入坐回
            rig.Guest2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Last2?.SeatState(2)?.PlayerName != null),
                "被清座者回来按普通加入应能坐上空位");
        }

        /// <summary>
        /// 【重连决策请求不被吞】结构契约 + 语义契约。
        ///
        /// 为什么必须有它：重连时服务端的发送顺序是 `lobby_res(RoomState)` → `SNAP:` → 重发的决策请求，
        /// 而战场页要等场景切换才挂载。旧逻辑"无 UI 订阅就自动回一条 Cancelled"会**替玩家取消这次选择**
        /// —— 症状是重连回来战场空着、轮到自己出牌却直接跳过（服务端侧看起来一切正常，极难排查）。
        /// 三处必须同时在位：
        ///   ① `ClientMatchView` 无订阅者时**扣留**（而不是立即取消）；
        ///   ② `ArenaOl` 在**首帧快照补帧之后**重放；
        ///   ③ `ClientSession` 只在"重连进进行中的对局"才开启扣留（其余路径保持旧的取消兜底，否则没人听的场景会卡到超时）。
        /// </summary>
        public void TestReconnectChoiceHoldContract()
        {
            string view = ReadSource("res://Script/Net/Godot/ClientMatchView.cs");
            Assert.IsNotNull(view, "应能读到 ClientMatchView.cs");
            Assert.IsTrue(view.Contains("_heldChoice = req;", StringComparison.Ordinal),
                "无决策 UI 订阅时必须扣留请求（_heldChoice = req），不能立刻回取消");
            Assert.IsTrue(view.Contains("public void ReplayHeldChoiceRequest()", StringComparison.Ordinal),
                "ClientMatchView 必须提供重放入口");
            Assert.IsTrue(view.Contains("public bool HoldChoiceWithoutListener { get; set; }", StringComparison.Ordinal),
                "扣留必须是可选开关（默认关闭，保住机器人/裸会话的取消兜底）");

            string arena = ReadSource("res://Script/UI/ArenaOl.cs");
            Assert.IsNotNull(arena, "应能读到 ArenaOl.cs");
            int iSnap = arena.IndexOf("OnSnapshotReceived(client.LastSnapshot);", StringComparison.Ordinal);
            int iReplay = arena.IndexOf("client.ReplayHeldChoiceRequest();", StringComparison.Ordinal);
            Assert.IsTrue(iSnap >= 0, "ArenaOl 必须有晚订阅补帧");
            Assert.IsTrue(iReplay > iSnap, "重放扣留请求必须排在首帧补帧之后（否则决策窗开在空战场上）");

            string session = ReadSource("res://Script/Net/Godot/ClientSession.cs");
            Assert.IsNotNull(session, "应能读到 ClientSession.cs");
            Assert.IsTrue(session.Contains("bool rejoiningRunningMatch = CurrentRoom == null && res.RoomState.Phase == RoomPhase.InMatch;",
                    StringComparison.Ordinal),
                "只有「重连进进行中的对局」才开启扣留");
            Assert.IsTrue(session.Contains("if (rejoiningRunningMatch) HoldChoiceWithoutListener = true;", StringComparison.Ordinal),
                "扣留开关必须由重连判定驱动");
        }

        /// <summary>读工程内源码文本（结构契约用；路径相对 `res://`）。</summary>
        private static string ReadSource(string resPath)
        {
            string rel = resPath.StartsWith("res://", StringComparison.Ordinal) ? resPath.Substring(6) : resPath;
            string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), rel)
                .Replace('/', System.IO.Path.DirectorySeparatorChar);
            return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;
        }

        /// <summary>取列表里最后一条失败应答（没有则 null）。</summary>
        private static LobbyResponse LastFail(List<LobbyResponse> list)        {
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && !list[i].Ok) return list[i];
            return null;
        }

        /// <summary>H1 用：`StartServing` 必抛异常的假对局宿主（模拟"建局装配中途失败"）。</summary>
        private sealed class ThrowingMatchHost : IRoomMatchHost
        {
            public void StartServing() => throw new InvalidOperationException("流程自检：模拟建局装配异常");
            public void StopServing() { }
            // 本桩在 StartServing 即抛异常，房间层会走 AbortStart 回退，永远不会走到第0回合调度
            public void StartMulligan() => throw new InvalidOperationException("流程自检：模拟进入调度异常");
            public void BindSeat(int seat, string sessionId) { }
            public void UnbindSession(string sessionId) { }
            public int SeatOfSession(string sessionId) => 0;
            public string SessionOfSeat(int seat) => null;
            public bool HandleMessage(string sessionId, string envelopeType, string payload) => false;
            public void PushSnapshot() { }
            public void PushSnapshotToSeat(int seat) { }
            public void ResendPendingChoices(int seat) { }
            public void Tick(long nowMs) { }
            public void ForfeitSeat(int seat, string reason) { }
            public bool IsOver => false;
            public int WinnerSeat => 0;
            public Action<int> OnGameOver { get; set; }
        }
    }
}
