using Godot;

namespace Script.IO
{
    /// <summary>
    /// 【大厅/房间 UI · 增量 C】**联机客户端本地偏好**（持久化到 `user://online_client.cfg`）：
    ///  · 上次使用的卡组（进入房间时自动选中并提交）；
    ///  · 上次连接的服务端地址/端口/昵称（省得每次重输）。
    ///
    /// 存储位置用 Godot 的 `user://`（每用户独立，不污染工程目录）；文件小、字段少，用 `ConfigFile` 语义最清晰。
    /// 读写都做容错：文件不存在/字段缺失/损坏时一律退回默认值，绝不因偏好损坏挡住联机。
    /// </summary>
    public static class OnlineClientPrefs
    {
        private const string Path = "user://online_client.cfg";
        private const string Section = "online";
        private const string AccountSection = "account";

        /// <summary>上次使用的卡组全路径（`res://Decks/xxx.json`；无记录时为空）。</summary>
        public static string LastDeckPath { get; private set; } = "";
        /// <summary>上次连接的服务端地址。</summary>
        public static string LastHost { get; private set; } = OnlineDefaults.Host;
        /// <summary>上次连接的端口。</summary>
        public static ushort LastPort { get; private set; } = OnlineDefaults.Port;
        /// <summary>上次使用的昵称。</summary>
        public static string LastName { get; private set; } = "玩家";

        /// <summary>
        /// 【账号 · 2026-11-13】**本设备的身份密钥**（首次运行生成，之后固定）。
        ///
        /// 它就是"游客账号"的凭据：服务端只存它的 SHA-256，凭它认出"还是这台设备的那个人"，
        /// 玩家因此不需要注册就能拥有卡组与战绩。绑定登录名+密码后，这个密钥继续有效
        /// （同一台设备免登录），换设备则用登录名+密码。
        ///
        /// 🔴 Web 上它落在 IndexedDB：**清站点数据/换浏览器就没了** —— 那时会变成一个新游客号。
        /// 这正是"想保住卡组就绑个密码"的理由，客户端要在界面上说清楚。
        /// </summary>
        public static string GuestKey { get; private set; } = "";

        /// <summary>【账号】服务端签发的登录令牌（无则空）。服务端重启不影响它（HMAC 无状态令牌）。</summary>
        public static string AuthToken { get; private set; } = "";

        /// <summary>账号是否已绑定（最近一次服务端应答的快照；仅用于界面展示，权威在服务端）。</summary>
        public static bool AccountBound { get; private set; }
        public static bool TrainingOptIn { get; private set; }
        public static string TrainingOwner { get; private set; }
        public static void SetTrainingOptIn(bool value) { EnsureLoaded(); TrainingOptIn = value; Save(); }

        /// <summary>登录名（未绑定为空）。</summary>
        public static string LoginName { get; private set; } = "";

        /// <summary>
        /// 【账号】玩家是否**手动改过**大厅昵称。
        /// 口径："大厅玩家名默认与账号一致，也可以手动改成不一致" —— 所以只有没手动改过的人才跟随账号名。
        /// 这个标志就是"有没有手动改过"的记录点。
        /// </summary>
        public static bool NickEdited { get; private set; }

        private static bool _loaded;

        /// <summary>读取偏好（幂等；首次访问自动加载）。</summary>
        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            var cfg = new ConfigFile();
            if (cfg.Load(Path) != Error.Ok)
            {
                GD.Print("[OnlineClientPrefs] 无本地偏好文件，使用默认值（首次运行属正常）");
                // 【账号】文件不存在也必须立刻有身份密钥，否则每次启动都是新游客号。
                EnsureGuestKey();
                Save();
                return;
            }
            LastDeckPath = cfg.GetValue(Section, "last_deck_path", "").AsString();
            LastHost = cfg.GetValue(Section, "last_host", LastHost).AsString();
            LastPort = (ushort)(int)cfg.GetValue(Section, "last_port", (int)LastPort);
            LastName = cfg.GetValue(Section, "last_nick", LastName).AsString();

