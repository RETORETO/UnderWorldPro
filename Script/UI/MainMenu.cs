using Godot;
using Script.IO;
using Script.Net.Godot;
using Script.UI;
using Script.UI.Online;

public partial class MainMenu : Control
{
    private Button _startButton;
    private Button _deckButton;
    private Button _quitButton;
    private Button _settingsButton;
    private SettingsWindow _settings;
    private Button _onlineButton;   // 【增量 B】联机对战（大厅页）
    private Button _hostButton;     // 【增量 D】建立主机（本进程内嵌服务端 + 自动建房）

    // 【账号 · 2026-11-13】登录入口与身份行（口径：登录相关控件从联机大厅移到首页）
    private Button _accountButton;
    private Label _accountLabel;
    private HomeLoginPanel _loginPanel;

    public override void _Ready()
    {
        // 【建立主机·增量 D】"回到首页 = 关闭本机主机"的唯一收口：
        // 首页既是本流程的唯一入口，也是"不再联机"的终点（覆盖大厅页「返回」、房间页离开后返回、退出前回首页等路径）。
        // 不放进 GameManager，避免 Manager → Net/Godot 的跨层依赖。
        if (LocalHostServer.IsRunning)
        {
            LocalHostServer.StopIfRunning();
            OnlineClientContext.Disconnect();
            GD.Print("【主菜单】返回首页：已关闭本机主机（端口已释放）");
        }

        // 获取按钮引用（通过路径或 @Export 绑定）
        _startButton = GetNode<Button>("ButtonContainer/StartButton");
        _deckButton = GetNode<Button>("ButtonContainer/DeckButton");
        _quitButton = GetNode<Button>("ButtonContainer/QuitButton");
        _settingsButton = GetNode<Button>("ButtonContainer/SettingsButton");
        _settingsButton.Pressed += OpenSettings;
        // 联机入口：场景里可能尚未加该按钮（旧场景），故用 GetNodeOrNull 容错
        _onlineButton = GetNodeOrNull<Button>("ButtonContainer/OnlineButton");
        // 建立主机入口：同样容错（旧场景/未加节点的场合不报错）
        _hostButton = GetNodeOrNull<Button>("ButtonContainer/HostButton");
        // 【账号 · 2026-11-13】登录入口（位置在「退出游戏」上方）
        _accountButton = GetNodeOrNull<Button>("ButtonContainer/AccountButton");
        _accountLabel = GetNodeOrNull<Label>("ButtonContainer/AccountLabel");

        // 绑定按钮点击事件
        _startButton.Pressed += OnStartPressed;
        GetNode<Button>("ButtonContainer/ChallengeButton").Pressed += OpenChallenge;
        _deckButton.Pressed += OnDeckPressed;
        _quitButton.Pressed += OnQuitPressed;
        if (_onlineButton != null) _onlineButton.Pressed += OnOnlinePressed;
        if (_hostButton != null) _hostButton.Pressed += OnHostPressed;
        if (_accountButton != null) _accountButton.Pressed += OnAccountPressed;

        // 同步 GameManager 状态（已是 MainMenu 场景，GoToState 内部会跳过重载）
        if (GameManager.Instance != null)
            GameManager.Instance.GoToState(GameManager.GameState.MainMenu);

        // 【性能排查入口】惰性解析命令行开关（Web 上是 index.html 的 GODOT_CONFIG.args）。
        // 诊断阶段打的 eA/e0~e3/eB 等标记已删除（结论见 Script/IO/WebSafeText.cs 与 DevFlags.cs）。
        WebPerfParams.Ensure();
        WebPerfParams.DumpBanner();

        if (!string.IsNullOrEmpty(WebPerfParams.AutoEnter))
            ScheduleAutoEnter();

        // 【2026-10-19 UI 美化】统一到卡组编辑界面的暗色金主题。
        ApplyTheme();

        // 【账号 · 2026-11-13】登录窗必须最后挂：它要压在标题/按钮之上（`z_index` 已置高）。
        BuildLoginPanel();

        // 【诊断】`--wp-login`：起真窗口截图核对登录窗版式（正常游玩恒为 false）
        if (WebPerfParams.AutoOpenLogin) _loginProbeFramesLeft = 2;
        // 【诊断】`--wp-logout`：无点击复现「退出登录」全链路（正常游玩恒为 false）
        if (WebPerfParams.AutoLogout) _logoutProbeFramesLeft = 2;
    }

