using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【Web 联机 · 2026-10-13】基于 Godot WebSocket 的传输实现（INetTransport），**浏览器可用的那一套**。
    ///
    /// 为什么必须另起一套（而不是继续用 ENet）：
    ///   浏览器的安全沙箱**不允许网页打开原始 UDP/TCP socket**。Godot 的 `ENetMultiplayerPeer` 建在 UDP 上，
    ///   所以在 Web 导出里 `CreateServer` / `CreateClient` 都不可能成立（实测直接让 wasm abort，页面冻死）。
    ///   浏览器唯一能做的双向长连接是 **WebSocket**（`ws://` / `wss://`），因此 Web 客户端必须走本传输。
    ///
    /// 与 <see cref="GodotEnetTransport"/> 的关系：
    ///   · **2026-10-14 起本类是全工程**唯一**在用的联机传输**（桌面与 Web 都走 WebSocket，见 `ClientSession.Connect`）；
    ///   · ENet 实现仍保留（回环/历史测试用），但不再进入联机主链路。
    ///   两者都实现 `INetTransport`，**上层（`LobbyServer`/`ServerHost`/`ClientSession`/`MatchHost`）一行都不用改** ——
    ///   协议是文本信封（`V2:&lt;type&gt;|&lt;json&gt;`），与传输无关。本类基本是 ENet 版的"换 peer 类型"版：
    ///   `ENetMultiplayerPeer` → `WebSocketMultiplayerPeer`，`CreateServer(port,maxClients)` → `CreateServer(port, "*", null)`，
    ///   `CreateClient(addr,port)` → `CreateClient("ws://addr:port", null)`。
    ///   关键语义已核对一致：`GetPacketPeer()` 取的是"**队列头部**那条包的来源"，
    ///   因此与 ENet 一样**必须先 `GetPacketPeer()` 再 `GetPacket()`**（见 DispatchAvailablePackets 的注释）。
    ///
    /// 角色限制：
    ///   · **客户端（浏览器 / 桌面都行）**：`ws://<host>:<port>` 连到 WebSocket 服务端；
    ///   · **服务端**：只有桌面/专用服务器能监听（浏览器永远不能当服务端）。
    ///     在 Web 上请求服务端角色会被 <see cref="UnsupportedOnWeb"/> 挡下并给出可读原因，不再 abort。
    ///
    /// 部署方式（统一后只有一种）：
    ///   · 专用服务器：`NetServer.tscn -- --port 18950`（WebSocket/TCP，桌面与浏览器都能连）；
    ///   · 房主自建：主菜单「建立主机」在本进程内起同一套 WebSocket 服务端（浏览器不能当房主）。
    /// </summary>
    public class GodotWebSocketTransport : INetTransport
    {
        private readonly EnetRole _role;
        private WebSocketMultiplayerPeer _peer;
        private readonly Encoding _utf8 = new UTF8Encoding(false);

        private Action<string, string> _sessionMessageHandler;
        private Action<string> _sessionConnectedHandler;
        private Action<string> _sessionDisconnectedHandler;

        private bool _running;
        /// <summary>客户端：是否曾观测到"连接中/已连接"（用于区分"刚创建尚未就绪"与"连接确实失败"）。</summary>
        private bool _linkWasUp;
        /// <summary>客户端：连接是否已判定失败（Poll 轮询已因此停止）。</summary>
        public bool LinkFailed { get; private set; }
        /// <summary>本传输因"Web 平台限制"而未能启动（服务端角色在浏览器上）。</summary>
        public bool UnsupportedOnWeb { get; private set; }

        // 服务端：WS peer id(long) ↔ 会话 id(string)
        private readonly Dictionary<long, string> _peerToSession = new Dictionary<long, string>();
        private readonly Dictionary<string, long> _sessionToPeer = new Dictionary<string, long>();
        private int _nextSessionSeq;

        /// <summary>
        /// 因「对端已关闭/关闭中」而**跳过**的下发次数（诊断与测试断言用）。
        /// 【批量断开修复 · 2026-10-17】见 <see cref="SendToSession"/> 的说明。
        /// </summary>
        public int SkippedClosedPeerSends { get; private set; }

        /// <summary>真正调用过 <c>PutPacket</c> 的次数（测试用它断言"批量断开窗口内零发送"）。</summary>
        public int PutPacketAttempts { get; private set; }

        /// <summary>客户端收到的下行消息所用的会话 id 占位（客户端不需要寻址；真实会话 id 见 Hello 应答）。</summary>
        public const string SelfSessionId = "self";

        /// <summary>
        /// WebSocket 出/入站缓冲上限（字节）。默认仅 65535，超过的报文会被底层 wslay **静默丢弃**
        /// （详见 <see cref="Start"/> 内的说明）。抬到 32 MiB 以容纳整局快照（实测约 103 KB）。
        /// 该值只作"上限校验"，不预分配内存。
        /// </summary>
        public const int WsBufferLimitBytes = 32 * 1024 * 1024;

        // —— 配置属性（供 INetTransport.Start() 无参启动读取）——
        /// <summary>监听端口（服务端角色）。</summary>
        public ushort Port { get; set; } = 18950;
        /// <summary>服务端地址（客户端角色；仅用于日志与拼 URL）。</summary>
        public string ServerAddress { get; set; } = "127.0.0.1";
        /// <summary>客户端完整 URL（留空则按 `ws://<see cref="ServerAddress"/>:<see cref="Port"/>` 拼）。</summary>
        public string Url { get; set; }

        /// <summary>当前平台是否是 Web 导出。</summary>
        public static bool IsWeb => _forceWebForTests || OS.HasFeature("web");

        /// <summary>
        /// 【Web 同源 · 2026-11-13】页面是 https 时客户端走的同源 WebSocket 路径。
        ///
        /// 为什么要同源：https 页面里 `ws://host:port` 属于**混合内容**，浏览器直接拦掉（控制台报
        /// `Mixed Content: ... was loaded over HTTPS, but attempted to connect to the insecure WebSocket endpoint`），
        /// 表现为「大厅一直连不上、服务端日志一条请求都看不到」。
        /// 而 `wss://` 要求证书对**该主机名**有效 —— 玩家拿到的证书是域名的，直连 IP:28950 既没有 TLS 也没有证书，
        /// 所以唯一可行解是：`wss://{当前页面 host}/ws`，由前置的 Caddy 终止 TLS 再明文反代回 28950。
        /// 路径本身不参与路由（Caddy 按 `Upgrade: websocket` 匹配），取 `/ws` 只为日志可读。
        /// </summary>
        public const string SameOriginWsPath = "/ws";

        /// <summary>页面地址（形如 `https://play.example.com:8443`）：空 = 非 Web 或取不到。</summary>
        private static string _pageOrigin;

        /// <summary>测试钩子：非空时替代真实 `location`（headless 没有 `location`，Web 分支平时跑不到）。</summary>
        private static string _pageOriginOverride;

        /// <summary>测试钩子：把「是否 Web」也接管掉（`OS.HasFeature("web")` 在无头恒 false）。</summary>
        private static bool _forceWebForTests;

        /// <summary>
        /// 测试专用：模拟「页面跑在某个地址上」。传 `(false, null)` 复原。
        /// 只影响 <see cref="BuildUrl"/>，不真的连任何东西。
        /// </summary>
        public static void ForceWebForTests(bool on, string pageOrigin)
        {
            _forceWebForTests = on;
            _pageOriginOverride = pageOrigin;
            _pageOrigin = null;   // 缓存作废，否则上一次的推导结果会把新钩子盖住
        }

        /// <summary>当前页面地址（`protocol//host`，含端口）；非 Web / 取不到时为空串。只推导一次。</summary>
        public static string PageOrigin
        {
            get
            {
                if (_pageOrigin != null) return _pageOrigin;
                _pageOrigin = "";
                if (!string.IsNullOrEmpty(_pageOriginOverride))
                {
                    _pageOrigin = _pageOriginOverride;
                    return _pageOrigin;
                }
                // 只有 wasm 上有 location；桌面/无头走 Eval 会直接报错，不试。
                if (!OS.HasFeature("web")) return _pageOrigin;
                try
                {
                    // 用 IIFE 是因为 Eval 对语句支持不一致（与 CardArtStore.ResolveBaseUrl 同款写法）。
                    var v = JavaScriptBridge.Eval("(function(){return location.protocol+'//'+location.host;})()", true);
                    string s = v.AsString();
                    if (!string.IsNullOrEmpty(s)) _pageOrigin = s;
                    else GD.PrintErr("[WS] 取页面地址为空，按非 Web 规则拼 URL");
                }
                catch (Exception e)
                {
                    GD.PrintErr("[WS] 取页面地址失败（按非 Web 规则拼 URL）：" + e.Message);
                }
                return _pageOrigin;
            }
        }

        /// <summary>去掉 `host:port` 里的端口（只处理 IPv4/域名；本工程不涉及 IPv6）。</summary>
        private static string HostPart(string hostPort)
        {
            if (string.IsNullOrEmpty(hostPort)) return "";
            int colon = hostPort.IndexOf(':');
            return colon < 0 ? hostPort : hostPort.Substring(0, colon);
        }

        /// <summary>
        /// 由 host/port 拼出连接 URL（host 里已带 scheme 时原样返回）。
        ///
        /// 三条分支：
        ///   ① 页面是 **https** → 一律 `wss://`（否则被混合内容拦），且**指向本服务器**的一律收敛到同源；
        ///      · 目标是「默认公共服」（<see cref="OnlineDefaults"/> 那对 host/port）或与页面同主机 ⇒ **同源**
        ///        `wss://{页面 host}/ws`，交给前置 Caddy 反代（这正是玩家不改任何输入框就能联机的原因）；
        ///      · 玩家手填了别的服务器 ⇒ 按 `wss://{host}:{port}` 直连（那台得自己开 TLS，否则连不上，日志会说话）；
        ///   ② 其余情形下的显式 URL（`ws://` / `wss://` 开头）→ 原样返回，尊重玩家手填；
        ///   ③ 桌面 / http 页面 → 保持历史的 `ws://{host}:{port}`，本地自测与回环行为完全不变。
        ///
        /// 【旧偏好兼容】README 曾让玩家在大厅手填 `wss://120.76.248.92:8443/ws` 并会被存进
        /// `user://online_client.cfg`。换成域名证书后那张 URL 里的 **IP 不在证书覆盖范围内**，
        /// 表现为"大厅一直转圈"，报错还看不出原因。所以「显式 URL 指向本服务器」在 https 页面里
        /// 同样收敛到同源 —— 玩家什么都不用清。
        /// </summary>
        public static string BuildUrl(string host, ushort port)
        {
            if (string.IsNullOrEmpty(host)) host = "127.0.0.1";

            bool explicitUrl = host.StartsWith("ws://", StringComparison.Ordinal)
                            || host.StartsWith("wss://", StringComparison.Ordinal);

            string origin = PageOrigin;
            const string httpsPrefix = "https://";
            bool pageIsHttps = origin.StartsWith(httpsPrefix, StringComparison.Ordinal);
            string pageHostPort = pageIsHttps ? origin.Substring(httpsPrefix.Length) : "";
            string pageHost = HostPart(pageHostPort);

            if (pageIsHttps && pageHostPort.Length > 0)
            {
                bool self;
                if (explicitUrl)
                {
                    // URL 里出现「默认服 IP」或「当前页面域名」⇒ 就是这台，交给同源代理。
                    self = host.Contains(Script.IO.OnlineDefaults.Host, StringComparison.Ordinal)
                        || (pageHost.Length > 0 && host.Contains(pageHost, StringComparison.Ordinal));
                }
                else
                {
                    string targetHost = HostPart(host);
                    self = string.Equals(targetHost, pageHost, StringComparison.Ordinal)
                        || (port == Script.IO.OnlineDefaults.Port
                            && string.Equals(targetHost, Script.IO.OnlineDefaults.Host, StringComparison.Ordinal));
                }

                if (self)
                {
                    string url = "wss://" + pageHostPort + SameOriginWsPath;
                    GD.Print($"[WS] 页面为 https，改用同源 WebSocket：{url}（原目标 {host} 会被混合内容/证书域名拦下）");
                    return url;
                }
            }

            if (explicitUrl) return host;

            // origin 拿到却解析不出主机（理论上不会发生）：退回直连 wss，至少不是必然被拦的 ws://。
            if (pageIsHttps) return "wss://" + host + ":" + port;

            return "ws://" + host + ":" + port;
        }

        /// <summary>懒创建（与服务端同款：Web 上若被拦下就不必真的造出 peer）。</summary>
        private WebSocketMultiplayerPeer Peer => _peer ??= new WebSocketMultiplayerPeer();

        public GodotWebSocketTransport(EnetRole role)
        {
            _role = role;
        }

        public void Start()
        {
            if (_running) return;

            // 【硬保险】浏览器不能监听端口 → 服务端角色在 Web 上永不成立。
            if (_role == EnetRole.Server && IsWeb)
            {
                UnsupportedOnWeb = true;
                GD.PrintErr("[GodotWebSocketTransport] 浏览器不允许网页监听端口，Web 版无法充当服务端。");
                return;
            }

            // 【大包修复 · 2026-10-14】必须在 CreateServer/CreateClient **之前**设置缓冲：
            // Godot 的 `WebSocketMultiplayerPeer` 会在握手时把这两个值复制给每个 `WebSocketPeer`（`_make_peer()`），
            // 而默认值只有 **65535 字节**。底层 wslay 的判定是
            //     `排队长度 + 本包长度 > outbound_buffer_size` → `ERR_OUT_OF_MEMORY` → **静默丢包**，
            // 且 `MultiplayerPeer.PutPacket` 在这种情况下**仍返回 Ok**（它只是入队）。
            // 本工程的整局快照实测 **约 103 KB**（109 张卡 + 合法性投影），正好撞上这个 64 KB 上限：
            // 表现为「服务端日志说"已下发快照"、客户端一条都没收到；大厅/房间等小消息全部正常」，
            // 于是进入战场后一张牌都不显示（手牌/牌库/地区/秘社全空）。
            // 入站缓冲同理（客户端收大包也要放得下）。此处统一抬到 32 MiB：这两项只是"上限校验"，
            // 不会预分配内存，实际占用等于真实排队字节数。
            Peer.OutboundBufferSize = WsBufferLimitBytes;
            Peer.InboundBufferSize = WsBufferLimitBytes;

            Error err;
            if (_role == EnetRole.Server)
            {
                // 绑到所有网卡（"*"），对手从局域网连进来；TLS 不启用（浏览器页面走 http，ws:// 即可）。
                GD.Print($"[WS] w1 即将 CreateServer port={Port}");
                err = Peer.CreateServer(Port, "*", null);
                GD.Print($"[WS] w2 CreateServer 已返回 err={err}");
                if (err != Error.Ok)
                    throw new InvalidOperationException($"[GodotWebSocketTransport] CreateServer failed: {err}");
                Peer.PeerConnected += OnPeerConnected;
                Peer.PeerDisconnected += OnPeerDisconnected;
            }
            else
            {
                string url = string.IsNullOrEmpty(Url) ? BuildUrl(ServerAddress, Port) : Url;
                Url = url;
                GD.Print($"[WS] w1 即将 CreateClient url={url}");
                err = Peer.CreateClient(url, null);
                GD.Print($"[WS] w2 CreateClient 已返回 err={err}");
                if (err != Error.Ok)
                    throw new InvalidOperationException($"[GodotWebSocketTransport] CreateClient failed: {err}");
            }
            _running = true;
            GD.Print("[WS] w3 传输已启动");
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            if (_role == EnetRole.Server)
            {
                Peer.PeerConnected -= OnPeerConnected;
                Peer.PeerDisconnected -= OnPeerDisconnected;
            }
            if (_peer != null) _peer.Close();
            _peerToSession.Clear();
            _sessionToPeer.Clear();
            _nextSessionSeq = 0;
        }

        // ==================== 发送 ====================

        public void SendToSession(string sessionId, string message)
        {
            if (!_running) return;
            if (_role != EnetRole.Server)
            {
                GD.PrintErr("[GodotWebSocketTransport] SendToSession 仅服务端可用（客户端请用 SendToServer）");
                return;
            }
            if (string.IsNullOrEmpty(sessionId)) return;
            if (!_sessionToPeer.TryGetValue(sessionId, out long wsPeerId)) return;   // 会话不存在：静默忽略

            // 【批量断开修复 · 2026-10-17】不能只看"字典里还在"就发。
            // Godot 的 _poll_server() 先把它这一帧发现的所有 ready_state != OPEN 的 peer 收进 to_remove，
            // 再**逐个** emit_signal(peer_disconnected) + peers_map.erase()。
            // 于是处理第 1 个断开时，同一帧关闭的其它 peer 仍在 peers_map / _sessionToPeer 里、但已非 OPEN；
            // 业务层（Broadcast/NoticeRoom/PushSnapshot）据此判"在线"照发 → 原生层打
            //   "ERROR: Condition \"ready_state != STATE_OPEN\" is true. Returning: FAILED" + C# 堆栈。
            // 而且这条错误**拦不住**：WebSocketMultiplayerPeer 的服务端定向分支会丢弃内层返回值、无条件
            // return OK，所以下面 err != Error.Ok 的分支对这种情况根本不会触发。只能提前跳过。
            WebSocketPeer wsPeer = _peer?.GetPeer((int)wsPeerId);
            if (wsPeer == null || wsPeer.GetReadyState() != WebSocketPeer.State.Open)
            {
                // Closing 也跳过：关闭握手中的 peer 已无法保证送达，继续发只会继续报原生错误。
                SkippedClosedPeerSends++;
                return;
            }

            PutPacketAttempts++;
            Peer.SetTargetPeer((int)wsPeerId);
            byte[] bytes = _utf8.GetBytes(message);
            Error err = Peer.PutPacket(bytes);
            // 【注释修正 · 2026-10-17】原注释说"出站缓冲不足时 PutPacket 会返回非 Ok"，与服务端定向分支的
            // 实现不符（内层返回值被丢弃、恒返回 OK）。本分支实际只能捕捉：
            //   ERR_INVALID_PARAMETER（target peer 不在 peers_map）与 ERR_UNCONFIGURED（传输整体未连接）。
            if (err != Error.Ok)
                GD.PrintErr($"[GodotWebSocketTransport] 下发失败 {sessionId}（{bytes.Length} 字节）：{err}。");
        }

        public void SendToServer(string message)
        {
            if (!_running) return;
            if (_role != EnetRole.Client)
            {
                GD.PrintErr("[GodotWebSocketTransport] SendToServer 仅客户端可用（服务端请用 SendToSession）");
                return;
            }
            if (Peer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Connected)
            {
                GD.PrintErr("[GodotWebSocketTransport] SendToServer 被忽略：客户端尚未连上服务端");
                return;
            }
            Peer.PutPacket(_utf8.GetBytes(message));
        }

        // ==================== 订阅 ====================

        public void OnSessionMessage(Action<string, string> handler) => _sessionMessageHandler = handler;
        public void OnSessionConnected(Action<string> handler) => _sessionConnectedHandler = handler;
        public void OnSessionDisconnected(Action<string> handler) => _sessionDisconnectedHandler = handler;

        // ==================== 轮询 ====================

        /// <summary>
        /// 由 Godot 节点的 _Process 每帧调用（Web 上由大厅页/房间页/战场页的 `_Process` 驱动）。
        /// 顺序与 ENet 版一致：先 Poll + 收包，**再**判定"链路是否已断"，
        /// 否则服务端停止前下发的收尾消息（"房间已关闭"）会被丢掉。
        /// </summary>
        public void Poll()
        {
            if (!_running) return;

            Peer.Poll();
            DispatchAvailablePackets();

            if (_role == EnetRole.Client)
            {
                var status = Peer.GetConnectionStatus();
                if (status != MultiplayerPeer.ConnectionStatus.Disconnected) _linkWasUp = true;
                else if (_linkWasUp)
                {
                    _running = false;
                    LinkFailed = true;
                    GD.PrintErr($"[GodotWebSocketTransport] 连接 {Url} 失败（状态=Disconnected），已停止轮询。"
                        + "请确认：① WebSocket 服务端已启动（`NetServer.tscn -- --port <端口>`）；"
                        + "② 地址端口填对（浏览器需用**服务端机器的局域网 IPv4**，不能是 127.0.0.1 除非同机）；"
                        + "③ 页面若是 https 打开，则必须用 wss://（混合内容会被浏览器拦掉）。");
                }
            }
        }

        /// <summary>
        /// 把队列里已到达的数据包全部分发出去（服务端按 peer 查会话，客户端用占位会话 id）。
        ///
        /// 【顺序很重要】`GetPacketPeer()` 返回的是**队列头部**那条包的来源（Godot 源码：
        /// `return _incoming_packets.front()->get().source;`），所以必须先取来源、再 `GetPacket()` 消费。
        /// 与 ENet 版是同一条规矩（只是原因不同：ENet 是消费后来源被重置）。
        /// </summary>
        private void DispatchAvailablePackets()
        {
            while (Peer.GetAvailablePacketCount() > 0)
            {
                long from = Peer.GetPacketPeer();
                byte[] bytes = Peer.GetPacket();
                string msg = _utf8.GetString(bytes);
                if (_role == EnetRole.Server)
                {
                    if (!_peerToSession.TryGetValue(from, out var sessionId)) continue;   // 未知来源，丢弃
                    _sessionMessageHandler?.Invoke(sessionId, msg);
                }
                else
                {
                    _sessionMessageHandler?.Invoke(SelfSessionId, msg);
                }
            }
        }

        // ==================== 查询 ====================

        /// <summary>服务端：当前已连入的会话 id 列表。</summary>
        public IReadOnlyCollection<string> ConnectedSessionIds => _sessionToPeer.Keys;

        /// <summary>
        /// 服务端：该会话是否**真的还能收包**。
        /// 【2026-10-17 强化】不再只查字典 —— 同帧批量断开时，已关闭的 peer 会在字典里多留一会儿
        /// （见 <see cref="SendToSession"/> 的说明），只看字典会让 Broadcast / PushSnapshot
        /// 继续往死连接序列化并下发 103 KB 快照。
        /// </summary>
        public bool IsSessionConnected(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return false;
            if (_peer == null) return false;
            if (!_sessionToPeer.TryGetValue(sessionId, out long id)) return false;
            // 只在字典命中后才调 GetPeer：它对不存在的 id 会打印原生 "Peer not found"。
            WebSocketPeer ws = _peer.GetPeer((int)id);
            return ws != null && ws.GetReadyState() == WebSocketPeer.State.Open;
        }

        public int ConnectedSessionCount => _sessionToPeer.Count;

        /// <summary>服务端主动断开某会话（优雅断开：先把它已排队的数据发完）。</summary>
        public void DisconnectSession(string sessionId, string reason)
        {
            if (_role != EnetRole.Server) return;
            if (string.IsNullOrEmpty(sessionId)) return;
            if (!_sessionToPeer.TryGetValue(sessionId, out long peerId)) return;
            GD.Print($"[GodotWebSocketTransport] 主动断开会话 {sessionId}（peer {peerId}）：{reason}");
            _sessionToPeer.Remove(sessionId);
            _peerToSession.Remove(peerId);
            Peer.DisconnectPeer((int)peerId, false);
        }

        /// <summary>客户端角色：是否已连上服务端。</summary>
        public bool IsClientConnected()
            => _running && _role == EnetRole.Client
            && Peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

        // ==================== 会话分配 ====================

        private void OnPeerConnected(long id)
        {
            if (_role != EnetRole.Server) return;
            if (_peerToSession.ContainsKey(id)) return;
            string sessionId = "w" + (++_nextSessionSeq);
            _peerToSession[id] = sessionId;
            _sessionToPeer[sessionId] = id;
            GD.Print($"[GodotWebSocketTransport] WS 客户端 {id} 已连接 → 会话 {sessionId}");
            _sessionConnectedHandler?.Invoke(sessionId);
        }

        private void OnPeerDisconnected(long id)
        {
            if (_role != EnetRole.Server) return;
            if (!_peerToSession.TryGetValue(id, out var sessionId)) return;
            _peerToSession.Remove(id);
            _sessionToPeer.Remove(sessionId);
            GD.Print($"[GodotWebSocketTransport] WS 客户端 {id}（会话 {sessionId}）已断开");
            _sessionDisconnectedHandler?.Invoke(sessionId);
        }
    }
}