            GuestKey = cfg.GetValue(AccountSection, "guest_key", "").AsString();
            AuthToken = cfg.GetValue(AccountSection, "auth_token", "").AsString();
            LoginName = cfg.GetValue(AccountSection, "login_name", "").AsString();
            AccountBound = (bool)cfg.GetValue(AccountSection, "account_bound", false);
            TrainingOptIn = (bool)cfg.GetValue(AccountSection, "training_opt_in", false);
            TrainingOwner = cfg.GetValue(AccountSection, "training_owner", "").AsString();
            NickEdited = (bool)cfg.GetValue(AccountSection, "nick_edited", false);
            EnsureGuestKey();
            // 【账号】口径：大厅玩家名**默认与账号一致**。玩家手动改过就尊重他的选择，不再覆盖。
            if (!NickEdited && !string.IsNullOrEmpty(LoginName)) LastName = LoginName;
            // 【Web 安全】空白判定改用 ASCII 版（Windows 上空实现会经 Unicode 类别表，Web 上不可靠）。
            if (WebSafeText.IsNullOrWhiteSpaceAscii(LastHost)) LastHost = OnlineDefaults.Host;
            if (LastPort == 0) LastPort = OnlineDefaults.Port;

            // 【2026-10-20 迁移】旧版本把默认地址写死成 `127.0.0.1:18950`（本机自测），
            // 而这个偏好文件落在 `user://`（跨版本共用），老用户本地存的就是这对"旧默认值"——
            // 不处理的话它会把新的公共服默认地址整个盖住，表现为"改了代码但界面还是 127.0.0.1"。
            // 因此把「旧默认那一对」视为"用户从未自定义"，直接迁到新默认；其余地址/端口一律原样保留。
            if (string.Equals(LastHost, "127.0.0.1", System.StringComparison.Ordinal) && LastPort == 18950)
            {
                LastHost = OnlineDefaults.Host;
                LastPort = OnlineDefaults.Port;
                GD.Print($"[OnlineClientPrefs] 旧默认地址迁移为 {LastHost}:{LastPort}");
            }

            if (WebSafeText.IsNullOrWhiteSpaceAscii(LastName)) LastName = "玩家";
            GD.Print($"[OnlineClientPrefs] 已载入偏好：卡组={LastDeckPath}，服务端={LastHost}:{LastPort}，昵称={LastName}");
        }

        /// <summary>记录本次使用的卡组并落盘。</summary>
        public static void SaveDeck(string deckPath) { EnsureLoaded(); LastDeckPath = deckPath ?? ""; Save(); }

        /// <summary>记录连接信息（地址/端口/昵称）并落盘。</summary>
        public static void SaveConnection(string host, ushort port, string nick)
        {
            EnsureLoaded();
            LastHost = WebSafeText.IsNullOrWhiteSpaceAscii(host) ? OnlineDefaults.Host : WebSafeText.TrimAscii(host);
            LastPort = port == 0 ? OnlineDefaults.Port : port;
            string trimmed = WebSafeText.IsNullOrWhiteSpaceAscii(nick) ? "玩家" : WebSafeText.TrimAscii(nick);
            // 【账号】昵称与账号名不一致 ⇒ 记录"玩家手动改过"，以后登录新账号也不再覆盖它
            if (!string.IsNullOrEmpty(LoginName) && !string.Equals(trimmed, LoginName, System.StringComparison.Ordinal))
                NickEdited = true;
            LastName = trimmed;
            Save();
        }