    /// <summary>【诊断】`--wp-logout` 的倒计时（按帧，避免依赖未经本工程验证的计时器接口）。</summary>
    private int _logoutProbeFramesLeft = -1;

    /// <summary>【诊断】`--wp-login` 的倒计时（按帧，避免依赖未经本工程验证的计时器接口）。</summary>
    private int _loginProbeFramesLeft = -1;

    /// <summary>
    /// 【账号 · 2026-11-13】首页登录窗。
    ///
    /// 口径（用户）：登录入口放在首页「退出游戏」上方；窗里有服务端地址/端口/账号/密码四个输入框
    /// 与「登录 / 注册」「游客模式」两个按钮；**不需要先点连接服务器** ——
    /// 点登录就自动连服务器并按输入账号登录/注册，点游客模式则直接进服务器。
    ///
    /// 面板本身不碰任何规则判断（连接/登录/退号全在 `HomeLoginPanel` 里），
    /// 首页只负责"按钮文案 + 身份行"这两个展示点。
    /// </summary>
    private void BuildLoginPanel()
    {
        // 🔴 必须先读本地偏好再刷新界面：`AccountBound` / `LoginName` 是 `EnsureLoaded()` 从磁盘填进来的，
        //    顺序反了第一帧就会把"已登录"显示成"游客 + 登录按钮"（实测就是这样：窗里写着"已登录 11111"，
        //    下面那行却写"游客"）。此后身份只跟服务端应答走。
        Script.IO.OnlineClientPrefs.EnsureLoaded();

        _loginPanel = new HomeLoginPanel { Name = "HomeLoginPanel" };
        AddChild(_loginPanel);
        _loginPanel.Changed += OnAccountStateChanged;
        SoloChallenge.Load();
        if (SoloChallenge.Pending) _loginPanel.SyncChallenge();
        _loginPanel.SyncTrainingRecords();
        RefreshAccountUi(null);
    }

    /// <summary>
    /// 账号按钮：**永远打开登录窗**，不做退出动作。
    ///
    /// 口径（2026-11-14 用户修正）：按钮位移 —— 二态的是**登录窗里那颗**主按钮
    /// （未登录「登录 / 注册」→ 已登录「退出登录」）；首页这颗只当入口，
    /// 已登录时显示账号名，点它还是开窗（玩家在那里既能退出也能换账号）。
    ///
    /// 🔴 判据是"服务端最近一次应答的身份"（`OnlineClientPrefs.AccountBound`），
    /// 不是页面自己的一个 bool —— 上一版大厅按钮"永远是退出登录"，根因不在文案而在退号没真退，
    /// 所以这里也不敢自己记状态：文案永远跟着服务端应答走。
    /// </summary>
    private void OnAccountPressed()
    {
        if (_loginPanel == null)
        {
            GD.PrintErr("[Account] 登录窗还没挂上，这次点击被丢弃（按钮与面板的构建顺序出了问题）");
            return;
        }
        // 现场日志：玩家报"退不出去"时，这一行能立刻区分"点了没进这里"和"进了但这儿判成未登录"
        GD.Print("[Account] 点击账号按钮：btn=" + (_accountButton?.Text ?? "")
            + " loggedIn=" + (HomeLoginPanel.IsLoggedIn ? "1" : "0")
            + " bound=" + (Script.IO.OnlineClientPrefs.AccountBound ? "1" : "0")
            + " name=" + (Script.IO.OnlineClientPrefs.LoginName ?? ""));

        _loginPanel.Open();
    }

