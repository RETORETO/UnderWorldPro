using Godot;

/// <summary>
/// Web 性能/诊断参数 —— 从 `index.html` 的 `GODOT_CONFIG.args` 读运行时开关。
///
/// 【为什么做成运行时开关】
/// 改一次开关不用重新导出（导出一次约 1~2 分钟，浏览器实跑约 1 分钟）。
/// 解析只在最早的自加载（<see cref="WebFontFallback"/>）与 <see cref="MainMenu"/> 里各调一次
/// （`Ensure()` 幂等），之后只读。
///
/// 【2026-10-12 更正】本类曾把 `OS.GetCmdlineArgs()` 判为"Web 上会 abort"并被清空成纯常量。
/// 逐句埋点后已证实**该调用完全正常**（实测打印 "项数=0"、Parse 跑完）；
/// 当时真正的崩点是 `String.StartsWith(string)` 与**负整数/浮点格式化**触发的 .NET 全球化路径
/// （见 <see cref="Script.IO.WebSafeText"/> 的类头说明）。所以本类恢复读运行时开关。
///
/// 【安全兜底】解析全部包在 try/catch 里，任何异常都退化为编译期默认值（<see cref="DevFlags"/>），
/// 因此引擎接口若变化，最多只是"开关不生效"，不会影响游戏本身。
/// </summary>
public static class WebPerfParams
{
#if GODOT_WEB
    // 自定义 Godot 导出模板直接加载程序集，未应用 runtimeconfig.json 的全球化设置。
    // 必须早于首次托管文本/数字操作，在模块加载时设置，不能等场景 _Ready。
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void InitializeWebCulture()
        => System.AppContext.SetSwitch("System.Globalization.Invariant", true);
#endif

#if GODOT_WEB
    // 4.7.2 定制模板直接启动 .NET 9，绕过 dotnet.runtime.js 的终结器线程初始化。
    // 只在该组合的主线程、托管运行时已就绪后调用一次。普通浏览器托管和旧模板自行管理。
    private static void StartWebFinalizers()
    {
        if (System.Environment.Version.Major != 9) return;
        try
        {
            using var version = Godot.Engine.GetVersionInfo();
            if (version["major"].AsInt32() != 4 || version["minor"].AsInt32() != 7 ||
                version["patch"].AsInt32() != 2) return;
            using var result = Godot.JavaScriptBridge.Eval("""
                (() => {
                    const runtime = typeof engine !== "undefined" && engine.rtenv;
                    if (!runtime || runtime.__dotnet_runtime || runtime.uwFinalizersStarted ||
                        typeof runtime._mono_wasm_init_finalizer_thread !== "function") return false;
                    runtime.uwFinalizersStarted = true;
                    runtime._mono_wasm_init_finalizer_thread();
                    return true;
                })()
                """, true);
            WebDiagnostics.Mark("runtime.finalizers", result.AsBool() ? "started" : "skipped");
        }
        catch (System.Exception e)
        {
            Godot.GD.PushWarning($"Web 终结器初始化失败 {e.GetType().Name}");
        }
    }
#endif
    private static bool _parsed;
    private static string[] _args = System.Array.Empty<string>();