        /// <summary>
        /// 【账号】记录服务端给的令牌与账号状态并落盘。
        /// 令牌是**服务端续签**的（每次 Hello 都会换一份新的），所以每次应答都要覆盖写，
        /// 不能只在登录时写一次 —— 否则 180 天后老令牌过期、玩家被迫重登。
        /// </summary>
        public static void SaveAccount(string token, bool bound, string loginName, string trainingOwner = null)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(token)) AuthToken = token;
            if (AccountBound && (!bound || !string.Equals(LoginName, loginName, System.StringComparison.Ordinal))) TrainingOptIn = false;
            AccountBound = bound;
            TrainingOwner = bound ? trainingOwner : null;

            string newLogin = loginName ?? "";
            bool loginChanged = !string.Equals(newLogin, LoginName, System.StringComparison.Ordinal);
            LoginName = newLogin;

            // 口径：大厅玩家名默认与账号一致。只在"玩家没手动改过"且"登录名变了"时自动跟随，
            // 否则会把玩家精心起的名字悄悄改掉。
            if (loginChanged && !NickEdited && !string.IsNullOrEmpty(LoginName)) LastName = LoginName;

            Save();
        }

        /// <summary>清掉令牌（退出登录）。设备密钥保留 —— 那是本机游客身份的凭据。</summary>
        public static void ClearAuthToken()
        {
            EnsureLoaded();
            AuthToken = "";
            AccountBound = false;
            TrainingOptIn = false;
            TrainingOwner = null;
            LoginName = "";
            Save();
        }

        /// <summary>确保设备身份密钥存在（首次运行时生成 32 字节随机）。</summary>
        private static void EnsureGuestKey()
        {
            if (!string.IsNullOrEmpty(GuestKey) && GuestKey.Length >= 16) return;
            // 用 Godot 的 Crypto 而不是 .NET 的 RandomNumberGenerator：
            // 它在浏览器端走 crypto.getRandomValues，是引擎保证可用的路径（.NET 侧在 wasm 上虽也应可用，
            // 但本工程的红线是"能在引擎里做到的事不要赌 BCL 的实现细节"）。
            byte[] bytes = new Crypto().GenerateRandomBytes(32);
            GuestKey = Base64Url(bytes);
            GD.Print($"[OnlineClientPrefs] 已生成设备身份密钥（{WebSafeText.Int(GuestKey.Length)} 字符，仅本机保存）");
        }

        private static string Base64Url(byte[] data)
        {
            string s = System.Convert.ToBase64String(data);
            return s.Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        private static void Save()
        {
            EnsureLoaded();
            // 【联机排查】整段包 try/catch：托管异常会打印出来；原生 abort 则捕不到（靠调用方的 k5/k5b 夹住）。
            GD.Print("[OnlineClientPrefs] s1 即将写盘 " + Path);
            try
            {
                var cfg = new ConfigFile();
                cfg.SetValue(Section, "last_deck_path", LastDeckPath);
                cfg.SetValue(Section, "last_host", LastHost);
                cfg.SetValue(Section, "last_port", (int)LastPort);
                cfg.SetValue(Section, "last_nick", LastName);
                // 【账号】设备密钥必须落盘：丢了就等于换了一台设备（游客号重置，云端卡组看不到）
                cfg.SetValue(AccountSection, "guest_key", GuestKey);
                cfg.SetValue(AccountSection, "auth_token", AuthToken);
                cfg.SetValue(AccountSection, "login_name", LoginName);
                cfg.SetValue(AccountSection, "account_bound", AccountBound);
                cfg.SetValue(AccountSection, "training_opt_in", TrainingOptIn);
                cfg.SetValue(AccountSection, "training_owner", TrainingOwner ?? "");
                cfg.SetValue(AccountSection, "nick_edited", NickEdited);
                var err = cfg.Save(Path);
                if (err != Error.Ok) GD.PrintErr($"[OnlineClientPrefs] 偏好写入失败：{err}");
                else GD.Print($"[OnlineClientPrefs] 偏好已保存：卡组={LastDeckPath}，服务端={LastHost}:{LastPort}，昵称={LastName}");
            }
            catch (System.Exception e)
            {
                GD.PrintErr("[OnlineClientPrefs] 写盘抛托管异常（已忽略）: " + e.GetType().Name + " " + e.Message);
            }
        }
    }
}
