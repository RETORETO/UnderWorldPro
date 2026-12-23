using Godot;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.UI.Online
{
    /// <summary>
    /// 【大厅/房间 UI · 增量 B】**联机战场页**：把既有的 `ArenaOl` 战场挂到"大厅会话"上。
    ///
    /// 与旧的单场路径（`NetEntry --client` → `NetworkMatchLauncher`）区别：
    ///   · 本页的连接来自 `OnlineClientContext`（大厅同一条连接）；
    ///   · 战场数据仍走同一套 `ClientMatchView` 投影与 `IMatchClientView` 接口（增量 B 抽出），
    ///     故 `ArenaOl` 的类型与交互逻辑**一行未改**。
    /// 对局结束后：先在**战场页**展示获胜者（`MatchResultDisplaySeconds` 秒，由服务端决定时长），
    /// 服务端随后自动复用原房间并广播 `Waiting`，本页再切回房间页——玩家无需点任何按钮。
    ///
    /// 【单机改造 · 批 2】新增**本地对局模式**：当 `LocalMatchLauncher` 已把"内嵌服务端 + 两条客户端会话"
    /// 装配好并切到本场景时，本页把**两条会话**都交给 `ArenaOl`（座位1、座位2），
    /// 于是 `F1/F2` 切视角与「空格=当前行动权玩家让过」才有真实会话可路由。
    /// 两种模式的差别只有三处：会话来源、Poll 归属（本地由启动器统一 Poll）、结束后的去向。
    /// </summary>
    public partial class OnlineArenaEntry : Node
    {
        private ClientSession _session;
        private ArenaOl _arena;

        // ==================== 本地对局模式（单机改造） ====================
        /// <summary>是否由 `LocalMatchLauncher` 驱动（本地服务器 + 两条会话）。</summary>
        private bool _localMode;
        private LocalMatchLauncher _localLauncher;

        public override void _Ready()
        {
            if (LocalMatchLauncher.IsActive)
            {
                AttachLocalMatch();
                return;
            }

            _session = OnlineClientContext.Take();
            if (_session == null)
            {
                GD.PrintErr("[OnlineArenaEntry] 没有活动会话，返回大厅");
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
                return;
            }

            var scene = GD.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
            _arena = scene?.Instantiate<ArenaOl>();
            if (_arena == null)
            {
                GD.PrintErr("[OnlineArenaEntry] ArenaOl.tscn 加载失败");
                return;
            }
            AddChild(_arena);
            _arena.AttachSession(_session, _session.MySeat);

            _session.OnRoomState += OnRoomState;
            _session.OnDisconnected += OnDisconnected;
            GD.Print($"[OnlineArenaEntry] 战场已挂载（座位 {_session.MySeat}，连接=大厅同一会话）");
        }

        /// <summary>
        /// 【本地对局】把两条会话都挂到战场：座位1 为初始视角，座位2 只登记（渲染不串台，但路由/回包可达）。
        /// 两条会话的 `OnRoomState` 都要订阅：房主（座位1）那条负责开局/结束，但断线可能先发生在任一条。
        /// </summary>
        private void AttachLocalMatch()
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher == null || launcher.Seat1 == null)
            {
                GD.PrintErr("[OnlineArenaEntry] 本地对局模式缺少启动器会话，返回主菜单");
                LocalMatchLauncher.StopIfRunning();
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.MainMenu);
                return;
            }

            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.load");
            var scene = GD.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.instantiate");
            _arena = scene?.Instantiate<ArenaOl>();
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.instantiated");
            if (_arena == null)
            {
                GD.PrintErr("[OnlineArenaEntry] ArenaOl.tscn 加载失败（本地对局模式）");
                return;
            }

            _localMode = true;
            _localLauncher = launcher;
#if GODOT_WEB
            _arena.AdoptOpeningCards(launcher.TakeOpeningCards());
            _arena.StageLocalOpening = true;
            _arena.ProcessMode = ProcessModeEnum.Disabled;
            launcher.PreparingArena = true;
#endif
            AddChild(_arena);
#if GODOT_WEB
            _openingStep = 1;
#else
            BindLocalSeats(launcher);
#endif
        }

        private void BindLocalSeats(LocalMatchLauncher launcher)
        {
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.attach");
            _arena.AttachLocalSeats(launcher.Seat1, launcher.Seat2);

            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.attached");
            launcher.Seat1.OnRoomState += OnRoomState;
            launcher.Seat1.OnDisconnected += OnDisconnected;
            if (launcher.Seat2 != null)
            {
                launcher.Seat2.OnRoomState += OnRoomState;
                launcher.Seat2.OnDisconnected += OnDisconnected;
            }

            GD.Print("[OnlineArenaEntry] 本地对局战场已挂载（双会话：F1=玩家甲 / F2=玩家乙，空格=当前行动权玩家让过）");
        }

#if GODOT_WEB
        private int _openingStep;