    /// <summary>
    /// 身份状态变化 → 刷新按钮文案与身份行（`message` 是给玩家看的一句话，可为空）。
    ///
    /// 口径（2026-11-14）：已登录时按钮显示**账号名**（不是「退出登录」）——
    /// 首页这颗按钮是"我是谁 + 进账号设置"的入口，退出动作在窗里那颗主按钮上。
    /// </summary>
    private void OnAccountStateChanged(string message)
    {
        RefreshAccountUi(message);
    }

    private void RefreshAccountUi(string message)
    {
        bool bound = HomeLoginPanel.IsLoggedIn;
        string name = HomeLoginPanel.AccountName;

        if (_accountButton != null) _accountButton.Text = bound ? name : "登录";
        if (_accountLabel != null)
        {
            if (!string.IsNullOrEmpty(message)) _accountLabel.Text = message;
            else _accountLabel.Text = bound ? "已登录（点击可退出或切换账号）" : "游客：卡组只存这台设备";
        }
    }

    private void OpenSettings()
    {
        if (_settings == null)
        {
            _settings = new SettingsWindow { Name = "SettingsWindow", Visible = false };
            AddChild(_settings);
        }
        WindowCenter.PopupCentered(_settings);
    }

    private void ApplyTheme()
    {
        var backdrop = new Control
        {
            Name = "MenuBackdrop",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);
        MoveChild(backdrop, 0);
        BackdropHelper.AttachCoverOver(backdrop, UITheme.Background, "res://Assets/Backdrops/scene_04.jpg");

        var challengeButton = GetNode<Button>("ButtonContainer/ChallengeButton");
        foreach (var button in new[] { _onlineButton, challengeButton, _deckButton, _startButton, _hostButton, _accountButton, _settingsButton, _quitButton })
        {
            if (button == null) continue;
            button.CustomMinimumSize = new Vector2(0f, 58f);
            button.Alignment = HorizontalAlignment.Left;
            button.ClipText = true;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            button.AddThemeFontSizeOverride("font_size", 24);
        }

        UITheme.ApplyFeaturedButton(_onlineButton);
        UITheme.ApplyPrimaryButton(_deckButton, shellFeedback: true);
        foreach (var button in new[] { challengeButton, _startButton, _hostButton, _accountButton, _settingsButton })
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
        UITheme.ApplyDangerButton(_quitButton, shellFeedback: true);

        UITheme.ApplyBody(_accountLabel);
    }

    /// <summary>
    /// 【性能排查】自动进入卡组编辑用的剩余帧数；-1 = 未启用。
    ///
    /// 为什么按帧计数而不是 `GetTree().CreateTimer()`：
    /// 本工程此前**从未调用过** `CreateTimer` / `ToSignal`（那些写法只出现在玩法代码里、
    /// 未必真的执行过），属于"未经验证"的接口。已被验证的是**每个 Node 都会走的基础回调**
    /// （`_Ready`/`_Process`），所以这里只用最基础的机制，避免再引入新的崩点。
    /// </summary>
    private int _autoEnterFramesLeft = -1;

    /// <summary>【诊断】自动进入的目标状态（由 `--wp-auto=` 解析而来）。</summary>
    private GameManager.GameState _autoTargetState = GameManager.GameState.DeckBuilder;

    /// <summary>
    /// 【联机排查·2026-10-13】`--wp-auto=` 的非场景动作：
    ///   · `host`   = 等价于点首页「建立主机」（走 `OnHostPressed`，含起内嵌服务端 + 自动建房）；
    ///   · `online` = 进联机大厅并**自动连接**（地址/端口/昵称来自 `--wp-host/--wp-port/--wp-name`）。
    /// 空串表示走普通的"切到某个场景"路径（见 <see cref="TryParseAutoTarget"/>）。
    /// </summary>
    private string _autoAction = "";

