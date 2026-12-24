using Godot;
using Script.Net.Account;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.UI.Online
{
    /// <summary>
    /// 【账号 · 2026-11-13】**首页登录窗**（口径：登录相关控件从联机大厅移到首页）。
    ///
    /// 为什么放在首页而不是大厅里：登录是"我是谁"，不是"我要进哪个房间"。
    /// 放在大厅里意味着**每次都要先进大厅才能登录**，而玩家的大部分时间其实在组卡器 ——
    /// 云端卡组是跟账号走的，登录入口却藏在对战流程里，玩家自然会问"登录后状态能延续到卡组界面吗"。
    ///
    /// 一次点击做完三件事（口径：「不需要点击连接服务器后才能登录」）：
    ///   ① 用窗里的地址/端口连服务端（已有可用会话就直接复用，不重复连）；
    ///   ② 等 Hello 应答（服务端在此刻按令牌/设备密钥认出人）；
    ///   ③ 发 `Login`（登录即注册，名字不存在就建号）。
    ///
    /// 「游客模式」= 同样的连接 + Hello，不进账号流程，连上就进大厅。
    ///
    /// 🔴 两条硬纪律（都是线上踩过的）：
    ///   · **按钮文案必须按服务端应答刷新**，不能只看本地标志 —— 上一版服务端退号没真退，
    ///     客户端"看起来退出了"但下次 Hello 又登回来，按钮就永远停在「退出登录」；
    ///   · **服务器没开账号功能时要明确指向「游客模式」**：`StorageUnavailable` 不是"密码错"，
    ///     玩家在那里反复试密码是白费力气。
    /// </summary>
    public partial class HomeLoginPanel : Control
    {
        /// <summary>连不上时的等待上限（秒）。超时给可读提示，不让玩家对着"正在连接…"干等。</summary>
        private const double ConnectTimeoutSeconds = 12.0;

        /// <summary>本次点击等待完成的事（连上 Hello 之后继续）。</summary>
        private enum Pending { None, Login, Guest, Logout }

        private PanelContainer _dialog;
        private LineEdit _hostInput, _portInput, _accountInput, _passwordInput;
        private Button _loginBtn, _guestBtn, _cancelBtn;
        private Label _hintLabel, _titleLabel;
        private Control _returnFocus;
        /// <summary>地址/端口/账号/密码四行的容器：已登录时整块收起（见 <see cref="ApplyIdentityUi"/>）。</summary>
        private VBoxContainer _credBox;

        private ClientSession _session;
        private Pending _pending;
        private double _waitSeconds;
        private string _loginRequestId;
        private string _logoutRequestId;
        /// <summary>
        /// 【2026-11-14】退号被"你还在房间里"拒绝时，自动离房后重试用。
        /// 只允许自动重试一次（`_logoutAutoLeft`）：服务端若因别的原因持续拒绝，不能变成死循环。
        /// </summary>
        private string _leaveRequestId;
        private bool _logoutAutoLeft;

        /// <summary>
        /// 身份状态发生变化（登录 / 退出 / Hello 认出人）。
        /// 参数是给玩家看的一句话（可为空）—— 退出登录不打开对话框，反馈只能走这里。
        /// </summary>
        public event System.Action<string> Changed;

        /// <summary>已登录（有账号名 + 账号已绑定密码）。</summary>
        public static bool IsLoggedIn
            => Script.IO.OnlineClientPrefs.AccountBound
               && !string.IsNullOrEmpty(Script.IO.OnlineClientPrefs.LoginName);

        /// <summary>当前账号名（游客为空串）。</summary>
        public static string AccountName => Script.IO.OnlineClientPrefs.LoginName ?? "";

        // ==================== 生命周期 ====================

        public override void _Ready()
        {
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            // 面板自身不挡事件：只有"变暗背景"和"对话框"会吃掉点击（关闭时整块 Visible=false）。
            MouseFilter = MouseFilterEnum.Ignore;
            // 跨兄弟置顶：`MoveToFront()` 只在同一父节点内重排，首页的按钮容器声明得更早，
            // 靠 z_index 才能保证对话框既画在最上面、也最先被命中（同 DeckBuilder 卡组库面板的坑）。
            ZIndex = 80;

            Script.IO.OnlineClientPrefs.EnsureLoaded();
            Build();
            Visible = false;
            AttachExistingSession();
        }

        private CheckBox _trainingToggle;
        private ClientSession _trainingSession;
        private double _trainingSeconds;
        public override void _ExitTree()
        {
            _trainingSession?.Dispose();
            _trainingSession = null;
            Detach();
            base._ExitTree();
        }

        public override void _Process(double delta)
        {
            if (_trainingSession != null)
            {
                _trainingSeconds += delta;
                try { _trainingSession.Poll(); }
                catch { _trainingSeconds = 999; }
                if (_trainingSeconds > 40 || _trainingSession.TrainingQueueStopped || _trainingSession.LinkFailed || !TrainingClientQueue.Enabled)
                { _trainingSession.Dispose(); _trainingSession = null; }
            }
            if (_probeStep != 0) TickProbe(delta);
            if (_pending == Pending.None) return;
            _waitSeconds += delta;
            if (_waitSeconds < ConnectTimeoutSeconds) return;
            _waitSeconds = 0;
            Pending stuck = _pending;      // 先留一份：退号/离房超时和"连不上"是两回事，文案不能共用
            _pending = Pending.None;
            _leaveRequestId = null;
            string timeout = stuck == Pending.Logout
                ? "退出登录超时：与服务端的连接可能已断开，请稍后重试。"
                : "连接超时：请检查「服务端地址」与「端口」是否正确（也可以先试「游客模式」）。";
            if (Visible) SetHint(timeout);
            Changed?.Invoke(timeout);
        }

        // ==================== 界面 ====================

        private void Build()
        {
            var dim = new ColorRect { Color = new Color(0.08f, 0.11f, 0.16f, 0.44f) };
            dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            dim.MouseFilter = MouseFilterEnum.Stop;   // 挡住底下的首页按钮
            AddChild(dim);

            var center = new CenterContainer();
            center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(center);

            // 用 PanelContainer（容器）而不是 Panel：Panel 不参与子节点最小尺寸传播，
            // 放进 CenterContainer 会被压成高度 0（对话框只剩一条边）。
            _dialog = new PanelContainer { CustomMinimumSize = new Vector2(560f, 0f) };
            UITheme.ApplyPanel(_dialog);
            center.AddChild(_dialog);

            var margin = new MarginContainer();
            foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
                margin.AddThemeConstantOverride(side, 22);
            _dialog.AddChild(margin);

            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 12);
            margin.AddChild(box);

            _titleLabel = new Label { Text = "登录 / 注册" };
            UITheme.ApplyTitle(_titleLabel, 24);
            box.AddChild(_titleLabel);

            // 【2026-11-14】四行输入单独装一个容器：已登录时整块收起。
            // 已登录还要玩家填账号密码是没意义的（要换账号先退出），而且一个亮着的密码框
            // 会让人以为"再点一次登录就能切账号"，实际主按钮那时已经是「退出登录」。
            _credBox = new VBoxContainer();
            _credBox.AddThemeConstantOverride("separation", 12);
            box.AddChild(_credBox);

            _hostInput = AddRow(_credBox, "服务端地址", "例如 120.76.248.92");
            _portInput = AddRow(_credBox, "端口", "例如 28950");
            _accountInput = AddRow(_credBox, "账号", "中文、符号都可以（没有就自动创建）");
            _passwordInput = AddRow(_credBox, "密码", "至少 6 位", secret: true);

            var btns = new HBoxContainer();
            btns.AddThemeConstantOverride("separation", 10);
            box.AddChild(btns);

            // 口径（2026-11-14）：**窗内这颗**按钮才是二态的 —— 未登录「登录 / 注册」，已登录「退出登录」。
            // 首页那颗按钮改成显示账号名、点击永远开这个窗（见 `MainMenu.RefreshAccountUi`）。
            _loginBtn = new Button { Text = "登录 / 注册", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            UITheme.ApplyPrimaryButton(_loginBtn, shellFeedback: true);
            _loginBtn.Pressed += OnPrimaryPressed;
            btns.AddChild(_loginBtn);

            _guestBtn = new Button { Text = "游客模式", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            UITheme.ApplySecondaryButton(_guestBtn, shellFeedback: true);
            _guestBtn.Pressed += OnGuestPressed;
            btns.AddChild(_guestBtn);

            _cancelBtn = new Button { Text = "取消", CustomMinimumSize = new Vector2(90f, 0f) };
            UITheme.ApplySecondaryButton(_cancelBtn, shellFeedback: true);
            _cancelBtn.Pressed += Close;
            btns.AddChild(_cancelBtn);

            _hintLabel = new Label { Text = "", AutowrapMode = TextServer.AutowrapMode.WordSmart };
            UITheme.ApplyBody(_hintLabel);
            box.AddChild(_hintLabel);
            _trainingToggle = new CheckBox { Text = "赛后提交对局用于 BOT 训练", ButtonPressed = Script.IO.OnlineClientPrefs.TrainingOptIn };
            _trainingToggle.Toggled += value =>
            {
                Script.IO.OnlineClientPrefs.SetTrainingOptIn(value);
                if (value && IsLoggedIn && string.IsNullOrEmpty(Script.IO.OnlineClientPrefs.TrainingOwner) && _pending == Pending.None)
                { var (host, port) = PrefsEndpoint(); EnsureConnected(host, port); }
            };
            box.AddChild(_trainingToggle);
            var trainingHint = new Label { Text = "自愿分享己方可见局面（含手牌）与操作，仅用于 BOT 训练；关闭后不再提交。联机需所有真人同意。", AutowrapMode = TextServer.AutowrapMode.WordSmart };
            UITheme.ApplyBody(trainingHint);
            box.AddChild(trainingHint);

            // 回车 = 提交（键盘输入完直接按回车是最顺手的路径）
            if (_accountInput != null) _accountInput.TextSubmitted += _ => OnPrimaryPressed();
            if (_passwordInput != null) _passwordInput.TextSubmitted += _ => OnPrimaryPressed();

            ApplyIdentityUi();
        }

        /// <summary>
        /// 按当前身份刷新窗内控件（口径 2026-11-14）：
        ///   · 未登录 → 标题「登录 / 注册」，四行输入 + 「登录 / 注册」「游客模式」；
        ///   · 已登录 → 标题「账号：xxx」，输入行与「游客模式」收起，主按钮变「退出登录」。
        ///
        /// 判据永远是 `OnlineClientPrefs`（服务端最近一次应答落盘的身份），不是窗内自记的 bool ——
        /// 上一版大厅按钮"永远显示退出登录"就是自己记状态记出来的。
        /// </summary>
        private void ApplyIdentityUi()
        {
            bool on = IsLoggedIn;
            _trainingToggle?.SetPressedNoSignal(Script.IO.OnlineClientPrefs.TrainingOptIn);
            if (_credBox != null) _credBox.Visible = !on;
            if (_guestBtn != null) _guestBtn.Visible = !on;
            if (_loginBtn != null) _loginBtn.Text = on ? "退出登录" : "登录 / 注册";
            if (_titleLabel != null) _titleLabel.Text = on ? "账号：" + AccountName : "登录 / 注册";
        }

        /// <summary>窗内主按钮：未登录 = 登录 / 注册；已登录 = 退出登录。</summary>
        private void OnPrimaryPressed()
        {
            if (IsLoggedIn)
            {
                // 退出要走服务端（摘本设备凭据），慢的时候必须立刻给反馈，否则玩家以为按钮坏了
                SetHint("正在退出登录…");
                RequestLogout();
                return;
            }
            OnLoginSubmit();
        }

        private static LineEdit AddRow(VBoxContainer box, string label, string placeholder, bool secret = false)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);

            var lb = new Label
            {
                Text = label,
                CustomMinimumSize = new Vector2(92f, 0f),
                VerticalAlignment = VerticalAlignment.Center,
            };
            UITheme.ApplyBody(lb);
            row.AddChild(lb);

            var edit = new LineEdit
            {
                PlaceholderText = placeholder,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Secret = secret,
            };
            UITheme.ApplyLineEdit(edit);
            row.AddChild(edit);

            box.AddChild(row);
            return edit;
        }

        // ==================== 打开 / 关闭 ====================

        /// <summary>
        /// 打开登录窗（地址/端口/账号回填上次的值；密码永远留空）。
        /// </summary>
        /// <param name="hint">
        /// 可选的"为什么开这个窗"（例如：未登录点「联机对战」被拦下）。给了就压在默认提示之上，
        /// 因为玩家此刻最想知道的是"我做错了什么"，而不是"没有账号可以自动创建"。
        /// </param>
        public void Open(string hint = null)
        {
            if (_dialog == null || Visible) return;
            _returnFocus = GetViewport().GuiGetFocusOwner();
            Script.IO.OnlineClientPrefs.EnsureLoaded();
            AttachExistingSession();

            var (host, port) = PrefsEndpoint();
            if (_hostInput != null) _hostInput.Text = host;
            if (_portInput != null) _portInput.Text = Script.IO.WebSafeText.Int(port);
            if (_accountInput != null) _accountInput.Text = AccountName;
            if (_passwordInput != null) _passwordInput.Text = "";

            _pending = Pending.None;
            _waitSeconds = 0;
            _loginRequestId = null;

            ApplyIdentityUi();
            SetHint(!string.IsNullOrEmpty(hint)
                ? hint
                : IsLoggedIn
                    ? "当前已登录：" + AccountName + "。要换账号或退回游客，点「退出登录」。"
                    : "没有账号？直接填名字和密码，会自动创建（登录即注册）。");

            Visible = true;
            // 已登录时输入行是收起的，聚焦一个隐藏控件只会报错
            if (!IsLoggedIn && _accountInput != null) _accountInput.GrabFocus();
            else _loginBtn?.GrabFocus();
        }

        public void Close()
        {
            Visible = false;
            _pending = Pending.None;
            _waitSeconds = 0;
            if (GodotObject.IsInstanceValid(_returnFocus) && _returnFocus.IsVisibleInTree())
                _returnFocus.GrabFocus();
            _returnFocus = null;
        }

        public override void _UnhandledKeyInput(InputEvent @event)
        {
            if (!Visible) return;
            if (@event is not InputEventKey key || !key.Pressed) return;
            if (key.Keycode != Key.Escape) return;
            Close();
            GetViewport().SetInputAsHandled();
        }

        /// <summary>刷新界面上的身份文案（不进对话框：首页身份行由 <see cref="Changed"/> 驱动）。</summary>
        public void RefreshState() => Changed?.Invoke(null);

        // ==================== 连接 ====================

        private (string Host, ushort Port) PrefsEndpoint()
        {
            Script.IO.OnlineClientPrefs.EnsureLoaded();
            string host = Script.IO.OnlineClientPrefs.LastHost;
            if (Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(host)) host = Script.IO.OnlineDefaults.Host;
            ushort port = Script.IO.OnlineClientPrefs.LastPort;
            if (port == 0) port = Script.IO.OnlineDefaults.Port;
            return (host, port);
        }

        /// <summary>读输入框的地址/端口（空则退回上次的值 / 公共服默认）。</summary>
        private (string Host, ushort Port) InputEndpoint()
        {
            var (defHost, defPort) = PrefsEndpoint();
            string host = Script.IO.WebSafeText.TrimAscii(_hostInput?.Text ?? "");
            if (Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(host)) host = defHost;

            ushort port = defPort;
            string portText = Script.IO.WebSafeText.TrimAscii(_portInput?.Text ?? "");
            if (!Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(portText)
                && Script.IO.WebSafeText.TryParseUshort(portText, out var p) && p > 0)
                port = p;
            return (host, port);
        }

        private void OnLoginSubmit()
        {
            if (Visible == false) return;
            string account = Script.IO.WebSafeText.TrimAscii(_accountInput?.Text ?? "");
            string pwd = _passwordInput?.Text ?? "";
            if (account.Length == 0 || pwd.Length == 0)
            {
                SetHint("账号和密码都要填。没有账号就用想要的名字 + 密码，会自动创建一个。");
                return;
            }

            var (host, port) = InputEndpoint();
            RememberEndpoint(host, port);
            _pending = Pending.Login;
            EnsureConnected(host, port);
        }

        private void OnGuestPressed()
        {
            var (host, port) = InputEndpoint();
            RememberEndpoint(host, port);
            _pending = Pending.Guest;
            EnsureConnected(host, port);
        }

        private void RememberEndpoint(string host, ushort port)
        {
            OnlineClientContext.LastHost = host;
            OnlineClientContext.LastPort = port;
            Script.IO.OnlineClientPrefs.SaveConnection(host, port, Script.IO.OnlineClientPrefs.LastName);
        }

        internal void SyncTrainingRecords()
        {
            if (!TrainingClientQueue.HasPending()) return;
            if (_session is { IsConnected: true, IsHelloAcked: true, TrainingSecureEndpoint: true })
                _session.SyncTrainingRecords();
            else if (_trainingSession == null && _pending == Pending.None)
            {
                // Dedicated TLS submission; never switch or disconnect the game's existing transport.
                try { _trainingSeconds = 0; _trainingSession = ClientSession.ConnectTraining(); }
                catch { }
            }
        }

        internal void SyncChallenge()
        {
            if (_session is { IsConnected: true, IsHelloAcked: true })
                Script.IO.SoloChallenge.Sync(_session);
            else if (Script.IO.OnlineClientPrefs.AccountBound && _pending == Pending.None)
            {
                var (host, port) = PrefsEndpoint();
                EnsureConnected(host, port);
            }
        }

        /// <summary>
        /// 保证"有一条已 Hello 的会话"：有就复用（玩家可能刚从大厅退回来），没有就新建。
        /// Hello 完成前不做事，全部挂在 <see cref="_pending"/> 上等应答。
        /// </summary>
        private void EnsureConnected(string host, ushort port)
        {
            if (_session == null && OnlineClientContext.HasSession) Attach(OnlineClientContext.Session);
            if (_session != null)
            {
                if (!_session.IsConnected)
                {
                    // 旧会话已断：释放掉再重连（`Dispose` 会把对局视图一起收干净）
                    OnlineClientContext.Disconnect();
                    _session = null;
                }
                else if (_session.IsHelloAcked)
                {
                    ContinuePending();
                    return;
                }
                else
                {
                    _waitSeconds = 0;
                    SetHint("已连接，正在登录大厅…");
                    return;
                }
            }

            _waitSeconds = 0;
            SetHint($"正在连接 {host}:{port} …");
            var session = ClientSession.Connect(host, port, NickForHello());
            if (session.UnsupportedOnWeb)
            {
                _pending = Pending.None;
                SetHint("当前平台无法建立网络连接。");
                return;
            }
            OnlineClientContext.SetSession(session);
            Attach(session);
        }

        private static string NickForHello()
        {
            string n = Script.IO.OnlineClientPrefs.LastName;
            return Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(n) ? "玩家" : n;
        }

        // ==================== 退出登录 ====================

        /// <summary>
        /// 首页按钮在已登录态点的是这里。**必须有会话**才能退：退号要服务端把"本设备免登录凭据"摘掉，
        /// 否则下次 Hello 会凭设备密钥又把人登回来（上一版就是这么坏掉的）。
        /// 所以没会话时先连上，Hello 应答后再发 `Logout`。
        /// </summary>
        public void RequestLogout()
        {
            Script.IO.OnlineClientPrefs.EnsureLoaded();
            GD.Print("[Logout] 收到退出登录请求 " + StateLine());
            _logoutAutoLeft = false;      // 每次新的点击都允许再自动离房一次
            _leaveRequestId = null;

            if (_session == null && OnlineClientContext.HasSession) Attach(OnlineClientContext.Session);

            // 在途同步先停：否则退号之后回来的那批应答会把上一任账号的卡组写进镜像。
            CloudDeckSync.Cancel();

            if (_session != null && _session.IsConnected && _session.IsHelloAcked)
            {
                SendLogout();
                return;
            }

            var (host, port) = PrefsEndpoint();
            _pending = Pending.Logout;
            GD.Print("[Logout] 没有可用会话，先连接 " + host + ":" + Script.IO.WebSafeText.Int(port));
            Changed?.Invoke("正在连接服务端…");
            EnsureConnected(host, port);
        }

        private void SendLogout()
        {
            if (_session == null) return;
            _logoutRequestId = _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.Logout,
                GuestKey = Script.IO.OnlineClientPrefs.GuestKey,
            });
            if (string.IsNullOrEmpty(_logoutRequestId))
            {
                _logoutRequestId = null;
                GD.PrintErr("[Logout] Logout 请求没有发出去（会话未连接）");
                Changed?.Invoke("退出登录请求发送失败（连接已断开），请稍后再试。");
                return;
            }
            GD.Print("[Logout] 已发 Logout 请求 req=" + _logoutRequestId
                + " guestKeyLen=" + Script.IO.WebSafeText.Int(Script.IO.OnlineClientPrefs.GuestKey?.Length ?? 0));
            // 请求已经出去了，后面的"连接超时"兜底不该再触发（否则 12 秒后会把结果文案冲掉）
            _pending = Pending.None;
            _waitSeconds = 0;
            Changed?.Invoke("正在退出登录…");
        }

        /// <summary>
        /// 【2026-11-14】退号被"请先退出房间"拒绝时：先发 `LeaveRoom`，应答到了再重发 `Logout`。
        ///
        /// 为什么由客户端补这一步、而不是放宽服务端：
        ///   "房间内不许换身份"是**对的**纪律（退号等于换了"重连时的同一个人"，对手会看到座位换人），
        ///   不该为了退号把它去掉。玩家在首页点「退出登录」，语义上就等于"我不想留在这个房间了"，
        ///   所以客户端主动离房是符合意图的，而不是绕过规则。
        ///
        /// 边界：只自动补一次（`_logoutAutoLeft`）；`LeaveRoom` 回 `NotInRoom` 也照样继续退号
        ///       （本来就不在房间，正是我们要的状态）；对局中退号会因此判负 —— 这是玩家主动点击的后果。
        /// </summary>
        private void RequestLeaveThenLogout()
        {
            if (_session == null || !_session.IsConnected)
            {
                const string gone = "退出登录失败：与服务端的连接已断开，请稍后重试。";
                if (Visible) SetHint(gone);
                Changed?.Invoke(gone);
                return;
            }

            GD.Print("[Logout] 服务端说仍在房间里 → 自动离房后重试退号");
            SetHint("正在退出当前房间…");
            Changed?.Invoke("正在退出当前房间…");

            // 超时兜底：离房/重试这一路也可能没有应答，别让界面永远"正在退出"
            _pending = Pending.Logout;
            _waitSeconds = 0;

            _leaveRequestId = _session.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            if (string.IsNullOrEmpty(_leaveRequestId))
            {
                _leaveRequestId = null;
                _pending = Pending.None;
                Changed?.Invoke("退出登录失败：无法向服务端发送离房请求。");
            }
        }

        // ==================== 会话事件 ====================

        private void AttachExistingSession()
        {
            if (OnlineClientContext.HasSession) Attach(OnlineClientContext.Session);
        }

        private void Attach(ClientSession session)
        {
            if (session == null || _session == session) return;
            Detach();
            _session = session;
            _session.OnConnected += OnSessionConnected;
            _session.OnDisconnected += OnSessionDisconnected;
            _session.OnLobbyResponse += OnLobbyResponse;
        }

        private void Detach()
        {
            if (_session == null) return;
            _session.OnConnected -= OnSessionConnected;
            _session.OnDisconnected -= OnSessionDisconnected;
            _session.OnLobbyResponse -= OnLobbyResponse;
            _session = null;
        }

        private void OnSessionConnected()
        {
            if (Visible && _pending != Pending.None) SetHint("已连接服务端，正在登录大厅…");
        }

        private void OnSessionDisconnected()
        {
            _pending = Pending.None;
            _loginRequestId = null;
            _logoutRequestId = null;
            _leaveRequestId = null;
            if (Visible) SetHint("与服务端的连接已断开：请检查地址/端口，或稍后重试。");
            Changed?.Invoke("与服务端断开连接。");
        }

        private void OnLobbyResponse(LobbyResponse res)
        {
            if (res == null) return;

            // 卡组同步是多轮请求，由 `CloudDeckSync` 自己推进；先让它消费，别被当成普通应答。
            if (CloudDeckSync.HandleResponse(res)) return;

            // ---- Hello 应答（带 SessionId）：服务端在此刻认出"我是谁" ----
            if (!string.IsNullOrEmpty(res.SessionId))
            {
                if (res.Ok)
                {
                    // 口径「游客不能使用云端卡组」：镜像在 user://（Web 上是 IndexedDB，关标签页也还在），
                    // 令牌失效 / 账号被删 / 换设备都不会走登录应答 —— 只有这一刻能拦住串号。
                    if (Script.IO.CloudDeckCache.ShouldClearFor(res.Account)) Script.IO.CloudDeckCache.Clear();
                    // 带令牌自动认回正式账号时也同步一次卡组（云端可能在别的设备上改过）
                    if (res.Account != null && res.Account.HasPassword) CloudDeckSync.Begin(_session);
                    // 服务端此刻才真正认出"我是谁"（可能靠令牌自动认回账号）⇒ 窗内按钮要跟着走
                    ApplyIdentityUi();
                    Changed?.Invoke(null);
                }
                if (_pending != Pending.None) ContinuePending();
                else if (Visible) SetHint("已连接服务器。");
                return;
            }

            // ---- 退出房间的应答（退号被"还在房间里"拒绝时才发）：成功与否都继续退号 ----
            if (!string.IsNullOrEmpty(_leaveRequestId) && res.RequestId == _leaveRequestId)
            {
                _leaveRequestId = null;
                GD.Print("[Logout] 离房应答 ok=" + (res.Ok ? "1" : "0") + " code=" + res.ErrorCode
                    + " → 继续退号");
                // `NotInRoom` 也照样继续：那说明本来就不在房间里，正是我们要的状态
                SendLogout();
                return;
            }

            // ---- 登录 / 注册应答 ----
            if (!string.IsNullOrEmpty(_loginRequestId) && res.RequestId == _loginRequestId)
            {
                _loginRequestId = null;
                if (res.Ok && res.Account != null) OnLoginSucceeded(res.Account);
                else OnLoginFailed(res);
                return;
            }

            // ---- 退出登录应答 ----
            if (!string.IsNullOrEmpty(_logoutRequestId) && res.RequestId == _logoutRequestId)
            {
                _logoutRequestId = null;
                OnLogoutAnswered(res);
                return;
            }
        }

        private void ContinuePending()
        {
            Pending p = _pending;
            _pending = Pending.None;
            switch (p)
            {
                case Pending.Login: SendLogin(); break;
                case Pending.Guest: EnterLobbyAsGuest(); break;
                case Pending.Logout: SendLogout(); break;
                default: break;
            }
        }

        private void SendLogin()
        {
            if (_session == null || !_session.IsConnected)
            {
                SetHint("连接已断开，请重试。");
                return;
            }
            string account = Script.IO.WebSafeText.TrimAscii(_accountInput?.Text ?? "");
            string pwd = _passwordInput?.Text ?? "";
            if (account.Length == 0 || pwd.Length == 0)
            {
                SetHint("账号和密码都要填。");
                return;
            }

            // 【口径】登录即注册：服务端在这名字不存在时直接建号，客户端不区分"注册"和"登录"。
            _loginRequestId = _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.Login,
                AccountName = account,
                Password = pwd,
                GuestKey = Script.IO.OnlineClientPrefs.GuestKey,
            });
            if (string.IsNullOrEmpty(_loginRequestId))
            {
                _loginRequestId = null;
                SetHint("登录请求发送失败（连接已断开），请重试。");
                return;
            }
            SetHint("正在登录…");
        }

        private void OnLoginSucceeded(AccountView account)
        {
            // 口径：大厅玩家名默认与账号一致（玩家手动改过的名字要尊重，不再覆盖）
            PushNameToSession(account.LoginName);

            // 换账号：上一任的云端镜像必须先清掉，否则新账号的清单里会混进别人的卡组
            Script.IO.CloudDeckCache.Clear();
            CloudDeckSync.Begin(_session);

            // 登录成功立刻切到"已登录"形态：主按钮变「退出登录」、输入行收起
            ApplyIdentityUi();

            string done = $"已登录：{account.LoginName} —— 卡组会跟着账号走（换设备登录也能看到）。";
            SetHint(done);
            Changed?.Invoke($"已登录：{account.LoginName}");
        }

        private void OnLoginFailed(LobbyResponse res)
        {
            if (res.ErrorCode == LobbyErrorCode.StorageUnavailable)
            {
                // 不是"密码错"，让玩家去试密码等于把人困在原地
                SetHint("这台服务器没有启用账号功能，登录不可用：请点「游客模式」进入（游客不能使用云端卡组）。");
                Changed?.Invoke("该服务器未启用账号功能，请用「游客模式」进入。");
                return;
            }
            SetHint(res.ErrorText ?? "登录失败，请重试。");
            Changed?.Invoke("登录失败：" + (res.ErrorText ?? "未知原因"));
        }

        private void OnLogoutAnswered(LobbyResponse res)
        {
            GD.Print("[Logout] 收到应答 ok=" + (res.Ok ? "1" : "0")
                + " code=" + res.ErrorCode
                + " accountId=" + (res.Account != null ? res.Account.AccountId ?? "" : "(无)")
                + " hasPassword=" + (res.Account != null && res.Account.HasPassword ? "1" : "0")
                + " tokenLen=" + Script.IO.WebSafeText.Int(res.AuthToken?.Length ?? 0)
                + (string.IsNullOrEmpty(res.ErrorText) ? "" : " err=" + res.ErrorText));

            // 【2026-11-14 线上报障】"退不出去"最常见的原因：服务端仍认为玩家在房间里。
            // 建房/进房后直接返回首页并不会让服务端算他离房（房间还在、座位还占着），
            // 而账号类请求在房间内一律被拒（`PhaseMismatch`）—— 于是一行小字"请先退出房间"，
            // 按钮却毫无变化，玩家只能反复点。这里自动补一步离房再重试（只一次）。
            if (!res.Ok && res.ErrorCode == LobbyErrorCode.PhaseMismatch && !_logoutAutoLeft)
            {
                _logoutAutoLeft = true;
                RequestLeaveThenLogout();
                return;
            }

            if (res.Ok)
            {
                // 游客不能看到云端卡组（口径）：必须在"退号成功"之后清，退号之前清等于白扔镜像
                //
                // 🔴 令牌也必须清：令牌的语义是"我是某个账号"，刚退完还留着它，下次 Hello
                // （新会话／重连）就会拿它把原账号认回来 —— 那正是"按钮永远显示退出登录"的第三层。
                // 服务端通常会在退号应答里回一份**游客**令牌（实测 81 字符），那种情况下
                // `ClientSession` 已经把它覆盖落盘了，这里清掉不影响身份（游客靠设备密钥认）；
                // 但"落盘失败 ⇒ 临时游客 ⇒ 不发令牌"这条路径上，留下旧令牌就是错，
                // 所以这里**不依赖应答**，统一清空更稳：下次 Hello 服务端会重新签发。
                Script.IO.OnlineClientPrefs.ClearAuthToken();
                Script.IO.CloudDeckCache.Clear();
                ApplyIdentityUi();      // 已退回游客：主按钮变回「登录 / 注册」，输入行重新露出
                const string done = "已退出登录：当前为游客身份（卡组只存这台设备）。";
                if (Visible) SetHint(done);
                Changed?.Invoke(done);
                return;
            }

            if (res.ErrorCode == LobbyErrorCode.StorageUnavailable)
            {
                // 服务器没有账号功能：本地清掉登录态是唯一能做的（镜像同样要清）
                Script.IO.OnlineClientPrefs.ClearAuthToken();
                Script.IO.CloudDeckCache.Clear();
                ApplyIdentityUi();
                const string local = "该服务器未启用账号功能；已在本机清除登录状态。";
                if (Visible) SetHint(local);
                Changed?.Invoke(local);
                return;
            }

            string fail = "退出登录失败：" + (res.ErrorText ?? "未知原因");
            if (Visible) SetHint(fail);
            Changed?.Invoke(fail);
        }

        /// <summary>把账号名推给服务端当大厅昵称（只在玩家没手动改过、且合法时）。</summary>
        private void PushNameToSession(string accountName)
        {
            if (_session == null || string.IsNullOrEmpty(accountName)) return;
            if (Script.IO.OnlineClientPrefs.NickEdited) return;
            if (!Nickname.IsValid(accountName, LobbyProtocol.DefaultNameMaxLen)) return;
            if (Nickname.SameIdentity(_session.PlayerName, accountName)) return;

            _session.SetLocalPlayerName(accountName);
            if (_session.IsConnected)
                _session.Send(new LobbyRequest { Kind = LobbyRequestKind.UpdateName, PlayerName = accountName });
        }

        /// <summary>游客模式：连上（Hello 完成）就直接进大厅，不进账号流程。</summary>
        private void EnterLobbyAsGuest()
        {
            Close();
            if (GameManager.Instance == null) return;
            GameManager.Instance.GoToStateDeferred(GameManager.GameState.LobbyOnline);
        }

        private void SetHint(string text)
        {
            if (_hintLabel != null) _hintLabel.Text = text ?? "";
            GD.Print("[HomeLoginPanel] " + text);
        }

        // ==================== 诊断：退号全链路（--wp-logout） ====================
        // 玩家报「依然无法退出登录」时，现象有三种且指向完全不同的根因：
        //   ① 点了没反应（点击没进 RequestLogout / 没有会话也连不上）
        //   ② 弹出了登录窗（`IsLoggedIn` 与服务端真实身份不一致）
        //   ③ 提示"退出登录失败：…"（服务端拒绝，最常见是"请先退出房间"）
        // 手动复现只能靠玩家复述，所以给一个无点击入口：打现状 →（未登录先登录）→ 退号 → 打结果。
        // 正常游玩 `_probeStep` 恒为 0，一次整型判断的开销。

        private int _probeStep;
        private double _probeWait;
        private int _probeTicks;
        private string _probeAccount = "";
        private string _probePassword = "";

        /// <summary>【诊断】`--wp-room`：退号前先建个房（复现"服务端认为你还在房间里"）。</summary>
        private bool _probeRoomFirst;

        /// <summary>
        /// 【诊断】`--wp-host/--wp-port`：探针要连的服务端。
        /// 不给就沿用本地偏好里的上次地址 —— 而"上次地址"常常是本机联调用的局域网 IP，
        /// 于是探针会连到不存在的服务、还照样打印"判定：成功"（看着通过其实一条请求都没发出去）。
        /// </summary>
        private string _probeHost = "";
        private int _probePort;

        /// <summary>
        /// 【诊断】这次探针**是否真的登录成功过**。
        /// 没有它，连不上服务端时探针也会打印"判定：成功（已退回游客）"——
        /// 因为它只判"现在是不是登录态"，而"从来没登进去"同样满足这个条件。
        /// </summary>
        private bool _probeEverLoggedIn;

        /// <summary>【诊断】`--wp-logout` 时由 MainMenu 调一次。</summary>
        public void RunLogoutProbe(string account, string password, bool enterRoomFirst = false,
            string host = "", int port = 0)
        {
            _probeAccount = account ?? "";
            _probePassword = password ?? "";
            _probeRoomFirst = enterRoomFirst;
            _probeHost = host ?? "";
            _probePort = port;
            _probeStep = 1;
            _probeWait = 0;
            _probeTicks = 0;
            _probeEverLoggedIn = IsLoggedIn;
            GD.Print("[LogoutProbe] 启动 " + StateLine() + " roomFirst=" + (_probeRoomFirst ? "1" : "0"));
        }

        private void TickProbe(double delta)
        {
            _probeWait += delta;

            if (_probeStep == 1)
            {
                if (_probeWait < 0.6) return;
                _probeWait = 0;
                GD.Print("[LogoutProbe] 点击前 " + StateLine());
                if (IsLoggedIn)
                {
                    GD.Print("[LogoutProbe] 已登录 ⇒ 走「退出登录」分支（不再开窗）");
                    BeginProbeRoomOrLogout();
                }
                else
                {
                    _probeStep = 2;
                    GD.Print("[LogoutProbe] 未登录 ⇒ 先按 --wp-user/--wp-pass 登录，再退");
                    Open();
                    if (!string.IsNullOrEmpty(_probeHost) && _hostInput != null) _hostInput.Text = _probeHost;
                    if (_probePort > 0 && _portInput != null) _portInput.Text = Script.IO.WebSafeText.Int(_probePort);
                    if (_accountInput != null) _accountInput.Text = _probeAccount;
                    if (_passwordInput != null) _passwordInput.Text = _probePassword;
                    OnLoginSubmit();
                }
                return;
            }

            if (_probeStep == 2)
            {
                if (_probeWait < 5.0) return;
                _probeWait = 0;
                if (IsLoggedIn) _probeEverLoggedIn = true;
                GD.Print("[LogoutProbe] 登录等待结束 " + StateLine());
                BeginProbeRoomOrLogout();
                return;
            }

            // 4：建房后等一拍（让服务端把会话记进房间），再点「退出登录」
            if (_probeStep == 4)
            {
                if (_probeWait < 1.2) return;
                _probeWait = 0;
                GD.Print("[LogoutProbe] 房间态就绪，开始点「退出登录」");
                _probeStep = 3;
                RequestLogout();
                return;
            }

            // 3：观察退号结果（每秒一行，最多 6 行）
            if (_probeWait < 1.0) return;
            _probeWait = 0;
            _probeTicks++;
            GD.Print("[LogoutProbe] 观察 " + Script.IO.WebSafeText.Int(_probeTicks) + "/6 " + StateLine()
                + " hint=" + (_hintLabel != null ? _hintLabel.Text : ""));
            if (_probeTicks >= 6)
            {
                _probeStep = 0;
                if (!_probeEverLoggedIn)
                {
                    GD.Print("[LogoutProbe] 判定：无效（本次从未登录成功 —— 检查 --wp-host/--wp-port 与账号密码）");
                    return;
                }
                GD.Print("[LogoutProbe] 判定：" + (IsLoggedIn ? "失败（仍是登录态）" : "成功（已退回游客）"));
            }
        }

        /// <summary>要复现"房间里退号"就先发一条 `CreateRoom`，否则直接退。</summary>
        private void BeginProbeRoomOrLogout()
        {
            if (!_probeRoomFirst)
            {
                _probeStep = 3;
                RequestLogout();
                return;
            }
            var s = OnlineClientContext.Session;
            if (s == null || !s.IsConnected)
            {
                GD.Print("[LogoutProbe] 建房跳过（没有可用会话）");
                _probeStep = 3;
                RequestLogout();
                return;
            }
            string rid = s.Send(new LobbyRequest { Kind = LobbyRequestKind.CreateRoom });
            GD.Print("[LogoutProbe] 已发 CreateRoom req=" + rid + "（模拟玩家建房后直接回首页）");
            _probeStep = 4;
            _probeWait = 0;
        }

        /// <summary>一行状态（纯字符串拼接：不碰任何数字格式化的文化路径，Web 上安全）。</summary>
        private string StateLine()
        {
            var s = OnlineClientContext.Session;
            bool conn = s != null && s.IsConnected;
            bool hello = s != null && s.IsHelloAcked;
            return "loggedIn=" + (IsLoggedIn ? "1" : "0")
                + " bound=" + (Script.IO.OnlineClientPrefs.AccountBound ? "1" : "0")
                + " name=" + (Script.IO.OnlineClientPrefs.LoginName ?? "")
                + " session=" + (s != null ? "1" : "0")
                + " conn=" + (conn ? "1" : "0")
                + " hello=" + (hello ? "1" : "0")
                + " loginBtn=" + (_loginBtn?.Text ?? "")
                + " title=" + (_titleLabel?.Text ?? "");
        }
    }
}