    // —— 编译期默认值（DevFlags）：没有命令行开关时用它们 ——
    private static bool _enabled = DevFlags.VerbosePerf;
    private static bool _frameProbe = DevFlags.FrameProbe;
    private static bool _skipTextures;
    private static bool _forceSync;
    private static bool _progressiveTextures = true;
    private static bool _noWordWrap;
    private static bool _skipPoolCards;
    private static int _pageSizeOverride = -1;
    private static string _autoEnter = DevFlags.AutoEnterDeck ? "deck" : "";
    /// <summary>自动进入前的等待秒数（单位：秒，默认 1.2s = 72 帧）。</summary>
    private static float _autoDelay = 1.2f;
    /// <summary>【联机排查】在 Web 上也照常调用 ENet（复现"点联机即卡死"的旧路径，对照用）。</summary>
    private static bool _netRaw;
    /// <summary>【联机】桌面端也强制用 WebSocket 传输（默认桌面走 ENet）。</summary>
    private static bool _webSocket;
    /// <summary>【联机排查】连上大厅后自动走一遍"建房 → 进房间"（等价于原有 `--smoke` 冒烟模式）。</summary>
    private static bool _smoke;
    /// <summary>【联机排查】冒烟时**加入**首个房间而不是自己建房（`--wp-join`）。</summary>
    private static bool _smokeJoin;
    /// <summary>`--wp-loop=N`：单机自动连开 N 局（默认 0=关闭）。</summary>
    private static int _localLoopRounds;
    /// <summary>【联机排查】`--wp-auto=online` 时要连的服务端地址/端口/昵称。</summary>
    private static string _netHost = "127.0.0.1";
    private static int _netPort = 18950;
    private static string _netName = "";
    /// <summary>【卡池检索·2026-10-17】`--wp-index=off`：禁用 card_index.json，强制走旧的编号子串过滤（A/B 对照）。</summary>
    private static bool _indexDisabled;
    /// <summary>【卡池检索·2026-10-17】`--wp-filter=on`：进卡组编辑时自动展开「高级筛选」面板（量布局用）。</summary>
    private static bool _autoExpandFilter;
    /// <summary>
    /// 【诊断·2026-11-12】`--wp-covert`：进对局后**自动**走一遍「点派遣暗藏 → 拖手牌到己方争夺区」。
    ///
    /// 为什么必须有无点击入口：派遣暗藏只能靠"拖拽"触发，无头浏览器 + CDP 点不出精确拖拽；
    /// 而"Web 版派遣暗藏就卡死"这条报障恰恰只在浏览器里复现（桌面同局正常）⇒
    /// 没有自动动作就只能等玩家手动复现，拿不到现场日志。
    /// 走的仍是生产路径：`ToggleMask` + `OnLocalHandCardDragEnded`（不自己拼 `SendPlayIntent`）。
    /// </summary>
    private static bool _covertProbe;
    /// <summary>
    /// 【诊断·2026-11-12】`--wp-badgehover`：进对局后**自动摆出**「结附于秘社的附属 + 指示物」
    /// 并依次走一遍生产悬浮路径（秘社整卡浮层 / 附属区角标展开面板 / 几何轮询）。
    ///
    /// 为什么需要：用户实测「Web 版在有结附于秘社的附属上放了指示物后，查看秘社 hover 区域立刻卡死」，
    /// 而"拖拽 + 精确悬停"在无头浏览器里做不出来；桌面同局只报引擎 ERROR、不 abort ⇒
    /// 必须让客户端自己按生产入口走一遍，才能把 wasm 的最后一条打印抓到盘上。
    /// 默认关闭，正常游玩零开销（一次静态布尔判断）。
    /// </summary>
    private static bool _badgeHoverProbe;
    /// <summary>
    /// 【诊断·2026-11-13】`--wp-deckload`：进组卡器后**自动展开"卡组库"面板**。
    ///
    /// 为什么需要：这份面板按来源分区（云端 / 本地 / 内置）+ 角标，属于"只能看不能算"的版式，
    /// 无头跑测试证明不了有没有挤爆、胶囊会不会被裁。有了这个开关，
    /// `--wp-auto=deck --wp-deckload` 就能起真窗口截图，不必用鼠标点那个 ▾。
    /// 默认关闭，正常游玩零开销。
    /// </summary>
    private static bool _autoOpenDeckLoad;
    /// <summary>
    /// 【诊断·2026-11-13】`--wp-login`：首页 `_Ready` 后**自动打开登录窗**。
    ///
    /// 为什么需要：登录窗是"只能看不能算"的版式（四个输入框 + 两个按钮 + 提示行），
    /// 无头测试证明不了会不会挤爆。有了它就能起真窗口截图核对，不必用鼠标点首页的「登录」。
    /// 默认关闭，正常游玩零开销。
    /// </summary>
    private static bool _autoOpenLogin;
    /// <summary>
    /// 【诊断·2026-11-14】`--wp-logout`：首页启动后**自动走一遍退出登录全链路**（无点击复现）。
    ///
    /// 为什么需要：玩家报「依然无法退出登录」，而退号是"点击 → 连接 → Hello → Logout → 应答 →
    /// 清本地态"五段式，任何一段断掉表现都一样（按钮没变）。没有自动入口就只能靠玩家复述，
    /// 而"点了没反应 / 按钮又变回来 / 弹了登录窗"三种现象指向完全不同的根因。
    /// 配合 `--wp-user=` / `--wp-pass=` 先在未登录时自动登录，再退。
    /// 默认关闭，正常游玩零开销。
    /// </summary>
    private static bool _autoLogout;
    /// <summary>【诊断】`--wp-user=` / `--wp-pass=`：给 `--wp-logout` 探针用的账号密码。</summary>
    private static string _probeUser = "", _probePass = "";
    /// <summary>【诊断】`--wp-room`：退号探针**先建个房间**再退（复现"服务端以为你还在房间里"）。</summary>
    private static bool _probeRoom;
    /// <summary>
    /// 【诊断·2026-11-12】`--wp-smokewait=<秒>`：冒烟模式在战场停留多久才自动认输（默认 8 秒）。
    ///
    /// 为什么需要可调：`--wp-smoke` 进战场 8 秒就认输，而"派遣暗藏卡死"要等那张背面卡
    /// 真的走到对手视角 / 对抗步骤才可能显形 —— 8 秒连一个完整回合都跑不完，等于测不到。
    /// 只在冒烟链路上生效，正常游玩不读它。
    /// </summary>
    private static float _smokeWaitSeconds = 8f;