    /// <summary>
    /// 【诊断】把 `--wp-auto=` 的取值映射到 GameState。
    /// 只用 `StringComparison.OrdinalIgnoreCase`（不走 ICU），未知目标返回 false。
    /// 支持任意场景是为了做「换一个场景是否也崩」的决定性对照：
    /// 若连最简单的 Lobby 也在首帧 abort，说明崩点在「场景切换」本身而不是 DeckBuilder 的内容。
    /// </summary>
    private static bool TryParseAutoTarget(string s, out GameManager.GameState st)
    {
        st = GameManager.GameState.DeckBuilder;
        if (string.Equals(s, "deck", System.StringComparison.OrdinalIgnoreCase)
         || string.Equals(s, "deckbuilder", System.StringComparison.OrdinalIgnoreCase)) { st = GameManager.GameState.DeckBuilder; return true; }
        if (string.Equals(s, "lobbyonline", System.StringComparison.OrdinalIgnoreCase)) { st = GameManager.GameState.LobbyOnline; return true; }
        if (string.Equals(s, "roomonline", System.StringComparison.OrdinalIgnoreCase)) { st = GameManager.GameState.RoomOnline; return true; }
        if (string.Equals(s, "mainmenu", System.StringComparison.OrdinalIgnoreCase)) { st = GameManager.GameState.MainMenu; return true; }
        return false;
    }

#if !UWPRO_WEB_RELEASE
    private BotMemoryDiagnostic _botCheck;
    private RadioRun _radioCheck;
#endif
    public override void _Process(double delta)
    {
#if !UWPRO_WEB_RELEASE
        if (_radioCheck != null)
        {
            if (_radioCheck.Tick(this)) _radioCheck = null;
            return;
        }
        if (_botCheck != null)
        {
            if (_botCheck.Tick()) _botCheck = null;
            return;
        }
#endif
        // 【账号 · 2026-11-13】首页同样要驱动大厅会话，理由与组卡器一致：
        //   会话保活 + 心跳，才能让"登录态"跨场景延续到组卡界面（`ClientSession.Poll()` 每帧只能驱动一次，
        //   而大厅页此时已释放）。没有这一行，玩家从大厅返回首页再进组卡器时服务端已按空闲超时断开。
        OnlineClientContext.Session?.Poll();

        // 【诊断】`--wp-login`：等一帧（让 _Ready 里的主题/布局落地）再开窗，供截图核对
        if (_loginProbeFramesLeft >= 0)
        {
            if (_loginProbeFramesLeft-- <= 0)
            {
                _loginProbeFramesLeft = -1;
                _loginPanel?.Open();
                // 诊断：把首页账号区的实际文案打进日志（无头也能核对"登录/退出登录"切没切换）
                GD.Print("[DIAG] accountBtn=" + (_accountButton?.Text ?? "")
                    + " accountLabel=" + (_accountLabel?.Text ?? ""));
            }
        }

        // 【诊断】`--wp-logout`：等一帧让主题/布局落地，再交给登录窗自己跑链路探针
        if (_logoutProbeFramesLeft >= 0)
        {
            if (_logoutProbeFramesLeft-- <= 0)
            {
                _logoutProbeFramesLeft = -1;
                GD.Print("[DIAG] 退号探针启动：accountBtn=" + (_accountButton?.Text ?? ""));
                _loginPanel?.RunLogoutProbe(WebPerfParams.ProbeUser, WebPerfParams.ProbePass, WebPerfParams.ProbeRoom,
                    WebPerfParams.NetHost, WebPerfParams.NetPort);
            }
        }

        if (_autoEnterFramesLeft < 0) return;
        if (_autoEnterFramesLeft-- > 0) return;
        _autoEnterFramesLeft = -1;

        if (!IsInsideTree()) return;                    // 期间场景已切换就放弃
        if (GameManager.Instance == null)
        {
            GD.PrintErr("[WebPerf] 自动进入失败：GameManager 未就绪");
            return;
        }

        // 【联机排查】非场景动作优先：`--wp-auto=host` / `--wp-auto=online`
        if (_autoAction == "host")
        {
            GD.Print("[WebPerf] 自动动作：建立主机（等价于点首页「建立主机」）");
            // `--wp-smoke` 与 `host` 组合：建房后自动「提交卡组 → 准备 → 开始」。
            // 缺这一行时，无头主机永远停在「阶段 Waiting」（房主不点准备、也不点开始），
            // "桌面版建主机 + 另一台客户端加入"这条真机联调路径就没法全自动跑，
            // 只能人工点两次鼠标——而这正是"Web 进对局就卡死"唯一可复现的入口。
            // 未带 `--wp-smoke` 时 SmokeMode 仍为 false，行为与改动前完全一致。
            OnlineClientContext.SmokeMode = WebPerfParams.Smoke;
            OnlineClientContext.SmokeIsHost = true;
            OnHostPressed();
            return;
        }
        if (_autoAction == "online")
        {
            string host = string.IsNullOrEmpty(WebPerfParams.NetHost) ? Script.IO.OnlineDefaults.Host : WebPerfParams.NetHost;
            string name = string.IsNullOrEmpty(WebPerfParams.NetName) ? "玩家" : WebPerfParams.NetName;
            GD.Print($"[WebPerf] 自动动作：联机大厅自动连接 host={host} port={WebPerfParams.NetPort}");
            OnlineClientContext.AutoConnect = true;     // 进大厅页后自动点「连接」
            OnlineClientContext.SmokeMode = WebPerfParams.Smoke;   // 可选：连上后自动建房进房间
            OnlineClientContext.SmokeIsHost = !WebPerfParams.SmokeJoin;   // --wp-join：改为加入首个房间（走「加入」按钮那条路）
            OnlineClientContext.LastHost = host;
            OnlineClientContext.LastPort = (ushort)WebPerfParams.NetPort;
            OnlineClientContext.LastName = name;
            GameManager.Instance.GoToState(GameManager.GameState.LobbyOnline);
            return;
        }

        if (_autoAction == "local")
        {
            GD.Print("[WebPerf] 自动动作：启动本地对局（等价于点首页「单机测试模式」）");
            OnStartPressed();
            return;
        }

        GD.Print("[WebPerf] 自动进入：" + _autoTargetState.ToString());
        if (_autoTargetState == GameManager.GameState.DeckBuilder)
            GameManager.Instance.EditingDeckPath = null; // 载入"上次使用的卡组"，与点「编辑卡组」一致
        GameManager.Instance.GoToState(_autoTargetState);
    }

