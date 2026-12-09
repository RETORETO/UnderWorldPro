using System.Collections.Generic;
using Godot;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.UI.Online
{
    /// <summary>
    /// 【大厅/房间 UI · 增量 B】**联机大厅页**（在线专用；单机 `Lobby.tscn` 保持原样不动）。
    ///
    /// 职责：填服务端地址/端口/昵称 → 连接 → 拉取房间列表 → 创建或加入房间 → 切到房间页。
    /// 数据全部来自服务端（`ClientSession` 事件）；本页不判断房主/准备等规则。
    /// </summary>
    public partial class LobbyOl : Control
    {
        // 【账号 · 2026-11-13】大厅只剩「昵称」一个输入框（口径）：
        //   服务端地址/端口/登录/注册/游客模式全部搬到**首页登录窗**（`HomeLoginPanel`）。
        //   大厅不再有「连接服务端」按钮 —— 进大厅时若没有可用会话，自动用上次的地址连接。
        private LineEdit _nameInput;
        private Button _refreshBtn, _createBtn, _backBtn;
        private Label _statusLabel;
        private VBoxContainer _roomListBox;

        private ClientSession _session;
        private sealed record RoomRow(PanelContainer Panel, Label Name, Label Host, Label Seats, Label Status, Button Join);
        private readonly Dictionary<string, RoomRow> _roomRows = new(System.StringComparer.Ordinal);
        private Label _emptyRooms;
        private string _roomRequestId, _joiningRoomId, _listRequestId;
        private bool _connecting, _leaving;

        public override void _Ready()
        {
            _nameInput = GetNodeOrNull<LineEdit>("Panel/NameInput");
            _refreshBtn = GetNodeOrNull<Button>("Panel/RefreshButton");
            _createBtn = GetNodeOrNull<Button>("Panel/CreateRoomButton");
            _backBtn = GetNodeOrNull<Button>("Panel/BackButton");
            _statusLabel = GetNodeOrNull<Label>("Panel/StatusLabel");
            _roomListBox = GetNodeOrNull<VBoxContainer>("Panel/Scroll/RoomList");

            // 回填昵称：优先用命令行 `--lobby` / 建房流程指定的值（OnlineClientContext 已置位），否则用本地偏好。
            // 【建立主机·增量 D】HostAutoFlow 必须在回填**之前**消费：房主流程没有 `--lobby`，靠它判定"用内存里的地址/昵称回填"。
            Script.IO.OnlineClientPrefs.EnsureLoaded();
            bool hostFlow = OnlineClientContext.ConsumeHostAutoFlow();
            _hostFlow = hostFlow;
            bool fromCli = OnlineClientContext.AutoConnect || hostFlow;
            if (!fromCli)
            {
                // 没有命令行/建房流程时，地址一律取上次用过的（首页登录窗会把新地址写进偏好）
                OnlineClientContext.LastHost = Script.IO.OnlineClientPrefs.LastHost;
                OnlineClientContext.LastPort = Script.IO.OnlineClientPrefs.LastPort;
            }
            if (_nameInput != null) _nameInput.Text = fromCli ? OnlineClientContext.LastName : Script.IO.OnlineClientPrefs.LastName;

            if (_refreshBtn != null) _refreshBtn.Pressed += () => RequestRoomList();
            if (_createBtn != null) _createBtn.Pressed += OnCreateRoomPressed;
            if (_backBtn != null) _backBtn.Pressed += OnBackPressed;
            RefreshNameHint();

            // 【实时昵称 · 2026-11-06】改完昵称**不必再点「连接服务器」**：输入框变化后防抖上行 `UpdateName`。
            // 必须在上面回填 `Text` **之后**订阅（Godot 的 `TextChanged` 在代码赋 Text 时也会发，
            // 订阅早了会在初始化时白跑一次改名）。
            if (_nameInput != null) _nameInput.TextChanged += OnNameInputChanged;

            ApplyTheme();   // 【2026-10-20 UI 美化】统一到卡组编辑界面的暗色金主题

            SetRoomActionsEnabled(false);
            if (Script.Net.Godot.GodotWebSocketTransport.IsWeb)
            {
                // 【传输层统一 · 2026-10-14】浏览器与桌面都走 WebSocket，所以服务端不再需要任何特殊开关；
                // 这段提示直接写在状态栏上，免得用户对着"正在连接…"猜原因。
                SetStatus(OnlineClientContext.HasSession
                    ? "已连接（Web 版走 WebSocket）"
                    : "Web 版联机：正在连接服务端…（服务端需已启动；地址在首页「登录」窗里改）");
            }
            else
            {
                SetStatus(OnlineClientContext.HasSession ? "已连接（可刷新房间列表）" : "未连接：正在连接服务端…");
            }
            if (OnlineClientContext.HasSession)
            {
                AttachSession(OnlineClientContext.Take());
                // 【H4】Hello 是**会话级**一次性动作，而本页是新实例：若会话早已登录成功（最常见的"打完一局回大厅"），
                // 必须按会话上的事实恢复按钮并拉列表；否则刷新/建房会永久灰、状态条永远停在"正在登录大厅…"。
                if (_session != null && _session.IsHelloAcked)
                {
                    _helloAcked = true;
                    SetRoomActionsEnabled(true);
                    if (TryHostAutoCreateRoom()) return;   // 主机流程：已登录 → 直接建房（一次性）
                    SetStatus($"已登录大厅（会话 {_session.MySessionId}），正在获取房间列表…");
                    RequestRoomList();
                }
            }
            else
            {
                // 【口径 · 2026-11-13】大厅没有「连接服务端」按钮了 ⇒ 进来就自动连（地址取上次的）。
                // 主机流程/--lobby 同样走这里：它们的地址已由上一步写进 OnlineClientContext。
                GD.Print("[LobbyOl] 按上次地址自动连接服务端（地址可在首页「登录」窗修改）");
                OnConnectPressed();
            }
        }

        /// <summary>
        /// 【2026-10-20 UI 美化】应用统一主题（见 `Script/UI/UITheme.cs`，真源取自卡组编辑界面）。
        /// 只动表现层：改颜色/样式，不碰任何节点名（`Panel/ConnectButton` 等路径被 `LobbyFlowTests` 断言依赖）。
        /// </summary>
        private void ApplyTheme()
        {
            BackdropHelper.ApplyPageBackdrop(this, "res://Assets/Backdrops/scene_03.jpg", 0.20f);
            if (GetNodeOrNull<Panel>("Panel") is Panel panel) UITheme.ApplyPanel(panel);
            UITheme.ApplyInset(GetNodeOrNull<ScrollContainer>("Panel/Scroll"));

            if (GetNodeOrNull<Label>("Panel/TitleLabel") is Label title) UITheme.ApplyTitle(title, 34);
            foreach (string path in new[]
            {
                "Panel/NameLabel", "Panel/RoomListTitle",
            })
            {
                if (GetNodeOrNull<Label>(path) is Label lb) UITheme.ApplyBody(lb);
            }
            if (_statusLabel != null) UITheme.ApplyBody(_statusLabel);

            if (_nameInput != null) UITheme.ApplyLineEdit(_nameInput);

            UITheme.ApplyPrimaryButton(_createBtn, shellFeedback: true);
            UITheme.ApplySecondaryButton(_refreshBtn, shellFeedback: true);
            UITheme.ApplySecondaryButton(_backBtn, shellFeedback: true);
        }

        /// <summary>
        /// 昵称框的占位提示：说清"名字默认跟账号一致、也可以自己改"。
        /// 大厅不再有登录控件（已移到首页），身份信息就靠这一行 tooltip 交代，
        /// 免得玩家在大厅里找不到"我在用哪个账号"。
        /// </summary>
        private void RefreshNameHint()
        {
            if (_nameInput == null) return;
            bool bound = Script.IO.OnlineClientPrefs.AccountBound
                         && !string.IsNullOrEmpty(Script.IO.OnlineClientPrefs.LoginName);
            _nameInput.PlaceholderText = bound ? "昵称（默认与账号一致，可改）" : "昵称（游客也可以随便起）";
            _nameInput.TooltipText = bound
                ? "当前账号：" + Script.IO.OnlineClientPrefs.LoginName + "（登录 / 退出在首页）"
                : "未登录：卡组只存这台设备（登录入口在首页）";
        }

        /// <summary>冒烟用：进入大厅后自动建房/加入（与按钮走同一处理函数）。</summary>
        private double _smokeTimer;
        private bool _smokeJoined;

        // ==================== 连接 ====================

        // ==================== 实时昵称（2026-11-06） ====================

        /// <summary>输入框停滞多久才上行改名（秒）：连续打字期间不发，避免每个字一条请求。</summary>
        private const double NameSyncDebounceSeconds = 0.6;

        private double _nameSyncTimer;
        private bool _nameDirty;

        private void OnNameInputChanged(string newText)
        {
            _nameDirty = true;
            _nameSyncTimer = 0;   // 边打边清零：停下来 0.6s 才真正上行
        }

        /// <summary>立即同步（点「加入 / 创建」前调用）：不等防抖，保证本条请求用的是输入框当前的名字。</summary>
        private void FlushNameNow()
        {
            _nameDirty = false;
            _nameSyncTimer = 0;
            SyncPlayerName(true);
        }

        /// <summary>
        /// 把输入框里的昵称同步给服务端（`UpdateName`）。**需求①**：改完昵称不必再点「连接服务器」。
        ///
        /// 三条分支：
        ///   · 空 / 不合法 → 不发（保留上一次已生效的名字，状态栏说明原因）；
        ///   · 尚未登录（没连接 / Hello 未应答）→ 只存本地偏好；连接时 Hello 会带上输入框里的名字；
        ///   · 已登录且与当前昵称不同 → 上行 `UpdateName`，并**先**改会话本地副本 ——
        ///     随后「加入 / 创建」即便应答还没回来，用的也是新名字（同一连接上请求保序，
        ///     服务端一定先处理 `UpdateName` 再处理 `JoinRoom`）。
        ///
        /// 房间内改名由服务端拒绝（`PhaseMismatch`）：本页在房间内也不会显示，故客户端不重复判断。
        /// </summary>
        private void SyncPlayerName(bool force)
        {
            if (_nameInput == null) return;
            string raw = Script.IO.WebSafeText.TrimAscii(_nameInput.Text);
            if (Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(raw))
            {
                if (force) SetStatus("请先填写昵称（可写成「昵称#后缀」）。");
                return;
            }
            if (!Nickname.IsValid(raw, LobbyProtocol.DefaultNameMaxLen))
            {
                SetStatus($"昵称不合法：长度需在 1–{Script.IO.WebSafeText.Int(LobbyProtocol.DefaultNameMaxLen)} 字符之间（可写成「昵称#后缀」）。");
                return;
            }

            SaveNamePref(raw);   // 落盘：下次启动/下次连接回填的就是最后输入的名字

            if (_session == null || !_session.IsConnected || !_helloAcked) return;
            if (Nickname.SameIdentity(_session.PlayerName, raw)) return;

            _session.SetLocalPlayerName(raw);
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.UpdateName, PlayerName = raw });
            SetStatus($"昵称已更新为「{Nickname.DisplayOf(raw)}」");
        }

        /// <summary>把昵称写进本地偏好（只在真正变化时落盘，避免每次防抖都写文件）。</summary>
        private void SaveNamePref(string raw)
        {
            if (Nickname.SameIdentity(Script.IO.OnlineClientPrefs.LastName, raw)) return;

            // 地址/端口取上下文（大厅已无输入框；首页登录窗与建房流程都写在这里）
            string host = OnlineClientContext.LastHost;
            ushort port = OnlineClientContext.LastPort;

            OnlineClientContext.LastName = raw;
            Script.IO.OnlineClientPrefs.SaveConnection(host, port, raw);
        }

        private void OnConnectPressed()
        {
            if (_connecting || _leaving) return;
            _connecting = true;
            UpdateRoomActions();
            // 【联机排查埋点 k0~k5】逐句夹住：最后打印出来的那一条，就是崩点所在。
            GD.Print("[LobbyOl] k0 OnConnectPressed 进入");
            if (_session != null)   // 已连接：断开后重连（允许改地址）
            {
                DetachSession();
                OnlineClientContext.Disconnect();
                SetStatus("已断开，正在使用新地址重连…");
            }
            GD.Print("[LobbyOl] k1 旧会话处理完成");

            // 【Web 安全】这一段的每次"值 -> 字符串 / 字符串 -> 数字"都必须绕开全球化：
            //   `string.IsNullOrWhiteSpace` / `Trim()` / `ushort.TryParse` 都可能经 NumberFormatInfo 或
            //   Unicode 类别表落到 ICU 上（Web 上直接 abort）。见 Script/IO/WebSafeText.cs 类头。
            //
            // 【口径 · 2026-11-13】大厅不再有地址/端口输入框（搬到首页登录窗）⇒ 地址一律取
            // `OnlineClientContext.LastHost/LastPort`（首页登录窗、建房流程、启动时从偏好回填都写在这里）。
            string host = Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(OnlineClientContext.LastHost)
                ? Script.IO.OnlineDefaults.Host : Script.IO.WebSafeText.TrimAscii(OnlineClientContext.LastHost);
            GD.Print("[LobbyOl] k2 host 解析完成: " + host);

            GD.Print("[LobbyOl] k3 即将解析 port");
            ushort port = OnlineClientContext.LastPort;
            if (port == 0) port = Script.IO.OnlineDefaults.Port;
            GD.Print("[LobbyOl] k3b port=" + Script.IO.WebSafeText.Int(port));

            string name = Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(_nameInput?.Text)
                ? "玩家" : Script.IO.WebSafeText.TrimAscii(_nameInput.Text);
            GD.Print("[LobbyOl] k4 name 解析完成");

            OnlineClientContext.LastHost = host;
            OnlineClientContext.LastPort = port;
            OnlineClientContext.LastName = name;
            GD.Print("[LobbyOl] k5 即将 SaveConnection");
            Script.IO.OnlineClientPrefs.SaveConnection(host, port, name);   // 持久化：下次自动回填
            GD.Print("[LobbyOl] k5b SaveConnection 完成");

            // 【联机排查埋点】n1/n2 夹住 Connect：n1 之后若进程没了，说明崩在 Connect 内部（CreateClient 一类的原生调用）。
            GD.Print("[LobbyOl] n1 即将 Connect host=" + host + " port=" + Script.IO.WebSafeText.Int(port) + " name=" + name);
            _session = ClientSession.Connect(host, port, name);
            GD.Print("[LobbyOl] n2 Connect 已返回");
            OnlineClientContext.SetSession(_session);
            AttachSession(_session);

            // 【硬保险】客户端传输在本平台不可用（历史上是"浏览器上请求 ENet 服务端"）。
            // 现在两端都走 WebSocket，正常不会走到这里；保留作兜底，避免状态栏永远停在"正在连接…"。
            if (_session.UnsupportedOnWeb)
            {
                OnDisconnected();
                GD.PrintErr("[LobbyOl] 当前平台的传输不可用，已中止本次连接");
                SetStatus("当前平台无法建立该网络连接（浏览器不支持监听端口）。"
                        + "需联机请连接一台已启动的服务端（桌面版「建立主机」或 NetServer）。");
                return;
            }

            SetStatus($"正在连接 {host}:{port} …");
        }

        private void AttachSession(ClientSession session)
        {
            if (session == null) return;
            _session = session;
            _session.OnConnected += OnConnected;
            _session.OnDisconnected += OnDisconnected;
            _session.OnNotice += OnNotice;
            _session.OnLobbyResponse += OnLobbyResponse;
            _session.OnRoomState += OnRoomState;
            GD.Print("[LobbyOl] 已绑定会话事件");
        }

        private void DetachSession()
        {
            if (_session == null) return;
            _session.OnConnected -= OnConnected;
            _session.OnDisconnected -= OnDisconnected;
            _session.OnNotice -= OnNotice;
            _session.OnLobbyResponse -= OnLobbyResponse;
            _session.OnRoomState -= OnRoomState;
            // 【账号 · 2026-11-13】**不要**在这里 Cancel 卡组同步：
            //   同步已经由 `CloudDeckSync` 自己订阅会话应答（不再回调本页），离开大厅时不打断它，
            //   玩家"登录 → 回首页 → 进组卡器"才能看到刚同步下来的云端卡组。
            //   （真正该中断的时机是退出登录，那里会显式 `CloudDeckSync.Cancel()`。）
            _session = null;
        }

        /// <summary>
        /// 离开大厅页时**必须反订阅**：会话是进程级长生命周期对象，而本页节点会被切场景释放；
        /// 若不反订阅，后续服务端事件会打到已释放节点上（报 ObjectDisposedException）。
        /// </summary>
        public override void _ExitTree()
        {
            DetachSession();
            // 【掉线重连】提示窗是本页的子节点，切场景时必须一并释放（否则 Window 会挂在根上不消失）
            if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow))
            {
                _noticeWindow.OnClosed = null;
                PopupTransition.Close(_noticeWindow, free: true);
                _noticeWindow = null;
            }
            base._ExitTree();
        }

        public override void _Process(double delta)
        {
            _session?.Poll();

            // 【实时昵称】防抖推进：输入停下来 0.6s 才上行一次改名（打字期间不打扰服务端）
            if (_nameDirty)
            {
                _nameSyncTimer += delta;
                if (_nameSyncTimer >= NameSyncDebounceSeconds)
                {
                    _nameDirty = false;
                    SyncPlayerName(false);
                }
            }

            // 冒烟模式：连接后自动建房/加入（等同用户点按钮）
            if (!OnlineClientContext.SmokeMode || _session == null || _smokeJoined) return;
            _smokeTimer += delta;
            if (_smokeTimer < 1.5) return;
            _smokeTimer = 0;
            if (!_session.IsConnected) return;
            _smokeJoined = true;
            if (OnlineClientContext.SmokeIsHost) { GD.Print("[LobbyOl][冒烟] 自动创建房间"); OnCreateRoomPressed(); }
            else if (TryJoinFirstRoom()) GD.Print("[LobbyOl][冒烟] 自动加入首个房间");
        }

        /// <summary>冒烟/便捷用：加入列表里的第一个可加入房间（与「加入」按钮同一请求）。</summary>
        private bool TryJoinFirstRoom()
        {
            if (_roomListBox == null || _session == null) return false;
            foreach (var child in _roomListBox.GetChildren())
            {
                // 【2026-10-20】房间行改成 PanelContainer（卡片底）包 HBoxContainer，这里两种都认。
                Node rowNode = child is HBoxContainer h ? h : (child as PanelContainer)?.GetChildOrNull<HBoxContainer>(0);
                if (rowNode == null) continue;
                foreach (var sub in rowNode.GetChildren())
                {
                    if (sub is not Button btn || btn.Disabled) continue;
                    btn.EmitSignal(BaseButton.SignalName.Pressed);
                    return true;
                }
            }
            _smokeJoined = false;   // 还没房间：下轮再试
            return false;
        }

        private void OnNotice(Script.Net.Lobby.ServerNotice notice)
        {
            SetStatus($"服务端通知：{notice?.Text}");
            // 被踢/房间关闭：回大厅
            if (notice != null && notice.Code == Script.Net.Lobby.LobbyErrorCode.Disconnected)
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
        }

        private void OnConnected()
        {
            // 注意：`ClientSession.OnConnected` 在**发送 Hello 之前**触发，此时服务端尚未登记本会话，
            // 立刻发 ListRooms 会被判 NotHelloed。故房间列表等 **Hello 的应答**到达后再拉（见 OnLobbyResponse）。
            SetStatus("已连接服务端，正在登录大厅…");
        }

        /// <summary>【H3】与服务端断开（服务端退出/网络中断）：提示并禁用房间操作，允许点「连接」重连。</summary>
        private void OnDisconnected()
        {
            _helloAcked = false;
            _connecting = false;
            _pendingJoinRoomId = _joiningRoomId = _roomRequestId = _listRequestId = null;
            _smokeJoined = false;
            UpdateRoomActions();
            // 【建立主机·增量 D】房主与**本进程内嵌服务端**断开时，顺手把服务端关掉：
            // 否则会留下"绑着端口却无人使用"的僵尸服务端，且首页的「建立主机」看起来仍在运行（实际谁也没连上）。
            if (LocalHostServer.IsRunning)
            {
                LocalHostServer.StopIfRunning();
                OnlineClientContext.HostAutoFlow = false;
                SetStatus("本机主机已停止：无法连接自身内嵌服务端（请重新点「建立主机」）。");
                return;
            }
            SetStatus("与服务端断开连接：可点「刷新房间列表」重新连接（地址在首页「登录」窗里改）。");
        }

        /// <summary>
        /// 【建立主机·增量 D】主机自动流程的一次性"建房"动作（Hello 就绪后调用）。
        /// 消费即清零：房主「离开房间」回到本页时不会被再次拖进房间。
        /// </summary>
        private bool TryHostAutoCreateRoom()
        {
            if (!_hostFlow) return false;
            _hostFlow = false;
            SetStatus("主机模式：正在创建房间…");
            OnCreateRoomPressed();
            return true;
        }

        /// <summary>本页是否处于"建立主机"自动流程中（从 `_Ready` 消费 `HostAutoFlow` 得到，一次性）。</summary>
        private bool _hostFlow;

        /// <summary>登录大厅（Hello）是否已成功应答（据此才允许列表/建房等请求）。</summary>
        private bool _helloAcked;

        /// <summary>
        /// 刷新房间列表。**兼作重连入口**：大厅已没有「连接服务端」按钮（口径：登录/连接搬到首页），
        /// 所以这里在"没有会话 / 链路已断"时先自动连一次，连上后 Hello 应答会再进来拉列表。
        /// </summary>
        private void RequestRoomList()
        {
            if (_connecting || _leaving || _listRequestId != null) return;
            if (_session == null || !_session.IsConnected)
            {
                SetStatus("正在连接服务端…");
                OnConnectPressed();
                return;
            }
            if (!_helloAcked)
            {
                SetStatus("正在登录大厅，稍后自动获取房间列表…");
                return;
            }
            _listRequestId = _session.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
            UpdateRoomActions();
        }

        // ==================== 服务端应答 ====================

        private void OnLobbyResponse(LobbyResponse res)
        {
            if (res == null || _leaving) return;
            // 【账号】卡组同步是多轮请求（每批一条应答），由 `CloudDeckSync` 自己推进；
            // 这里必须先让它消费掉，否则会被当普通应答塞进状态栏、甚至误判成"进入房间"。
            if (CloudDeckSync.HandleResponse(res)) return;

            // Hello 应答：带 SessionId；收到即表示登录完成，此后才发其它请求
            if (res.Ok && !string.IsNullOrEmpty(res.SessionId) && !_helloAcked)
            {
                _helloAcked = true;
                _connecting = false;
                SetRoomActionsEnabled(true);
                RefreshNameHint();       // 【账号】Hello 应答自带账号视图（游客 or 已登录）⇒ 更新昵称框提示
                // 【账号】口径「游客不能使用云端卡组」的**最后一道闸**：
                //   镜像在 user://（Web 上就是 IndexedDB），上一任账号的卡组不会因为"这次是游客"自己消失；
                //   令牌失效 / 账号被删 / 换设备 都不会走登录应答，只有这里能拦住串号。
                if (Script.IO.CloudDeckCache.ShouldClearFor(res.Account))
                {
                    Script.IO.CloudDeckCache.Clear();
                }
                // 【账号】带令牌自动恢复出正式账号时，也同步一次卡组：
                // 云端可能在别的设备上改过，本地镜像必须跟上（否则组卡器里看到的是旧的）。
                if (res.Account != null && res.Account.HasPassword) CloudDeckSync.Begin(_session);
                // 【实时昵称】Hello 带的是点「连接」那一刻的名字；登录成功后再核一次输入框，
                // 若这期间改过名就补一条 `UpdateName`（保序在后面的建房/加入之前）。
                FlushNameNow();
                if (TryHostAutoCreateRoom()) return;   // 主机流程：登录完成 → 自动建房（一次性）
                SetStatus($"已登录大厅（会话 {res.SessionId}），正在获取房间列表…");
                RequestRoomList();
                FlushPendingJoin();                    // 【掉线重连】"先连接再自动加入"的补发
                return;
            }

            if (_roomRequestId != null && res.RequestId == _roomRequestId)
            {
                bool joining = _joiningRoomId != null;
                _roomRequestId = _joiningRoomId = null;
                UpdateRoomActions();
                if (res.Ok && res.RoomState != null) OnRoomState(res.RoomState);
                else if (!res.Ok)
                {
                    SetStatus($"{(joining ? "加入" : "创建")}房间失败：{res.ErrorText}");
                    if (joining) ShowNotice(res.ErrorText);
                }
                return;
            }

            if (_listRequestId != null && res.RequestId == _listRequestId)
            {
                _listRequestId = null;
                UpdateRoomActions();
                if (res.Ok && res.RoomList != null) RebuildRoomList(res.RoomList);
                else if (_roomRequestId == null) SetStatus($"刷新失败：{res.ErrorText}");
                return;
            }
            if (res.Ok || _roomRequestId != null) return;
            if (_connecting)
            {
                _connecting = false;
                _pendingJoinRoomId = _joiningRoomId = null;
                DetachSession();
                OnlineClientContext.Disconnect();
                UpdateRoomActions();
            }
            SetStatus($"请求失败（{res.ErrorCode}）：{res.ErrorText}");
        }

        private void OnRoomState(RoomState state)
        {
            // 房间状态到达即代表已在房内（无论是建房还是加入）
            if (state == null || _leaving) return;
            _leaving = true;
            UpdateRoomActions();
            SetStatus($"已进入房间 {state.RoomId}");
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.RoomOnline);
        }

        private void RebuildRoomList(RoomListSnapshot list)
        {
            if (_roomListBox == null) return;
            var retained = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var room in list.Rooms)
            {
                if (string.IsNullOrEmpty(room?.RoomId) || !retained.Add(room.RoomId)) continue;
                if (!_roomRows.TryGetValue(room.RoomId, out var row))
                {
                    row = CreateRoomRow(room.RoomId);
                    _roomRows.Add(room.RoomId, row);
                    _roomListBox.AddChild(row.Panel);
                }
                row.Name.Text = room.RoomName;
                row.Name.TooltipText = room.RoomName;
                row.Host.Text = $"房主 {room.HostDisplayName}";
                row.Host.TooltipText = row.Host.Text;
                row.Seats.Text = $"{room.PlayerCount} / {room.MaxPlayers}";
                row.Status.Text = room.Phase switch
                {
                    RoomPhase.Waiting => "等待中",
                    RoomPhase.Ready => "已准备",
                    RoomPhase.Starting => "开局中",
                    RoomPhase.InMatch => "对局中",
                    RoomPhase.Finished => "已结束",
                    RoomPhase.Closed => "已关闭",
                    _ => room.Phase.ToString(),
                };
                row.Status.AddThemeColorOverride("font_color", room.Phase == RoomPhase.Ready ? UITheme.Success : UITheme.Text);
            }
            foreach (string id in new List<string>(_roomRows.Keys))
            {
                if (retained.Contains(id)) continue;
                var panel = _roomRows[id].Panel;
                _roomListBox.RemoveChild(panel);
                panel.QueueFree();
                _roomRows.Remove(id);
            }
            if (_emptyRooms == null)
            {
                _emptyRooms = new Label { Text = "暂无房间，可点击「创建房间」" };
                UITheme.ApplyBody(_emptyRooms);
                _roomListBox.AddChild(_emptyRooms);
            }
            _emptyRooms.Visible = _roomRows.Count == 0;
            if (_roomRequestId == null && _pendingJoinRoomId == null)
                SetStatus($"房间列表已刷新：{_roomRows.Count} / {list.MaxRooms} 间");
            UpdateRoomActions();
        }

        private RoomRow CreateRoomRow(string roomId)
        {
                // 【2026-10-20 UI 美化】每间房做成一张「深底 + 灰蓝描边」的卡片行，与卡组编辑界面的行风格一致。
                var card = new PanelContainer();
                UITheme.ApplyPanel(card);
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 18);
                card.AddChild(row);

                var identity = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                identity.AddThemeConstantOverride("separation", 0);
                row.AddChild(identity);
                var roomName = new Label
                {
                    ClipText = true,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                };
                UITheme.ApplyTitle(roomName, 22);
                identity.AddChild(roomName);
                var host = new Label
                {
                    ClipText = true,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                };
                UITheme.ApplyBody(host);
                identity.AddChild(host);

                var seats = new Label { CustomMinimumSize = new Vector2(64, 0), HorizontalAlignment = HorizontalAlignment.Center };
                UITheme.ApplyBody(seats);
                row.AddChild(seats);
                var status = new Label
                {
                    CustomMinimumSize = new Vector2(88, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
                row.AddChild(status);

                // 【掉线重连 · 2026-11-05】「加入」按钮**常亮**（需求 2）：满员 / 对局中都允许点，
                // 由服务端裁决后弹窗说明原因（满员 / 两名在线玩家 / 该对局只有原玩家能重连）。
                // 置灰会让"掉线回来的玩家"根本点不到自己的重连入口。
                var join = new Button
                {
                    Text = "加入房间",
                    CustomMinimumSize = new Vector2(112, 40),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                };
                UITheme.ApplySecondaryButton(join, shellFeedback: true);
                join.Pressed += () => RequestJoin(roomId);
                row.AddChild(join);
                return new RoomRow(card, roomName, host, seats, status, join);
        }

        // ==================== 按钮 ====================

        // ==================== 加入 / 重连 ====================

        /// <summary>暂存的"待加入房间号"：未连接时点「加入」，先自动连接/登录，成功后再补发这条请求。</summary>
        private string _pendingJoinRoomId;

        private OnlineNoticeWindow _noticeWindow;

        /// <summary>
        /// 点「加入」：既可能是普通加入，也可能是**掉线重连**（房间已开局、同名座位保留中）。
        /// 判断全在服务端，客户端只负责"确保连上 → 发请求 → 失败弹窗"。
        ///
        /// 【掉线重连 · 2026-11-05】未连接时**先自动连接**（用输入框里的地址与昵称），
        /// 连上并登录后再补发这条加入 —— 掉线回大厅后会话已被释放，
        /// 若要求玩家"先点连接再点加入"，需求里的"掉线后点加入即可重连"就走不通。
        /// </summary>
        private void RequestJoin(string roomId)
        {
            if (string.IsNullOrEmpty(roomId) || _leaving || _roomRequestId != null || _pendingJoinRoomId != null) return;
            _joiningRoomId = roomId;

            // 【实时昵称】先把输入框里的名字同步上去（同一连接保序 ⇒ 服务端先改名再判准入）。
            // 需求①：改完昵称直接点「加入」就该按新名字判，不需要先点一次「连接服务器」。
            FlushNameNow();

            if (_session == null || !_session.IsConnected)
            {
                _pendingJoinRoomId = roomId;
                UpdateRoomActions();
                SetStatus("正在连接服务端，连接成功后自动加入该房间…");
                OnConnectPressed();
                return;
            }
            if (!_helloAcked)
            {
                _pendingJoinRoomId = roomId;
                UpdateRoomActions();
                SetStatus("正在登录大厅，登录后自动加入该房间…");
                return;
            }
            _roomRequestId = _session.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = roomId });
            UpdateRoomActions();
            SetStatus("正在加入房间…");
        }

        /// <summary>登录完成后的"补发加入"（一次性，消费即清）。</summary>
        private void FlushPendingJoin()
        {
            if (string.IsNullOrEmpty(_pendingJoinRoomId)) return;
            string roomId = _pendingJoinRoomId;
            _pendingJoinRoomId = null;
            RequestJoin(roomId);
        }

        /// <summary>
        /// 弹一个联机提示窗（点「确定」关闭，点窗外不关闭；同屏只保留一个）。
        /// 用于"加入被服务端拒绝"这类必须让玩家看到原因的场合（需求 5）。
        /// </summary>
        private void ShowNotice(string message)
        {
            if (string.IsNullOrEmpty(message)) message = "操作未完成。";
            if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow))
            {
                _noticeWindow.Init(message);
                return;
            }
            _noticeWindow = new OnlineNoticeWindow();
            AddChild(_noticeWindow);
            var origin = GetViewport().GuiGetFocusOwner();
            _noticeWindow.OnClosed = () =>
            {
                _noticeWindow = null;
                if (GodotObject.IsInstanceValid(origin) && origin.IsVisibleInTree()) origin.GrabFocus();
                else if (_refreshBtn?.Disabled == false) _refreshBtn.GrabFocus();
            };
            _noticeWindow.Init(message);
            WindowCenter.PopupCentered(_noticeWindow);
        }

        private void OnCreateRoomPressed()
        {
            if (_session?.IsConnected != true || !_helloAcked || _leaving
                || _roomRequestId != null || _pendingJoinRoomId != null) return;
            // 【实时昵称】建房用的房主名同样取输入框当前值（房间列表里的"房主"立刻是改名后的）
            FlushNameNow();
            _roomRequestId = _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.CreateRoom,
                RoomSettings = new RoomSettings { InitialAreaCount = 3 },
            });
            UpdateRoomActions();
            SetStatus("正在创建房间…");
        }

        private void OnBackPressed()
        {
            if (_leaving) return;
            _leaving = true;
            DetachSession();
            OnlineClientContext.Disconnect();
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.MainMenu);
        }

        private void SetRoomActionsEnabled(bool enabled)
        {
            _helloAcked = enabled;
            UpdateRoomActions();
        }

        private void UpdateRoomActions()
        {
            bool busy = _roomRequestId != null || _pendingJoinRoomId != null;
            if (_refreshBtn != null)
            {
                _refreshBtn.Disabled = _leaving || _connecting || _listRequestId != null;
                _refreshBtn.Text = _connecting ? "连接中…" : _listRequestId != null ? "刷新中…" : "刷新房间列表";
            }
            if (_createBtn != null)
            {
                _createBtn.Disabled = _leaving || !_helloAcked || busy;
                _createBtn.Text = _roomRequestId != null && _joiningRoomId == null ? "创建中…" : "创建房间";
            }
            foreach (var (id, row) in _roomRows)
            {
                row.Join.Disabled = _leaving || busy;
                row.Join.Text = busy && id == _joiningRoomId ? "加入中…" : "加入房间";
            }
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.Text = text;
            GD.Print($"[LobbyOl] {text}");
        }
    }
}