    /// <summary>
    /// 【必须在任何读取之前调用一次】解析 index.html 的 GODOT_CONFIG.args。
    /// 目前在最早上树的自加载里调一次（避免更早的阶段读引擎接口），MainMenu 里再调一次（幂等）。
    /// </summary>
    public static void Ensure()
    {
        if (_parsed) return;
        _parsed = true;
#if GODOT_WEB
        StartWebFinalizers();
#endif

        try
        {
            string[] a = OS.GetCmdlineArgs();
            if (a != null) { _args = a; Parse(); }
        }
        catch (System.Exception e)
        {
            // 退化为编译期默认值即可，不影响游戏
            GD.PrintErr("[WebPerf] 读取命令行开关失败（已退化为编译期默认值）: " + e.Message);
        }
    }

    private static void Parse()
    {
        foreach (string raw in _args)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            // 【必须用序数比较】单参数 StartsWith 在 Web 上会 abort（见 WebSafeText）。
            if (!raw.StartsWith("--wp-", System.StringComparison.Ordinal)) continue;

            string s = raw.Substring(5);            // 去掉 "--wp-"
            string key = s, val = "";
            int eq = s.IndexOf('=');
            if (eq >= 0) { key = s.Substring(0, eq); val = s.Substring(eq + 1); }

            switch (Script.IO.WebSafeText.ToLowerAscii(key))
            {
                case "perf":     _enabled = true; break;
                case "noperf":   _enabled = false; break;
                case "probe":    _frameProbe = true; break;
#if GODOT_WEB
                case "runtimecheck": CheckWebRuntime(); break;
#endif
                case "noprobe":  _frameProbe = false; break;
                case "notex":    _skipTextures = true; break;   // E2：完全不加载卡图
                case "sync":     _forceSync = true; break;      // 回到旧的同步加载路径
                case "prog":     _progressiveTextures = true; break;
                case "nowrap":   _noWordWrap = true; break;     // 禁用智能换行
                case "nocards":  _skipPoolCards = true; break;  // 连卡牌面板都不建
                case "pagesize": _pageSizeOverride = ParseInt(val, -1); break;
                case "delayms":  _autoDelay = ParseInt(val, 1200) / 1000f; break;  // 自动进入的延迟（毫秒）
#if !UWPRO_WEB_RELEASE
                case "endurance":
                    Endurance = true;
                    EnduranceRounds = System.Math.Max(0, ParseInt(val, 0));
                    break;
                case "frameaudit": FrameAudit = true; break;
                case "drawgroups": DrawGroups = true; break;
#endif
                case "snapshotperf": SnapshotPerf = true; break;
                case "botprofile": BotProfile = val; break;
                case "auto":     _autoEnter = val; break;       // 目标场景：deck/lobby/room/host/online
                // —— 联机排查（2026-10-13）——
                case "netraw":   _netRaw = true; break;         // Web 上也照常调 ENet（复现旧崩溃）
                case "ws":       _webSocket = true; break;      // 桌面也用 WebSocket 传输
                case "smoke":    _smoke = true; break;          // 连上大厅后自动建房进房间
                case "join":     _smokeJoin = true; break;      // 冒烟时改为「加入首个房间」（=点「加入」按钮）
                case "loop":     _localLoopRounds = ParseInt(val, 0); break;   // 单机自动连开 N 局（重开局崩溃回归）
                case "host":     _netHost = val; break;         // 连接目标地址
                case "port":     _netPort = ParseInt(val, 18950); break;
                case "name":     _netName = val; break;
                // —— 卡池结构化检索（2026-10-17）——
                case "index":    _indexDisabled = string.Equals(val, "off", System.StringComparison.OrdinalIgnoreCase); break;
                case "filter":   _autoExpandFilter = string.Equals(val, "on", System.StringComparison.OrdinalIgnoreCase); break;
                case "covert":   _covertProbe = true; break;   // 诊断：自动派遣暗藏一次（见字段注释）
                case "badgehover": _badgeHoverProbe = true; break;  // 诊断：自动摆结附+指示物并 hover 秘社
                case "deckload": _autoOpenDeckLoad = true; break;   // 诊断：进组卡器就展开"卡组库"面板（截图用）
                case "login": _autoOpenLogin = true; break;         // 诊断：首页自动打开登录窗（截图用）
                case "logout": _autoLogout = true; break;           // 诊断：首页自动走一遍退出登录全链路
                case "user": _probeUser = val; break;               // 诊断：退号探针用的账号
                case "pass": _probePass = val; break;               // 诊断：退号探针用的密码
                case "room": _probeRoom = true; break;              // 诊断：退号探针先建房（复现房间态）
                case "smokewait": _smokeWaitSeconds = ParseInt(val, 8); break;   // 冒烟停留秒数
                default:
                    GD.PushWarning("[WebPerf] 未知开关，已忽略: " + raw);
                    break;
            }
        }
    }