    /// <summary>
    /// 【诊断】由运行时开关 `--wp-auto=deck` 触发自动进入，省掉无头浏览器里模拟点击的坐标问题。
    /// 这里只做登记，真正的进入在 <see cref="_Process"/> 里按帧倒计时执行。
    ///
    /// 为什么按帧计数而不是 `GetTree().CreateTimer()`：
    /// 本工程此前**从未调用过** `CreateTimer` / `ToSignal`（那些写法只出现在玩法代码里、
    /// 未必真的执行过），属于"未经验证"的接口。已被验证的是**每个 Node 都会走的基础回调**
    /// （`_Ready`/`_Process`），所以这里只用最基础的机制，避免再引入新的崩点。
    /// </summary>
    private void ScheduleAutoEnter()
    {
        // 【为什么不用 ToLowerInvariant】
        // 曾在这里用 `WebPerfParams.AutoEnter.ToLowerInvariant()`，Web 上崩在它上面
        //（会走 .NET 全球化/ICU 路径，见 WebSafeText 的类头说明）。
        // 改用纯序数比较 StringComparison.OrdinalIgnoreCase（不需要 ICU 数据）。
        string target = WebPerfParams.AutoEnter;
#if !UWPRO_WEB_RELEASE
        if (target is "radio90" or "grave32" or "bottom12")
        {
            _radioCheck = new RadioRun();
            return;
        }
        if (target == "botcheck")
        {
            _botCheck = new BotMemoryDiagnostic();
            return;
        }

#endif
        // 【联机排查】非场景动作：与点按钮走**同一个**处理函数，保证实验测的就是真实路径。
        if (string.Equals(target, "host", System.StringComparison.OrdinalIgnoreCase))
        {
            _autoAction = "host";
            int f0 = (int)(WebPerfParams.AutoDelay * 60f);
            _autoEnterFramesLeft = f0 < 1 ? 1 : f0;
            return;
        }
        if (string.Equals(target, "online", System.StringComparison.OrdinalIgnoreCase))
        {
            _autoAction = "online";
            int f1 = (int)(WebPerfParams.AutoDelay * 60f);
            _autoEnterFramesLeft = f1 < 1 ? 1 : f1;
            return;
        }

        // 【单机改造 · 批 3】热座场景（Room / Arena）已删除：`--wp-auto=lobby|room|arena|local`
        // 一律等价于点首页「单机测试模式」→ 启动本地对局（内嵌服务端 + 双客户端）→ 进 OnlineArena。
        // 桌面与 Web 都通过同一本地对局入口。
        //
        // 【人机对战 · 2026-11-05】`--wp-auto=botmatch`：与 local 同一条路，额外把"座位2 由电脑操作"
        // 置位（房间页会自动勾上该框并切到 Bot 卡组）——这是无鼠标环境下验证人机整链的唯一入口。
        //
        // 【双 Bot 观战 · 2026-11-06】`--wp-auto=botvsbot`：**两个座位都交给 Bot**。无鼠标环境下
        // 跑"两个 Bot 自己打完整局"，用来验证 Bot 决策链路（人机模式里玩家自己的点击节奏会掩盖 Bot 行为）。
        if (string.Equals(target, "botvsbot", System.StringComparison.OrdinalIgnoreCase))
        {
            LocalMatchLauncher.AutoBotSeat1 = true;
            LocalMatchLauncher.AutoBotSeat2 = true;
            _autoAction = "local";
            int fb = (int)(WebPerfParams.AutoDelay * 60f);
            _autoEnterFramesLeft = fb < 1 ? 1 : fb;
            return;
        }
        if (string.Equals(target, "botmatch", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target, "botmatchhard", System.StringComparison.OrdinalIgnoreCase))
        {
            LocalMatchLauncher.AutoBotSeat2 = true;
            _autoAction = "local";
            int f3 = (int)(WebPerfParams.AutoDelay * 60f);
            _autoEnterFramesLeft = f3 < 1 ? 1 : f3;
            return;
        }
        if (string.Equals(target, "lobby", System.StringComparison.OrdinalIgnoreCase)
         || string.Equals(target, "room", System.StringComparison.OrdinalIgnoreCase)
         || string.Equals(target, "arena", System.StringComparison.OrdinalIgnoreCase)
         || string.Equals(target, "local", System.StringComparison.OrdinalIgnoreCase))
        {
            _autoAction = "local";
            int f2 = (int)(WebPerfParams.AutoDelay * 60f);
            _autoEnterFramesLeft = f2 < 1 ? 1 : f2;
            return;
        }

        bool ok = TryParseAutoTarget(target, out _autoTargetState);
        if (!ok)
        {
            GD.PrintErr($"[WebPerf] 未知的 auto 目标：{target}（支持 deck/lobby/local/room/arena/lobbyonline/roomonline/mainmenu/host/online）");
            return;
        }

        int frames = (int)(WebPerfParams.AutoDelay * 60f);
        if (frames < 1) frames = 1;
        _autoEnterFramesLeft = frames;
    }

