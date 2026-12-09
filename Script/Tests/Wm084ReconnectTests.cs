using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    /// <summary>
    /// 【WN03·WM084 对局重连】「命运无常」结算期的**逐玩家决策**在真实对局里掉线会怎样。
    ///
    /// 卡文（`WM084_mingyunwuchang.tres`）：「行动：每位玩家选择一项或多项，并各自执行：…」
    /// ⇒ 结算时引擎**逐个座位**下发 `ForceChoice`（是否执行某项）+ `SelectTarget`（该项的目标）。
    /// 这正是"作答座位断线"最容易撞上的位置：服务端 `await` 的那条请求恰好属于掉线的人。
    ///
    /// R37 裁定（2026-12-01·用户原文）：「挂起，重连补发同一请求」。四条落地含义，本套件逐条验：
    ///  ① **不代选**：掉线座位挂起，不按取消收尾；堆叠不动、原子锁不放、场上资源不改；
    ///  ② **窗口不推进**：另一位玩家在此期间**收不到**任何新请求（他不是下一个作答者）；
    ///  ③ **补发同一请求**：房间重连（`LobbyServer.ReconnectToSeat` → `BindSeat` + `PushSnapshotToSeat`
    ///     + `ResendPendingChoices`）后客户端收到的 `RequestId` 与挂起的那条**完全相同**，
    ///     候选 `OptionUids` 逐项相同（重建请求会让窗形/候选漂移，玩家看到"不是刚才那个窗"）；
    ///  ④ **重试只算一次**：同一 `RequestId` 再回一次包只会收到 `ChoiceAck.Stale`，结算收尾仍恰好一次。
    ///
    /// 【席＝询问顺序，不是座位号】`RunEachPlayerItemsAsync` 按 `ResolvePlayerSide` 的顺序逐座位问，
    /// 而那个顺序随**先手**变化（本局先手由 RNG 决定）⇒ 用例里"第一席"＝**先被提问的一方**、
    /// "第二席"＝后问的一方，运行时由"哪条会话先收到请求"判定（<see cref="WaitFirstAskedSeat"/>）。
    /// 把它写死成座位 1 会让用例在半数随机种子下变成另一个场景（首版就红在这里）。
    ///
    /// 为什么另起一个套件而不是塞进 `LobbyFlowTests`：那套件是"大厅/房间流程自检"，本套件是
    /// **卡牌结算 + 断线**的组合验收面；装配同源（真实 WebSocket 服务端 + 两条真实 `ClientSession`），
    /// 但用例意图不同。也刻意**不**复用它的私有脚手架（"自包含，避免改绿文件"，与
    /// `GuiInputSmokeTests` 同一条纪律）。
    ///
    /// ⚠ 本套件的客户端是**裸会话**（没有战场页），但每条会话都订阅了
    /// `ClientMatchView.OnClientChoiceRequest`（见 `SeatDriver`）——等价于"玩家本人的窗口开着、
    /// 还没作答"：`ClientMatchView` 只要看到有订阅者就不再走"无 UI 自动兜底/扣留"分支，
    /// 请求会被原样交给用例 ⇒ 由本用例**一条一条手动回包**，才能精确控制"谁、在哪一瞬、答了哪一条"。
    /// （重连补发那条另有 `HoldChoiceWithoutListener` 兜底，本套件不依赖它，其结构契约由
    /// `LobbyFlowTests.TestReconnectChoiceHoldContract` 守着。）
    ///
    /// ==================== 【2026-12-02·WP02 延缓：接手前先读这段】 ====================
    ///
    /// 用户口径（2026-12-02）：「断线重连部分可以延缓制作，已制作的逻辑完成收口留下注释不影响后续制作即可」。
    /// 所以本套件按**已经绿了的部分**收口，**不**再往下加用例；下面是明确的边界与接手要点。
    ///
    /// 已覆盖（两例都绿，是回归资产，改本卡/网关时别删）：
    ///  · 第二席／第一席在「是否执行」这一问上掉线 ⇒ 请求挂起不代选、对方收不到新请求、
    ///    `CurrentSettlement` 与原子锁保持、场上资源不动；
    ///  · 房间重连后 `RequestId` 与 `OptionUids` 逐项相同。续答后锁释放、事务留在墓地，旧回包判 `stale`。
    ///
    /// 尚未覆盖（WP02 剩余四条，接手时照做，不要重新设计）：
    ///  ① **失联发生在选目标阶段**（`SelectTarget`，不是 `ForceChoice`）：现有两例断的是"是否执行"，
    ///     候选只有两个按钮；选目标的候选是**真实卡 UID 列表**，重发时更可能漂移，必须另验一次。
    ///  ② **双端快照／控件可见性**：目前只断言服务端 `Entries`（且结算一开始就已弹出）与
    ///     `CurrentSettlement` 还在；"玩家屏幕上那条结算条目还在、且另一位在线玩家也看得见同一条"
    ///     要落在**两份客户端快照**（`IMatchClientView.LastSnapshot.Stack`）或实际控件上。
    ///  ③ **跨真实淡出时间**（`ArenaOl.StackRetireDuration`）：挂起期间推进过退场时长仍不应开始淡出。
    ///     纯会话套件没有 `ArenaOl`，这条要搬进带战场的装配（`GuiInputSmokeTests` 那种），
    ///     或在会话层另找一个可断言的"未开始退场"信号 —— 别用睡眠蒙。
    ///  ④ **收尾次数／只进墓一次**：现有两例检查最终区位和重试回执。若重启这批，须直接断言
    ///     `TailRuns == 1`、同一张事务只产生一次进墓事件，重复回包不再次迁区。
    ///
    /// 走通的现成路径（别再摸索）：装配见 `StartRig`／`PrepareMatch`；断线走生产路径
    /// `Lobby.OnSessionLeft(sessionId)`（保留座位、只 `UnbindSession`）；重连＝**同名新会话** `JoinRoom`
    /// （服务端 `ReconnectToSeat`）。「第一席/第二席」必须用 `WaitFirstAskedSeat` 现取，
    /// **不能**写死座位号（顺序随先手变）。落点断言一律查 `GetZoneCards(CardZone.AssetZone, seat)`
    /// ——`MoveToAsset` 会 `TransferOwnership`，用 `EffectiveControllerId` 判会得到"看起来对、
    /// 其实换了维度"的结论。
    /// =================================================================
    /// </summary>
    public class Wm084ReconnectTests : TestRunner
    {
        /// <summary>每个用例使用独立端口。</summary>
        private const ushort PortSecondSeatDrop = 18998;
        private const ushort PortFirstSeatDrop = 19061;
        private const ushort PortOfflineExpiry = 19062;

        // ==================== 装配 ====================

        private sealed class Rig : IDisposable
        {
            public INetTransport Transport;
            public ServerHost Host;
            public LobbyServer Lobby;
            public ServerMatchFactory Factory;
            public ClientSession Seat1;
            public ClientSession Seat2;
            public readonly List<ClientSession> Extra = new List<ClientSession>();
            public string RoomId;
            public MatchHost Match;
            public SeatDriver D1;
            public SeatDriver D2;

            public ClientSession SessionOf(int seat) => seat == 1 ? Seat1 : Seat2;
            public SeatDriver DriverOf(int seat) => seat == 1 ? D1 : D2;
            public static string NickOf(int seat) => seat == 1 ? "玩家甲" : "玩家乙";

            public void Dispose()
            {
                Seat1?.Dispose();
                Seat2?.Dispose();
                foreach (var c in Extra) c?.Dispose();
                Extra.Clear();
                try { Host?.Stop(); } catch { /* 已停则忽略 */ }
            }
        }

        private static Rig StartRig(ushort port)
        {
            var rig = new Rig();
            var cfg = new ServerConfig { Port = port, MaxConnections = 16, MaxRooms = 4, Verbose = false };
            rig.Transport = new GodotWebSocketTransport(EnetRole.Server) { Port = port };
            rig.Factory = new ServerMatchFactory(null, rig.Transport);
            rig.Lobby = new LobbyServer(cfg, new GameDeckValidator(), room => rig.Factory.Create(room))
            {
                LogHook = _ => { },
            };
            rig.Lobby.OnRoomClosed = room => rig.Factory.Destroy(room);
            rig.Lobby.OnMatchAssemblyReleased = room => rig.Factory.Destroy(room);
            rig.Host = new ServerHost(rig.Transport, cfg, rig.Lobby, rig.Lobby, null) { LogHook = _ => { } };
            rig.Host.RoomIdOfSession = sessionId => rig.Lobby.RoomOfSession(sessionId);
            rig.Lobby.Host = rig.Host;
            rig.Host.Start();

            rig.Seat1 = ClientSession.Connect("127.0.0.1", port, Rig.NickOf(1));
            rig.Seat2 = ClientSession.Connect("127.0.0.1", port, Rig.NickOf(2));
            Assert.IsTrue(Pump(rig, 12000, () => rig.Seat1.MySessionId != null && rig.Seat2.MySessionId != null),
                "两条客户端会话都应完成 Hello 握手");
            rig.D1 = new SeatDriver(rig.Seat1);
            rig.D2 = new SeatDriver(rig.Seat2);
            return rig;
        }

        private static bool Pump(Rig rig, int timeoutMs, Func<bool> until)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                // 同步测试期间 Godot 不跑帧，需同样在主线程处理定时器唤醒的 await 续算。
                (SynchronizationContext.Current as GodotSynchronizationContext)?.ExecutePendingContinuations();
                rig.Host?.Poll();
                rig.Lobby?.Tick(0.05);
                rig.Seat1?.Poll();
                rig.Seat2?.Poll();
                foreach (var c in rig.Extra) c?.Poll();
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static string DeckJson()
        {
            var deck = Script.IO.DeckListLoader.Load("res://Decks/default_deck.json");
            return deck == null ? null : Script.IO.DeckListLoader.ToJsonText(deck);
        }

        /// <summary>建房 → 双方入座 → 交卡组 → 准备 → 开局（真实大厅链路，与生产同一条）。</summary>
        private static void PrepareMatch(Rig rig)
        {
            string deckJson = DeckJson();
            Assert.IsNotNull(deckJson, "测试卡组应能加载（res://Decks/default_deck.json）");

            var r1 = new List<RoomState>();
            var r2 = new List<RoomState>();
            rig.Seat1.OnRoomState += s => r1.Add(s);
            rig.Seat2.OnRoomState += s => r2.Add(s);

            rig.Seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            Assert.IsTrue(Pump(rig, 6000, () => r1.Count > 0), "房主应建房成功");
            rig.RoomId = r1[r1.Count - 1].RoomId;

            rig.Seat2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.RoomId });
            Assert.IsTrue(Pump(rig, 6000, () => r2.Count > 0 && r2[r2.Count - 1].SeatState(2)?.PlayerName != null),
                "座位2 应就座");

            rig.Seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "甲卡组", DeckJson = deckJson });
            rig.Seat2.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckName = "乙卡组", DeckJson = deckJson });
            Assert.IsTrue(Pump(rig, 10000, () => r1[r1.Count - 1].SeatState(1)?.DeckValid == true
                                                && r2[r2.Count - 1].SeatState(2)?.DeckValid == true),
                "双方卡组都应通过校验");

            rig.Seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            rig.Seat2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            Assert.IsTrue(Pump(rig, 6000, () => r1[r1.Count - 1].Phase == RoomPhase.Ready), "双方准备后应为 Ready");

            rig.Seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
            Assert.IsTrue(Pump(rig, 15000, () => r1[r1.Count - 1].Phase == RoomPhase.InMatch), "房主开始后应进入 InMatch");

            var room = rig.Lobby.GetRoom(rig.RoomId);
            Assert.IsNotNull(room, "大厅里应能按房间号找到本局房间");
            Assert.IsTrue(room.Match is MatchHost, "房间的对局宿主应是 MatchHost");
            rig.Match = (MatchHost)room.Match;
            Assert.IsNotNull(rig.Match.Game, "对局宿主应已装配 GameInitializer");
            // 超时压到秒级：本套件全程 < 20s，别让任何意外把用例拖到分钟级。
            rig.Match.Gateway.TimeoutProvider = _ => 5;
        }

        // ==================== 请求记录 ====================

        /// <summary>某条客户端会话收到的决策请求（只记录，**不代答**）。
        ///
        /// ⚠ 必须订阅 `ClientMatchView.OnClientChoiceRequest`，不能订阅 `ClientSession.OnMatchEnvelope`：
        /// 后者只透传**全量快照**（`ClientSession.OnMessage` 里 `IsFullSnapshot` 才 Invoke），
        /// 决策请求在它那里是"交给 `ClientMatchView` 分发"的，根本不会出现在事件上
        /// （首版就红在"两条会话都收不到请求"，而服务端日志里明明下发了 `req_1`）。
        /// 另外：**只要这个事件有订阅者**，`ClientMatchView` 就不再走"无 UI 自动兜底/扣留"分支
        /// ⇒ 恰好等价于"玩家本人的窗口开着、还没作答"，正是本套件要的状态。</summary>
        private sealed class SeatDriver
        {
            public readonly ClientSession Session;
            public readonly List<ChoiceRequest> Received = new List<ChoiceRequest>();

            public SeatDriver(ClientSession session)
            {
                Session = session;
                session.MatchView.OnClientChoiceRequest += OnRequest;
            }

            private void OnRequest(ChoiceRequest req)
            {
                if (req == null || string.IsNullOrEmpty(req.RequestId)) return;
                Received.Add(req);
            }

            public ChoiceRequest LastOf(ChoiceRequest.Kind kind) => Received.LastOrDefault(r => r.RequestKind == kind);
        }

        private static ChoiceResult Pick(ChoiceRequest req, string uid)
            => new ChoiceResult { RequestId = req.RequestId, SelectedUid = uid, Cancelled = false };

        private static ChoiceResult AnswerYes(ChoiceRequest req) => Pick(req, Script.Manager.EffectEngine.DirectAskYesUid);

        /// <summary>某座位被问到的"执行 / 不执行"。</summary>
        private static ChoiceRequest WaitItemAsk(Rig rig, int seat, int timeoutMs)
        {
            var d = rig.DriverOf(seat);
            Assert.IsTrue(Pump(rig, timeoutMs, () => d.LastOf(ChoiceRequest.Kind.ForceChoice) != null),
                $"座位 {seat} 应被逐项询问「是否执行某项」（WM084 的每位玩家逐项选择）");
            return d.LastOf(ChoiceRequest.Kind.ForceChoice);
        }

        /// <summary>某座位被要"该项的目标"（自己的角色）。</summary>
        private static ChoiceRequest WaitItemTarget(Rig rig, int seat, int timeoutMs)
        {
            var d = rig.DriverOf(seat);
            Assert.IsTrue(Pump(rig, timeoutMs, () => d.LastOf(ChoiceRequest.Kind.SelectTarget) != null),
                $"座位 {seat} 答「执行」后应被要求选择该项目标");
            return d.LastOf(ChoiceRequest.Kind.SelectTarget);
        }

        /// <summary>
        /// 等"谁先被问"：`RunEachPlayerItemsAsync` 按 `ResolvePlayerSide` 的顺序逐个问，
        /// 顺序随先手变化 ⇒ 由流量判定，返回先收到请求的座位号。
        /// </summary>
        private static int WaitFirstAskedSeat(Rig rig, int timeoutMs)
        {
            Assert.IsTrue(Pump(rig, timeoutMs, () => rig.D1.Received.Count > 0 || rig.D2.Received.Count > 0),
                "★结算开始后应立刻向第一位玩家下发逐项询问");
            return rig.D1.Received.Count > 0 ? 1 : 2;
        }

        /// <summary>走完某座位的那一项：答「执行」→ 取其角色 → 断言它横置并进了**该座位**的资产区。</summary>
        private static void CompleteItemFor(Rig rig, int seat, CardInstance character, int timeoutMs)
        {
            var ask = WaitItemAsk(rig, seat, timeoutMs);
            rig.DriverOf(seat).Session.SendChoiceResult(AnswerYes(ask));
            var target = WaitItemTarget(rig, seat, timeoutMs);
            Assert.IsTrue(target.OptionUids.Contains(character.UID),
                $"座位 {seat} 的目标候选里应有他自己的角色（实际 {string.Join(",", target.OptionUids)}）");
            rig.DriverOf(seat).Session.SendChoiceResult(Pick(target, character.UID));
            Assert.IsTrue(Pump(rig, timeoutMs, () => character.CurrentZone == CardZone.AssetZone && character.IsTapped),
                $"★座位 {seat} 答完后该项应真的执行（角色横置并进本方资产区）");
            Assert.IsTrue(rig.Match.Game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat)
                    .Any(c => c.UID == character.UID),
                $"★落点必须是座位 {seat} 的资产区（结算期控制者覆盖）");
            Assert.AreEqual(seat, character.EffectiveControllerId, "★控制者仍是该座位");
        }

        // ==================== 布景 ====================

        /// <summary>开局调度上报（第 0 回合是"客户端主动上报"，服务端不下发决策请求）。</summary>
        private static void ReportMulligan(Rig rig, MatchHost match)
        {
            rig.Seat1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
            rig.Seat2.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
            Assert.IsTrue(Pump(rig, 12000, () =>
                    match.Game.TurnManager.CurrentPhase != global::TurnManager.TurnPhase.StartPrepare
                    || match.Game.TurnManager.PriorityPlayerId > 0),
                "双方上报调度后应离开第 0 回合（或已产生行动权）");
        }

        /// <summary>
        /// 把对局推进到「P1 持行动权」的可出牌状态，并摆好 WM084 需要的东西：
        /// · P1 手牌一张 WM084 + 足够费用；
        /// · 双方各一个**无进场触发**的角色（＝第二项「将一个本方角色横置并置于资产区」的唯一目标）。
        /// 刻意**不**给附属、不给势力标志 ⇒ 第一、三项不可做、不会被问（`IsEachPlayerItemFeasible`），
        /// 每位玩家的询问序列就固定成「是否执行第二项」→「选那张角色」，断言才有确定性。
        /// </summary>
        private static (CardInstance spell, CardInstance mine, CardInstance theirs) SetupWm084(MatchHost match)
        {
            var game = match.Game;
            var tm = game.TurnManager;

            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count > 0, "开局应有地区");
            string areaUid = areas[0];

            // 角色：固定实卡（无领袖 / 无独有 / 无进场触发），避免规则牺牲窗插进来。
            var mine = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC084_jietouhunhun"), 1);
            game.ZoneManager.MoveToArea(mine, areaUid, 1);
            var theirs = game.CardManager.CreateCardInstance(JzWmFixture.Load("LC", "LC021_chenzhidebaobiao"), 2);
            game.ZoneManager.MoveToArea(theirs, areaUid, 2);
            Assert.AreEqual(CardZone.AreaZone, mine.CurrentZone, "P1 的角色应在场上");
            Assert.AreEqual(CardZone.AreaZone, theirs.CurrentZone, "P2 的角色应在场上");
            Assert.IsFalse(mine.IsTapped, "布景前提：P1 的角色未横置");
            Assert.IsFalse(theirs.IsTapped, "布景前提：P2 的角色未横置");

            // WM084：走真实手牌打出（结局要读得出来：结算进墓地）。
            var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM084_mingyunwuchang"), 1);
            game.ZoneManager.MoveToHand(spell, 1);

            // 推进到 P1 的行动步骤，再给费用（临时费用在每次阶段流转时清空 ⇒ 必须放在推进之后）。
            Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                $"应能推进到行动步骤：{phaseErr}");
            if (tm.PriorityPlayerId != 1)
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                    "先手若是 P2，则推进到后手行动步骤（P1 持权）");
            Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");
            game.PlayerManager.GrantTemporaryMana(1, 6);
            Assert.IsTrue(game.PlayerManager.GetAvailableMana(1) >= spell.PlayerTemplate.Cost,
                "前置：P1 应付得起 WM084");
            return (spell, mine, theirs);
        }

        /// <summary>P1 从客户端上行**正式打出意图**（不直调服务端 `PlayCard`）。</summary>
        private static void PlayWm084FromClient(Rig rig, MatchHost match, string spellUid)
        {
            string areaUid = match.Game.AreaManager.GetOrderedAreaUids()[0];
            rig.Seat1.SendMatchIntent(PlayerIntent.Kind.PlayCard, spellUid, areaUid, "");
            Assert.IsTrue(Pump(rig, 12000, () => match.Game.StackManager.Entries.Count > 0),
                "★客户端上行 PlayCard 后事务应入堆叠（入栈 + 响应窗口）");
            Assert.AreEqual(1, match.Game.TurnManager.PriorityPlayerId,
                "前置：入堆叠后响应窗口的优先权归入栈方");
        }

        /// <summary>响应窗口：入栈方先让过，对手再让过 ⇒ 堆叠开始结算。</summary>
        private static void PassBoth(Rig rig, MatchHost match)
        {
            var tm = match.Game.TurnManager;
            rig.Seat1.SendMatchIntent(PlayerIntent.Kind.Pass);
            Assert.IsTrue(Pump(rig, 8000, () => tm.PriorityPlayerId != 1), "入栈方让过后优先权应交给对手");
            rig.Seat2.SendMatchIntent(PlayerIntent.Kind.Pass);
            Assert.IsTrue(Pump(rig, 8000, () => match.Game.EffectEngine.HasPendingSettlement
                                                    || match.Game.StackManager.Entries.Count == 0),
                "双方让过后堆叠应开始结算");
        }

        // ==================== 用例 1：第二席（后问的一方）作答时断线 ====================

        /// <summary>
        /// 【WN03·主用例】P1 打出 WM084 → 第一席答完自己那一轮 → 轮到第二席作答时第二席断线。
        ///
        /// 断线期间必须：第二席那条请求挂起、另一席收不到新请求、堆叠条目还在、原子锁还在、
        /// 第二席的场上资源不动（他那项**没被自动执行**）。
        /// 重连后：同一 `RequestId` + 同序候选补发；回包只生效一次（重试拿 `stale`）；结算收尾一次。
        /// </summary>
        [Scenario("SCN-WM084-EACH-PLAYER-RECONNECT-SEAT2", "WINDOW_CHAIN")]
        public void TestWM084_第二席作答时断线_挂起不代选_重连补发同一请求()
        {
            Rig rig = null;
            MatchHost match = null;
            try
            {
                rig = StartRig(PortSecondSeatDrop);
                PrepareMatch(rig);
                match = rig.Match;
                var game = match.Game;
                var tm = game.TurnManager;

                ReportMulligan(rig, match);
                var setup = SetupWm084(match);
                var spell = setup.spell;
                var mine = setup.mine;
                var theirs = setup.theirs;

                // ---- 打出 → 双方让过 → 结算开始，逐座位询问 ----
                PlayWm084FromClient(rig, match, spell.UID);
                PassBoth(rig, match);

                int firstSeat = WaitFirstAskedSeat(rig, 15000);
                int secondSeat = 3 - firstSeat;
                var firstChar = firstSeat == 1 ? mine : theirs;
                var secondChar = secondSeat == 1 ? mine : theirs;
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, rig.DriverOf(firstSeat).LastOf(ChoiceRequest.Kind.ForceChoice).RequestKind,
                    "先问的是「是否执行某项」（逐项询问），不是先要目标");

                // 第一席走完它那一项（真实回包：执行 + 取目标）
                CompleteItemFor(rig, firstSeat, firstChar, 15000);

                // ---- 轮到第二席：等它真的收到请求，然后让这个座位断线 ----
                var secondAsk = WaitItemAsk(rig, secondSeat, 15000);
                var held = match.Gateway.PeekPendingRequest(secondSeat);
                Assert.IsNotNull(held, "第二席此刻应有一条挂起中的请求（人还没回包）");
                Assert.AreEqual(secondAsk.RequestId, held.RequestId,
                    "客户端收到的就是网关挂起的那一条（不是另一条并行的请求）");
                string originalId = held.RequestId;
                var originalCandidates = held.OptionUids?.ToList() ?? new List<string>();
                Assert.IsTrue(originalCandidates.Count >= 2, "逐项询问应有「执行 / 不执行」两个候选");
                int secondReceivedBefore = rig.DriverOf(secondSeat).Received.Count;
                // 基准取**这一刻**（结算已开始、逐座位询问已发出）：结算一开始 `StackManager.Entries`
                // 就把顶部弹出了（日志 `[Stack] 结算顶部: … (剩0)`），玩家看到的"还压在堆叠里"是
                // 快照 `Stack`，不是服务端这份列表 ⇒ 能验的是"挂起期间它不再变动"，
                // 加上"同一个结算上下文还在"才是 R37 说的**不清栈**（不是丢弃结算）。
                int entriesDuringDrop = game.StackManager.Entries.Count;
                var settlementDuringDrop = game.EffectEngine.CurrentSettlement;
                Assert.IsNotNull(settlementDuringDrop, "前置：此刻应正处在结算中（逐座位询问由这条结算驱动）");

                // 【断线】服务端视角的掉线＝会话离房：`LobbyServer.OnSessionLeft` 走的正是生产那条路
                // （对局中掉线 ⇒ 保留座位、`UnbindSession`、不判负）。刻意不对客户端调 `Disconnect()`：
                // 本地回环下它会立刻再触发一次传输层回调，与"手动让服务端感知掉线"重复且引入时序竞争。
                rig.Lobby.OnSessionLeft(rig.SessionOf(secondSeat).MySessionId);
                Assert.IsTrue(Pump(rig, 8000, () => match.SessionOfSeat(secondSeat) == null),
                    "★掉线后座位到会话的绑定应被解除（网关据此判「离线」，改走挂起）");

                // ---- 断线期间的四个不变量（①②是 R37 的核心）----
                Pump(rig, 1500, () => false);   // 空转一个窗口：让任何"该推进"的异步都有机会发生
                Assert.AreEqual(1, match.Gateway.PendingCount(secondSeat),
                    "★掉线座位那条请求必须继续挂起（不得替他取消/自动选）");
                Assert.AreEqual(0, match.Gateway.PendingCount(firstSeat),
                    "★另一名玩家在此期间不得被下发新请求（结算在等第二席，窗口不推进）");
                Assert.AreEqual(entriesDuringDrop, game.StackManager.Entries.Count,
                    "★挂起期间堆叠不再变动（不重新入栈、也不被清空）");
                Assert.IsTrue(ReferenceEquals(settlementDuringDrop, game.EffectEngine.CurrentSettlement),
                    "★同一个结算上下文必须还在（挂起＝暂停在这条结算里，不是把它丢掉）");
                Assert.IsTrue(game.EffectEngine.HasPendingSettlement,
                    "★挂起期间仍算「结算未完成」（否则事务会被提前送墓、回合被误判推进）");
                Assert.IsTrue(tm.IsAtomicLocked, "★原子锁必须保持（否则别的意图能插进结算中间）");
                Assert.IsFalse(game.PlayerManager.IsGameOver, "★掉线不判负（判负只由行动权超时触发）");
                Assert.AreEqual(CardZone.AreaZone, secondChar.CurrentZone,
                    "★第二席那一项没有被自动执行（他的角色还在场上）");
                Assert.IsFalse(secondChar.IsTapped, "★第二席的角色不得被替玩家横置");
                Assert.AreEqual(CardZone.AssetZone, firstChar.CurrentZone,
                    "第一席已完成的那一项保持有效（挂起不回滚前序结算）");
                Assert.AreEqual(secondReceivedBefore, rig.DriverOf(secondSeat).Received.Count,
                    "断线后旧会话不应再收到请求");

                // ---- 房间重连：同名新会话接回同一座位 ----
                var back = ClientSession.Connect("127.0.0.1", PortSecondSeatDrop, Rig.NickOf(secondSeat));
                rig.Extra.Add(back);
                var dBack = new SeatDriver(back);
                Assert.IsTrue(Pump(rig, 8000, () => back.MySessionId != null), "同名会话应完成登录");
                back.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.RoomId });
                Assert.IsTrue(Pump(rig, 12000, () => back.MySeat == secondSeat),
                    "★同名会话应重连回原座位（`ReconnectToSeat`）");

                Assert.IsTrue(Pump(rig, 12000, () => dBack.Received.Count > 0),
                    "★重连后必须补发挂起中的那条请求（不重发就永远卡到超时）");
                var resent = dBack.Received[0];
                Assert.AreEqual(originalId, resent.RequestId,
                    "★补发的必须是同一个 RequestId（幂等：不重新收集、不重建请求）");
                CollectionAssertEqual(originalCandidates, resent.OptionUids?.ToList() ?? new List<string>(),
                    "★补发的候选必须与掉线前逐项相同（重建会让窗形/候选漂移）");
                Assert.AreEqual(CardZone.AreaZone, secondChar.CurrentZone, "补发期间目标仍未被动过");

                // ---- 重连后回包：执行该项 → 再取目标 → 收尾 ----
                back.SendChoiceResult(AnswerYes(resent));
                Assert.IsTrue(Pump(rig, 12000, () => dBack.LastOf(ChoiceRequest.Kind.SelectTarget) != null),
                    "答「执行」后应收到该项的取目标请求（第二席也要自己选目标）");
                var targetReq = dBack.LastOf(ChoiceRequest.Kind.SelectTarget);
                Assert.IsTrue(targetReq.OptionUids.Contains(secondChar.UID),
                    "第二席的目标候选里应有他自己的角色");
                back.SendChoiceResult(Pick(targetReq, secondChar.UID));

                Assert.IsTrue(Pump(rig, 15000,
                        () => !game.EffectEngine.HasPendingSettlement && !tm.IsAtomicLocked
                              && game.StackManager.Entries.Count == 0),
                    "★第二席答复后整条链应结算完毕（挂起的结算续上并收尾）");
                Assert.AreEqual(CardZone.AssetZone, secondChar.CurrentZone, "★第二席那一项应真的执行");
                Assert.IsTrue(secondChar.IsTapped, "★执行第二项＝横置该角色");
                Assert.AreEqual(secondSeat, secondChar.EffectiveControllerId, "★落点必须是第二席的资产区");
                Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AssetZone, secondSeat)
                        .Any(c => c.UID == secondChar.UID),
                    "★角色应在第二席的资产区里");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务结算完毕进墓地");
                Assert.AreEqual(2, dBack.Received.Count, "第二席总共只应收到「逐项询问 + 取目标」两条");

                // ---- 重试回包只生效一次 ----
                int ackBefore = match.Gateway.AckCount;
                back.SendChoiceResult(Pick(targetReq, secondChar.UID));
                Assert.IsTrue(Pump(rig, 6000, () => match.Gateway.AckCount > ackBefore), "重复回包应收到回执");
                Assert.AreEqual(ChoiceAck.Stale, match.Gateway.LastAck?.Reason,
                    "★同一 RequestId 的重试回包必须判 stale（不当成一条新决策再执行一次）");
                Assert.AreEqual(0, match.Gateway.PendingCount(0), "结束后不应残留未决请求");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务仍在墓地（没有被再次结算）");
                Assert.AreEqual(2, dBack.Received.Count, "重试不得让第二席再被问一遍");
                Assert.AreEqual(CardZone.AssetZone, firstChar.CurrentZone, "第一席的那一项也仍是已执行状态");
            }
            finally
            {
                rig?.Dispose();
            }
        }

        // ==================== 用例 2：第一席（先被问的一方）作答时断线（对照） ====================

        /// <summary>
        /// 【WN03·对照】第一席**自己**作答时断线（而不是像主用例那样等第二席）。
        ///
        /// 差别正是要覆盖的那一维：断线的人既是**先被问的人**、又是**最先撞上挂起的人**，
        /// 而且此刻两席都还没执行任何一项 —— 所以还要证明"回滚为零"：
        /// 谁的角色都不许被替玩家横置/搬进资产区。
        /// 重连后两席依次答完，整条结算正常收尾（不给"掉过线就跳过这项"留口子）。
        /// </summary>
        [Scenario("SCN-WM084-EACH-PLAYER-RECONNECT-SEAT1", "WINDOW_CHAIN")]
        public void TestWM084_第一席作答时断线_同样挂起并重连补发()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(PortFirstSeatDrop);
                PrepareMatch(rig);
                var match = rig.Match;
                var game = match.Game;
                var tm = game.TurnManager;

                ReportMulligan(rig, match);
                var setup = SetupWm084(match);
                var spell = setup.spell;
                var mine = setup.mine;
                var theirs = setup.theirs;

                PlayWm084FromClient(rig, match, spell.UID);
                PassBoth(rig, match);

                int firstSeat = WaitFirstAskedSeat(rig, 15000);
                int secondSeat = 3 - firstSeat;
                var firstChar = firstSeat == 1 ? mine : theirs;
                var secondChar = secondSeat == 1 ? mine : theirs;
                var ask = rig.DriverOf(firstSeat).LastOf(ChoiceRequest.Kind.ForceChoice);
                Assert.IsNotNull(ask, "第一席此刻应已被问到");
                var held = match.Gateway.PeekPendingRequest(firstSeat);
                Assert.IsNotNull(held, "第一席此刻应有一条挂起中的请求");
                string originalId = held.RequestId;
                var originalCandidates = held.OptionUids?.ToList() ?? new List<string>();
                // 同主用例：结算一开始堆叠顶部就被弹出 ⇒ 基准只能取"结算已开始"之后的值。
                int entriesDuringDrop = game.StackManager.Entries.Count;
                var settlementDuringDrop = game.EffectEngine.CurrentSettlement;
                Assert.IsNotNull(settlementDuringDrop, "前置：此刻应正处在结算中");

                rig.Lobby.OnSessionLeft(rig.SessionOf(firstSeat).MySessionId);
                Assert.IsTrue(Pump(rig, 8000, () => match.SessionOfSeat(firstSeat) == null),
                    "★掉线后第一席的绑定应被解除");

                Pump(rig, 1500, () => false);
                Assert.AreEqual(1, match.Gateway.PendingCount(firstSeat),
                    "★第一席那条请求必须挂起（不代选、不按取消收尾）");
                Assert.AreEqual(0, match.Gateway.PendingCount(secondSeat),
                    "★第二席不得被推进到自己的询问（结算在等第一席）");
                Assert.AreEqual(entriesDuringDrop, game.StackManager.Entries.Count,
                    "★挂起期间堆叠不再变动");
                Assert.IsTrue(ReferenceEquals(settlementDuringDrop, game.EffectEngine.CurrentSettlement),
                    "★同一个结算上下文必须还在");
                Assert.IsTrue(game.EffectEngine.HasPendingSettlement,
                    "★挂起期间仍算「结算未完成」");
                Assert.IsTrue(tm.IsAtomicLocked, "★原子锁保持");
                Assert.AreEqual(CardZone.AreaZone, firstChar.CurrentZone, "★第一席的角色不得被替玩家搬到资产区");
                Assert.AreEqual(CardZone.AreaZone, secondChar.CurrentZone, "★第二席此刻也还没轮到");
                Assert.IsFalse(firstChar.IsTapped, "★第一席的角色不得被替玩家横置");
                Assert.IsFalse(game.PlayerManager.IsGameOver, "★掉线不判负");

                // ---- 重连：同名新会话接回同一座位 ----
                var back = ClientSession.Connect("127.0.0.1", PortFirstSeatDrop, Rig.NickOf(firstSeat));
                rig.Extra.Add(back);
                var dBack = new SeatDriver(back);
                Assert.IsTrue(Pump(rig, 8000, () => back.MySessionId != null), "同名会话应完成登录");
                back.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.RoomId });
                Assert.IsTrue(Pump(rig, 12000, () => back.MySeat == firstSeat), "★同名会话应重连回原座位");
                Assert.IsTrue(Pump(rig, 12000, () => dBack.Received.Count > 0), "★重连后应补发挂起请求");
                Assert.AreEqual(originalId, dBack.Received[0].RequestId, "★补发的是同一个 RequestId");
                CollectionAssertEqual(originalCandidates, dBack.Received[0].OptionUids?.ToList() ?? new List<string>(),
                    "★补发的候选逐项相同");

                // ---- 重连后把第一席那一项答完 ----
                back.SendChoiceResult(AnswerYes(dBack.Received[0]));
                Assert.IsTrue(Pump(rig, 12000, () => dBack.LastOf(ChoiceRequest.Kind.SelectTarget) != null),
                    "答「执行」后应收到该项的取目标请求");
                var targetReq = dBack.LastOf(ChoiceRequest.Kind.SelectTarget);
                Assert.IsTrue(targetReq.OptionUids.Contains(firstChar.UID), "目标候选里应有他自己的角色");
                back.SendChoiceResult(Pick(targetReq, firstChar.UID));
                Assert.IsTrue(Pump(rig, 15000, () => firstChar.CurrentZone == CardZone.AssetZone && firstChar.IsTapped),
                    "★第一席重连后答复应真的执行（角色横置进他的资产区）");
                Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AssetZone, firstSeat)
                        .Any(c => c.UID == firstChar.UID),
                    "★落点必须是第一席的资产区");

                // ---- 第二席随后被问：正常答完，整条链收尾 ----
                CompleteItemFor(rig, secondSeat, secondChar, 15000);
                Assert.IsTrue(Pump(rig, 15000,
                        () => !game.EffectEngine.HasPendingSettlement && !tm.IsAtomicLocked
                              && game.StackManager.Entries.Count == 0),
                    "★两席都答完后整条链应结算完毕");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务结算完毕进墓地");
                Assert.AreEqual(0, match.Gateway.PendingCount(0), "结束后不应残留未决请求");
            }
            finally
            {
                rig?.Dispose();
            }
        }

        [Scenario("SCN-WM084-EACH-PLAYER-DISCONNECT-TIMEOUT", "WINDOW_CHAIN")]
        public void TestWM084_取目标时真实断线_宽限到期只取消该项并继续结算()
        {
            using var rig = StartRig(PortOfflineExpiry);
            PrepareMatch(rig);
            var match = rig.Match;
            var game = match.Game;
            var turn = game.TurnManager;
            ReportMulligan(rig, match);
            var (spell, mine, theirs) = SetupWm084(match);
            int firstSeat = turn.FirstPlayerId;
            int secondSeat = 3 - firstSeat;
            var firstCharacter = firstSeat == 1 ? mine : theirs;
            var secondCharacter = secondSeat == 1 ? mine : theirs;

            // 第一席先完成牺牲并抓牌，再在后一个选项的目标请求上断线。
            var attachment = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("JC", "JC020_yinbidefeidao"), firstSeat);
            game.ZoneManager.AttachAndRegister(attachment, firstCharacter);
            int graveMoves = 0;
            game.ZoneManager.OnCardMoved += (card, zone, _, _) =>
            {
                if (card.UID == spell.UID && zone == CardZone.Graveyard) graveMoves++;
            };

            const int onlineTimeoutSeconds = 1;
            const int offlineGraceSeconds = 2;
            var gateway = match.Gateway;
            gateway.TimeoutProvider = request => request.PlayerId == firstSeat
                && request.RequestKind == ChoiceRequest.Kind.SelectTarget
                && request.OptionUids.Contains(firstCharacter.UID) ? onlineTimeoutSeconds : 15;
            gateway.OfflineGraceSeconds = offlineGraceSeconds;

            PlayWm084FromClient(rig, match, spell.UID);
            PassBoth(rig, match);
            Assert.AreEqual(firstSeat, WaitFirstAskedSeat(rig, 8000), "先手应先收到 WM084 的询问");
            var firstDriver = rig.DriverOf(firstSeat);
            var sacrificeAsk = WaitItemAsk(rig, firstSeat, 8000);
            Assert.IsTrue(sacrificeAsk.Prompt.Contains("牺牲一个附属"), "第一项应询问牺牲附属");
            firstDriver.Session.SendChoiceResult(AnswerYes(sacrificeAsk));
            Assert.IsTrue(Pump(rig, 8000, () => firstDriver.Received.Count >= 2), "接受后应收到牺牲目标");
            var sacrificeTarget = firstDriver.Received[1];
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, sacrificeTarget.RequestKind);
            Assert.IsTrue(sacrificeTarget.OptionUids.Contains(attachment.UID), "第一项应能选到本方附属");
            int handBeforeDraw = game.ZoneManager.GetZoneCards(CardZone.Hand, firstSeat).Count;
            firstDriver.Session.SendChoiceResult(Pick(sacrificeTarget, attachment.UID));
            Assert.IsTrue(Pump(rig, 8000, () => firstDriver.Received.Count >= 3),
                "牺牲附属后应继续询问下一项");
            var tapAsk = firstDriver.Received[2];
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, tapAsk.RequestKind);
            Assert.IsTrue(tapAsk.Prompt.Contains("横置"), "第二项应询问横置角色并置于资产区");
            Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone);
            Assert.AreEqual(handBeforeDraw + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, firstSeat).Count);

            var timer = Stopwatch.StartNew();
            firstDriver.Session.SendChoiceResult(AnswerYes(tapAsk));
            Assert.IsTrue(Pump(rig, 8000, () => firstDriver.Received.Count >= 4), "第二项应下发角色目标请求");
            var target = firstDriver.Received[3];
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target.RequestKind);
            Assert.IsTrue(target.OptionUids.Contains(firstCharacter.UID), "过期回放使用原来的合法候选");
            Assert.AreEqual(target.RequestId, gateway.PeekPendingRequest(firstSeat)?.RequestId);
            var heldSettlement = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(heldSettlement);

            string droppedSessionId = firstDriver.Session.MySessionId;
            firstDriver.Session.Disconnect();
            Assert.IsTrue(Pump(rig, 8000, () => !rig.Transport.IsSessionConnected(droppedSessionId)
                && match.SessionOfSeat(firstSeat) == null), "WebSocket 断开应经大厅解除原座位的会话绑定");

            // 跨过在线超时，再检查原请求、结算条目和原子锁是否都还在。
            Assert.IsFalse(Pump(rig, onlineTimeoutSeconds * 1000 + 250,
                () => gateway.PendingCount(firstSeat) == 0), "进入掉线宽限时仍须等待原请求");
            Assert.AreEqual(target.RequestId, gateway.PeekPendingRequest(firstSeat)?.RequestId);
            Assert.AreEqual(0, rig.DriverOf(secondSeat).Received.Count, "宽限期间不能推进到下一座位");
            Assert.AreEqual(heldSettlement, game.EffectEngine.CurrentSettlement);
            Assert.AreEqual(spell.UID, game.StackManager.Resolving?.SourceCardUid);
            Assert.IsTrue(turn.IsAtomicLocked);
            Assert.AreEqual(CardZone.AreaZone, firstCharacter.CurrentZone);
            Assert.IsFalse(firstCharacter.IsTapped);

            WaitItemAsk(rig, secondSeat, 8000);
            Assert.IsTrue(timer.ElapsedMilliseconds >= (onlineTimeoutSeconds + offlineGraceSeconds) * 1000 - 100,
                "在线超时后应等待完整的掉线宽限才推进到下一座位");
            Assert.AreEqual(0, gateway.PendingCount(firstSeat), "宽限到期应清掉过期目标请求");
            Assert.AreEqual(CardZone.AreaZone, firstCharacter.CurrentZone, "超时不得自动把角色移进资产区");
            Assert.IsFalse(firstCharacter.IsTapped, "超时不得自动横置角色");
            Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone, "已完成的牺牲仍有效");
            Assert.AreEqual(handBeforeDraw + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, firstSeat).Count,
                "已完成的抓牌仍有效");
            Assert.IsFalse(game.PlayerManager.IsGameOver, "决策取消后对局仍在进行");

            var back = ClientSession.Connect("127.0.0.1", PortOfflineExpiry, Rig.NickOf(firstSeat));
            rig.Extra.Add(back);
            var backDriver = new SeatDriver(back);
            ChoiceAck replayAck = null;
            back.MatchView.OnClientChoiceAck += ack => replayAck = ack;
            Assert.IsTrue(Pump(rig, 8000, () => back.MySessionId != null));
            back.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = rig.RoomId });
            Assert.IsTrue(Pump(rig, 8000, () => back.MySeat == firstSeat));
            back.SendChoiceResult(Pick(target, firstCharacter.UID));
            Assert.IsTrue(Pump(rig, 8000, () => replayAck != null), "真实客户端应收到过期回包的回执");
            Assert.AreEqual(target.RequestId, replayAck.RequestId);
            Assert.AreEqual(ChoiceAck.Stale, replayAck.Reason);
            Assert.IsFalse(replayAck.Ok);
            Assert.AreEqual(0, backDriver.Received.Count, "重连时已过期的请求不可补发");
            Assert.AreEqual(1, gateway.PendingCount(secondSeat), "过期回包不得消耗下一座位的请求");

            CompleteItemFor(rig, secondSeat, secondCharacter, 8000);
            Assert.IsTrue(Pump(rig, 8000, () => !game.EffectEngine.HasPendingSettlement && !turn.IsAtomicLocked
                && game.StackManager.Resolving == null), "在线座位答完后应结算收尾并释放原子锁");
            Assert.AreEqual(0, gateway.PendingCount());
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(1, heldSettlement.TailRuns, "同一个结算会话只收尾一次");
            Assert.AreEqual(1, graveMoves, "WM084 只迁入墓地一次");
            Assert.AreEqual(CardZone.AreaZone, firstCharacter.CurrentZone);
            Assert.IsFalse(firstCharacter.IsTapped);
            Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone);
        }

        /// <summary>逐项比较两个字符串序列（本仓库没有 `CollectionAssert`，自己写一条带上下文的断言）。</summary>
        private static void CollectionAssertEqual(IReadOnlyList<string> expected, IReadOnlyList<string> actual, string message)
        {
            int n = Math.Max(expected?.Count ?? 0, actual?.Count ?? 0);
            for (int i = 0; i < n; i++)
            {
                string a = expected != null && i < expected.Count ? expected[i] : null;
                string b = actual != null && i < actual.Count ? actual[i] : null;
                if (a != b)
                    Assert.IsTrue(false, $"{message}（第 {i + 1} 项：期望 {a ?? "<无>"}，实际 {b ?? "<无>"}）");
            }
        }
    }
}