#if GODOT_WEB
    // 仅供导出包冒烟测试。故意使用曾使 WASM 中止的 API，数值在运行时生成，防止常量折叠。
    private static void CheckWebRuntime()
    {
        GD.Print("[WebRuntime] begin");
        int n = -1 - (int)(Time.GetTicksMsec() % 100);
        string expected = Script.IO.WebSafeText.Int(n);
        string text = "命令X" + expected;
        bool ok = int.TryParse(expected, out int parsed) && parsed == n
            && $"{n}" == expected && (n - 0.5f).ToString("F2") == expected + ".50"
            && text.StartsWith("命令") && text.Equals(text.ToLower(), System.StringComparison.OrdinalIgnoreCase);
        GD.Print("[WebRuntime] culture " + (ok ? "PASS" : "FAIL"));
        var ids = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        for (int i = 0; i < 128; ++i)
        {
            string uid = Script.Data.Effects.StackEffectInstance.NewTriggerUid();
            ok &= uid.Length == 32 && ids.Add(uid);
        }
        if (ok) GD.Print("[WebRuntime] PASS");
        else GD.PrintErr("[WebRuntime] FAIL");
    }
#endif

    private static int ParseInt(string s, int def)
    {
        // 纯手工解析，避免任何全球化/格式解析路径
        if (string.IsNullOrEmpty(s)) return def;
        int v = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '0' || c > '9') return def;
            v = v * 10 + (c - '0');
        }
        return v;
    }

    // ================= 对外只读属性 =================
    /// <summary>是否输出 [PERF] 计时日志。</summary>
    public static bool Enabled => _enabled;
    /// <summary>是否启用首帧探针。⚠️ 见 <see cref="DevFlags.FrameProbe"/> 的警告。</summary>
    public static bool FrameProbe => _frameProbe;
    /// <summary>每页渲染多少张（-1 = 用代码里的默认值）。</summary>
    public static int PageSizeOverride => _pageSizeOverride;
    /// <summary>E2：完全不加载纹理，用来量"摘掉纹理后还剩多少耗时"。</summary>
    public static bool SkipTextures => _skipTextures;
    /// <summary>是否分帧渐进填图（默认 true）。</summary>
    public static bool ProgressiveTextures => _progressiveTextures;
    /// <summary>强制同步加载（对照用）。</summary>
    public static bool ForceSync => _forceSync;
    /// <summary>用 Arbitrary（按字符换行）替代 WordSmart（按词智能换行）。</summary>
    public static bool NoWordWrap => _noWordWrap;
    /// <summary>连卡牌面板都不创建。</summary>
    public static bool SkipPoolCards => _skipPoolCards;
    /// <summary>自动进入的目标场景名（"deck"/"lobby"/…；空 = 不自动进入）。</summary>
    public static string AutoEnter => _autoEnter;
    public static string BotProfile { get; private set; }