    private void OpenChallenge()
    {
        if (LocalMatchLauncher.IsActive)
        {
            ShowTempMessage("请先结束当前本地对局");
            return;
        }
        SoloChallenge.Load();
        _loginPanel.SyncChallenge();
        var panel = new ChallengePanel();
        panel.Selected += (rival, tier) =>
        {
            if (!rival.CanPlay(tier)) return;
            if (!LocalMatchLauncher.Start(out var error, OnLocalMatchFailed))
            {
                panel.QueueFree();
                ShowTempMessage(error);
                return;
            }
            var local = LocalMatchLauncher.Instance;
            local.Challenge = rival;
            local.Seat1IsBot = false;
            local.Seat2IsBot = true;
            local.Seat2BotDifficulty = (BotDifficulty)tier;
            GameManager.Instance.GoToState(GameManager.GameState.RoomLocal);
        };
        AddChild(panel);
    }

    private void OnStartPressed()
    {
        // 【单机改造 · 批 2】"单机"不再是热座，而是**本地联机**：
        // 本进程起内嵌服务端 + 两条真实客户端会话（座位1=玩家甲、座位2=玩家乙），
        // 规则只在服务端跑一份，战场用 `ArenaOl`（与真实联机同一条代码路径）。
        // 这样 F1/F2 切视角、空格=当前行动权玩家让过才有真实会话可路由（见《单机改造为本地联机.md》）。
        //
        // 【2026-10-29 用户口径】不再"点完直接进战场"：先进**单机房间页**（`LocalRoomOl`），
        // 玩家给 P1/P2 各选一份卡组、点「开始对战」才开打（没有「准备」按钮）。
        GD.Print("点击单机测试模式：启动本地对局（内嵌服务端 + 双客户端会话）→ 进入单机房间页");
        var gm = GameManager.Instance;
        if (gm == null) return;

        if (LocalMatchLauncher.IsActive)
        {
            // 已在本地对局中（例如从战场页退回后再次点击）：
            //   · 已进战场 → 直接回战场；
            //   · 还停在房间页阶段 → 回房间页（**不要**硬跳战场，那会挂上一个没有对局的空战场）。
            var target = LocalMatchLauncher.IsInLocalMatch
                ? GameManager.GameState.OnlineArena
                : GameManager.GameState.RoomLocal;
            GD.Print($"【主菜单】本地对局已在进行，直接进入 {target}");
            gm.GoToState(target);
            return;
        }

        // 【诊断/冒烟】`--wp-auto=local`：进房间页后自动用默认卡组点「开始对战」。
        // 生产（AutoEnter 为空）恒为 false，玩家自己选卡组。
        if (string.Equals(_autoAction, "local", System.StringComparison.Ordinal))
            LocalMatchLauncher.AutoBeginWithDefaultDecks = true;

        if (!LocalMatchLauncher.Start(out var error, OnLocalMatchFailed))
        {
            LocalMatchLauncher.AutoBeginWithDefaultDecks = false;
            GD.PrintErr($"【主菜单】无法开始本地对局：{error}");
            ShowTempMessage($"无法开始本地对局：{error}");
            return;
        }
        gm.GoToState(GameManager.GameState.RoomLocal);
    }

