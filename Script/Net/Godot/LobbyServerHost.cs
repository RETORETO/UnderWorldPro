using System;
using Godot;
using Script.Net.Account;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【大厅/房间 · 批次 6 收尾】**大厅服务端宿主**：把"服务端进程要装配的一切"收成一个可复用节点，
    /// 供两个入口共用，避免两份服务端装配代码：
    ///   · `Scenes/Net/NetServer.tscn`（`NetServerEntry`）——正式 headless 服务端入口（推荐）；
    ///   · `Scenes/Net/NetEntry.tscn --server`（`NetMatchEntry`）——开发/兼容入口（薄适配，内部用本类）。
    ///
    /// 装配内容：WebSocket 服务端传输 → `ServerMatchFactory`（每房间一套对局）→ `LobbyServer`（房间状态机 + 对局通道路由）
    /// → `ServerHost`（会话/协议/幂等底座）。每帧 `Poll()` 驱动传输与房间超时清理。
    /// </summary>
    public partial class LobbyServerHost : Node
    {
        private INetTransport _transport;
        private ServerHost _host;
        private LobbyServer _lobby;
        private ServerMatchFactory _matchFactory;
        private AccountService _accounts;

        public ServerHost Host => _host;
        public LobbyServer Lobby => _lobby;
        internal ServerMatchFactory LocalFactory => _transport is LocalMatchTransport ? _matchFactory : null;
        public ServerConfig Config { get; private set; }
        /// <summary>是否已成功启动（端口占用等失败时为 false）。</summary>
        public bool Started { get; private set; }

        /// <summary>启动服务端。返回是否成功（失败会打印可读原因，不抛异常，便于入口给出友好提示）。</summary>
        public bool Start(ServerConfig config) => Start(config, null);

        internal bool Start(ServerConfig config, LocalMatchTransport localTransport)
        {
            if (Started) return true;
            Config = config ?? new ServerConfig();

            // 【传输层统一 · 2026-10-14】服务端固定用 **WebSocket** 监听：
            // 桌面客户端与浏览器客户端现在走同一种传输，两端因此能进同一个房间，
            // 也让"桌面玩家点建立主机开出来的服务端"能被浏览器直接连上。
            // 连接数上限由 `ServerHost` 层把关（`WebSocketMultiplayerPeer` 本身没有 maxClients 参数）。
            _transport = localTransport is null
                ? new GodotWebSocketTransport(EnetRole.Server) { Port = Config.Port }
                : localTransport;
            try
            {
                _transport.Start();
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[LobbyServerHost] 监听失败（端口 {Config.Port} 可能被占用）：{ex.Message}");
                GD.PrintErr("[LobbyServerHost] 请换端口（--port 19000）或先关闭占用该端口的进程。");
                return false;
            }

            _matchFactory = new ServerMatchFactory(this, _transport)
            {
                // 【行动权超时】把房间层的配置带进每场对局（默认 3 分钟，--action-timeout 可调）
                ActionTimeoutMs = (Config.ActionTimeoutSeconds > 0 ? Config.ActionTimeoutSeconds : 180) * 1000,
            };
            _lobby = new LobbyServer(Config, new GameDeckValidator(), room => _matchFactory.Create(room))
            {
                LogHook = msg => GD.Print(msg),
            };
            _lobby.OnRoomClosed = room => _matchFactory.Destroy(room);
            // H1：建局失败回退时也要释放半成品对局装配（房间没关，但这一局的节点必须回收）
            _lobby.OnMatchAssemblyReleased = room => _matchFactory.Destroy(room);

            _accounts = localTransport is null ? BuildAccounts(Config) : null;
            if (localTransport is null && _accounts != null)
                _matchFactory.CreateTrainingTrace = room => TrainingTrace.Online(room, Config.DataDir);
            _host = new ServerHost(_transport, Config, _lobby, _lobby, _accounts)
            {
                LogHook = msg => GD.Print(msg),
                // 【账号】房间内禁止登录/绑定/登出（身份变了，掉线重连的"同一个人"判据就变了）
                RoomIdOfSession = sessionId => _lobby.RoomOfSession(sessionId),
            };
            _lobby.Host = _host;
            _host.Start();

            Started = true;
            if (localTransport is null)
            {
                GD.Print($"[LobbyServerHost] 大厅服务端就绪：传输=WebSocket(TCP，桌面与浏览器都能连)"
                    + $"，端口 {Config.Port}，最大连接 {Config.MaxConnections}，最大房间 {Config.MaxRooms}"
                    + $"，昵称上限 {Config.NameMaxLen}，协议版本 {Config.ProtocolVersion}");
                PrintClientHint(Config);
            }
            else
            {
                GD.Print("[LobbyServerHost] 本地对局宿主就绪（内存传输）");
            }
            return true;
        }

        public override void _Process(double delta)
        {
            if (!Started) return;
            _host?.Poll();
            _lobby?.Tick(delta);
        }

        internal void Shutdown()
        {
            if (!Started) return;
            Started = false;
            GD.Print("[LobbyServerHost] 停止服务端");
            try { _host?.Stop(); } catch { /* 退出期忽略 */ }
        }

        public override void _ExitTree()
        {
            Shutdown();
            base._ExitTree();
        }

        /// <summary>
        /// 【账号 · 2026-11-13】按配置装配账号服务。
        ///
        /// **任何异常都降级为 null（无账号模式），绝不让服务端起不来**：
        /// 一个数据目录权限写错，不该导致全服不能联机 —— 联机是核心功能，账号是附加功能，
        /// 两者的失败必须能分开。降级后玩家仍能玩，只是登录/云端卡组不可用（日志里有明确一行）。
        /// </summary>
        private static AccountService BuildAccounts(ServerConfig config)
        {
            if (config == null || !config.AccountsEnabled)
            {
                GD.Print("[LobbyServerHost] 未配置 --data-dir：账号与云端卡组关闭（联机不受影响）");
                return null;
            }
            try
            {
                var store = new FileAccountStore(config.DataDir) { LogHook = msg => GD.Print(msg) };
                var tokens = AuthTokenService.LoadOrCreate(System.IO.Path.Combine(config.DataDir, "token.key"));
                var svc = new AccountService(store, tokens) { LogHook = msg => GD.Print(msg) };
                GD.Print($"[LobbyServerHost] 账号功能已启用：数据目录 {config.DataDir}，现有账号 {svc.AccountCount} 个");
                return svc;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[LobbyServerHost] 账号数据目录不可用（{config.DataDir}）：{ex.GetType().Name}: {ex.Message}");
                GD.PrintErr("[LobbyServerHost] 已降级为无账号模式：玩家仍可联机，登录与云端卡组不可用。");
                return null;
            }
        }

        /// <summary>打印"客户端怎么连"的提示（含本机候选 IPv4），减少手工翻文档。</summary>
        private static void PrintClientHint(ServerConfig config)
        {
            GD.Print("[LobbyServerHost] 客户端启动方式：");
            GD.Print("[LobbyServerHost]   A) 图形客户端：主菜单 →「联机对战」→ 填地址端口昵称 → 连接");
            GD.Print("[LobbyServerHost]   B) 命令行：<godot_mono_console.exe> --path <工程> res://Scenes/Net/NetEntry.tscn -- --lobby <本机IP> " + config.Port + " 昵称");
            GD.Print("[LobbyServerHost]   本机候选 IPv4：");
            foreach (var addr in IP.GetLocalAddresses())
            {
                if (addr == "127.0.0.1" || addr.Contains(':')) continue;   // 只列 IPv4
                GD.Print($"[LobbyServerHost]     {addr}:{config.Port}（Windows 防火墙需允许 TCP 入站）");
            }
        }
    }
}