#if !UWPRO_WEB_RELEASE
    public static bool Endurance { get; private set; }
    public static int EnduranceRounds { get; private set; }
    public static bool FrameAudit { get; private set; }
    public static bool DrawGroups { get; private set; }
#endif
    public static bool SnapshotPerf { get; private set; }
    /// <summary>自动进入前的等待秒数（默认 1.2s；`--wp-delayms=N` 可改）。</summary>
    public static float AutoDelay => _autoDelay;
    /// <summary>Web 上也照常调用 ENet（`--wp-netraw`；仅用于复现旧崩溃做对照）。</summary>
    public static bool NetRaw => _netRaw;
    /// <summary>桌面端也强制用 WebSocket 传输（`--wp-ws`）；Web 端恒为 true（不受此开关影响）。</summary>
    public static bool WebSocket => _webSocket;
    /// <summary>连上大厅后自动建房进房间（`--wp-smoke`；仅用于无点击实测）。</summary>
    public static bool Smoke => _smoke;
    /// <summary>【联机排查】冒烟时加入首个房间（`--wp-join`），而不是自己建房。</summary>
    public static bool SmokeJoin => _smokeJoin;
    /// <summary>`--wp-auto=online` 的目标地址 / 端口 / 昵称。</summary>
    public static string NetHost => _netHost;
    public static int NetPort => _netPort;
    public static string NetName => _netName;
    /// <summary>
    /// 【单机重开局回归】`--wp-loop=N`：本地对局自动连开 N 局，每局进战场后自动投降。
    /// 用途：在**真实生产入口 + 图形渲染**下走一遍"开局→投降→回主菜单→再开局"，
    /// 复现/回归 `gchandle.is_released()` 闪退（见 `Script/IO/RefCountedFinalizerGuard.cs`）。
    /// 0 = 关闭（正常游玩恒为 0）。
    /// </summary>
    public static int LocalLoopRounds => _localLoopRounds;
    /// <summary>`--wp-index=off`：禁用卡池检索索引，强制走旧编号过滤（用于 A/B 证明索引未引入回归）。</summary>
    public static bool IndexDisabled => _indexDisabled;
    /// <summary>`--wp-filter=on`：进卡组编辑时自动展开高级筛选面板（用于量"展开后卡池可视高度"）。</summary>
    public static bool AutoExpandFilter => _autoExpandFilter;
    /// <summary>【诊断】`--wp-badgehover`：自动摆结附+指示物并 hover 秘社（无点击复现 Web 卡死用）。</summary>
    public static bool BadgeHoverProbe => _badgeHoverProbe;
    /// <summary>【诊断】进组卡器后自动展开"卡组库"面板（`--wp-deckload`，仅供截图/版式核对）。</summary>
    public static bool AutoOpenDeckLoad => _autoOpenDeckLoad;
    /// <summary>【诊断】首页自动打开登录窗（`--wp-login`，仅供截图/版式核对）。</summary>
    public static bool AutoOpenLogin => _autoOpenLogin;
    /// <summary>【诊断】首页自动走一遍退出登录全链路（`--wp-logout`，无点击复现"退不出去"）。</summary>
    public static bool AutoLogout => _autoLogout;
    /// <summary>【诊断】`--wp-user=` / `--wp-pass=`：退号探针用的账号密码。</summary>
    public static string ProbeUser => _probeUser ?? "";
    public static string ProbePass => _probePass ?? "";
    /// <summary>【诊断】`--wp-room`：退号探针先建房（复现"服务端以为还在房间"）。</summary>
    public static bool ProbeRoom => _probeRoom;
    /// <summary>【诊断】`--wp-covert`：自动走一遍派遣暗藏（无点击复现 Web 卡死用）。</summary>
    public static bool CovertProbe => _covertProbe;
    /// <summary>【诊断】`--wp-smokewait=<秒>`：冒烟模式在战场停留多久才认输（默认 8）。</summary>
    public static float SmokeWaitSeconds => _smokeWaitSeconds;
    /// <summary>已解析到的命令行项数（诊断用）。</summary>
    public static int ArgCount => _args.Length;
    /// <summary>已解析（诊断用）。</summary>
    public static bool Ok => _parsed;

    /// <summary>
    /// 把生效的开关打一行出来，便于对照日志。
    ///
    /// 【2026-10-12 定版写法】逐 token 二分已把当时的崩点钉死在「**格式化负整数**」上
    /// （正数 1200 正常、负数 -1 立刻 Aborted）。
    /// 所以这里所有数字一律走 <see cref="Script.IO.WebSafeText.Int"/>，永远不碰 NumberFormatInfo；
    /// 布尔也不做插值，直接三目成 "1"/"0"，把「值 -> 字符串」的所有可能文化路径全部掐掉。
    /// </summary>
    public static void DumpBanner()
    {
        GD.Print("[WebPerf] 开关 enabled=" + (_enabled ? "1" : "0")
               + " probe=" + (_frameProbe ? "1" : "0")
               + " auto='" + (_autoEnter ?? "") + "'"
               + " delayms=" + Script.IO.WebSafeText.Int((int)(_autoDelay * 1000f))
               + " notex=" + (_skipTextures ? "1" : "0")
               + " nowrap=" + (_noWordWrap ? "1" : "0")
               + " nocards=" + (_skipPoolCards ? "1" : "0")
               + " sync=" + (_forceSync ? "1" : "0")
               + " prog=" + (_progressiveTextures ? "1" : "0")
               + " pagesize=" + Script.IO.WebSafeText.Int(_pageSizeOverride)
               + " netraw=" + (_netRaw ? "1" : "0")
               + " ws=" + (_webSocket ? "1" : "0")
               + " smoke=" + (_smoke ? "1" : "0")
               + " join=" + (_smokeJoin ? "1" : "0")
               + " loop=" + Script.IO.WebSafeText.Int(_localLoopRounds)
               + " index=" + (_indexDisabled ? "off" : "on")
               + " filter=" + (_autoExpandFilter ? "on" : "off")
               + " argc=" + Script.IO.WebSafeText.Int(_args.Length));
    }

    public static void Log(string msg) { if (_enabled) GD.Print("[PERF] " + msg); }
    public static void Summary(string msg) { if (_enabled) GD.Print("[PERF] " + msg); }
}