    /// <summary>
    /// 本地对局异步阶段失败（卡组校验、超时、断线）→ 在首页给可见提示，不回退到热座。
    ///
    /// 【为什么先判节点有效性】失败回调**可能在场景已经切走之后**才触发：本地对局启动成功后
    /// 会延迟切到 `OnlineArena`，MainMenu 随即被 `Free`；如果此时启动器才走进 `Fail()`
    ///（例如后端阶段超时），闭包里的 `this` 已是释放对象，`ShowTempMessage` 里的 `AddChild`
    /// 会抛 `ObjectDisposedException: 'MainMenu'`（真机冒烟实测）。这里无效就只留日志，
    /// 因为玩家此时已在战场页，首页提示本来也看不见。
    /// </summary>
    private void OnLocalMatchFailed(string reason)
    {
        if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
        {
            GD.PrintErr($"[主菜单] 本地对局启动失败（首页已销毁，仅记录）：{reason}");
            return;
        }
        ShowTempMessage($"本地对局启动失败：{reason}");
    }

    /// <summary>
    /// 【增量 B】进入联机大厅页（在线专用场景；单机「开始游戏」流程不受影响）。
    ///
    /// 口径（2026-11-14）：**未登录直接拦下**并顺手打开登录窗 —— 联机对战要按账号认人
    /// （断线重连、云端卡组都挂在账号上），游客进来只会得到"换台设备就一无所有"的体验。
    /// 「建立主机」不拦（见 <see cref="OnHostPressed"/>）：那是本机开服务端给朋友连，
    /// 不需要云端账号，拦了反而挡住局域网联机。
    /// </summary>
    private void OnOnlinePressed()
    {
        if (!HomeLoginPanel.IsLoggedIn)
        {
            const string need = "联机对战需要先登录：请登录后再进行联机对战。";
            GD.Print("[MainMenu] 未登录点击「联机对战」→ 拦截，并打开登录窗");
            RefreshAccountUi(need);
            if (_loginPanel != null) _loginPanel.Open(need);
            return;
        }

        GD.Print("【主菜单】进入联机大厅");
        GameManager.Instance.GoToState(GameManager.GameState.LobbyOnline);
    }

