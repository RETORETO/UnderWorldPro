using System;
using System.Collections.Generic;

namespace Script.Net.Lobby
{
    /// <summary>
    /// 【大厅/房间 · 增量 A】大厅业务实现：**服务端权威**的房间列表与房间状态机。
    ///
    /// 同时实现两个接口：
    ///   · `ILobbyHandler`：处理握手层交来的 `lobby_req`（已通过 Hello/版本/幂等校验）；
    ///   · `IMatchRouter`：把对局通道消息（`intent`/`choice_res`）按"会话 → 房间 → 该房对局宿主"路由。
    ///
    /// 权威与校验（不信任客户端）：
    ///   · 权限：只有房主能开始/踢人；越权一律拒绝并回具体错误码；
    ///   · 阶段：`Starting`/`InMatch` 阶段拒绝一切房间操作（避免开局竞态）；
    ///   · 卡组（D6）：点「准备」时校验（不通过则准备不生效）；点「开始」时**复检**（不通过则不开始并取消该方准备）；
    ///     **已准备后卡组锁定**（再发 `SelectDeck` 一律 `DeckLocked` 拒绝，需先取消准备）；
    ///   · 可见性（D7）：对手卡组信息由 `RoomState.ForViewer` 在下发前裁掉（本类只负责把状态交给 `ServerHost`）。
    ///
    /// 与业务无关的连接/协议/幂等由 `ServerHost` 负责；对局规则由 `IRoomMatchHost`（Godot 侧 `MatchHost`）负责。
    /// </summary>
    public class LobbyServer : ILobbyHandler, IMatchRouter, ILobbyShutdown
    {
        private readonly RoomRegistry _rooms;
        private readonly IDeckValidator _deckValidator;
        private readonly Func<RoomSession, IRoomMatchHost> _matchFactory;
        private readonly ServerConfig _config;

        /// <summary>会话 → 房间号（本类的成员权威表）。</summary>
        private readonly Dictionary<string, string> _sessionRoom = new Dictionary<string, string>();

        /// <summary>会话目录（由 `ServerHost` 注入：查昵称/在线状态）。</summary>
        public ServerHost Host { get; set; }

        /// <summary>日志钩子（默认 Console）。</summary>
        public Action<string> LogHook { get; set; }

        /// <summary>房间被销毁时回调（服务端入口可用于释放对局节点等）。</summary>
        public Action<RoomSession> OnRoomClosed;

        /// <summary>
        /// 【H1】建局失败回退时回调：请服务端入口释放"半成品对局装配"（`ServerMatchFactory.Destroy`）。
        /// 与 `OnRoomClosed` 分开命名：房间**没有**关闭，只是这一局的装配被丢弃。
        /// </summary>
        public Action<RoomSession> OnMatchAssemblyReleased;

        /// <summary>卡在 `Starting` 的兜底回退时限（毫秒）：超过则视为建局异常残留，退回 `Waiting`。</summary>
        public const long StartingGraceMs = 15000;

        public LobbyServer(ServerConfig config, IDeckValidator deckValidator,
            Func<RoomSession, IRoomMatchHost> matchFactory)
        {
            _config = config ?? new ServerConfig();
            _deckValidator = deckValidator ?? new PermissiveDeckValidator();
            _matchFactory = matchFactory;
            _rooms = new RoomRegistry(_config.MaxRooms);
        }

        public int RoomCount => _rooms.Count;
        public RoomSession GetRoom(string roomId) => _rooms.Get(roomId);
        public string RoomOfSession(string sessionId)
            => !string.IsNullOrEmpty(sessionId) && _sessionRoom.TryGetValue(sessionId, out var rid) ? rid : null;

        // ====================================================================
        // ILobbyHandler
        // ====================================================================

        public void Handle(string sessionId, LobbyRequest req)
        {
            if (req == null) return;
            var room = CurrentRoom(sessionId);
            switch (req.Kind)
            {
                case LobbyRequestKind.ListRooms: HandleListRooms(sessionId, req); break;
                case LobbyRequestKind.CreateRoom: HandleCreateRoom(sessionId, req); break;
                case LobbyRequestKind.JoinRoom: HandleJoinRoom(sessionId, req); break;
                case LobbyRequestKind.LeaveRoom: HandleLeaveRoom(sessionId, req); break;
                case LobbyRequestKind.SetSeed: HandleSetSeed(sessionId, req, room); break;
                case LobbyRequestKind.SetReady: HandleSetReady(sessionId, req, room); break;
                case LobbyRequestKind.SelectDeck: HandleSelectDeck(sessionId, req, room); break;
                case LobbyRequestKind.StartMatch: HandleStartMatch(sessionId, req, room); break;
                case LobbyRequestKind.Kick: HandleKick(sessionId, req, room); break;
                case LobbyRequestKind.UpdateName: HandleUpdateName(sessionId, req); break;
                case LobbyRequestKind.Ping:
                    {
                        var res = LobbyResponse.Success(req.RequestId);
                        res.SessionId = sessionId;
                        Host?.Respond(sessionId, res);
                        break;
                    }
                default:
                    Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.UnknownRequest);
                    break;
            }
        }

        /// <summary>会话断开（含主动退出/踢人后的连接关闭）：按"离开房间"处理。</summary>
        /// <remarks>
        /// 【掉线重连 · 2026-11-05】这条链路是**掉线**语义：对局中的座位会被**保留**（`ReserveSeat`），
        /// 等原玩家以同名会话重连；主动点「退出房间」走 `HandleLeaveRoom`，那条仍然判负。
        /// </remarks>
        public void OnSessionLeft(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            var room = CurrentRoom(sessionId);
            if (room == null) return;
            LeaveRoomInternal(room, sessionId, "连接断开", notifySelf: false, disconnected: true);
        }

        // ====================================================================
        // IMatchRouter（对局通道）
        // ====================================================================

        public bool TryRoute(string sessionId, string envelopeType, string payload)
        {
            var room = CurrentRoom(sessionId);
            var match = room?.Match;
            if (match == null) return false;
            // M3：**只有 InMatch 才对局通道开放**。终局后仍放行会让已结束的对局继续改状态甚至二次触发结束信号，
            // 使客户端看到的结果与房间广播不一致（下一局由服务端在结果展示结束后自动复用房间驱动，不需要 Finished 通道）。
            if (room.Phase != RoomPhase.InMatch) return false;
            return match.HandleMessage(sessionId, envelopeType, payload);
        }

        // ====================================================================
        // ILobbyShutdown（服务端停止）
        // ====================================================================

