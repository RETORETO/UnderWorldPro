using System;
using Godot;
using Script.IO;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【加入 BOT · 2026-11-09】**联机房间里的电脑座位**：房主进程内多养一条客户端会话。
    ///
    /// 需求（用户 2026-11-09）：
    ///   · 联机房间加一个「加入 BOT」按钮，只有房主、且房里还有空位时能点；
    ///   · BOT 在房里时，房主**可以看到也可以替它选卡组**；
    ///   · 这种对局的基本逻辑与「单人测试模式」一致，但**不能切换视角**；
    ///   · BOT 与玩家一样占一个位置、可被房主踢出；只剩 BOT 时房间解散（服务端 `HumanCount`）。
    ///
    /// 为什么是"又一条真实连接"而不是服务端内置 AI：
    ///   单机模式已经是「内嵌服务端 + 两条真实 `ClientSession`」，BOT 只是第二条会话上的
    ///   <see cref="SmartBotClient"/>。联机沿用同一条链路 —— 服务端把决策请求真实发给它、
    ///   它把真实意图回上去，走的是与真人**完全一样**的校验与快照路径。
    ///   服务端不需要"凭空造一个会打牌的座位"（那是另一套规则实现，迟早与真人对局分叉）。
    ///
    /// 生命周期挂在 `GameManager` 子树（**不能挂在房间页/战场页**）：
    ///   页面会随 `GoToState` 反复重建（房间页 → 战场 → 房间页），而这条会话必须横跨全程。
    ///   `LocalMatchLauncher` 出于同样的理由挂在同一层。
    ///
    /// 大厅流程由本类代跑、`SmartBotClient` 只跑对局决策（`autoLobby=false`）：
    ///   BOT 不能自己挑卡组（玩家看不到它挑了啥），所以卡组由房主在房间页代选
    ///   （<see cref="SubmitDeck"/>），本类负责把"选完 → 等待校验 → 自动准备"接上。
    /// </summary>
    public partial class OnlineBotSeat : Node
    {
        /// <summary>挂到 `GameManager` 子树时的节点名。</summary>
        public const string NodeName = "OnlineBotSeat";

        /// <summary>BOT 昵称的主体（服务端显示为「BOT（座位N）」）。</summary>
        public const string BotDisplayName = "BOT";

        private enum Stage
        {
            Connecting,   // 已建会话，等 Hello 应答
            Joining,      // 已发 JoinRoom(JoinAsBot)，等房间状态
            InRoom,       // 已在房内（大厅 + 对局都由本类/Bot 各自推进）
            Failed,
        }

        /// <summary>握手 + 入房的兜底超时（秒）。正常 <1s，8s 只防"永远卡在 Connecting"。</summary>
        private const double JoinTimeoutSeconds = 8.0;

        private static OnlineBotSeat _instance;

        /// <summary>当前活着的 BOT 座位（没有/已释放时为 null）。</summary>
        public static OnlineBotSeat Instance
        {
            get
            {
                if (_instance == null) return null;
                if (!GodotObject.IsInstanceValid(_instance)) { _instance = null; return null; }
                return _instance;
            }
        }

        /// <summary>本进程是否已有 BOT 在房里（按钮据此置灰）。</summary>
        public static bool IsActive
        {
            get
            {
                var inst = Instance;
                return inst != null && inst._stage == Stage.InRoom;
            }
        }

        private ClientSession _session;
        private SmartBotClient _bot;
        private Stage _stage = Stage.Connecting;
        private double _stageElapsed;
        private string _roomId;
        private string _botName;
        private Action<string> _onFailed;
        private bool _stopping;

        /// <summary>卡组已提交、等校验通过后自动准备（房主替 BOT 选完卡组不必再点一次"准备"）。</summary>
        private bool _autoReadyPending;

        /// <summary>最近一次失败原因（成功后为 null）。</summary>
        public string LastError { get; private set; }

        /// <summary>BOT 的座位号（1/2；未入房为 0）。</summary>
        public int Seat => _session?.MySeat ?? 0;

        /// <summary>BOT 自己视角的房间状态（未入房为 null）。</summary>
        public RoomState Room => _session?.CurrentRoom;

        /// <summary>BOT 是否已在房内。</summary>
        public bool IsInRoom => _stage == Stage.InRoom && Room != null && Seat > 0;

        /// <summary>BOT 是否已失败（UI 据此提示"电脑没进来"）。</summary>
        public bool IsFailed => _stage == Stage.Failed;

        /// <summary>BOT 座位自己的卡组状态（本人视角，因此卡组名/违规原因可见）。</summary>
        public RoomSeatState MySeatState => IsInRoom ? Room?.SeatState(Seat) : null;

        /// <summary>BOT 撞上的服务端地址（诊断用）。</summary>
        public string BotName => _botName;

        // ==================== 启动 / 停止 ====================

        /// <summary>
        /// 拉起一个 BOT 并让它加入 <paramref name="roomId"/>。
        /// 返回 false 时 <paramref name="error"/> 是可直接展示给玩家的原因（同步失败，例如场景树不可用）。
        /// 异步失败（连不上、房间已满）走 <paramref name="onFailed"/>。
        /// </summary>
        public static bool Start(string host, ushort port, string roomId, string botName,
                                 Action<string> onFailed, out string error)
        {
            error = null;

            // 幂等：已经有一个在跑就不重复起（重复点「加入 BOT」不该塞两台电脑）
            var existing = Instance;
            if (existing != null)
            {
                if (existing._stage != Stage.Failed) return true;
                existing.Stop();
            }

            if (string.IsNullOrEmpty(roomId))
            {
                error = "没有可加入的房间。";
                return false;
            }

            var parent = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            if (parent == null)
            {
                error = "场景树不可用，无法挂载 BOT。";
                return false;
            }

            var node = new OnlineBotSeat
            {
                Name = NodeName,
                _roomId = roomId,
                _botName = string.IsNullOrEmpty(botName) ? BuildBotName() : botName,
                _onFailed = onFailed,
                _stage = Stage.Connecting,
            };
            parent.AddChild(node);   // 触发 _Ready（登记静态实例）

            try
            {
                node._session = ClientSession.Connect(host, port, node._botName);
            }
            catch (Exception ex)
            {
                node.Stop();
                error = "无法建立 BOT 连接：" + ex.Message;
                return false;
            }

            if (node._session.UnsupportedOnWeb)
            {
                node.Stop();
                error = "当前平台无法建立第二条连接，不能加入电脑。";
                return false;
            }

            // 【掉线重连】显式声明：机器人**永远不扣留**决策请求（它没有 UI，扣住就没人答）。
            node._session.HoldChoiceWithoutListener = false;
            node._session.OnNotice += node.OnNotice;
            node._session.OnRoomState += node.OnRoomState;

            GD.Print($"[OnlineBotSeat] 正在把 BOT「{node._botName}」送进房间 {roomId}（{host}:{WebSafeText.Int(port)}）");
            return true;
        }

        /// <summary>只在运行时停止（收口点用，避免各处重复判空）。</summary>
        public static void StopIfRunning()
        {
            var inst = Instance;
            inst?.Stop();
        }

        /// <summary>停止并释放这条 BOT 会话（幂等）。服务端会按"离开房间"清掉该座位。</summary>
        public void Stop()
        {
            if (_stopping) return;
            _stopping = true;
            try
            {
                if (_session != null)
                {
                    _session.OnNotice -= OnNotice;
                    _session.OnRoomState -= OnRoomState;
                    try { _session.Dispose(); } catch { /* 已释放则忽略 */ }
                    _session = null;
                }
                _bot = null;      // 非 Node，会话释放后跟着丢掉即可
                _stage = Stage.Failed;
            }
            finally
            {
                _stopping = false;
            }

            if (_instance == this) _instance = null;
            if (GodotObject.IsInstanceValid(this)) QueueFree();
            GD.Print("[OnlineBotSeat] BOT 已退出");
        }

        public override void _Ready() => _instance = this;

        public override void _ExitTree()
        {
            if (_session != null)
            {
                try
                {
                    _session.OnNotice -= OnNotice;
                    _session.OnRoomState -= OnRoomState;
                    _session.Dispose();
                }
                catch { /* 忽略 */ }
                _session = null;
            }
            _bot = null;
            if (_instance == this) _instance = null;
            base._ExitTree();
        }

        // ==================== 每帧推进 ====================

        public override void _Process(double delta)
        {
            if (_session == null || _stage == Stage.Failed) return;

            // 传输层由本类独占驱动（`SmartBotClient` 是 `autoPoll=false`：同一个 peer 一帧 poll 两次会丢包）
            _session.Poll();
            if (_session.LinkFailed) { Fail("BOT 与服务端的连接失败。"); return; }

            switch (_stage)
            {
                case Stage.Connecting:
                    _stageElapsed += delta;
                    if (_stageElapsed > JoinTimeoutSeconds) { Fail("BOT 连接服务端超时。"); return; }
                    if (!_session.IsHelloAcked) return;
                    _session.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = _roomId, JoinAsBot = true });
                    _stageElapsed = 0;
                    _stage = Stage.Joining;
                    GD.Print($"[OnlineBotSeat] BOT「{_botName}」已登录大厅，正在加入房间 {_roomId}");
                    break;

                case Stage.Joining:
                    _stageElapsed += delta;
                    if (_stageElapsed > JoinTimeoutSeconds) { Fail("BOT 加入房间超时（房间可能已满/已开局）。"); return; }
                    // 🔴 这里**不能**用 `IsInRoom`：它自身要求 `_stage == InRoom`，在 Joining 分支里恒为 false，
                    // 状态机会永远停在 Joining（真机探针第一次就是死在这里：BOT 已经坐在座位上，本类却一直说"还没进房"）。
                    if (Room == null || Seat <= 0) return;
                    GD.Print($"[OnlineBotSeat] BOT 已进入房间 {_roomId}，座位 {WebSafeText.Int(Seat)}，等待房主选卡组");
                    _stage = Stage.InRoom;
                    AttachBot();
                    break;

                case Stage.InRoom:
                    // 座位没了 / 房间关了（被房主踢出、房间解散）：自己收掉，不留一条僵尸连接
                    var room = Room;
                    if (room == null || room.ViewerSeat == 0 || room.Phase == RoomPhase.Closed)
                    {
                        GD.Print("[OnlineBotSeat] BOT 已不在房间（被踢出或房间关闭），释放连接");
                        Stop();
                        return;
                    }
                    // 卡组校验通过 → 自动准备（房主不必为 BOT 再点一次"准备"）
                    TryAutoReady(room);
                    break;
            }

            _bot?.Poll(delta);
        }

        /// <summary>
        /// 把 <see cref="SmartBotClient"/> 挂上这条会话：`autoLobby=false`（大厅由本类代跑）、
        /// `autoPoll=false`（传输层由本类驱动）。它只负责对局内的意图与决策回包。
        /// </summary>
        private void AttachBot()
        {
            if (_bot != null || _session == null) return;
            _bot = new SmartBotClient(_session, isHost: false, deckPath: null, autoLobby: false, autoPoll: false)
            {
                Verbose = true,
                Tag = "网战BOT",
            };
            GD.Print($"[OnlineBotSeat] BOT 已接管座位 {WebSafeText.Int(Seat)} 的对局决策");
        }

        /// <summary>卡组通过校验且尚未准备 → 替 BOT 发一次 `SetReady`（避免"房主已选卡组、房间却卡在 Waiting"）。</summary>
        private void TryAutoReady(RoomState room)
        {
            if (!_autoReadyPending || _session == null) return;
            var mine = room.SeatState(Seat);
            if (mine == null) return;
            if (!mine.HasDeck || !mine.DeckValid) return;   // 还没校验完 / 校验不过：继续等
            _autoReadyPending = false;
            if (mine.Ready) return;
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
            GD.Print("[OnlineBotSeat] BOT 卡组已通过校验 → 自动准备");
        }

        // ==================== 房主代理操作（房间页调用） ====================

        /// <summary>
        /// 替 BOT 提交卡组（房主的卡组下拉框选中即调）。
        ///
        /// 必须先 `SetReady(false)`：服务端对"已准备"的座位会以 `DeckLocked` 拒绝换卡组。
        /// 两条请求走同一条连接、服务端保序处理，所以这里连着发是安全的。
        /// </summary>
        public bool SubmitDeck(string path, out string error)
        {
            error = null;
            if (_session == null || !IsInRoom) { error = "BOT 还没进房间。"; return false; }
            if (string.IsNullOrEmpty(path)) { error = "未选择卡组。"; return false; }

            var deck = DeckListLoader.Load(path);
            if (deck == null) { error = $"卡组文件无法读取：{path}"; return false; }
            if (_bot != null) _bot.Archetype = BotDeckCatalog.ProfileIdOf(path);

            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = false });
            _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = deck.DeckName,
                DeckJson = DeckListLoader.ToJsonText(deck),
            });
            _autoReadyPending = true;   // 校验通过后由 `_Process` 自动准备
            GD.Print($"[OnlineBotSeat] 房主为 BOT 选择卡组「{DeckCatalog.DisplayName(path)}」");
            return true;
        }

        /// <summary>替 BOT 改准备状态（房间页的"取消准备"等场景用；正常交卡组会自动准备）。</summary>
        public void SetReady(bool ready)
        {
            if (_session == null || !IsInRoom) return;
            _autoReadyPending = false;
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = ready });
        }

        // ==================== 下行 ====================

        private void OnRoomState(RoomState state)
        {
            if (state == null || _stopping) return;
            // 被踢：服务端在下发 `Closed` 或把 ViewerSeat 置 0 之前会先给一条 Notice，
            // 但两种路径都可能先到，这里只做"日志可见"，收尾统一由 `_Process` 的 InRoom 分支处理。
            if (_stage == Stage.InRoom && (state.ViewerSeat == 0 || state.Phase == RoomPhase.Closed))
                GD.Print($"[OnlineBotSeat] BOT 收到房间终止状态（{state.Phase}，座位 {WebSafeText.Int(state.ViewerSeat)}）");
        }

        private void OnNotice(ServerNotice notice)
        {
            if (notice == null || _stopping) return;
            if (notice.Code == LobbyErrorCode.Disconnected)
            {
                GD.Print($"[OnlineBotSeat] BOT 收到服务端通知：{notice.Text}，释放连接");
                Stop();
            }
        }

        // ==================== 失败 ====================

        private void Fail(string reason)
        {
            if (_stage == Stage.Failed) return;
            LastError = reason;
            GD.PrintErr($"[OnlineBotSeat] {reason}");

            var cb = _onFailed;
            _onFailed = null;
            Stop();
            cb?.Invoke(reason);
        }

        /// <summary>默认 BOT 昵称：`BOT#` + 4 位十进制（服务端靠「完整昵称完全一致」做重连匹配，后缀必须唯一）。</summary>
        private static string BuildBotName()
        {
            int n = (int)(System.Environment.TickCount64 % 10000);
            return $"{BotDisplayName}#{WebSafeText.Int(n).PadLeft(4, '0')}";
        }
    }
}