    /// <summary>
    /// 【增量 D】建立主机：**本进程内**起内嵌大厅服务端，再让本进程的客户端连自己并**自动创建一个房间**，
    /// 从而"单一程序实例同时承担服务端与客户端"；对手在另一台机器用「联机对战」填本机局域网 IPv4 即可加入（见 D12/D13/D14）。
    /// </summary>
    private void OnHostPressed()
    {
        if (GameManager.Instance == null)
        {
            GD.PrintErr("【主菜单】建立主机失败：GameManager 未就绪");
            return;
        }

        // 防御：确保从"干净的一条连接"开始（正常情况下回首页时已断开）
        if (OnlineClientContext.HasSession) OnlineClientContext.Disconnect();

        if (!LocalHostServer.Start(out var error))
        {
            GD.PrintErr($"【主菜单】建立主机失败：{error}");
            ShowTempMessage($"建立主机失败：{error}");
            return;
        }
        GD.Print("[主菜单] n2 LocalHostServer.Start 成功");

        OnlineClientPrefs.EnsureLoaded();
        OnlineClientContext.HostAutoFlow = true;      // 一次性：进大厅页后自动连接并建房（消费即清零）
        OnlineClientContext.LastHost = "127.0.0.1";   // 本机客户端连自己起的内嵌服务端
        OnlineClientContext.LastPort = LocalHostServer.Port;
        OnlineClientContext.LastName = Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(OnlineClientPrefs.LastName) ? "主机玩家" : OnlineClientPrefs.LastName;
        GD.Print($"【主菜单】已建立主机：端口 {LocalHostServer.Port}；对手可连接 {LocalHostServer.AddressHint(LocalHostServer.Port)}"
            + "（对手在「联机对战」填上面的地址即可；若连不上：Windows 防火墙需放行该 TCP 端口入站）");
        GameManager.Instance.GoToState(GameManager.GameState.LobbyOnline);
    }

    private void OnDeckPressed()
    {
        GD.Print("【主菜单】进入卡组编辑");
        GameManager.Instance.EditingDeckPath = null; // 进编辑页即载入"上次使用的卡组"（与房间页同一口径）
        GameManager.Instance.GoToState(GameManager.GameState.DeckBuilder);
    }

    private void OnQuitPressed()
    {
        GD.Print("退出游戏");
        GameSfx.QuitFromMenu(GetTree());
    }

    // 临时提示方法（可用于未完成功能）
    private void ShowTempMessage(string message)
    {
        // 简单实现：创建一个 Label 显示几秒后消失
        var label = new Label
        {
            Text = message,
            Position = new Vector2(100, 100),
            Size = new Vector2(300, 50)
        };
        AddChild(label);
        // 使用 Timer 自动移除
        var timer = new Timer();
        timer.WaitTime = 2.0f;
        timer.OneShot = true;
        timer.Timeout += () =>
        {
            label.QueueFree();
            timer.QueueFree();
        };
        AddChild(timer);
        timer.Start();
    }
}