        /// <summary>
        /// 【H3】服务端停止前关闭全部房间：`CloseRoom` 会给在座客户端下发 `RoomState(Phase=Closed)`，
        /// 客户端据此回大厅并提示，而不是看到"连接无声消失 + 页面卡住"。幂等（房间已关闭时为空操作）。
        /// </summary>
        public void OnServerStopping(string reason)
        {
            var all = new List<RoomSession>(_rooms.All);
            if (all.Count > 0) Log($"[Lobby] 服务端停止：关闭全部房间（{all.Count} 个）");
            foreach (var room in all) CloseRoom(room, reason ?? "服务端已停止");
        }

        // ====================================================================
        // 大厅：列表 / 创建 / 加入
        // ====================================================================

        private void HandleListRooms(string sessionId, LobbyRequest req)
        {
            var res = LobbyResponse.Success(req.RequestId);
            res.RoomList = _rooms.List();
            res.SessionId = sessionId;
            Host?.Respond(sessionId, res);
        }

        private void HandleCreateRoom(string sessionId, LobbyRequest req)
        {
            if (CurrentRoom(sessionId) != null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.AlreadyInRoom);
                return;
            }
            if (_rooms.IsFull)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "服务器房间已满，请稍后再试。");
                return;
            }
            string hostName = PlayerName(sessionId);
            // 房间名只显示昵称主体（`#后缀` 是身份凭据，不进入任何展示文本）
            var room = _rooms.Create($"{Nickname.DisplayOf(hostName)} 的房间", Now(), req.RoomSettings);
            if (room == null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "服务器房间已满。");
                return;
            }
            var seat = room.Seat(1);
            seat.SessionId = sessionId;
            seat.PlayerName = hostName;
            room.HostSeat = 1;
            room.RefreshLobbyPhase();
            _sessionRoom[sessionId] = room.RoomId;
            Log($"[Lobby] {sessionId}（{seat.PlayerName}）创建房间 {room.RoomId}");

            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(1);
            Host?.Respond(sessionId, res);
            Broadcast(room);
        }

        /// <summary>
        /// 加入房间 / 掉线重连。
        ///
        /// 【掉线重连 · 2026-11-05】准入按"对局是否已开始"分两套（需求确认结果）：
        ///   · **未开局**（`Waiting`/`Ready`）：**空位优先** —— 只要有空座，来的是谁都能坐（正常开新局）。
        ///     满员则拒绝；此时两人一定都在线，因为未开局掉线不保留座位（直接清座）。
        ///   · **已开局**（`Starting`/`InMatch`/`Finished`）：**不再接受新人**，只允许
        ///     "完整昵称逐字符完全一致 + 该座位处于保留状态"的原玩家重连；
        ///     两人都在线 → `TwoPlayersOnline`；有保留座位但名字对不上 → `ReconnectNameMismatch`。
        /// 三种拒绝都带可读文案，客户端直接弹窗（大厅「加入」按钮因此可以常亮，不靠置灰拦截）。
        /// </summary>
        private void HandleJoinRoom(string sessionId, LobbyRequest req)
        {
            if (CurrentRoom(sessionId) != null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.AlreadyInRoom);
                return;
            }
            var room = _rooms.Get(req.RoomId);
            if (room == null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.RoomNotFound);
                return;
            }

            string myName = PlayerName(sessionId);

            // ① 未开局：空位优先
            if (room.IsLobbyPhase)
            {
                int freeSeat = room.FreeSeat();
                if (freeSeat == 0)
                {
                    Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.RoomFull,
                        "房间已满（2/2），请稍后再试或换一个房间。");
                    return;
                }
                JoinSeat(room, freeSeat, sessionId, myName, req, req.JoinAsBot);
                return;
            }

            // 【加入 BOT】已开局的房间不接受任何新连接 —— BOT 同样不行：
            // 房主的按钮只在对局开始前出现，这里再权威拒一次，防止改包把电脑塞进打到一半的牌局。
            if (req.JoinAsBot)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch,
                    "对局已开始，不能加入电脑。");
                return;
            }

            // ② 已开局：**先按账号**找（账号是唯一身份），旧客户端（无账号凭据）才回退到昵称。
            // 顺序不能反：昵称现在是可以随手改的展示名，先按昵称匹配等于把身份判据降级成"谁名字像谁"。
            string myAccount = AccountOf(sessionId);
            bool hasAccount = !string.IsNullOrEmpty(myAccount);

            var reserved = hasAccount
                ? room.FindReservedSeatByAccount(myAccount)
                : room.FindReservedSeatByName(myName);
            if (reserved != null)
            {
                ReconnectToSeat(room, reserved, sessionId, req);
                return;
            }

            // 同账号但座位还"在座"：可能是 ① 他本人已在里面（另一台设备）；② 他刚断线、服务端还没来得及标记保留。
            // ②必须能接回去 —— 断线瞬间重连是很常见的（客户端自己重连，服务端的 close 事件可能晚一拍到）。
            var online = hasAccount
                ? room.FindSeatByAccount(myAccount)
                : room.FindSeatByName(myName);
            if (online != null)
            {
                if (!online.Online || !IsConnected(online.SessionId))
                {
                    ReconnectToSeat(room, online, sessionId, req);
                    return;
                }
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.AlreadyInRoom,
                    "这个账号已经在房间中在线，不能重复加入。");
                return;
            }

            if (room.Seat(1).Online && room.Seat(2).Online)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.TwoPlayersOnline);
                return;
            }

            Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.ReconnectNameMismatch);
        }

        /// <summary>正常入座（未开局的新玩家 / 房主代叫的 BOT）。</summary>
        private void JoinSeat(RoomSession room, int seatNo, string sessionId, string playerName,
                              LobbyRequest req, bool isBot = false)
        {
            var seat = room.Seat(seatNo);
            seat.SessionId = sessionId;
            seat.PlayerName = playerName;
            seat.AccountId = AccountOf(sessionId);   // 【账号】座位记住"这是谁"，重连按它判
            seat.Reserved = false;
            seat.ReservedAtTick = 0;
            seat.IsBot = isBot;
            room.RefreshLobbyPhase();
            room.LastActiveTick = Now();
            _sessionRoom[sessionId] = room.RoomId;
            Log($"[Lobby] {sessionId}（{Nickname.DisplayOf(playerName)}）加入房间 {room.RoomId} 座位 {seatNo}"
                + (isBot ? "（BOT）" : ""));

            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(seatNo);
            Host?.Respond(sessionId, res);
            Broadcast(room);
        }

        /// <summary>
        /// 【掉线重连 · 2026-11-05】把新会话接回保留中的座位，并补齐三样"掉线期间丢掉的东西"：
        ///   ① 房间状态（`RoomState`，客户端据此从大厅重新进入房间/战场）；
        ///   ② **整局快照**（客户端战场是从零重建的，没有快照就是一片空白）；
        ///   ③ **挂起中的决策请求**（掉线时服务端可能正在等他选牌，不重发就会一直卡住直到超时）。
        /// 顺序不能反：先绑座（网关要靠"座位 → 会话"寻址），再下发状态/快照/请求，最后广播让对手看到"已上线"。
        /// </summary>
        private void ReconnectToSeat(RoomSession room, RoomSeat seat, string sessionId, LobbyRequest req)
        {
            int seatNo = seat.Seat;
            seat.SessionId = sessionId;
            seat.Reserved = false;
            seat.ReservedAtTick = 0;
            // 【账号】把账号补到座位上（旧会话可能是在"账号功能还没上线"时入座的）。
            // 不覆盖已有值：座位原本记的账号才是权威，新会话能接回来只是因为它两者一致。
            string myAccount = AccountOf(sessionId);
            if (!string.IsNullOrEmpty(myAccount)) seat.AccountId = myAccount;
            room.LastActiveTick = Now();
            _sessionRoom[sessionId] = room.RoomId;

            // 旧绑定指向已经断开的会话，直接覆盖（MatchHost.BindSeat 会顺手清掉旧会话的反查项）
            try
            {
                room.Match?.BindSeat(seatNo, sessionId);
                room.Match?.SetHistoryDelta(seatNo, Host?.GetSession(sessionId)?.SupportsHistoryDelta == true);
            }
            catch (Exception ex) { Log($"[Lobby] 房间 {room.RoomId} 重连绑座异常：{ex.GetType().Name}: {ex.Message}"); }

            Log($"[Lobby] {sessionId}（{Nickname.DisplayOf(seat.PlayerName)}）重连回房间 {room.RoomId} 座位 {seatNo}");

            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(seatNo);
            Host?.Respond(sessionId, res);

            try { room.Match?.PushSnapshotToSeat(seatNo); }
            catch (Exception ex) { Log($"[Lobby] 房间 {room.RoomId} 重连补发快照异常：{ex.GetType().Name}: {ex.Message}"); }
            try { room.Match?.ResendPendingChoices(seatNo); }
            catch (Exception ex) { Log($"[Lobby] 房间 {room.RoomId} 重连补发决策请求异常：{ex.GetType().Name}: {ex.Message}"); }

            Broadcast(room);
            NoticeOpponent(room, seatNo, "对手已重新连接。");
        }

        /// <summary>
        /// 只给"另一个座位"发一条提示（不发给 <paramref name="exceptSeat"/>，也不给离线座位）。
        /// 掉线/重连这类事件必须用**非 `Disconnected`** 的错误码：客户端把 `Disconnected`
        /// 当作"被踢出/房间已关闭"，会把玩家直接赶回大厅。
        /// </summary>
        private void NoticeOpponent(RoomSession room, int exceptSeat, string text)
        {
            if (room == null) return;
            for (int s = 1; s <= 2; s++)
            {
                if (s == exceptSeat) continue;
                var seat = room.Seat(s);
                if (seat == null || !seat.Online || !IsConnected(seat.SessionId)) continue;
                Host?.Notice(seat.SessionId, LobbyErrorCode.None, text, room.RoomId);
            }
        }

        /// <summary>主动离开房间（协议请求）。</summary>
        private void HandleLeaveRoom(string sessionId, LobbyRequest req)
        {
            var room = CurrentRoom(sessionId);
            if (room == null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom);
                return;
            }
            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            Host?.Respond(sessionId, res);
            LeaveRoomInternal(room, sessionId, "玩家离开", notifySelf: false);
        }

        // ====================================================================
        // 房间：准备 / 卡组
        // ====================================================================

        private void HandleSetSeed(string sessionId, LobbyRequest req, RoomSession room)
        {
            var seat = room?.SeatOfSession(sessionId);
            if (seat == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            if (seat.Seat != room.HostSeat)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotHost, "只有房主可以设置种子。");
                return;
            }
            if (!room.IsLobbyPhase)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "开始后不能更改种子。");
                return;
            }
            int? seed = req.RoomSettings?.Seed;
            if (seed != room.Settings.Seed)
            {
                room.Settings.Seed = seed;
                // 对手准备时看到的是旧设置。电脑无需手动确认，保留它已有的准备状态。
                for (int i = 1; i <= 2; i++)
                    if (!room.Seat(i).IsBot) room.Seat(i).Ready = false;
                room.RefreshLobbyPhase();
                room.LastActiveTick = Now();
            }
            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(seat.Seat);
            Host?.Respond(sessionId, res);
            Broadcast(room);
        }

        private void HandleSetReady(string sessionId, LobbyRequest req, RoomSession room)
        {
            if (room == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            if (!room.IsLobbyPhase)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "当前阶段无法改变准备状态。");
                return;
            }
            var seat = room.SeatOfSession(sessionId);
            if (seat == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }

            if (req.Ready && !seat.IsBot && req.RoomSettings?.Seed != room.Settings.Seed)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "种子已变更，请确认后重新准备。");
                Broadcast(room);
                return;
            }

            if (req.Ready && !seat.DeckValid)
            {
                // D6：违规卡组点准备 → 报"卡组违规"，准备不生效
                string why = string.IsNullOrEmpty(seat.DeckError) ? "请先选择合法卡组。" : seat.DeckError;
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.InvalidDeck, $"卡组违规：{why}");
                Broadcast(room);
                return;
            }

            seat.Ready = req.Ready;
            seat.TrainingConsent = req.Ready && !seat.IsBot && req.TrainingConsent;
            room.RefreshLobbyPhase();
            room.LastActiveTick = Now();
            Log($"[Lobby] 房间 {room.RoomId} 座位 {seat.Seat}（{seat.PlayerName}）{(req.Ready ? "已准备" : "取消准备")} → 阶段 {room.Phase}");

            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(seat.Seat);
            Host?.Respond(sessionId, res);
            Broadcast(room);
        }

        private void HandleSelectDeck(string sessionId, LobbyRequest req, RoomSession room)
        {
            if (room == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            if (!room.IsLobbyPhase)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "当前阶段无法更换卡组。");
                return;
            }
            var seat = room.SeatOfSession(sessionId);
            if (seat == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }

            // 卡组锁定：已准备就不再接受更换（客户端下拉框已禁用，这里是**权威拒绝**，改包也绕不过）
            if (seat.Ready)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.DeckLocked,
                    "已准备：卡组已锁定，请先取消准备再更换卡组。");
                return;
            }

            bool ok = _deckValidator.Validate(req.DeckJson, req.DeckId, out var deck, out var deckName, out var count, out var err);
            seat.DeckValid = ok;
            if (ok)
            {
                seat.Deck = deck;
                seat.DeckName = string.IsNullOrWhiteSpace(req.DeckName) ? deckName : req.DeckName.Trim();
                seat.DeckCardCount = count;
                seat.DeckError = null;
                Log($"[Lobby] 房间 {room.RoomId} 座位 {seat.Seat} 卡组通过校验：{seat.DeckName}（{count} 张）");
            }
            else
            {
                seat.Deck = null;
                seat.DeckName = null;
                seat.DeckCardCount = 0;
                seat.DeckError = err ?? "卡组不合法";
                // 卡组失效则自动取消准备（否则会出现"已准备但卡组违规"的中间态）
                seat.Ready = false;
                Log($"[Lobby] 房间 {room.RoomId} 座位 {seat.Seat} 卡组违规：{seat.DeckError}");
            }
            room.RefreshLobbyPhase();
            room.LastActiveTick = Now();

            var res = ok ? LobbyResponse.Success(req.RequestId)
                         : LobbyResponse.Fail(req.RequestId, LobbyErrorCode.InvalidDeck, $"卡组违规：{seat.DeckError}");
            res.SessionId = sessionId;
            res.RoomState = room.ToState(IsConnected).ForViewer(seat.Seat);
            Host?.Respond(sessionId, res);
            Broadcast(room);
        }

        // ====================================================================
        // 房间：开始 / 踢人
        // ====================================================================

        private void HandleStartMatch(string sessionId, LobbyRequest req, RoomSession room)
        {
            if (room == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            var seat = room.SeatOfSession(sessionId);
            if (seat == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            if (seat.Seat != room.HostSeat)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotHost, "只有房主可以开始对局。");
                return;
            }
            if (!room.IsLobbyPhase)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "当前阶段无法开始对局。");
                return;
            }
            if (room.OccupiedCount < 2)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch,
                    "需要两个座位都在座才能开始（可点「加入 BOT」让电脑补位）。");
                return;
            }

            // D6：开局时**复检**双方卡组；任一方非法 → 不开始，并取消该方准备
            for (int s = 1; s <= 2; s++)
            {
                var st = room.Seat(s);
                if (st.DeckValid && st.Deck != null) continue;
                st.Ready = false;
                st.DeckValid = false;
                if (string.IsNullOrEmpty(st.DeckError)) st.DeckError = "未提交合法卡组";
                room.RefreshLobbyPhase();
                Log($"[Lobby] 房间 {room.RoomId} 开始被拒：座位 {s} 卡组违规（已取消其准备）");
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.InvalidDeck,
                    $"座位 {s} 卡组违规，已取消其准备：{st.DeckError}");
                Broadcast(room);
                return;
            }

            if (!room.BothReady)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch, "请双方确认房间设置并准备。");
                return;
            }

            if (_matchFactory == null)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.Internal, "服务端未装配对局工厂。");
                return;
            }

            room.Phase = RoomPhase.Starting;
            room.StartingAtTick = Now();
            Broadcast(room);

            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            Host?.Respond(sessionId, res);

            StartMatchInternal(room);
        }

        /// <summary>
        /// 建局（**时序固定**，见 PLAN §12.2）：创建对局宿主 → 绑座（1/2）→ StartServing → 推初始快照 → 进入 InMatch。
        /// 绑座必须先于 StartServing：网关的"座位→会话"解析在建局期即可能被调用（首个决策请求）。
        ///
        /// 【H1 修复】`_matchFactory`、`BindSeat`、`StartServing`、`PushSnapshot` **任一环节抛异常都整段回退**：
        /// 停止已装配的宿主 → 释放半成品装配 → 退回 `Waiting` + 取消双方准备 + 通知双方。
        /// 不这样做的话房间会永久停在 `Starting`（`Tick` 只回收空房与 `Finished`），既占满 `MaxRooms`，又让双方 UI 全灰。
        /// </summary>
        private void StartMatchInternal(RoomSession room)
        {
            IRoomMatchHost match = null;
            string failure = null;
            try
            {
                match = _matchFactory(room);
                if (match != null)
                {
                    room.Match = match;
                    match.OnGameOver = winner => OnMatchGameOver(room, winner);

                    for (int seat = 1; seat <= 2; seat++)
                    {
                        var sid = room.Seat(seat).SessionId;
                        match.BindSeat(seat, sid);
                        match.SetHistoryDelta(seat, Host?.GetSession(sid)?.SupportsHistoryDelta == true);
                    }
                    match.StartAndPublish();
                }
            }
            catch (Exception ex)
            {
                failure = $"{ex.GetType().Name}: {ex.Message}";
                Log($"[Lobby] 房间 {room.RoomId} 建局异常：{failure}");
            }

            if (match == null || failure != null)
            {
                AbortStart(room, failure ?? "服务端未装配对局工厂。");
                return;
            }

            room.Phase = RoomPhase.InMatch;
            room.Summary = null;          // 上一局的结果横幅不带到新一局（M5 允许 Waiting 阶段保留 Summary）
            room.LastActiveTick = Now();
            Log($"[Lobby] 房间 {room.RoomId} 对局开始（座位1={room.Seat(1).PlayerName} / 座位2={room.Seat(2).PlayerName}）");
            Broadcast(room);

            // 【第0回合·调度步骤】广播之后再进第 0 回合：先把阶段置为 Mulligan 并下发一份快照，
            // 客户端据此弹调度框；调度选择**由客户端主动上报**（不做服务端主动下发，避免请求早于订阅而丢失），
            // 双方上报齐了自动结算并开始第 1 回合。
            try
            {
                room.Match?.StartMulligan();
            }
            catch (Exception ex)
            {
                Log($"[Lobby] 房间 {room.RoomId} 进入第0回合调度步骤异常：{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>【H1】建局失败回退：常见于对局装配抛异常。绝不把房间留在 `Starting`。</summary>
        private void AbortStart(RoomSession room, string reason)
        {
            if (room.Match != null)
            {
                try { room.Match.StopServing(); }
                catch (Exception ex) { Log($"[Lobby] 建局回退时 StopServing 异常：{ex.Message}"); }
                room.Match = null;
            }
            room.Phase = RoomPhase.Waiting;
            room.Seat(1).Ready = false;
            room.Seat(2).Ready = false;
            room.LastActiveTick = Now();

            try { OnMatchAssemblyReleased?.Invoke(room); }
            catch (Exception ex) { Log($"[Lobby] 释放半成品对局装配异常：{ex.Message}"); }

            Log($"[Lobby] 房间 {room.RoomId} 建局失败，已退回等待阶段（{reason}）");
            Broadcast(room);
            NoticeRoom(room, LobbyErrorCode.Internal, $"建局失败，已退回准备阶段：{reason}");
        }

        private void OnMatchGameOver(RoomSession room, int winnerSeat)
        {
            if (room.Phase == RoomPhase.Closed) return;
            room.Summary = new MatchSummary
            {
                WinnerSeat = winnerSeat,
                // winnerSeat == 0 ＝ 平局（双方同时抓牌失败且同分，见 `PlayerManager.ResolveDrawFailures`）
                Reason = winnerSeat == 1 || winnerSeat == 2 ? $"座位 {winnerSeat} 获胜" : "平局",
            };
            room.Phase = RoomPhase.Finished;
            room.FinishedAtTick = Now();
            Log($"[Lobby] 房间 {room.RoomId} 对局结束：获胜座位 {winnerSeat}" +
                $"（结果展示 {_config.MatchResultDisplaySeconds}s 后自动回到本房间）");
            Broadcast(room);
            // M5：若是"对手掉线/退出"导致只剩一人，房间不能停在 Finished（重开永远等不到对方）。
            // 此处 **不清掉线保留座**（dropOffline: false）：结果展示期间座位保持原样，
            // 清理统一放到 `ReuseRoomAfterMatch`（展示结束、真正回到房间那一刻）。
            RecoverIfOpponentGone(room, "对手已离开（掉线或退出）", dropOffline: false);
        }

        /// <summary>
        /// 【M5】对局结束（或结束后有人离座）且房里只剩一人时，把房间退回 `Waiting`：
        ///   · 否则房间以"1 人 / Finished"的形态卡住 —— 它在大厅列表里长时间不可加入，留下的一方也开不了下一局；
        ///   · `Summary` 清空：结果只在**战场页**展示，房间页不再显示任何结果横幅。
        ///
        /// 【赛后清座 · 2026-11-06】`dropOffline=true` 时先清掉「保留中但没回来」的座位再判人数：
        ///   否则 1 名在线玩家 + 1 个掉线保留座会让 `OccupiedCount` 恒为 2，房间永远退不回 `Waiting`。
        /// `OnMatchGameOver` 必须传 `false` —— 那一刻掉线者的座位要留到**结果展示结束**，
        /// 否则投降方会被瞬间切回房间页、看不到获胜横幅。
        /// </summary>
        private void RecoverIfOpponentGone(RoomSession room, string reason, bool dropOffline = true)
        {
            if (room == null || room.Phase != RoomPhase.Finished) return;
            if (dropOffline) DropOfflineSeats(room, reason);
            // 【加入 BOT】只剩 BOT（真人全走了）等同"房间无人"：BOT 不能自己开下一局。
            if (room.HumanCount == 0) { CloseRoom(room, "房间无人"); return; }
            if (room.OccupiedCount >= 2) return;

            room.Phase = RoomPhase.Waiting;
            room.Summary = null;
            for (int s = 1; s <= 2; s++) room.Seat(s).Ready = false;
            room.LastActiveTick = Now();
            Log($"[Lobby] 房间 {room.RoomId} 只剩 {room.OccupiedCount} 人，退回等待阶段（{reason}）");
            Broadcast(room);
            NoticeRoom(room, LobbyErrorCode.Disconnected, $"{reason}，房间已回到等待状态（可等新玩家加入，或点「退出房间」）。");
        }

        /// <summary>
        /// 【赛后清座 · 2026-11-06】把「保留中且没有在线会话」的座位直接清掉（座位号不回退）。
        ///
        /// 需求：「对方掉线、我投降 → 回到房间页时该掉线玩家已被踢掉」。
        /// 适用场景是**任何**对局结束回房（投降 / 超时判负 / 正常分出胜负）：
        /// 保留座位的意义只到本局结束为止，赛后它还占着座位就等于让留下的人永远开不了下一局。
        /// 被清座者若之后又回来点「加入」，按普通加入处理（未开局 ⇒ 空位优先，见 `HandleJoinRoom`）。
        /// </summary>
        /// <returns>被清掉的座位数。</returns>
        private int DropOfflineSeats(RoomSession room, string reason)
        {
            if (room == null) return 0;
            int dropped = 0;
            for (int s = 1; s <= 2; s++)
            {
                var seat = room.Seat(s);
                if (seat == null || !seat.Reserved) continue;
                if (seat.Online && IsConnected(seat.SessionId)) continue;   // 已重连回来：不动
                Log($"[Lobby] 房间 {room.RoomId} 座位 {s}（{Nickname.DisplayOf(seat.PlayerName)}）掉线未归，清座（{reason}）");
                room.ClearSeat(s);
                dropped++;
            }
            if (dropped > 0) room.TransferHostIfNeeded();
            return dropped;
        }

        private void HandleKick(string sessionId, LobbyRequest req, RoomSession room)
        {
            if (room == null) { Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotInRoom); return; }
            var seat = room.SeatOfSession(sessionId);
            if (seat == null || seat.Seat != room.HostSeat)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.NotHost, "只有房主可以踢人。");
                return;
            }
            var target = room.Seat(req.TargetSeat);
            if (target == null || !target.Occupied || req.TargetSeat == room.HostSeat)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.InvalidSeat, "目标座位无效或为房主自己。");
                return;
            }
            // 【H2 修复】阶段守卫：`Kick` 原先只校验"我是房主"，对局中踢对手会走 `LeaveRoomInternal` 的
            // InMatch 分支 → `ForfeitSeat(对手)` → 房主凭空获胜（可被主动利用）。对局中一律拒绝，等结束后再踢。
            if (!room.IsLobbyPhase && room.Phase != RoomPhase.Finished)
            {
                Host?.RespondFail(Host?.GetSession(sessionId), req, LobbyErrorCode.PhaseMismatch,
                    "对局进行中不能踢人（请等本局结束）。");
                return;
            }

            string kickedSession = target.SessionId;
            var res = LobbyResponse.Success(req.RequestId);
            res.SessionId = sessionId;
            Host?.Respond(sessionId, res);

            Host?.Notice(kickedSession, LobbyErrorCode.Disconnected, "你已被房主移出房间。", room.RoomId);
            LeaveRoomInternal(room, kickedSession, "被房主移出", notifySelf: false, forceClear: true);
        }

        /// <summary>
        /// 【实时昵称 · 2026-11-06】大厅内改昵称：改完即生效，**不必点「连接服务器」重连**。
        ///
        /// 守卫与理由：
        ///   · **房间内拒绝**（`PhaseMismatch`）：重连识别靠「完整昵称逐字符一致」，进房后改名会让
        ///     掉线后的自己接不回原座位，对手看到的显示名也会莫名变化 ⇒ 昵称在房间内锁定。
        ///   · 与 Hello 走**同一套** `Nickname.Normalize` + `IsValid`，避免两条路径的长度/字符规则分叉。
        ///   · **幂等**：与当前昵称一致时不写状态、不记日志，直接回成功（客户端防抖可能重发同一条）。
        /// </summary>
        private void HandleUpdateName(string sessionId, LobbyRequest req)
        {
            var session = Host?.GetSession(sessionId);
            if (session == null) return;

            if (!string.IsNullOrEmpty(RoomOfSession(sessionId)))
            {
                Host.RespondFail(session, req, LobbyErrorCode.PhaseMismatch,
                    "房间内不能修改昵称，请先退出房间回到大厅。");
                return;
            }

            string name = Nickname.Normalize(req.PlayerName);
            if (!Nickname.IsValid(name, _config.NameMaxLen))
            {
                Host.RespondFail(session, req, LobbyErrorCode.NameInvalid,
                    $"昵称不合法：长度需在 1–{Script.IO.WebSafeText.Int(_config.NameMaxLen)} 字符之间（可写成「昵称#后缀」）。");
                return;
            }

            if (!Nickname.SameIdentity(session.PlayerName, name))
            {
                Log($"[Lobby] 会话 {sessionId} 昵称变更：{Nickname.DisplayOf(session.PlayerName)} → {Nickname.DisplayOf(name)}");
                session.PlayerName = name;
            }

            Host.Respond(session, LobbyResponse.Success(req.RequestId));
        }

        /// <summary>
        /// 【结果展示结束 → 自动复用房间】关闭本局宿主并回到"同一房间 / 双方未准备"：
        ///   · 房间号、座位、房主、卡组全部保留（与旧"再来一局"一致），房主再点「开始对局」即可开下一局；
        ///   · `Summary` 清空（结果只在战场页展示，房间页不再显示结果横幅）；
        ///   · 由 `Tick` 在 `Finished` 停留超过 `MatchResultDisplaySeconds` 后驱动，**无需任何玩家操作**。
        /// </summary>
        private void ReuseRoomAfterMatch(RoomSession room)
        {
            if (room == null || room.Phase != RoomPhase.Finished) return;

            if (room.Match != null)
            {
                try { room.Match.StopServing(); } catch (Exception ex) { Log($"[Lobby] StopServing 异常：{ex.Message}"); }
                room.Match = null;
            }
            // 释放对局装配（与 AbortStart 一致），避免对局场景/节点残留
            try { OnMatchAssemblyReleased?.Invoke(room); }
            catch (Exception ex) { Log($"[Lobby] 释放对局装配异常：{ex.Message}"); }

            // 【赛后清座 · 2026-11-06】"回到房间"这一刻，把掉线且没回来的座位清掉（需求：投降后回房踢掉掉线玩家）。
            // 放在 StopServing 之后：此时对局已停，清座不会再牵动对局座位绑定。
            int dropped = DropOfflineSeats(room, "对局结束回房，清理掉线未归的座位");
            // 【加入 BOT】只剩 BOT 时房间同样解散（真人都不在了，没人会点下一局）。
            if (room.HumanCount == 0)
            {
                CloseRoom(room, "对局结束后无人在座");
                return;
            }

            room.Summary = null;
            room.Phase = RoomPhase.Waiting;
            for (int s = 1; s <= 2; s++) room.Seat(s).Ready = false;
            room.LastActiveTick = Now();
            Log($"[Lobby] 房间 {room.RoomId} 结果展示结束：本局已关闭，自动回到本房间"
                + $"（{room.OccupiedCount} 人未准备，卡组保留{(dropped > 0 ? $"，清理掉线座位 {dropped} 个" : "")}）");
            Broadcast(room);
        }

        // ====================================================================
        // 离开 / 销毁 / 超时
        // ====================================================================

        /// <summary>
        /// 离开处理（主动离开、掉线、被踢共用）。
        ///
        /// 【掉线重连 · 2026-11-05】对局中**掉线**与**主动退出**从此分开：
        ///   · 掉线（`disconnected=true`，即 `OnSessionLeft` 链路）→ **不判负**，座位转 `ReserveSeat`，
        ///     等原玩家以「完整昵称完全一致」的会话重连；判负只由"有行动权 3 分钟不动"（`MatchHost` 计时）触发。
        ///   · 主动退出（`LeaveRoom` 请求）→ 仍按 D5 判该方认负 —— 玩家自己放弃，不能靠断网逃避。
        ///   · 未开局阶段掉线 → 直接清座（需求确认：房间等待阶段不保留座位，避免另一人被死座卡住）。
        /// </summary>
        private void LeaveRoomInternal(RoomSession room, string sessionId, string reason, bool notifySelf,
                                       bool forceClear = false, bool disconnected = false)
        {
            if (room == null || string.IsNullOrEmpty(sessionId)) return;
            var seat = room.SeatOfSession(sessionId);
            _sessionRoom.Remove(sessionId);

            if (seat == null)
            {
                // 会话已不在座位（可能刚刚已被清）——仍需在无人时销毁房间
                if (room.HumanCount == 0) CloseRoom(room, reason);
                return;
            }
            int seatNo = seat.Seat;

            if (room.Phase == RoomPhase.InMatch && room.Match != null && disconnected && !forceClear
                && !seat.IsBot)
            {
                // 【掉线重连】保留座位，不判负、不释放、不转移房主
                // （【加入 BOT】BOT 座位不进这个分支：电脑不会"重连回来"，保留只会让对局/房间
                //   一直挂到一个永远不会到达的会话上，所以它按"退出"处理 —— 对局中则判它负。）
                try { room.Match.UnbindSession(sessionId); } catch { /* 旧会话已断，解绑失败可忽略 */ }
                room.ReserveSeat(seatNo, Now());
                room.LastActiveTick = Now();
                Log($"[Lobby] 房间 {room.RoomId} 座位 {seatNo}（{Nickname.DisplayOf(seat.PlayerName)}）掉线："
                    + "座位保留等待重连（不判负；行动权 3 分钟未行动才判负）");
                Broadcast(room);
                // 只提醒**对手**（掉线者自己收不到，勿用 `Disconnected` 码：
                // 客户端把该码当"被踢/房间关"处理，会把人直接赶回大厅）
                NoticeOpponent(room, seatNo, "对手已掉线：座位保留等待重连（轮到其行动时 3 分钟内未回来将判负）。");
                return;
            }

            if (room.Phase == RoomPhase.InMatch && room.Match != null)
            {
                Log($"[Lobby] 房间 {room.RoomId} 座位 {seatNo} 在对局中主动离开（{reason}）→ 判该方认负（D5）");
                try { room.Match.ForfeitSeat(seatNo, reason); }
                catch (Exception ex) { Log($"[Lobby] ForfeitSeat 异常：{ex.Message}"); }
                // 对局结束会经 OnMatchGameOver 置 Finished 并广播；此处继续走座位释放
            }
            else if (room.Match != null)
            {
                try { room.Match.UnbindSession(sessionId); } catch { /* 已结束的宿主允许失败 */ }
            }

            // 座位立即释放（座位号不回退：另一名玩家的座位号保持不变）。
            room.ClearSeat(seatNo);
            bool hostChanged = room.TransferHostIfNeeded();
            room.LastActiveTick = Now();
            if (room.IsLobbyPhase) room.RefreshLobbyPhase();
            Log($"[Lobby] 房间 {room.RoomId} 座位 {seatNo} 已释放（{reason}）{(hostChanged ? $"，房主转移至座位 {room.HostSeat}" : "")}");

            if (notifySelf) Host?.Notice(sessionId, LobbyErrorCode.Disconnected, reason, room.RoomId);

            // 【加入 BOT】**只剩 BOT ⇒ 房间解散**（用户口径：玩家退出房间时若房里只剩 BOT，房间解散）。
            // 用 HumanCount 而不是 OccupiedCount：BOT 座位上确实还挂着一条活连接，
            // 但它不会点「开始对局」，留着房间只会在大厅列表里挂一间永远开不起来的房。
            if (room.HumanCount == 0)
            {
                CloseRoom(room, "房间无人（仅剩 BOT）");
                return;
            }
            // M5：结束后有人离开 → 房间退回等待（否则留下的一方重开永远等不到对方）
            RecoverIfOpponentGone(room, "对手已离开");
            Broadcast(room);
        }

        /// <summary>
        /// 关闭房间（销毁并从注册表移除）。
        /// 【M1 修复】先把 `Phase = Closed` 的**房间状态下发给在座客户端**（客户端据此回大厅并提示），再清座位、
        /// 移出注册表。不能走 `Broadcast`：它对 `Closed` 会提前返回，导致客户端侧 `Closed` 分支成了永远收不到的死代码，
        /// 玩家在"房间超时销毁/服务端停止/被踢空"时只能自己点「退出房间」。
        /// </summary>
        private void CloseRoom(RoomSession room, string reason)
        {
            if (room == null || room.Phase == RoomPhase.Closed) return;
            if (room.Match != null)
            {
                try { room.Match.StopServing(); } catch { }
                room.Match = null;
            }

            room.Phase = RoomPhase.Closed;
            int notified = 0;
            for (int s = 1; s <= 2; s++)
            {
                var seat = room.Seat(s);
                if (!seat.Occupied || !IsConnected(seat.SessionId)) continue;
                // 房间状态（Phase=Closed）先于任何后续状态变化发出，保证客户端看到的是"房间已关闭"
                Host?.SendRoomState(seat.SessionId, s, room.ToState(IsConnected));
                notified++;
            }
            if (notified > 0) Log($"[Lobby] 房间 {room.RoomId} 已向 {notified} 个在座会话下发 Closed 状态（客户端据此回大厅）");

            for (int s = 1; s <= 2; s++)
            {
                if (room.Seat(s).SessionId != null) _sessionRoom.Remove(room.Seat(s).SessionId);
                room.ClearSeat(s);
            }
            _rooms.Remove(room.RoomId);
            Log($"[Lobby] 房间 {room.RoomId} 已关闭（{reason}），当前房间数 {_rooms.Count}");
            OnRoomClosed?.Invoke(room);
        }

        /// <summary>
        /// 每帧驱动（服务端入口调用）：
        ///   · 【结果展示】`Finished` 超过 `MatchResultDisplaySeconds` → 自动复用房间回到等待阶段（无需玩家操作）；
        ///   · 结束后超过 `FinishedRoomTtlSeconds` 无人操作 → 销毁；长时间无人在座的房间（异常情况兜底）→ 销毁；
        ///   · 【H1 兜底】卡在 `Starting` 超过 `StartingGraceMs` 的房间 → 回退 `Waiting`；
        ///   · 【M7】空闲超过 `SessionIdleTimeoutSeconds` 且**不在任何房间**的会话 → 回收连接槽位。
        /// </summary>
        public void Tick(double delta)
        {
            if (delta <= 0) return;
            _idleAccum += delta;
            if (_idleAccum < 1.0) return;    // 每秒检查一次即可
            _idleAccum = 0;

            long now = Now();
            // ① 结果展示到点 → 自动复用房间（先于"超时销毁"，保证房间回到等待阶段而不是被销毁）
            SweepFinishedRooms(now);

            // ② 【行动权超时 · 2026-11-05】驱动每场对局的 3 分钟计时（纯托管层只喂时间，判定在 `MatchHost`）
            TickMatchClocks(now);

            var toClose = new List<RoomSession>();
            foreach (var room in _rooms.All)
            {
                // 【加入 BOT】只剩 BOT 的房间也回收：真人走了就没人推进这间房了。
                if (room.HumanCount == 0) { toClose.Add(room); continue; }
                if (room.Phase == RoomPhase.Finished &&
                    now - room.FinishedAtTick > _config.FinishedRoomTtlSeconds * 1000L)
                    toClose.Add(room);
            }
            foreach (var room in toClose) CloseRoom(room, "超时");

            SweepStartingRooms(now);
            SweepIdleSessions(now);
        }
        private double _idleAccum;

        /// <summary>
        /// 【结果展示 → 自动回房】`Finished` 停留超过 `MatchResultDisplaySeconds`（战场页展示获胜者的时长）后，
        /// 自动关闭本局并复用原房间回到等待阶段；期间无需玩家点击任何按钮。
        /// </summary>
        private void SweepFinishedRooms(long now)
        {
            int secs = _config.MatchResultDisplaySeconds;
            long limit = (secs > 0 ? secs : 0) * 1000L;
            List<RoomSession> done = null;
            foreach (var room in _rooms.All)
            {
                if (room.Phase != RoomPhase.Finished) continue;
                if (now - room.FinishedAtTick <= limit) continue;
                (done ??= new List<RoomSession>()).Add(room);
            }
            if (done == null) return;
            foreach (var room in done) ReuseRoomAfterMatch(room);
        }

        /// <summary>
        /// 【行动权超时 · 2026-11-05】每秒驱动一次所有进行中对局的计时器。
        /// 判负由 `IRoomMatchHost.Tick` 内部完成（到点调 `ForfeitSeat` → `OnGameOver` → 房间转 `Finished`），
        /// 本层只负责"喂时间"与兜住异常 —— 房间状态机不应该因为一场对局的计时异常而整体停摆。
        /// </summary>
        private void TickMatchClocks(long now)
        {
            foreach (var room in _rooms.All)
            {
                if (room.Phase != RoomPhase.InMatch || room.Match == null) continue;
                try { room.Match.Tick(now); }
                catch (Exception ex) { Log($"[Lobby] 房间 {room.RoomId} 行动权计时异常：{ex.GetType().Name}: {ex.Message}"); }
            }
        }

        /// <summary>【H1 兜底】`Starting` 停留超时的房间退不回 `InMatch` 也不能永远占位（异常残留的唯一出口）。</summary>
        private void SweepStartingRooms(long now)
        {
            List<RoomSession> stuck = null;
            foreach (var room in _rooms.All)
            {
                if (room.Phase != RoomPhase.Starting) continue;
                if (now - room.StartingAtTick <= StartingGraceMs) continue;
                (stuck ??= new List<RoomSession>()).Add(room);
            }
            if (stuck == null) return;
            foreach (var room in stuck) AbortStart(room, $"建局超时（>{StartingGraceMs / 1000}s 未进入对局）");
        }

        /// <summary>
        /// 回收失联连接。分三档（秒；≤0 = 关闭该档）：
        ///   · 不在任何房间 —— `SessionIdleTimeoutSeconds`（默认 300）
        ///   · 在房间（等待/准备）—— 同上
        ///   · 对局中 —— `MatchIdleTimeoutSeconds`（默认 900；桌游思考窗口刻意放宽）
        ///
        /// 【幽灵连接·2026-10-20 修复】原实现 `if (RoomOfSession(sid) != null) continue;` 让"在房会话"**永远**不被回收：
        /// 客户端进程被杀 / 断网 / 休眠形成 TCP 半开时服务端收不到 close 帧，座位被永久占住 ⇒ 房间永不判空、
        /// 房间数不再回落（实测日志：50 次建连 / 48 次断开，残留 2 个死会话把房间 r2 占死，房间数长期停在 1），
        /// 持续累积还会吃光 `MaxConnections`（16）导致新玩家直接 `ServerFull`。
        ///
        /// 现在靠**客户端心跳**（`ClientSession` 每 15s 一条 `Ping`，服务端只刷新 `LastMessageTick`）：
        /// 正常思考时心跳照发，玩家想多久都不会被踢；只有心跳彻底停止才算失联。
        /// `HeartbeatSeen` 是能力协商 —— 旧客户端不发心跳，仍走原规则（在房不回收），避免"服务端先升级就误伤旧客户端"。
        /// </summary>
        private void SweepIdleSessions(long now)
        {
            if (Host == null) return;
            int idleLimit = _config.SessionIdleTimeoutSeconds;
            int matchLimit = _config.MatchIdleTimeoutSeconds;

            foreach (var sid in new List<string>(Host.SessionIds))
            {
                var info = Host.GetSession(sid);
                if (info == null) continue;

                var room = CurrentRoom(sid);
                int limit;
                string where;
                if (room == null)
                {
                    if (idleLimit <= 0) continue;
                    limit = idleLimit;
                    where = "不在房间";
                }
                else
                {
                    // 在房/对局中：只有发过心跳的新版客户端才做失联回收（旧客户端保持原行为，不踢）。
                    if (!info.HeartbeatSeen) continue;
                    if (room.Phase == RoomPhase.InMatch)
                    {
                        if (matchLimit <= 0) continue;
                        limit = matchLimit;
                        where = "对局中";
                    }
                    else
                    {
                        if (idleLimit <= 0) continue;
                        limit = idleLimit;
                        where = $"房间 {room.RoomId}（{room.Phase}）";
                    }
                }

                if (now - info.LastMessageTick <= limit * 1000L) continue;
                Log($"[Lobby] 会话 {sid}（{info.PlayerName ?? "未登录"}，{where}）失联超过 {limit}s，回收连接并释放座位");
                Host.Notice(sid, LobbyErrorCode.Disconnected, "长时间无响应，连接已断开。");
                Host.Disconnect(sid, "idle timeout");
            }
        }

        // ====================================================================
        // 工具
        // ====================================================================

        private RoomSession CurrentRoom(string sessionId)
        {
            string rid = RoomOfSession(sessionId);
            var room = _rooms.Get(rid);
            if (room == null && rid != null) _sessionRoom.Remove(sessionId);   // 表与注册表自愈
            return room;
        }

        private string PlayerName(string sessionId)
            => Host?.GetSession(sessionId)?.PlayerName ?? "玩家";

        /// <summary>【账号】该会话绑定的账号 id（未启用账号功能 / 临时游客时为 null）。</summary>
        private string AccountOf(string sessionId) => Host?.GetSession(sessionId)?.AccountId;

        private bool IsConnected(string sessionId) => Host?.IsConnected(sessionId) ?? false;

        private static long Now() => Environment.TickCount64;

        /// <summary>向房间内所有在座且已连接的会话广播房间状态（按查看者裁剪，D7）。</summary>
        public void Broadcast(RoomSession room)
        {
            if (room == null || room.Phase == RoomPhase.Closed) return;
            for (int s = 1; s <= 2; s++)
            {
                var seat = room.Seat(s);
                if (!seat.Occupied) continue;
                if (!IsConnected(seat.SessionId)) continue;
                Host?.SendRoomState(seat.SessionId, s, room.ToState(IsConnected));
            }
        }

        private void NoticeRoom(RoomSession room, LobbyErrorCode code, string text)
        {
            for (int s = 1; s <= 2; s++)
            {
                var seat = room.Seat(s);
                if (!seat.Occupied) continue;
                // 【2026-10-17】与 Broadcast / CloseRoom 的在线判断对齐：
                // 原来只判 Occupied，批量断开时会继续向已关闭的 peer 发包（原生 ERROR + 堆栈）。
                if (!IsConnected(seat.SessionId)) continue;
                Host?.Notice(seat.SessionId, code, text, room.RoomId);
            }
        }

        private void Log(string msg) { if (LogHook != null) LogHook(msg); else Console.WriteLine(msg); }
    }
}