#endif

        public override void _Process(double delta)
        {
#if GODOT_WEB
            if (_openingStep != 0)
            {
                if (!IsInstanceValid(_localLauncher) || !IsInstanceValid(_arena)) return;
                if (_openingStep == 1)
                {
                    _arena.BuildPresentationTools();
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.tools");
                    _openingStep++;
                    return;
                }
                if (_openingStep == 2)
                {
                    _arena.BuildArenaCommands();
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("arena.commands");
                    _openingStep++;
                    return;
                }
                if (_openingStep == 3)
                {
                    BindLocalSeats(_localLauncher);
                    _openingStep++;
                    if (_arena.BeginOpeningLayer()) return;
                }
                else if (_arena.PrepareOpeningLayer()) return;

                _openingStep = 0;
                _arena.StageLocalOpening = false;
                _arena.ProcessMode = ProcessModeEnum.Inherit;
                _localLauncher.PreparingArena = false;
                return;
            }
#endif
            // 本地模式下两条会话统一由 `LocalMatchLauncher._Process` 驱动，这里**不能**再 Poll
            // （同一个 WebSocket peer 一帧 poll 两次会丢/乱序）。
            if (_localMode)
            {
                if (_localLauncher?.Challenge != null) OnlineClientContext.Session?.Poll();
                HandleLocalGameOver();
                TickLocalLoopSmoke(delta);
                return;
            }

            _session?.Poll();

            // 冒烟模式：进入战场若干秒后自动认输（等同玩家点「投降」），用于验证"结束→战场页展示结果→自动回房间页"闭环
            if (!OnlineClientContext.SmokeMode || _smokeConceded || _session == null) return;
            _smokeTimer += delta;
            if (_smokeTimer < global::WebPerfParams.SmokeWaitSeconds) return;
            _smokeConceded = true;
            GD.Print("[OnlineArenaEntry][冒烟] 自动认输（验证对局结束→回房间页）");
            _session.SendMatchIntent(Script.Net.PlayerIntent.Kind.Concede);
        }
        private double _smokeTimer;
        private bool _smokeConceded;

        /// <summary>
        /// 【本地对局】单一场景收口：本地模式没有"房间页"可回，服务端结果展示结束、房间被复用回 `Waiting` 时，
        /// 直接停掉本地对局并回主菜单（玩家重新点「单机测试模式」即开下一局）。
        ///
        /// 为什么不用 `OnRoomState` 事件驱动：两条会话各订阅一次，同一次状态变化会进来两次；
        /// 放在 `_Process` 里用幂等标志收口，"停哪一次都一样"。
        /// </summary>
        private void HandleLocalGameOver()
        {
            if (_localFinished || _localLauncher == null) return;
            var room = _localLauncher.Seat1?.CurrentRoom;
            if (room == null) return;
            if (room.Phase != RoomPhase.Waiting && room.Phase != RoomPhase.Ready && room.Phase != RoomPhase.Closed) return;

            _localFinished = true;
            GD.Print($"[OnlineArenaEntry] 本地对局结束（房间阶段 {room.Phase}），停止本地对局并回主菜单");
            TeardownArena();
            LocalMatchLauncher.StopIfRunning();
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.MainMenu);
        }
        private bool _localFinished;

        /// <summary>
        /// 【单机重开局回归 · `--wp-loop=N`】进战场若干秒后自动认输，把"投降 → 回主菜单 → 再开局"
        /// 整条链自动跑完。仅诊断用，`LocalLoopRounds=0`（正常游玩）时本方法立即返回。
        /// </summary>
        private void TickLocalLoopSmoke(double delta)
        {
            int cfg = WebPerfParams.LocalLoopRounds;
            if (cfg <= 0 || _loopSmokeDone) return;
            if (_loopSmokeLeft < 0) _loopSmokeLeft = cfg;   // 懒初始化（本页每局都会重建）
            if (_loopSmokeLeft <= 0) return;                // 投降预算用完 → 本局停下来，不再自动结束
            if (_localLauncher == null || !LocalMatchLauncher.IsInLocalMatch) return;
            _loopSmokeTimer += delta;
            if (_loopSmokeTimer < 6.0) return;
            _loopSmokeDone = true;
            _loopSmokeLeft--;
            GD.Print($"[WebPerf][loop] 自动投降（验证「投降 → 回主菜单 → 再开局」不崩；剩余 {_loopSmokeLeft} 次）");
            _localLauncher.Seat1?.SendMatchIntent(Script.Net.PlayerIntent.Kind.Concede);
        }
        private double _loopSmokeTimer;
        private bool _loopSmokeDone;
        /// <summary>还剩几次自动投降（静态：本页每局重建，实例字段会被清零）。</summary>
        private static int _loopSmokeLeft = -1;

        private void OnRoomState(RoomState state)
        {
            if (state == null) return;
            // 房间被销毁/服务端停止：直接回大厅（房间页拿不到座位，去了也只会再跳一次）
            if (state.Phase == RoomPhase.Closed)
            {
                GD.Print("[OnlineArenaEntry] 房间已关闭，返回大厅");
                TeardownArena();                      // ★ 必须先拆战场，再释放会话
                if (_localMode) LocalMatchLauncher.StopIfRunning();
                else
                {
                    // 【加入 BOT】房间没了，房主在本进程养的那台电脑也要一起收掉（否则留一条孤儿连接）
                    OnlineBotSeat.StopIfRunning();
                    OnlineClientContext.Disconnect();
                }
                GameManager.Instance?.GoToStateDeferred(_localMode
                    ? GameManager.GameState.MainMenu
                    : GameManager.GameState.LobbyOnline);
                return;
            }
            // 对局结束（Finished）→ **停在战场页**展示获胜者，等服务端展示结束后复用房间再切走。
            if (state.Phase == RoomPhase.Finished)
            {
                int winner = state.MatchSummary?.WinnerSeat ?? 0;
                if (_localLauncher?.RecordsChallenge == true && winner == 1 && state.ViewerSeat == 1 &&
                    Script.IO.SoloChallenge.Pending && OnlineClientContext.Session is { IsConnected: true } online)
                    Script.IO.SoloChallenge.Sync(online);
                GD.Print($"[OnlineArenaEntry] 对局结束：获胜座位 {winner}，战场页展示结果（稍后自动回到房间）");
                _arena?.ShowMatchResult(winner);
                return;
            }
            // 房间回到可玩阶段（服务端已自动复用原房间）→ 回房间页（房间页不再显示结果，直接可重新准备）
            if (state.Phase == RoomPhase.Waiting || state.Phase == RoomPhase.Ready)
            {
                if (_localMode) return;              // 本地模式由 HandleLocalGameOver 收口
                GD.Print($"[OnlineArenaEntry] 房间已回到 {state.Phase}，返回房间页");
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.RoomOnline);
            }
        }

        /// <summary>【H3】与服务端断开：释放会话并回大厅提示（对局由服务端按 D5 判负结束）。</summary>
        private void OnDisconnected()
        {
            if (_localMode)
            {
                GD.PrintErr("[OnlineArenaEntry] 本地对局连接断开，停止本地对局并回主菜单");
                TeardownArena();
                LocalMatchLauncher.StopIfRunning();
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.MainMenu);
                return;
            }

            GD.PrintErr("[OnlineArenaEntry] 与服务端断开连接，返回大厅");
            TeardownArena();                          // ★ 必须先拆战场，再释放会话
            OnlineBotSeat.StopIfRunning();            // 主机都断了：本进程的电脑没有留着的意义
            OnlineClientContext.Disconnect();
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
        }

        /// <summary>
        /// 拆掉战场子树。
        ///
        /// 【2026-10-17 · 顺序很重要】**必须先拆 Arena 再释放会话**：
        /// `ArenaOl` 会把投影的 `ClientPlayerManager` / `ClientZoneManager` 注入 `CardUI` / `AreaSlot`
        /// 的长期字段（`SetStatsDependencies`）。若先 `ClientSession.Dispose()`（它会 `Free()` 这 9 个 Manager），
        /// UI 下一次刷新就会访问已释放的原生节点（use-after-free）。
        ///
        /// `RemoveChild` 是**同步**的，会立刻触发 `ArenaOl._ExitTree` → `DetachLauncher()`（反订阅 + 清快照队列），
        /// 之后再没有任何活跃的访问路径，这时才安全地释放投影。
        /// </summary>
        private void TeardownArena()
        {
            var arena = _arena;
            _arena = null;
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return;

            arena.DetachLauncher();                                  // 先反订阅（幂等）
            if (arena.GetParent() == this) RemoveChild(arena);        // 同步离树 → 触发 _ExitTree
            arena.QueueFree();                                       // 子树帧末释放

            // 【重开局崩溃修复 · 2026-11-04 加固】战场子树里 100+ 张 `CardUI` / 卡图（`Texture2D`）的
            // C# 包装要在帧末 `QueueFree` 真正释放后才变成无主垃圾。登记"待排空"，确保下一局
            // `LocalMatchLauncher.Start()` 的同步 `Drain()`（受 `_pending` 门控）知道还有残留要冲，
            // 不漏掉这批包装（否则二次 Load 同批 `res://` 时旧 gchandle 已被释放，旧包装被 GC 即 FATAL）。
            RefCountedFinalizerGuard.MarkPending();

            GD.Print("[OnlineArenaEntry] 战场子树已拆除");
        }

        public override void _ExitTree()
        {
#if GODOT_WEB
            if (_openingStep != 0 && IsInstanceValid(_localLauncher)) _localLauncher.PreparingArena = false;
#endif
            if (_session != null)
            {
                _session.OnRoomState -= OnRoomState;
                _session.OnDisconnected -= OnDisconnected;
            }
            if (_localLauncher != null)
            {
                if (_localLauncher.Seat1 != null)
                {
                    _localLauncher.Seat1.OnRoomState -= OnRoomState;
                    _localLauncher.Seat1.OnDisconnected -= OnDisconnected;
                }
                if (_localLauncher.Seat2 != null)
                {
                    _localLauncher.Seat2.OnRoomState -= OnRoomState;
                    _localLauncher.Seat2.OnDisconnected -= OnDisconnected;
                }
            }
            WebArenaOpening.OnSceneChange(false);
            base._ExitTree();
        }
    }
}
