using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    /// <summary>
    /// 【加入 BOT · 2026-11-09】联机房间的"电脑座位"验收。
    ///
    /// 覆盖用户当天提的三条口径：
    ///   ① 联机房间页与单机房间页同款双座位布局，但**和玩家对战看不到对手卡组**（D7 不放宽）；
    ///   ② 房主可加 BOT，BOT 在房内时**房主能看到/能替它选卡组**（`JoinAsBot` → `RoomSeat.IsBot` → `ForViewer`）；
    ///   ③ BOT 占一个位、可被踢；**只剩 BOT 时房间解散**（`RoomSession.HumanCount`），房主身份不转给 BOT。
    ///
    /// 前四条起真实 WebSocket 服务端 + 真实客户端会话（与 `LobbyFlowTests` 同一套脚手架口径），
    /// 后几条是纯数据/场景/源码契约，用来锁住"以后有人重构时别悄悄改回去"。
    /// </summary>
    public class OnlineBotRoomTests : TestRunner
    {
        /// <summary>独立端口：避开 `LobbyFlowTests` 的 18995 与线上默认 18950。</summary>
        private const ushort Port = 18996;
        /// <summary>同一进程内并行跑第二个 rig 时用的端口（WebSocket 监听不能同端口双绑）。</summary>
        private const ushort PortB = 18997;

        // ==================== 脚手架 ====================

        private sealed class Rig : IDisposable
        {
            public INetTransport Transport;
            public ServerHost Host;
            public LobbyServer Lobby;
            public ServerMatchFactory Factory;
            public ClientSession Host1;
            public ClientSession Bot2;

            public readonly List<RoomState> StateH1 = new List<RoomState>();
            public readonly List<RoomState> StateBot = new List<RoomState>();
            public readonly List<LobbyResponse> ResH1 = new List<LobbyResponse>();
            public readonly List<LobbyResponse> ResBot = new List<LobbyResponse>();
            public readonly List<string> NoticesBot = new List<string>();

            public RoomState Last1 => StateH1.Count == 0 ? null : StateH1[StateH1.Count - 1];
            public RoomState LastBot => StateBot.Count == 0 ? null : StateBot[StateBot.Count - 1];

            public void Dispose()
            {
                Host1?.Dispose();
                Bot2?.Dispose();
                Host?.Stop();
            }
        }

        private static Rig StartRig(ushort port = Port)
        {
            var rig = new Rig();
            var cfg = new ServerConfig { Port = port, MaxConnections = 16, MaxRooms = 4, Verbose = false };
            cfg.Port = port;
            rig.Transport = new GodotWebSocketTransport(EnetRole.Server) { Port = port };
            rig.Factory = new ServerMatchFactory(null, rig.Transport);
            rig.Lobby = new LobbyServer(cfg, new GameDeckValidator(), room => rig.Factory.Create(room))
            {
                LogHook = _ => { },
            };
            rig.Lobby.OnRoomClosed = room => rig.Factory.Destroy(room);
            rig.Lobby.OnMatchAssemblyReleased = room => rig.Factory.Destroy(room);
            rig.Host = new ServerHost(rig.Transport, cfg, rig.Lobby, rig.Lobby) { LogHook = _ => { } };
            rig.Lobby.Host = rig.Host;
            rig.Host.Start();

            rig.Host1 = ClientSession.Connect("127.0.0.1", port, "房主甲");
            rig.Host1.OnLobbyResponse += r => rig.ResH1.Add(r);
            rig.Host1.OnRoomState += s => rig.StateH1.Add(s);

            rig.Bot2 = ClientSession.Connect("127.0.0.1", port, "BOT#0001");
            rig.Bot2.HoldChoiceWithoutListener = false;   // 与 OnlineBotSeat 同口径：机器人不扣留决策请求
            rig.Bot2.OnLobbyResponse += r => rig.ResBot.Add(r);
            rig.Bot2.OnRoomState += s => rig.StateBot.Add(s);
            rig.Bot2.OnNotice += n => rig.NoticesBot.Add(n.Text);

            Pump(rig, 4000, () => rig.Host1.IsConnected && rig.Bot2.IsConnected);
            Pump(rig, 3000, () => rig.Host1.MySessionId != null && rig.Bot2.MySessionId != null);
            return rig;
        }

        private static bool Pump(Rig rig, int timeoutMs, Func<bool> until)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                rig.Host.Poll();
                rig.Lobby.Tick(0.05);
                rig.Host1?.Poll();
                rig.Bot2?.Poll();
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        /// <summary>建房（房主就座 1）并让 BOT 以 `JoinAsBot` 入座 2。</summary>
        private static string CreateRoomWithBot(Rig rig)
        {
            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(1)?.PlayerName != null), "房主应建房成功");
            string roomId = rig.Last1.RoomId;

            rig.Bot2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId, JoinAsBot = true });
            Assert.IsTrue(Pump(rig, 3000, () => rig.Last1?.SeatState(2)?.PlayerName != null), "BOT 应入座 2");
            return roomId;
        }

        private static string DefaultDeckJson()
        {
            var deck = DeckListLoader.Load("res://Decks/default_deck.json");
            return deck == null ? null : DeckListLoader.ToJsonText(deck);
        }

        // ==================== ① BOT 入座即被标记，且不算"房里还有人" ====================

        public void TestBotJoinIsMarkedAndNotCountedAsHuman()
        {
            using var rig = StartRig();
            string roomId = CreateRoomWithBot(rig);

            var seat2 = rig.Last1.SeatState(2);
            Assert.IsNotNull(seat2, "房主视角应看得到座位 2");
            Assert.IsTrue(seat2.IsBot, "以 `JoinAsBot` 入座的座位必须下发 `IsBot=true`（UI 靠它显示「电脑」并交还卡组下拉框）");
            Assert.IsFalse(rig.Last1.SeatState(1).IsBot, "正常入座的房主不能被标成 BOT");

            var room = rig.Lobby.GetRoom(roomId);
            Assert.IsNotNull(room, "房应存在");
            Assert.AreEqual(2, room.OccupiedCount, "BOT 占一个位置（开局/满员判定要把它算进去）");
            Assert.AreEqual(1, room.HumanCount, "BOT 不能算真人（房间是否该解散看它）");

            // BOT 自己视角：看不到房主的卡组（D7 对 BOT 同样生效，虽然它不会有 UI）
            Assert.IsNotNull(rig.LastBot, "BOT 应收到自己的房间状态");
            Assert.IsFalse(rig.LastBot.SeatState(1).HasDeck, "BOT 视角不应看到房主的卡组");
        }

        // ==================== ② 房主可见 BOT 卡组；真人对手仍然不可见 ====================

        public void TestHostSeesBotDeck()
        {
            using var rig = StartRig();
            string roomId = CreateRoomWithBot(rig);

            // 房主替 BOT 提交卡组（就是 `OnlineBotSeat.SubmitDeck` 的动作：走 BOT 自己那条会话）
            rig.Bot2.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = "电脑卡组",
                DeckJson = DefaultDeckJson(),
            });
            Assert.IsTrue(Pump(rig, 4000, () => rig.Last1?.SeatState(2)?.HasDeck == true),
                "BOT 提交卡组后，房主视角应看得到它已提交（ForViewer 的房主例外）");
            Assert.AreEqual("电脑卡组", rig.Last1.SeatState(2).DeckName, "房主应看得到 BOT 的卡组名");
            Assert.IsTrue(rig.Last1.SeatState(2).DeckCardCount > 0, "房主应看得到 BOT 的卡组张数");
            Assert.IsTrue(rig.Last1.SeatState(2).DeckValid, "BOT 卡组应通过服务端校验");
        }

        /// <summary>反例：真人对手的卡组对房主**一律不可见**（D7 不能被这次改动放宽）。</summary>
        public void TestHumanOpponentDeckStaysHidden()
        {
            using var rig2 = StartRig2(out var guest);
            rig2.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump2(rig2, guest, 3000, () => rig2.Last1?.SeatState(1)?.PlayerName != null), "房主建房");
            guest.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig2.Last1.RoomId });
            Assert.IsTrue(Pump2(rig2, guest, 3000, () => rig2.Last1?.SeatState(2)?.PlayerName != null), "真人入座");
            guest.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = "真人卡组",
                DeckJson = DefaultDeckJson(),
            });
            Assert.IsTrue(Pump2(rig2, guest, 4000, () => rig2.Last1?.SeatState(2)?.DeckValid == true), "真人卡组应校验通过");
            var opp = rig2.Last1.SeatState(2);
            Assert.IsFalse(opp.HasDeck, "真人对手的 HasDeck 必须对房主裁掉");
            Assert.IsNull(opp.DeckName, "真人对手的卡组名必须为 null（需求：和玩家对战不能看到对手选择的卡组）");
            Assert.AreEqual(0, opp.DeckCardCount, "真人对手的卡组张数必须为 0");
            Assert.IsFalse(opp.IsBot, "真人对手不能被标成 BOT");
            guest.Dispose();
        }

        private sealed class Rig2 : IDisposable
        {
            public ServerHost Host;
            public LobbyServer Lobby;
            public ServerMatchFactory Factory;
            public ClientSession Host1;
            public readonly List<RoomState> StateH1 = new List<RoomState>();
            public RoomState Last1 => StateH1.Count == 0 ? null : StateH1[StateH1.Count - 1];
            public void Dispose() { Host1?.Dispose(); Host?.Stop(); }
        }

        private static Rig2 StartRig2(out ClientSession guest, ushort port = PortB)
        {
            var rig = new Rig2();
            var cfg = new ServerConfig { Port = port, MaxConnections = 16, MaxRooms = 4, Verbose = false };
            cfg.Port = port;
            var transport = new GodotWebSocketTransport(EnetRole.Server) { Port = port };
            rig.Factory = new ServerMatchFactory(null, transport);
            rig.Lobby = new LobbyServer(cfg, new GameDeckValidator(), room => rig.Factory.Create(room)) { LogHook = _ => { } };
            rig.Lobby.OnRoomClosed = room => rig.Factory.Destroy(room);
            rig.Lobby.OnMatchAssemblyReleased = room => rig.Factory.Destroy(room);
            rig.Host = new ServerHost(transport, cfg, rig.Lobby, rig.Lobby) { LogHook = _ => { } };
            rig.Lobby.Host = rig.Host;
            rig.Host.Start();

            rig.Host1 = ClientSession.Connect("127.0.0.1", port, "房主丙");
            rig.Host1.OnRoomState += s => rig.StateH1.Add(s);
            guest = ClientSession.Connect("127.0.0.1", port, "玩家丁");
            var g = guest;   // `out` 参数不能被 lambda 捕获，先落到局部变量

            Pump2(rig, g, 4000, () => rig.Host1.IsConnected && g.IsConnected);
            Pump2(rig, g, 3000, () => rig.Host1.MySessionId != null && g.MySessionId != null);
            return rig;
        }

        private static bool Pump2(Rig2 rig, ClientSession guest, int timeoutMs, Func<bool> until)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                rig.Host.Poll();
                rig.Lobby.Tick(0.05);
                rig.Host1?.Poll();
                guest?.Poll();
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        // ==================== ③ 只剩 BOT ⇒ 房间解散；踢 BOT ⇒ 座位释放 ====================

        public void TestRoomClosesWhenOnlyBotRemains()
        {
            using var rig = StartRig();
            string roomId = CreateRoomWithBot(rig);
            Assert.IsNotNull(rig.Lobby.GetRoom(roomId), "房间应存在");

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            Assert.IsTrue(Pump(rig, 5000, () => rig.Lobby.GetRoom(roomId) == null),
                "房主离开后房里只剩 BOT ⇒ 房间必须解散（否则大厅里挂一间永远开不起来的房）");
            Assert.AreEqual(0, rig.Lobby.RoomCount, "房间数应归零");
        }

        public void TestKickBotFreesSeat()
        {
            using var rig = StartRig();
            string roomId = CreateRoomWithBot(rig);

            rig.Host1.Send(new LobbyRequest { Kind = LobbyRequestKind.Kick, TargetSeat = 2 });
            Assert.IsTrue(Pump(rig, 4000,
                () => rig.Last1?.SeatState(2)?.PlayerName == null), "踢出后座位 2 应清空");
            Assert.IsFalse(rig.Last1.SeatState(2).IsBot, "清空的座位不能残留 BOT 标记");
            Assert.IsTrue(rig.NoticesBot.Count > 0, "被踢的 BOT 会话应收到服务端通知（它据此释放自己那条连接）");

            var room = rig.Lobby.GetRoom(roomId);
            Assert.IsNotNull(room, "房主还在，房间不应被销毁");
            Assert.AreEqual(1, room.OccupiedCount, "踢掉 BOT 后只剩房主");
            Assert.AreEqual(1, room.HostSeat, "房主仍是座位 1");
        }

        // ==================== ④ 纯数据：HumanCount / 房主不转给 BOT / ClearSeat 清标记 ====================

        public void TestHumanCountAndHostTransferSkipBot()
        {
            var room = new RoomSession { RoomId = "r-bot" };
            room.Seat(1).SessionId = "s-host";
            room.Seat(1).PlayerName = "房主";
            room.Seat(2).SessionId = "s-bot";
            room.Seat(2).PlayerName = "BOT#0001";
            room.Seat(2).IsBot = true;

            Assert.AreEqual(2, room.OccupiedCount, "BOT 占位（开局/满员用它）");
            Assert.AreEqual(1, room.HumanCount, "HumanCount 必须排除 BOT");

            // 房主座位空了：不能把房主转给 BOT（转过去「开始对局」永远点不了）
            room.Seat(1).SessionId = null;
            room.Seat(1).PlayerName = null;
            Assert.IsFalse(room.TransferHostIfNeeded(), "房主不应转移给 BOT");
            Assert.AreEqual(1, room.HostSeat, "房主座位号应保持不变");

            // 清座必须把 BOT 标记一起清掉（否则空位会被当成"房主的电脑"）
            room.ClearSeat(2);
            Assert.IsFalse(room.Seat(2).IsBot, "ClearSeat 必须清 IsBot");
            Assert.IsFalse(room.Seat(2).Occupied, "清座后不再占位");
            Assert.AreEqual(0, room.HumanCount, "没有任何真人 ⇒ 房间该解散");
        }

        // ==================== ⑤ UI / 接线契约 ====================

        /// <summary>联机房间页必须是"双座位面板 + 加入 BOT"的布局，且保留既有测试依赖的节点名。</summary>
        public void TestRoomSceneHasTwoSeatPanelsAndBotButton()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/RoomOl.tscn");
            Assert.IsNotNull(scene, "RoomOl.tscn 应可加载");
            var node = scene.Instantiate();
            Assert.IsNotNull(node, "RoomOl.tscn 应可实例化");

            string[] required =
            {
                "Panel/RoomLabel",
                "Panel/HintLabel",
                "Panel/Seat1Panel/Seat1TitleLabel",
                "Panel/Seat1Panel/Seat1Option",        // 与单机房间页同款：每座位一个卡组下拉框
                "Panel/Seat1Panel/Seat1StatusLabel",
                "Panel/Seat2Panel/Seat2TitleLabel",
                "Panel/Seat2Panel/Seat2Option",
                "Panel/Seat2Panel/Seat2StatusLabel",
                "Panel/AddBotButton",                  // 新增「加入 BOT」
                "Panel/ReadyButton",                   // `LobbyFlowTests` 依赖这个路径，不能改名
                "Panel/StartButton",
                "Panel/LeaveButton",
                "Panel/StatusLabel",
            };
            foreach (string path in required)
                Assert.IsNotNull(node.GetNodeOrNull(path), $"RoomOl.tscn 应包含节点 {path}");

            node.Free();
        }

        /// <summary>
        /// 源码契约：几条"改回去就会静默坏掉"的接线必须留在原位。
        /// 扫描前剔掉整行注释（`//` 开头的行）—— 否则把代码注释掉也能假绿。
        /// </summary>
        public void TestBotWiringSourceContracts()
        {
            string bot = ReadCode("res://Script/Net/Godot/OnlineBotSeat.cs");
            Assert.IsTrue(bot.Contains("JoinAsBot = true"),
                "BOT 必须以 `JoinAsBot = true` 加入房间（服务端据此打 IsBot 标记）");
            Assert.IsTrue(bot.Contains("autoLobby: false") && bot.Contains("autoPoll: false"),
                "SmartBotClient 必须用 autoLobby=false / autoPoll=false（大厅由 OnlineBotSeat 代跑、传输层不能重复 Poll）");
            Assert.IsTrue(bot.Contains("HoldChoiceWithoutListener = false"),
                "BOT 不能扣留决策请求（它没有 UI，扣住就没人答）");

            string room = ReadCode("res://Script/UI/Online/RoomOl.cs");
            Assert.IsTrue(room.Contains("OnlineBotSeat.Start("), "房间页必须真的能拉起 BOT");
            Assert.IsTrue(room.Contains("BotSeatOf("), "房间页需要识别 BOT 座位（决定谁能改它的卡组）");
            Assert.IsTrue(room.Contains("OnlineBotSeat.StopIfRunning()"),
                "离开房间/房间关闭/断线时必须收掉 BOT 会话");

            string state = ReadCode("res://Script/Net/Lobby/RoomState.cs");
            Assert.IsTrue(state.Contains("isHostViewingBot"),
                "ForViewer 必须有「房主看 BOT」这一例外；没有它房主就看不到 BOT 卡组");

            string arena = ReadCode("res://Script/UI/ArenaOl.cs");
            Assert.IsTrue(arena.Contains("_viewSeatLocked = true;"), "联机会话挂载时必须锁视角");
            Assert.IsTrue(arena.Contains("_viewSeatLocked = false;"), "本地双会话（单机测试模式）必须解锁视角");
        }

        /// <summary>读源码并**剔掉整行注释**（`Contains` 会命中注释里抄的字面量，导致假绿）。</summary>
        private static string ReadCode(string resPath)
        {
            using var f = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            while (!f.EofReached())
            {
                string line = f.GetLine();
                string trimmed = WebSafeText.TrimAscii(line ?? string.Empty);
                if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                if (trimmed.StartsWith("///", StringComparison.Ordinal)) continue;
                if (trimmed.StartsWith("*", StringComparison.Ordinal)) continue;
                if (trimmed.StartsWith("/*", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
