using System;
using System.Collections.Generic;
using System.IO;
using Script.Net.Account;
using Script.Net.Lobby;

namespace Script.Tests
{
    /// <summary>
    /// 【账号 · A9】账号 / 登录 / 云端卡组的回归契约。
    ///
    /// 这套契约守的是三件"玩家会直接踩到"的事，而不是实现细节：
    ///  1. **游客即开即玩**：第一次进来就有账号，第二次进来还是同一个（设备密钥不能每次都变）；
    ///  2. **绑定之后能带走**：有了登录名+密码，换设备/换浏览器能登回来，卡组还在；
    ///  3. **反复重启不丢**：存储层重建（= 服务端重启）后，账号索引、卡组、令牌全部照旧可用。
    ///
    /// 另外钉死两条"看起来像小事、出事就很难查"的：
    ///  4. 登录失败**不区分**"没这个账号"与"密码错"（否则登录接口可以被用来枚举账号）；
    ///  5. 写盘失败必须把失败**报出来**（回 `StorageUnavailable`），不许假装保存成功 —— W-3 的教训。
    /// </summary>
    public class AccountTests : TestRunner
    {
        // ==================== 工具 ====================

        private static long Now() => 1700000000L;   // 固定时间：令牌有效期断言不受真实时钟影响

        private static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "uwpro_acc_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (Exception) { }
        }

        /// <summary>造一套"服务端"（文件存储，模拟真实落盘）。</summary>
        private static (AccountService Svc, FileAccountStore Store, AuthTokenService Tokens, string Dir) NewServer(string dir = null)
        {
            dir ??= NewTempDir();
            var store = new FileAccountStore(dir);
            var tokens = AuthTokenService.LoadOrCreate(Path.Combine(dir, "token.key"));
            var svc = new AccountService(store, tokens);
            return (svc, store, tokens, dir);
        }

        private const string GuestA = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string GuestB = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

        // ==================== 1. 游客身份 ====================

        public void Test挑战进度按对手合并并在重启后保留()
        {
            var (svc, _, _, dir) = NewServer();
            var bus = new Script.Net.LocalMatchTransport();
            var host = new ServerHost(bus, new ServerConfig(), null, accounts: svc);
            try
            {
                host.Start();
                var client = bus.CreateClient();
                LobbyResponse reply = null;
                client.OnSessionMessage((_, message) =>
                {
                    if (Script.Net.NetEnvelope.UnwrapType(message) == Script.Net.NetEnvelope.Types.LobbyResponse)
                        reply = LobbySerializer.DeserializeResponse(Script.Net.NetEnvelope.UnwrapPayload(message));
                });
                client.Start();
                int seq = 0;
                LobbyResponse Request(LobbyRequest req)
                {
                    reply = null;
                    req.RequestId = (++seq).ToString();
                    client.SendToServer(Script.Net.NetEnvelope.Wrap(Script.Net.NetEnvelope.Types.LobbyRequest,
                        LobbySerializer.Serialize(req)));
                    host.Poll();
                    client.Poll();
                    Assert.IsNotNull(reply);
                    return reply;
                }
                var hello = Request(new LobbyRequest { Kind = LobbyRequestKind.Hello, GuestKey = GuestA,
                    ProtocolVersion = LobbyProtocol.ProtocolVersion, PlayerName = "小明" });
                string owner = hello.Account.AccountId;
                const string bell = "red-black-bell", white = "white-anglican";
                var first = Request(new LobbyRequest { Kind = LobbyRequestKind.SyncChallenge,
                    ChallengeOwner = owner, ChallengeWins = new() { [bell] = 2 } });
                Assert.IsTrue(first.Ok);
                Assert.AreEqual(1, first.Account.ChallengeWins.Count);
                var other = Request(new LobbyRequest { Kind = LobbyRequestKind.SyncChallenge,
                    ChallengeOwner = "other", ChallengeWins = new() { [bell] = 3 } });
                Assert.IsFalse(other.Ok);
                var merged = Request(new LobbyRequest { Kind = LobbyRequestKind.SyncChallenge,
                    ChallengeOwner = owner, ChallengeWins = new() { [bell] = 1, [white] = 1, ["unknown"] = 2 } });
                Assert.IsTrue(merged.Ok);
                var wins = new FileAccountStore(dir).Load(owner).ChallengeWins;
                Assert.AreEqual(2, wins.Count);
                Assert.AreEqual(2, wins[bell]);
                Assert.AreEqual(1, wins[white]);
            }
            finally { host.Stop(); Cleanup(dir); }
        }

        public void Test同一会话云端保存回执和删除均以磁盘为准()
        {
            var (svc, _, _, dir) = NewServer();
            var bus = new Script.Net.LocalMatchTransport();
            var host = new ServerHost(bus, new ServerConfig(), null, accounts: svc);
            try
            {
                host.Start();
                using var session = Script.Net.Godot.ClientSession.ConnectLocal(bus, "decktest");
                LobbyResponse last = null;
                session.OnLobbyResponse += reply => last = reply;
                void Pump() { host.Poll(); session.Poll(); }
                session.Poll();
                Pump();
                Assert.IsTrue(session.IsHelloAcked);
                var id = session.MySessionId;
                session.Send(new LobbyRequest { Kind = LobbyRequestKind.Login,
                    AccountName = "decktest", Password = "test-only-123" });
                Pump();
                Assert.IsTrue(last.Ok);
                var owner = last.Account.AccountId;
                const string name = "保存删除验证", json = "{\"cards\":[]}";
                LobbyResponse Save(string deckName)
                {
                    LobbyResponse result = null;
                    var tree = (Godot.SceneTree)Godot.Engine.GetMainLoop();
                    Script.Net.Godot.CloudDeckSync.SendSave(session, deckName, json,
                        tree.CreateTimer(12), reply => result = reply);
                    Assert.IsNull(result, "提交时不能提前报成功");
                    Pump();
                    Assert.IsNotNull(result);
                    return result;
                }
                Assert.IsTrue(Save(name).Ok);
                Assert.AreEqual(json, new FileAccountStore(dir).Load(owner).FindDeck(name).Json);
                Assert.IsFalse(Save("").Ok, "服务端拒绝须传回客户端");
                Assert.IsTrue(session.IsConnected && session.IsHelloAcked);
                Assert.AreEqual(id, session.MySessionId);
                session.Send(new LobbyRequest { Kind = LobbyRequestKind.DeleteDeck, DeckName = name });
                Pump();
                Assert.IsTrue(last.Ok);
                Assert.IsNull(new FileAccountStore(dir).Load(owner).FindDeck(name));
                Assert.IsTrue(session.IsConnected && session.IsHelloAcked);
                Assert.AreEqual(id, session.MySessionId);
            }
            finally { host.Stop(); Cleanup(dir); }
        }

        public void Test首次进来自动建游客账号且落盘()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "小明", Now(), out string token, out bool persisted);

                Assert.IsTrue(rec != null, "首次 Hello 必须拿到账号");
                Assert.IsTrue(persisted, "必须真的落盘（persisted=true），否则重启后这个游客号就没了");
                Assert.IsTrue(rec.IsGuest, "没有密码的账号必须是游客");
                Assert.IsFalse(rec.HasPassword, "游客不该有密码");
                Assert.IsTrue(rec.AccountId.StartsWith("a-", StringComparison.Ordinal), "账号 id 前缀应为 a-，实际：" + rec.AccountId);
                Assert.IsTrue(!string.IsNullOrEmpty(token), "必须签发令牌");
                Assert.AreEqual(1, store.Count, "应只有一个账号");
                Assert.IsTrue(File.Exists(Path.Combine(dir, "accounts", rec.AccountId + ".json")),
                    "账号文件必须存在：" + rec.AccountId + ".json");
            }
            finally { Cleanup(dir); }
        }

        public void Test同一设备密钥再进来还是同一个账号()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                var first = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                var second = svc.ResolveOnHello(null, GuestA, "小明改名了", Now(), out _, out _);

                Assert.AreEqual(first.AccountId, second.AccountId, "同一设备密钥必须对应同一个账号（否则每次进来都是新号）");
                Assert.AreEqual(1, store.Count, "不得因为重复 Hello 而多建账号");
                Assert.AreEqual("小明改名了", second.NickName, "昵称应更新为最新一次");
            }
            finally { Cleanup(dir); }
        }

        public void Test不同设备密钥是不同的游客()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                var a = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                var b = svc.ResolveOnHello(null, GuestB, "B", Now(), out _, out _);
                Assert.AreNotEqual(a.AccountId, b.AccountId, "两个设备必须是两个账号");
                Assert.AreEqual(2, store.Count, "应有两个账号");
            }
            finally { Cleanup(dir); }
        }

        public void Test没有凭据也能进但在内存里()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                // 旧客户端（不带 GuestKey/令牌）：必须还能用，但这是临时身份
                var rec = svc.ResolveOnHello(null, null, "旧客户端", Now(), out _, out bool persisted);
                Assert.IsTrue(rec != null, "旧客户端也必须能进（向后兼容）");
                Assert.IsFalse(persisted, "无凭据时不应落盘（临时身份）");
            }
            finally { Cleanup(dir); }
        }

        public void Test令牌优先于设备密钥()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var bound = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                Assert.IsTrue(svc.Bind(bound, "xiaoming", "pass123456", Now()).Ok, "绑定应成功");
                var again = svc.Bind(bound, "x", "y", Now());   // 已绑定后再绑：必须被拒
                Assert.IsFalse(again.Ok, "已绑定的账号再次绑定必须被拒绝（换号请走登录）");

                // 换一台设备（GuestB），但带着令牌
                var relogin = svc.ResolveOnHello(svc.Login("xiaoming", "pass123456", Now()).Token, GuestB, "小明", Now(), out _, out _);
                Assert.AreEqual(bound.AccountId, relogin.AccountId, "有有效令牌时必须认令牌里的账号，不能被设备密钥带跑");
            }
            finally { Cleanup(dir); }
        }

        // ==================== 2. 绑定 / 登录 ====================

        public void Test绑定后可用登录名密码登录回来()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                var bind = svc.Bind(guest, "XiaoMing", "pass123456", Now());

                Assert.IsTrue(bind.Ok, "绑定应成功，实际：" + bind.Text);
                Assert.IsTrue(bind.Record.HasPassword, "绑定后应有密码");
                Assert.IsFalse(bind.Record.IsGuest, "绑定后不再是游客");
                Assert.IsTrue(!string.IsNullOrEmpty(bind.Token), "绑定后应签发新令牌");

                var login = svc.Login("xiaoming", "pass123456", Now());
                Assert.IsTrue(login.Ok, "大小写不同的登录名也应能登进来（ASCII 折叠），实际：" + login.Text);
                Assert.AreEqual(guest.AccountId, login.Record.AccountId, "登录必须回到同一个账号");
            }
            finally { Cleanup(dir); }
        }

        public void Test登录名重复必须被拒绝()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var a = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                var b = svc.ResolveOnHello(null, GuestB, "B", Now(), out _, out _);
                Assert.IsTrue(svc.Bind(a, "sameName", "pass123456", Now()).Ok, "第一个绑定应成功");

                var dup = svc.Bind(b, "SAMENAME", "pass123456", Now());
                Assert.IsFalse(dup.Ok, "重复登录名必须失败");
                Assert.AreEqual(LobbyErrorCode.LoginNameTaken, dup.Code, "错误码应为 LoginNameTaken，实际：" + dup.Code);
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 【口径 2026-11-13】登录即注册 ⇒ "账号不存在"不再是失败路径。
        /// 但**密码错**必须失败，而且不能因为密码错就偷偷建一个同名新号把原账号顶掉。
        /// </summary>
        public void Test密码错只报错不建号()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                var a = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                svc.Bind(a, "someone", "pass123456", Now());
                string originalId = a.AccountId;

                var wrongPwd = svc.Login("someone", "wrongpass", Now());

                Assert.IsFalse(wrongPwd.Ok, "密码错必须失败");
                Assert.AreEqual(LobbyErrorCode.AuthFailed, wrongPwd.Code, "错误码应为 AuthFailed，实际：" + wrongPwd.Code);
                Assert.AreEqual(1, store.Count, "密码错不得创建任何新账号");
                Assert.AreEqual(originalId, store.FindByLoginName("someone"), "原账号必须原样保留");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 【口径 2026-11-13】**登录即注册**：库里没有这个登录名时，直接按玩家输入的名字+密码建号，
        /// 不需要任何独立的注册步骤。
        /// </summary>
        public void Test登录即注册_库里没有就直接建号()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "游客", Now(), out _, out _);

                var r = svc.Login("新玩家小明", "pass123456", Now(), guest);

                Assert.IsTrue(r.Ok, "库中没有该登录名时必须直接注册成功，实际：" + r.Text);
                Assert.AreEqual("新玩家小明", r.Record.LoginName, "登录名应写成玩家输入的那个");
                Assert.IsTrue(r.Record.HasPassword, "注册后必须有密码");
                Assert.IsFalse(r.Record.IsGuest, "注册后不再是游客");
                Assert.AreEqual(1, store.Count, "应只有 1 个账号（原地升级游客号，不另建）");
                Assert.AreEqual(guest.AccountId, r.Record.AccountId, "应原地升级当前游客号，而不是新建一个孤立账号");

                // 再用同样的凭据登录一次（这次走"已存在"路径）
                var again = svc.Login("新玩家小明", "pass123456", Now());
                Assert.IsTrue(again.Ok, "注册后必须能正常登录");
                Assert.AreEqual(r.Record.AccountId, again.Record.AccountId, "两次必须是同一个账号");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 玩家先以游客玩了几局、存了卡组，再起名注册 —— 那些卡组必须跟过来。
        /// 这条是"登录即注册"最容易出错的地方：不小心就会建一个空账号，玩家以为自己的卡组没了。
        /// </summary>
        public void Test登录即注册时游客卡组会跟过来()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "游客", Now(), out _, out _);
                svc.UpsertDeck(guest, "游客时存的", "{\"keep\":1}", Now(), out _, out _);

                var r = svc.Login("后来起名的", "pass123456", Now(), guest);

                Assert.IsTrue(r.Ok, "注册应成功，实际：" + r.Text);
                var deck = svc.GetDeck(r.Record, "游客时存的");
                Assert.IsTrue(deck != null, "游客期间存的卡组必须跟着进正式账号");
                Assert.AreEqual("{\"keep\":1}", deck.Json, "卡组内容必须逐字一致");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 换设备用登录名登进已有账号时，当前设备的游客号也要并进去（两边卡组都保住，同名以账号那份为准）。
        /// </summary>
        public void Test换设备登录会合并两边卡组()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var deviceA = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                var reg = svc.Login("跨设备", "pass123456", Now(), deviceA);
                svc.UpsertDeck(reg.Record, "A 的卡组", "{\"from\":\"A\"}", Now(), out _, out _);

                var deviceB = svc.ResolveOnHello(null, GuestB, "B", Now(), out _, out _);
                svc.UpsertDeck(deviceB, "B 的卡组", "{\"from\":\"B\"}", Now(), out _, out _);

                var login = svc.Login("跨设备", "pass123456", Now(), deviceB);
                Assert.IsTrue(login.Ok, "登录应成功，实际：" + login.Text);

                Assert.IsTrue(svc.GetDeck(login.Record, "A 的卡组") != null, "原账号的卡组必须还在");
                Assert.IsTrue(svc.GetDeck(login.Record, "B 的卡组") != null, "新设备的卡组必须被合并进来");

                // 合并后旧游客号应作废：设备密钥要转到正式账号上，否则下次 Hello 又认回那个空号
                Assert.AreEqual(login.Record.AccountId, svc.Store.FindByGuestKeyHash(AccountService.HashGuestKey(GuestB)),
                    "设备密钥应已转到正式账号上，不再指向那个游客号");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>口径：账号/密码**不限定字符或文字**（中文、空格、标点、emoji 都行）。</summary>
        public void Test账号密码允许任意文字()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "游客", Now(), out _, out _);
                const string fancyName = "小明 的号/一";
                const string fancyPwd = "密码 with 空格!@#";

                var r = svc.Login(fancyName, fancyPwd, Now(), guest);
                Assert.IsTrue(r.Ok, "含中文/空格/斜杠的账号名应被接受，实际：" + r.Text);

                var again = svc.Login(fancyName, fancyPwd, Now());
                Assert.IsTrue(again.Ok, "同样的凭据必须能登回来");
                Assert.AreEqual(r.Record.AccountId, again.Record.AccountId);
            }
            finally { Cleanup(dir); }
        }

        /// <summary>口径：大厅玩家名**默认等于账号名**（玩家之后仍可用 UpdateName 改）。</summary>
        public void Test登录后昵称默认为账号名()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "随手起的", Now(), out _, out _);
                var r = svc.Login("正式名字", "pass123456", Now(), guest);

                Assert.IsTrue(r.Ok, "登录应成功");
                Assert.AreEqual("正式名字", r.Record.NickName, "登录后昵称应默认等于账号名");
            }
            finally { Cleanup(dir); }
        }

        public void Test连续失败会被锁定()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var a = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                svc.Bind(a, "target", "pass123456", Now());

                // 注意用"长度合法但不对"的密码：太短的密码会被 ValidatePassword 直接挡下（本地就能判），
                // 不计入失败次数 —— 那是刻意的，别把它当暴力破解来锁。
                for (int i = 0; i < svc.MaxLoginFailures; i++) svc.Login("target", "wrongpassword", Now());
                var locked = svc.Login("target", "pass123456", Now());   // 密码对也不行

                Assert.IsFalse(locked.Ok, "锁定期内即使密码正确也应拒绝");
                Assert.AreEqual(LobbyErrorCode.TooManyAttempts, locked.Code, "错误码应为 TooManyAttempts，实际：" + locked.Code);

                var later = svc.Login("target", "pass123456", Now() + svc.LoginLockSeconds + 1);
                Assert.IsTrue(later.Ok, "锁定到期后应能正常登录");
            }
            finally { Cleanup(dir); }
        }

        public void Test密码太短必须被拒绝()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var a = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                var r = svc.Bind(a, "shortpwd", "12345", Now());
                Assert.IsFalse(r.Ok, "5 位密码应被拒绝");
                Assert.AreEqual(LobbyErrorCode.PasswordInvalid, r.Code, "错误码应为 PasswordInvalid");
            }
            finally { Cleanup(dir); }
        }

        // -------------------- 退出登录（2026-11-13 报障修正）--------------------

        /// <summary>
        /// 【退出登录】退号必须**真的退回游客**：把本设备的免登录凭据从账号上摘掉。
        ///
        /// 线上报障的现象是"无论是否登录，按钮永远显示「退出登录」"。根因有两层，缺一不可，
        /// 本用例把两层都钉住：
        ///   ① 服务端只按设备密钥重新解析 ⇒ 查回的正是刚退出的那个账号
        ///      （"登录即注册"走原地升级，`GuestKeyHash` 一直留在档案上）；
        ///   ② 存储层索引当时"只加不摘" ⇒ 即使档案里的 `GuestKeyHash` 已清空，
        ///      `FindByGuestKeyHash` 仍指向旧账号（重启重建索引才恢复正常，所以表现为"时好时坏"）。
        /// </summary>
        public void Test退出登录必须真的退回游客()
        {
            var (svc, store, _, dir) = NewServer();
            try
            {
                // 游客 → 用这个游客号原地注册成正式账号（这就是"登录即注册"在设备上发生的事）
                var guest = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                var login = svc.Login("小明", "password1", Now(), guest);
                Assert.IsTrue(login.Ok, "前置：登录即注册应成功");
                Assert.IsTrue(login.Record.HasPassword, "前置：已是正式账号");

                // 前置：设备密钥此刻**直接对应正式账号**（免登录），这正是"退不掉"的来源
                var beforeLogout = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                Assert.AreEqual(login.Record.AccountId, beforeLogout.AccountId,
                    "前置：绑过的设备应当凭设备密钥直接回到该账号");

                var after = svc.Logout(beforeLogout, GuestA, "小明", Now(),
                    out string token, out bool persisted, out var code, out var text);
                Assert.IsTrue(after != null, $"退出登录应成功（{code}：{text}）");
                Assert.IsFalse(after.HasPassword, "退出后必须是游客身份（没有密码）");
                Assert.IsTrue(after.IsGuest, "退出后必须是游客账号");
                Assert.AreNotEqual(login.Record.AccountId, after.AccountId,
                    "退出后不能还是那个账号 —— 这就是「退了还是登录态」的根因");
                Assert.IsTrue(persisted, "退出后的游客号必须落盘");
                Assert.IsFalse(string.IsNullOrEmpty(token), "必须签发新令牌");

                // 重启一次：索引重建后仍然必须是游客（第 ② 层就在这一步露馅）
                var store2 = new FileAccountStore(dir);
                var svc2 = new AccountService(store2, AuthTokenService.LoadOrCreate(Path.Combine(dir, "token.key")));
                var again = svc2.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                Assert.AreEqual(after.AccountId, again.AccountId, "重启后本设备仍是同一个游客号");
                Assert.IsFalse(again.HasPassword, "重启后不能又变回正式账号");

                // 退号 ≠ 删号：正式账号与它的云端卡组必须还在
                var formal = store2.Load(login.Record.AccountId);
                Assert.IsTrue(formal != null && formal.HasPassword, "正式账号本身不能因为退号被删");
                Assert.IsFalse(string.IsNullOrEmpty(formal.LoginName), "正式账号的登录名必须保留（还能再登回来）");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 【退出登录】只摘**自己那一份**凭据：设备密钥为空 / 对不上时，绝不能顺手把别人的免登录也摘了。
        /// </summary>
        public void Test退出登录不会误摘别的凭据()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var guest = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                var login = svc.Login("小明", "password1", Now(), guest);
                Assert.IsTrue(login.Ok, "前置：注册应成功");

                // 空设备密钥：不能当成"本设备"，也就不能摘
                var rec1 = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                var r1 = svc.Logout(rec1, "", "小明", Now(), out _, out _, out _, out _);
                Assert.IsTrue(r1 != null, "空设备密钥时退号仍应给出一个身份");

                var stillBound = svc.ResolveOnHello(null, GuestA, "小明", Now(), out _, out _);
                Assert.AreEqual(login.Record.AccountId, stillBound.AccountId,
                    "设备密钥对不上时不得摘掉该账号的免登录凭据（下一个人还要用）");
            }
            finally { Cleanup(dir); }
        }

        /// <summary>
        /// 【运维 · 2026-11-14】管理员在服务运行期间删掉档案后，**同一个登录名必须还能重新注册**。
        ///
        /// 索引只存在内存里（启动时扫目录重建），删文件不会通知进程：`FindByLoginName` 仍返回旧 id，
        /// `Load` 又取不到 ⇒ 这个名字从此既登不上（"登录名或密码不正确"）也注册不了（被"已存在"挡下）。
        /// 清理线上测试号时正好踩到：`e2eprobe01` 删档后无法再次注册。
        /// </summary>
        public void Test被外部删除的账号名应可重新注册()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var first = svc.Login("reborn01", "password1", Now());
                Assert.IsTrue(first.Ok, "前置：首次注册应成功");
                string id1 = first.Record.AccountId;

                // 模拟管理员在服务运行期间删档：进程内存里的索引仍指着 id1
                string file = Path.Combine(dir, "accounts", id1 + ".json");
                Assert.IsTrue(File.Exists(file), "档案文件应位于 accounts/ 下");
                File.Delete(file);

                var again = svc.Login("reborn01", "password2", Now() + 5);
                Assert.IsTrue(again.Ok,
                    "档案被外部删除后，同一个登录名必须能按新账号注册（实际：" + again.Code + " " + again.Text + "）");
                Assert.AreNotEqual(id1, again.Record.AccountId, "应是一个新账号，不能复用已删除的 id");

                // 再登一次：确认索引现在指向新号（陈的那条必须已经被摘掉）
                var back = svc.Login("reborn01", "password2", Now() + 10);
                Assert.IsTrue(back.Ok, "新注册的账号应能正常登录");
                Assert.AreEqual(again.Record.AccountId, back.Record.AccountId, "登录应命中新账号");
            }
            finally { Cleanup(dir); }
        }

        // ==================== 3. 云端卡组 ====================
        public void Test卡组保存后可列出与取回()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                string json = "{\"deckName\":\"主卡组\",\"cards\":[],\"councils\":[]}";

                Assert.IsTrue(svc.UpsertDeck(rec, "我的第一副", json, Now(), out var code, out var text),
                    "保存应成功，实际：" + code + " " + text);

                var list = svc.ListDecks(rec);
                Assert.AreEqual(1, list.Count, "应列出 1 份卡组");
                Assert.AreEqual("我的第一副", list[0].Name, "名字应一致");

                var loaded = svc.GetDeck(rec, "我的第一副");
                Assert.IsTrue(loaded != null, "应能按名字取回");
                Assert.AreEqual(json, loaded.Json, "内容必须逐字一致");
                Assert.IsTrue(loaded.SizeBytes > 0, "应记录内容大小");
            }
            finally { Cleanup(dir); }
        }

        public void Test同名保存是覆盖不是新增()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                svc.UpsertDeck(rec, "同名字", "{\"v\":1}", Now(), out _, out _);
                svc.UpsertDeck(rec, "同名字", "{\"v\":2}", Now() + 10, out _, out _);

                Assert.AreEqual(1, rec.Decks.Count, "同名保存不得新增第二份");
                Assert.AreEqual("{\"v\":2}", svc.GetDeck(rec, "同名字").Json, "内容应被覆盖成最新");
            }
            finally { Cleanup(dir); }
        }

        public void Test卡组数量有上限()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                svc.MaxDecks = 3;
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                for (int i = 0; i < 3; i++) svc.UpsertDeck(rec, "d" + i, "{}", Now(), out _, out _);

                bool ok = svc.UpsertDeck(rec, "d3", "{}", Now(), out var code, out _);
                Assert.IsFalse(ok, "超过上限必须失败");
                Assert.AreEqual(LobbyErrorCode.DeckQuotaExceeded, code, "错误码应为 DeckQuotaExceeded，实际：" + code);
            }
            finally { Cleanup(dir); }
        }

        public void Test卡组名非法必须被拒绝()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                Assert.IsFalse(svc.UpsertDeck(rec, "a/b", "{}", Now(), out var c1, out _), "含斜杠的卡组名应被拒绝");
                Assert.AreEqual(LobbyErrorCode.DeckNameInvalid, c1, "错误码应为 DeckNameInvalid");
                Assert.IsFalse(svc.UpsertDeck(rec, "", "{}", Now(), out var c2, out _), "空名应被拒绝");
                Assert.AreEqual(LobbyErrorCode.DeckNameInvalid, c2);
            }
            finally { Cleanup(dir); }
        }

        public void Test写盘失败必须报错而不是假装成功()
        {
            var mem = new InMemoryAccountStore();
            var svc = new AccountService(mem, new AuthTokenService(new byte[32]));
            var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);

            mem.FailNextSave = true;
            bool ok = svc.UpsertDeck(rec, "会失败", "{}", Now(), out var code, out var text);
            Assert.IsFalse(ok, "存储写失败时 UpsertDeck 必须返回 false");
            Assert.AreEqual(LobbyErrorCode.StorageUnavailable, code, "错误码应为 StorageUnavailable");
            Assert.IsTrue(!string.IsNullOrEmpty(text), "必须带可展示给玩家的文案");
        }

        public void Test删除卡组()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                svc.UpsertDeck(rec, "要删的", "{}", Now(), out _, out _);
                Assert.IsTrue(svc.DeleteDeck(rec, "要删的", Now()), "删除应成功");
                Assert.AreEqual(0, rec.Decks.Count, "删完应为空");
                Assert.IsFalse(svc.DeleteDeck(rec, "不存在", Now()), "删不存在的应返回 false");
            }
            finally { Cleanup(dir); }
        }

        public void Test云端删除后重连不会重新上传本地副本()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                Assert.IsTrue(svc.UpsertDeck(rec, "删掉", "{\"removed\":true}", Now(), out _, out _));
                Assert.IsTrue(svc.UpsertDeck(rec, "保留", "{\"keep\":true}", Now(), out _, out _));
                Assert.IsTrue(svc.DeleteDeck(rec, "删掉", Now(), out var code));
                Assert.AreEqual(LobbyErrorCode.None, code);
                var (fresh, store, _, _) = NewServer(dir);
                rec = store.Load(rec.AccountId);
                Assert.IsTrue(fresh.SyncDecks(rec, new List<StoredDeck>
                {
                    new StoredDeck { Name = "删掉", Json = "{\"removed\":true}" }
                }, Now(), out var decks, out int added, out _, out _, out _));
                Assert.AreEqual(0, added);
                Assert.AreEqual(1, decks.Count);
                Assert.AreEqual("保留", decks[0].Name);
                Assert.IsTrue(fresh.UpsertDeck(rec, "删掉", "{\"explicit\":true}", Now(), out _, out _));
                Assert.IsNotNull(fresh.GetDeck(rec, "删掉"), "手动保存仍可恢复同名云端卡组");
            }
            finally { Cleanup(dir); }
        }

        public void Test删除改名的云端卡组不会换后缀复活()
        {
            var (svc, _, _, dir) = NewServer();
            try
            {
                var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                Assert.IsTrue(svc.UpsertDeck(rec, "卡组", "{\"first\":true}", Now(), out _, out _));
                var copy = new List<StoredDeck> { new StoredDeck { Name = "卡组", Json = "{\"second\":true}" } };
                Assert.IsTrue(svc.SyncDecks(rec, copy, Now(), out _, out int added, out _, out _, out _));
                Assert.AreEqual(1, added);
                Assert.IsTrue(svc.DeleteDeck(rec, "卡组 (2)", Now()));
                Assert.IsTrue(svc.SyncDecks(rec, copy, Now(), out var decks, out added, out _, out _, out _));
                Assert.AreEqual(0, added);
                Assert.AreEqual(1, decks.Count);
                Assert.AreEqual("卡组", decks[0].Name);
            }
            finally { Cleanup(dir); }
        }

        public void Test云端卡组删除写盘失败保留原卡组()
        {
            var mem = new InMemoryAccountStore();
            var svc = new AccountService(mem, new AuthTokenService(new byte[32]));
            var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
            Assert.IsTrue(svc.UpsertDeck(rec, "保留", "{}", Now(), out _, out _));

            mem.FailNextSave = true;
            Assert.IsFalse(svc.DeleteDeck(rec, "保留", Now(), out var code));
            Assert.AreEqual(LobbyErrorCode.StorageUnavailable, code);
            Assert.IsNotNull(svc.GetDeck(rec, "保留"));
            Assert.IsFalse(rec.DeletedDecks.ContainsKey("保留"));
        }

        // ==================== 4. 重启不丢（这才是部署时的真问题）====================

        public void Test重启后账号索引与卡组都还在()
        {
            string dir = NewTempDir();
            try
            {
                string accountId;
                {
                    var (svc, _, _, _) = NewServer(dir);
                    var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);
                    svc.Bind(rec, "restartcase", "pass123456", Now());
                    svc.UpsertDeck(rec, "重启前存的", "{\"keep\":true}", Now(), out _, out _);
                    accountId = rec.AccountId;
                }

                // 模拟进程重启：全新一套对象，只共用磁盘目录
                var (svc2, store2, tokens2, _) = NewServer(dir);
                Assert.AreEqual(1, store2.Count, "重启后应扫到 1 个账号（索引靠扫目录重建）");
                Assert.AreEqual(accountId, store2.FindByLoginName("restartcase"), "登录名索引必须能从文件重建");
                Assert.AreEqual(accountId, store2.FindByGuestKeyHash(AccountService.HashGuestKey(GuestA)),
                    "设备密钥索引必须能从文件重建");

                var login = svc2.Login("restartcase", "pass123456", Now());
                Assert.IsTrue(login.Ok, "重启后必须能正常登录");

                var deck = svc2.GetDeck(login.Record, "重启前存的");
                Assert.IsTrue(deck != null, "重启后云端卡组必须还在");
                Assert.AreEqual("{\"keep\":true}", deck.Json, "卡组内容必须逐字一致");

                // 令牌也应跨重启有效（HMAC 密钥存盘）
                Assert.IsTrue(tokens2.TryValidate(login.Token, Now(), out string id), "重启后令牌必须仍然有效（否则每次部署全员掉登录）");
                Assert.AreEqual(accountId, id, "令牌解出的账号应一致");
            }
            finally { Cleanup(dir); }
        }

        public void Test令牌密钥文件只生成一次()
        {
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, "token.key");
                var t1 = AuthTokenService.LoadOrCreate(path);
                var before = File.ReadAllBytes(path);

                var t2 = AuthTokenService.LoadOrCreate(path);
                var after = File.ReadAllBytes(path);

                Assert.AreEqual(before.Length, after.Length, "密钥文件长度不应变化（说明没有重新生成）");
                for (int i = 0; i < before.Length; i++)
                    Assert.AreEqual(before[i], after[i], "密钥必须沿用磁盘上那一份，第 " + i + " 字节不同");

                // 两份实例签出的令牌应互相认
                string token = t1.Issue("a-1234567890ab", Now());
                Assert.IsTrue(t2.TryValidate(token, Now(), out string id), "同一密钥文件的另一份实例必须认得这个令牌");
                Assert.AreEqual("a-1234567890ab", id);
            }
            finally { Cleanup(dir); }
        }

        public void Test令牌过期与篡改都失效()
        {
            var tokens = new AuthTokenService(new byte[32]);
            string token = tokens.Issue("a-abcdefabcdef", Now());
            Assert.IsTrue(tokens.TryValidate(token, Now(), out _), "有效期内的令牌应通过");
            Assert.IsFalse(tokens.TryValidate(token, Now() + AuthTokenService.DefaultTtlSeconds + 1, out _), "过期后必须失效");

            // 改一个字符（篡改 payload 或签名）
            char[] chars = token.ToCharArray();
            chars[chars.Length - 2] = chars[chars.Length - 2] == 'A' ? 'B' : 'A';
            string tampered = new string(chars);
            Assert.IsFalse(tokens.TryValidate(tampered, Now(), out _), "被篡改的令牌必须失效");

            Assert.IsFalse(tokens.TryValidate("garbage", Now(), out _), "垃圾字符串必须返回 false 而不是抛异常");
            Assert.IsFalse(tokens.TryValidate(null, Now(), out _), "null 必须返回 false");
        }

        // ==================== 5. 批量同步（登录后自动同步）====================

        /// <summary>完全一致的卡组再同步一次不得产生副本 —— 否则每次登录云端都会翻一倍。</summary>
        public void Test同步_完全一致不重复()
        {
            var mem = new InMemoryAccountStore();
            var svc = new AccountService(mem, new AuthTokenService(new byte[32]));
            var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);

            var incoming = new List<StoredDeck> { new StoredDeck { Name = "甲", Json = "{\"a\":1}" } };
            svc.SyncDecks(rec, incoming, Now(), out _, out int added1, out _, out _, out _);
            svc.SyncDecks(rec, incoming, Now(), out _, out int added2, out _, out _, out _);

            Assert.AreEqual(1, added1, "第一次应新增 1 份");
            Assert.AreEqual(0, added2, "内容完全一致时不得重复新增");
            Assert.AreEqual(1, rec.Decks.Count, "云端应仍只有 1 份");
        }

        /// <summary>同名但内容不同 ⇒ 服务端自动改名（`名字 (2)`），两份都保住。</summary>
        public void Test同步_同名不同内容自动改名()
        {
            var mem = new InMemoryAccountStore();
            var svc = new AccountService(mem, new AuthTokenService(new byte[32]));
            var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);

            svc.SyncDecks(rec, new List<StoredDeck> { new StoredDeck { Name = "甲", Json = "{\"a\":1}" } },
                Now(), out _, out _, out _, out _, out _);

            svc.SyncDecks(rec, new List<StoredDeck> { new StoredDeck { Name = "甲", Json = "{\"a\":2}" } },
                Now(), out _, out int added, out int renamed, out _, out _);

            Assert.AreEqual(1, added, "内容不同应作为新的一份加入");
            Assert.AreEqual(1, renamed, "应记一笔「自动改名」");
            Assert.AreEqual(2, rec.Decks.Count, "两份都要保住");
            Assert.IsTrue(rec.FindDeck("甲 (2)") != null, "应被改名为「甲 (2)」");
            Assert.AreEqual("{\"a\":1}", rec.FindDeck("甲").Json, "原有的那份不能被覆盖");
        }

        /// <summary>
        /// 候选名上已经存着一模一样的内容 ⇒ 直接用那一份，不再新建。
        /// 场景：换设备同一份卡组同步两次，第二台设备不该在云端多出一份 `甲 (2)`。
        /// </summary>
        public void Test同步_改名候选已存在同内容时不重复()
        {
            var mem = new InMemoryAccountStore();
            var svc = new AccountService(mem, new AuthTokenService(new byte[32]));
            var rec = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);

            svc.SyncDecks(rec, new List<StoredDeck>
            {
                new StoredDeck { Name = "甲", Json = "{\"a\":1}" },
                new StoredDeck { Name = "甲 (2)", Json = "{\"a\":2}" },
            }, Now(), out _, out _, out _, out _, out _);

            int before = rec.Decks.Count;
            svc.SyncDecks(rec, new List<StoredDeck> { new StoredDeck { Name = "甲", Json = "{\"a\":2}" } },
                Now(), out _, out int added, out _, out _, out _);

            Assert.AreEqual(0, added, "「甲 (2)」已经有同样内容，不该再建「甲 (3)」");
            Assert.AreEqual(before, rec.Decks.Count, "云端份数不应变化");
        }

        /// <summary>
        /// 【卡组来源与去重】用户口径：
        ///  · 本地与云端「名字+内容都相同」⇒ 只显示云端那份；
        ///  · 名字相同但内容不同 ⇒ 两份都显示；
        ///  · 显示文本要带来源。
        /// </summary>
        public void Test清单合并云端与本地并按来源去重()
        {
            const string dup = "__ts_dup_deck__";
            const string diff = "__ts_diff_deck__";
            string localDup = Script.IO.DeckCatalog.UserDeckDir + "/" + dup + ".json";
            string cloudDup = Script.IO.DeckCatalog.CloudDeckDir + "/" + dup + ".json";
            string localDiff = Script.IO.DeckCatalog.UserDeckDir + "/" + diff + ".json";
            string cloudDiff = Script.IO.DeckCatalog.CloudDeckDir + "/" + diff + ".json";
            var created = new[] { localDup, cloudDup, localDiff, cloudDiff };

            try
            {
                Script.IO.DeckCatalog.EnsureUserDeckDir();
                Script.IO.DeckCatalog.EnsureCloudDeckDir();
                WriteText(localDup, "{\"v\":1}");
                WriteText(cloudDup, "{\"v\":1}");    // 与本地完全一致
                WriteText(localDiff, "{\"v\":1}");
                WriteText(cloudDiff, "{\"v\":2}");   // 同名不同内容

                var list = Script.IO.DeckCatalog.ListDeckPaths();

                Assert.IsTrue(list.Contains(cloudDup), "云端那份必须显示");
                Assert.IsFalse(list.Contains(localDup), "与云端完全一致的本地那份必须隐去（只显示云端）");
                Assert.IsTrue(list.Contains(cloudDiff), "同名不同内容的云端那份要显示");
                Assert.IsTrue(list.Contains(localDiff), "同名不同内容的本地那份也要显示");

                Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Cloud, Script.IO.DeckCatalog.SourceOf(cloudDup), "来源应为云端");
                Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Local, Script.IO.DeckCatalog.SourceOf(localDiff), "来源应为本地");
                Assert.IsTrue(Script.IO.DeckCatalog.LabelOf(cloudDup).EndsWith("（云端）", StringComparison.Ordinal),
                    "显示文本必须带来源标记，实际：" + Script.IO.DeckCatalog.LabelOf(cloudDup));
            }
            finally
            {
                foreach (string p in created)
                {
                    try { if (Godot.FileAccess.FileExists(p)) Godot.DirAccess.RemoveAbsolute(p); } catch (Exception) { }
                }
            }
        }

        private static void WriteText(string path, string text)
        {
            using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
            if (f == null) throw new InvalidOperationException("测试写入失败：" + path);
            f.StoreString(text);
            f.Flush();
        }

        /// <summary>
        /// 【来源分区 UI】组卡器与房间页的"云端 / 本地 / 内置"分区渲染依赖 `GroupBySource`。
        /// 钉住三件事：**组序固定**（云端 → 本地 → 内置＝真源优先级）、每组只装自己那类、组内保持名字序。
        /// 顺序错了界面就会把"云端"画在"本地"下面，玩家会以为本地才是跟着账号走的那份。
        /// </summary>
        public void Test卡组清单按来源分组且云端在前()
        {
            const string cloudOnly = "__ts_group_cloud__";
            const string localOnly = "__ts_group_local__";
            string cloudPath = Script.IO.DeckCatalog.CloudDeckDir + "/" + cloudOnly + ".json";
            string localPath = Script.IO.DeckCatalog.UserDeckDir + "/" + localOnly + ".json";

            try
            {
                Script.IO.DeckCatalog.EnsureUserDeckDir();
                Script.IO.DeckCatalog.EnsureCloudDeckDir();
                WriteText(cloudPath, "{\"v\":7}");
                WriteText(localPath, "{\"v\":8}");

                var groups = Script.IO.DeckCatalog.GroupBySource();

                Assert.AreEqual(3, groups.Count, "必须固定返回三组（空组也要在，组序才稳定）");
                Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Cloud, groups[0].Key, "第一组必须是云端");
                Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Local, groups[1].Key, "第二组必须是本地");
                Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Builtin, groups[2].Key, "第三组必须是内置");

                Assert.IsTrue(groups[0].Value.Contains(cloudPath), "云端组必须含云端那份");
                Assert.IsFalse(groups[1].Value.Contains(cloudPath), "云端那份不得出现在本地组");
                Assert.IsTrue(groups[1].Value.Contains(localPath), "本地组必须含本地那份");
                Assert.IsFalse(groups[0].Value.Contains(localPath), "本地那份不得出现在云端组");

                // 内置组是随包样例（res://Decks），至少要有东西，否则说明分组把内置算丢了
                Assert.IsTrue(groups[2].Value.Count > 0, "内置组不该为空（随包卡组必须在列表里）");
                foreach (string p in groups[2].Value)
                    Assert.AreEqual(Script.IO.DeckCatalog.DeckSource.Builtin, Script.IO.DeckCatalog.SourceOf(p),
                        "内置组里混入了其它来源：" + p);
            }
            finally
            {
                foreach (string p in new[] { cloudPath, localPath })
                {
                    try { if (Godot.FileAccess.FileExists(p)) Godot.DirAccess.RemoveAbsolute(p); } catch (Exception) { }
                }
            }
        }


        /// <summary>
        /// 【游客不能用云端卡组】判据本身：只有「已绑定密码」的账号才允许看到云端镜像。
        /// 这条不是 UI 细节 —— 镜像是 `user://` 上的文件，Web 上关标签页也还在，
        /// 少清一次就会让游客在组卡器里选中上一任账号的卡组（看起来完全正常）。
        /// </summary>
        public void Test游客不得看到云端卡组()
        {
            var guest = new Script.Net.Account.AccountView { AccountId = "a-1", IsGuest = true, HasPassword = false };
            var bound = new Script.Net.Account.AccountView { AccountId = "a-2", IsGuest = false, HasPassword = true, LoginName = "玩家甲" };

            Assert.IsTrue(Script.IO.CloudDeckCache.ShouldClearFor(null),
                "服务端没下发账号视图（老服务端）必须按游客处理 —— 宁可多清一次");
            Assert.IsTrue(Script.IO.CloudDeckCache.ShouldClearFor(guest), "纯游客必须清空云端镜像");
            Assert.IsFalse(Script.IO.CloudDeckCache.ShouldClearFor(bound),
                "已绑定密码的账号**不能**清 —— 清了会让玩家每次连大厅都看不到自己的云端卡组（同步期间空窗）");

            // 真清一次：清完清单里不许剩任何云端条目
            string cloudPath = Script.IO.DeckCatalog.CloudPath("__ts_guest_cloud__");
            Script.IO.DeckCatalog.EnsureCloudDeckDir();
            WriteText(cloudPath, "{\"v\":9}");
            try
            {
                Assert.IsTrue(Script.IO.DeckCatalog.ListCloudDeckPaths().Contains(cloudPath), "前置：云端镜像里应该有一份");
                Script.IO.CloudDeckCache.Clear();
                Assert.IsFalse(Script.IO.DeckCatalog.ListDeckPaths().Contains(cloudPath), "清空后游客的清单里不得再出现云端条目");
            }
            finally
            {
                try { if (Godot.FileAccess.FileExists(cloudPath)) Godot.DirAccess.RemoveAbsolute(cloudPath); } catch (Exception) { }
            }
        }

        /// <summary>
        /// 源码契约：Hello 应答必须**调用**上面那条判据。
        /// 单测只能证明"判据对"，证明不了"调用点还在" —— 而这里的失效表现是静默串号。
        /// </summary>
        public void Test契约_Hello应答必须按账号清空云端镜像()
        {
            // 【2026-11-13】Hello 有两个入口，**两处都必须清**：
            //   · 首页登录窗（登录 / 游客模式从首页连）；
            //   · 大厅（点「联机对战」时没有会话 → 大厅按上次地址自动连）。
            // 只守一处的话，另一条入口进来就会看到上一任账号的云端卡组。
            foreach (string file in new[]
            {
                "Script/UI/Online/HomeLoginPanel.cs",
                "Script/UI/Online/LobbyOl.cs",
            })
            {
                string text = StripCommentLines(File.ReadAllText(ProjectPath(file)));

                int judge = text.IndexOf("CloudDeckCache.ShouldClearFor", StringComparison.Ordinal);
                int clear = text.IndexOf("CloudDeckCache.Clear()", StringComparison.Ordinal);
                Assert.IsTrue(judge >= 0, file + "：Hello 应答里必须用 CloudDeckCache.ShouldClearFor(res.Account) 判定要不要清镜像");
                Assert.IsTrue(clear > judge, file + "：判定之后必须真的调用 CloudDeckCache.Clear()（只判定不执行等于没做）");

                // 反向：只允许出现"按判据清"，不许出现"无条件清"（无条件清会把已登录玩家的镜像也抹掉）
                Assert.IsTrue(text.IndexOf("if (Script.IO.CloudDeckCache.ShouldClearFor", StringComparison.Ordinal) >= 0,
                    file + "：清空动作必须被 ShouldClearFor 括住");
            }
        }

        /// <summary>
        /// 源码契约：账号按钮必须**能退出去**，且退出走的是服务端 `Logout`（退回本设备游客号）。
        ///
        /// 为什么值得钉死：这条链最容易"看起来有、其实没接"——
        /// 按钮文案改不动（玩家找不到出口）、或发的是本地清令牌（下次 Hello 又用旧令牌登回来）、
        /// 或退号后没清云端镜像（游客直接看到上一任账号的卡组）。三处都在同一个文件里，逐条断言。
        /// </summary>
        public void Test契约_退出登录必须走服务端并清云端镜像()
        {
            // 【2026-11-13 搬家】登录/退号已从大厅移到首页登录窗（口径），所以契约跟着代码走。
            string text = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/Online/HomeLoginPanel.cs")));

            Assert.IsTrue(text.IndexOf("LobbyRequestKind.Logout", StringComparison.Ordinal) >= 0,
                "退出登录必须发 `Logout` 请求（只清本地令牌不算退出：下次 Hello 会拿旧令牌登回来）");
            Assert.IsTrue(text.IndexOf("_logoutRequestId", StringComparison.Ordinal) >= 0,
                "退出登录要有在途请求 id：镜像必须在**退号成功之后**才清");

            int send = text.IndexOf("LobbyRequestKind.Logout", StringComparison.Ordinal);
            int ack = text.IndexOf("res.RequestId == _logoutRequestId", StringComparison.Ordinal);
            int done = text.IndexOf("已退出登录", StringComparison.Ordinal);
            Assert.IsTrue(ack > send, "必须有一段专门的「退出登录应答」处理（否则退号成功也没人清镜像）");
            Assert.IsTrue(done > ack, "退出成功的分支要给出「已退出登录」的明确提示");

            // 从**应答分支**往后找清镜像：登录分支里那次清镜像在 `ack` 之前，不会被算进来
            int clear = text.IndexOf("CloudDeckCache.Clear()", ack, StringComparison.Ordinal);
            Assert.IsTrue(clear > ack && clear < done,
                "退号应答里必须先清云端镜像再提示成功（游客不能看到云端卡组）");

            // 按钮**位置**（2026-11-14 用户修正）：二态的是**登录窗里那颗**主按钮；
            // 首页那颗改成显示账号名、点击永远开窗。两处都要钉，否则很容易被"改回首页按钮退出"。
            Assert.IsTrue(text.IndexOf("\"退出登录\"", StringComparison.Ordinal) >= 0,
                "登录窗的主按钮在已登录态必须显示「退出登录」");
            Assert.IsTrue(text.IndexOf("_loginBtn.Text", StringComparison.Ordinal) >= 0,
                "窗内主按钮文案要随身份刷新（ApplyIdentityUi）");

            string menu = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/MainMenu.cs")));
            Assert.IsTrue(menu.IndexOf("HomeLoginPanel.AccountName", StringComparison.Ordinal) >= 0,
                "首页账号按钮在已登录态应显示**账号名**（口径 2026-11-14），不是「退出登录」");
            Assert.IsTrue(menu.IndexOf("_accountButton.Text", StringComparison.Ordinal) >= 0,
                "按钮文案要随登录态刷新（RefreshAccountUi 里改）");
            Assert.IsTrue(menu.IndexOf("\"退出登录\"", StringComparison.Ordinal) < 0,
                "首页那颗按钮不再承担退出动作（退出在登录窗里）；出现这串说明被改回去了");
        }

        /// <summary>
        /// 源码契约：退号成功后**本机不得残留任何令牌**。
        ///
        /// 令牌的语义是"我是某个账号"。退号成功却把上一任的令牌留在本地，下次 Hello（重连/重启）
        /// 就会拿它把原账号认回来 —— 玩家看到的就是"点了退出登录，按钮又变回退出登录"（第三层）。
        /// 而"服务端一定会回一份新的游客令牌"这件事**不能假设**：落盘失败时服务端只能给临时游客、不发令牌。
        /// </summary>
        public void Test契约_退号成功后本机不得残留令牌()
        {
            string text = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/Online/HomeLoginPanel.cs")));

            int ack = text.IndexOf("res.RequestId == _logoutRequestId", StringComparison.Ordinal);
            int done = text.IndexOf("已退出登录", StringComparison.Ordinal);
            Assert.IsTrue(ack > 0, "必须有专门的退号应答分支");
            Assert.IsTrue(done > ack, "退号成功分支要给出「已退出登录」提示");

            // 关键在**位置**：清令牌必须落在成功分支内（ack..done 之间）。
            // 文件后面那个 StorageUnavailable 分支也调了同一个方法，所以"往 ack 之后找到"是不够的 ——
            // 只找到后面那次就等于成功分支漏清（这正是"退号看着成功、下次又登回来"的写法）。
            int clearToken = text.IndexOf("OnlineClientPrefs.ClearAuthToken()", ack, StringComparison.Ordinal);
            Assert.IsTrue(clearToken > ack && clearToken < done,
                "退号成功分支里必须清掉本地令牌（否则下次 Hello 拿旧令牌登回原账号，按钮永远显示退出登录）");
        }

        /// <summary>
        /// 源码契约：退号被"你还在房间里"拒绝时，客户端必须**自动离房再重试一次**。
        ///
        /// 线上报障「依然无法退出登录」的直接原因就是这个：服务端把 `Logout` 拒成 `PhaseMismatch`，
        /// 而客户端只往身份行贴一句"请先退出房间"——玩家盯着按钮，只会觉得点了没用。
        /// 房间内禁止换身份的规则是对的（对手会看到座位换人），所以修法在客户端：主动离房再退。
        ///
        /// 三条一起断言，缺一条这个修复就失效：
        ///  ① 按 `PhaseMismatch` 分支（换别的码判断就永远进不来）；
        ///  ② 真的发 `LeaveRoom`；
        ///  ③ 有"只重试一次"的闸（否则服务端持续拒绝会变成死循环，把会话打爆）。
        /// </summary>
        public void Test契约_退号被房间态拒绝时必须自动离房重试()
        {
            string text = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/Online/HomeLoginPanel.cs")));

            Assert.IsTrue(text.IndexOf("LobbyErrorCode.PhaseMismatch", StringComparison.Ordinal) >= 0,
                "退号失败必须单独识别 PhaseMismatch（「还在房间里」是唯一可由客户端自行解除的拒绝）");
            Assert.IsTrue(text.IndexOf("LobbyRequestKind.LeaveRoom", StringComparison.Ordinal) >= 0,
                "认出来之后必须真的发 LeaveRoom（只提示不动作等于没修）");
            Assert.IsTrue(text.IndexOf("_logoutAutoLeft", StringComparison.Ordinal) >= 0,
                "自动重试必须有一次性闸门（否则服务端持续拒绝会无限重发）");

            // 顺序按**调用位置**断言，不按方法定义位置：`RequestLeaveThenLogout` 定义在应答处理之前，
            // 用它去比文件偏移会得到相反结论（这条最早就是这样假红的）。
            int deny = text.IndexOf("LobbyErrorCode.PhaseMismatch", StringComparison.Ordinal);
            int call = text.IndexOf("RequestLeaveThenLogout()", deny, StringComparison.Ordinal);
            Assert.IsTrue(call > deny, "认出 PhaseMismatch 之后必须调离房重试（只判断不动作等于没修）");
            Assert.IsTrue(text.IndexOf("LobbyRequestKind.LeaveRoom", StringComparison.Ordinal) >= 0,
                "离房重试里必须真的发 LeaveRoom");

            // 重试路径：离房应答到达后要回到退号（否则离完房就停在那儿了）
            int leaveAck = text.IndexOf("离房应答", StringComparison.Ordinal);
            Assert.IsTrue(leaveAck >= 0, "离房应答必须有专门分支（在应答处理里）");
            int resend = text.IndexOf("SendLogout()", leaveAck, StringComparison.Ordinal);
            Assert.IsTrue(resend > leaveAck, "离房应答到达后必须重发退号（否则停在「正在退出当前房间…」）");
        }

        /// <summary>
        /// 源码契约（2026-11-14）：**未登录点「联机对战」必须被拦下，「建立主机」不拦**。
        ///
        /// 两条口径的合体，少任何一半都不对：
        ///   · 联机对战按账号认人（断线重连要用账号、云端卡组挂在账号上），游客进来"换台设备就一无所有"；
        ///   · 但「建立主机」是本机开服务端给朋友连，不需要云端账号 —— 拦了等于把局域网联机挡死。
        ///
        /// 断言必须按**方法体**取（大括号配对），不能按整篇搜：同文件里 `RefreshAccountUi`
        /// 也有登录态判断，整篇搜会被它糊过去（看着绿、其实「联机对战」根本没拦）。
        /// </summary>
        public void Test契约_未登录联机对战要拦截且建主机不拦()
        {
            string menu = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/MainMenu.cs")));

            string online = MethodBody(menu, "private void OnOnlinePressed()");
            Assert.IsTrue(online.Length > 0, "找不到 OnOnlinePressed（改名要同步改这条契约）");
            int guard = online.IndexOf("HomeLoginPanel.IsLoggedIn", StringComparison.Ordinal);
            Assert.IsTrue(guard >= 0, "「联机对战」必须先判登录态，否则未登录玩家直接进大厅");
            int enter = online.IndexOf("GoToState(", StringComparison.Ordinal);
            Assert.IsTrue(enter > guard, "判断必须落在进大厅**之前**（顺序反了就形同虚设）");
            Assert.IsTrue(online.IndexOf("请登录后再进行联机对战", StringComparison.Ordinal) >= 0,
                "拦截时要把话说清楚：玩家得知道为什么进不去、接下来该做什么");
            Assert.IsTrue(online.IndexOf("_loginPanel.Open(", StringComparison.Ordinal) >= 0,
                "拦下之后要顺手打开登录窗（只说\"请登录\"却不给入口，玩家只会到处找）");

            string host = MethodBody(menu, "private void OnHostPressed()");
            Assert.IsTrue(host.Length > 0, "找不到 OnHostPressed（改名要同步改这条契约）");
            Assert.IsTrue(host.IndexOf("IsLoggedIn", StringComparison.Ordinal) < 0,
                "「建立主机」不许加登录判断：它只在本机起服务端，不需要云端账号");
        }

        /// <summary>
        /// 源码契约（2026-11-14）：**首页账号按钮是入口，不是退出开关** —— 已登录时点它仍然开窗。
        /// 退出动作只属于登录窗里那颗主按钮（见 <see cref="Test契约_退出登录必须走服务端并清云端镜像"/>）。
        /// </summary>
        public void Test契约_首页账号按钮永远打开登录窗()
        {
            string menu = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/MainMenu.cs")));
            string body = MethodBody(menu, "private void OnAccountPressed()");
            Assert.IsTrue(body.Length > 0, "找不到 OnAccountPressed（改名要同步改这条契约）");
            Assert.IsTrue(body.IndexOf("_loginPanel.Open(", StringComparison.Ordinal) >= 0,
                "点击必须打开登录窗：退出与换账号都在窗里做");
            Assert.IsTrue(body.IndexOf("RequestLogout", StringComparison.Ordinal) < 0,
                "首页按钮不许直接退号（口径 2026-11-14：二态的是窗内主按钮）");
        }

        /// <summary>
        /// 源码契约：**服务器没启用账号功能时必须引导「游客模式」**。
        ///
        /// `StorageUnavailable` 与"密码错"是两件完全不同的事：前者无论试多少次密码都进不去，
        /// 不把玩家指向游客模式等于把人困在登录窗里（用户 2026-11-13 补的口径）。
        /// </summary>
        public void Test契约_服务器不支持账号时必须引导游客模式()
        {
            string text = StripCommentLines(File.ReadAllText(ProjectPath("Script/UI/Online/HomeLoginPanel.cs")));

            Assert.IsTrue(text.IndexOf("\"游客模式\"", StringComparison.Ordinal) >= 0,
                "登录窗里必须有「游客模式」按钮");
            int code = text.IndexOf("LobbyErrorCode.StorageUnavailable", StringComparison.Ordinal);
            Assert.IsTrue(code >= 0, "登录失败要单独识别 StorageUnavailable（服务器没启用账号功能）");

            // 逐行收紧：凡是告诉玩家"服务器没启用账号功能"的那一句，都必须同时指向「游客模式」。
            // （早期写法只要求"整篇里 code 之后出现过游客模式"，同一段后面随便一句带这五个字就能假绿。）
            int hit = 0;
            foreach (string line in text.Split('\n'))
            {
                if (line.IndexOf("没有启用账号功能", StringComparison.Ordinal) < 0) continue;
                hit++;
                Assert.IsTrue(line.IndexOf("游客模式", StringComparison.Ordinal) >= 0,
                    "这句提示只说\"没有账号功能\"却不指向「游客模式」，玩家会一直在密码上打转：" + line.Trim());
            }
            Assert.IsTrue(hit > 0, "登录失败分支必须有一句明确的\"该服务器未启用账号功能\"提示");
        }

        /// <summary>
        /// 源码契约：卡组同步必须**自己订阅会话应答**。
        ///
        /// 同步常常从首页登录触发，玩家点完登录很可能直接进组卡器（那里不处理大厅应答）。
        /// 只靠场景转发会让最后一批应答永远没人接 ⇒ 镜像写不出来 ⇒ "登录了但云端卡组是空的"。
        /// </summary>
        public void Test契约_卡组同步必须自己订阅会话应答()
        {
            string text = StripCommentLines(File.ReadAllText(ProjectPath("Script/Net/Godot/CloudDeckSync.cs")));

            Assert.IsTrue(text.IndexOf("OnLobbyResponse += OnSessionResponse", StringComparison.Ordinal) >= 0,
                "同步开始时要订阅会话应答（否则离开大厅/首页就收不到后续批次）");
            Assert.IsTrue(text.IndexOf("OnLobbyResponse -= OnSessionResponse", StringComparison.Ordinal) >= 0,
                "结束/中断时必须退订（静态类会一直抓着会话，退订漏了就是泄漏 + 幽灵回调）");
        }

        // ==================== 6. 重连身份：账号而不是昵称 ====================
        /// <summary>
        /// 【口径 2026-11-13】断线重连**不再以大厅玩家名为依据，改以账号为依据**。
        ///
        /// 这条守的是旧判据的硬伤：昵称现在默认等于账号名、但玩家可以随便改，
        /// 于是"两个账号用同一个昵称"完全可能。旧逻辑按昵称匹配 → 谁先连回来谁占座，
        /// 甚至陌生人改个名字就能顶掉别人的座位。按账号匹配则各自归位。
        /// </summary>
        public void Test座位按账号匹配而不是昵称()
        {
            var room = new RoomSession { RoomId = "r1", Phase = RoomPhase.InMatch };

            var s1 = room.Seat(1);
            s1.SessionId = "sess-1";
            s1.PlayerName = "同名玩家";
            s1.AccountId = "a-000000000001";

            var s2 = room.Seat(2);
            s2.Reserved = true;                    // 掉线保留中
            s2.PlayerName = "同名玩家";             // 故意同名
            s2.AccountId = "a-000000000002";

            Assert.AreEqual(1, room.FindSeatByAccount("a-000000000001").Seat, "按账号必须精确找到座位 1");
            Assert.AreEqual(2, room.FindSeatByAccount("a-000000000002").Seat, "按账号必须精确找到座位 2");
            Assert.IsTrue(room.FindSeatByAccount("a-999999999999") == null, "未知账号不得命中任何座位");

            Assert.AreEqual(2, room.FindReservedSeatByAccount("a-000000000002").Seat, "保留座位必须能按账号找回");
            Assert.IsTrue(room.FindReservedSeatByAccount("a-000000000001") == null, "座位 1 没保留，不该被当成可重连座位");

            // 反证：旧判据（按昵称）在这里根本无法区分两个人 —— 这就是必须换判据的原因
            Assert.IsTrue(room.FindSeatByName("同名玩家") != null, "按昵称找必然命中（同名时无法区分是谁）");
        }

        /// <summary>
        /// 源码契约：`LobbyServer` 的重连判定必须走账号。
        /// 这条是"改回纯昵称"的守门 —— 没有它，上面那条单元测试照样绿，而线上已经认错人。
        /// </summary>
        public void Test契约_重连判定必须使用账号()
        {
            string path = ProjectPath("Script/Net/Lobby/LobbyServer.cs");
            string text = StripCommentLines(File.ReadAllText(path));

            Assert.IsTrue(text.IndexOf("FindReservedSeatByAccount", StringComparison.Ordinal) >= 0,
                "重连的保留座位查找必须包含「按账号」这一路（否则改个昵称就能顶掉别人的座位）");
            Assert.IsTrue(text.IndexOf("FindSeatByAccount", StringComparison.Ordinal) >= 0,
                "「同账号是否已在房间里」的判定必须按账号");

            // 账号判据要排在昵称判据之前：顺序反了，同名时会先按昵称命中别人
            int byAccount = text.IndexOf("FindReservedSeatByAccount", StringComparison.Ordinal);
            int byName = text.IndexOf("FindReservedSeatByName", StringComparison.Ordinal);
            Assert.IsTrue(byAccount >= 0 && byName > byAccount,
                "必须先按账号匹配、旧客户端才回退到昵称（顺序反了等于没改）");
        }

        // ==================== 6. 存储层自身 ====================

        public void Test账号id白名单拦住路径穿越()
        {
            Assert.IsTrue(FileAccountStore.IsSafeId("a-0123456789ab"), "正常 id 应通过");
            Assert.IsFalse(FileAccountStore.IsSafeId("../etc/passwd"), "含 .. 与斜杠必须被拒");
            Assert.IsFalse(FileAccountStore.IsSafeId("a/../../x"), "含斜杠必须被拒");
            Assert.IsFalse(FileAccountStore.IsSafeId("A-UP"), "大写不在白名单（id 只由服务端生成）");
            Assert.IsFalse(FileAccountStore.IsSafeId(""), "空字符串必须被拒");
        }

        public void Test损坏的账号文件不影响其它账号()
        {
            string dir = NewTempDir();
            try
            {
                var (svc, store, _, _) = NewServer(dir);
                var good = svc.ResolveOnHello(null, GuestA, "A", Now(), out _, out _);

                // 手工塞一个坏文件（模拟磁盘写坏/人为编辑错误）
                File.WriteAllText(Path.Combine(dir, "accounts", "a-broken000000.json"), "{ 这不是合法 JSON ");

                var store2 = new FileAccountStore(dir);   // 重启扫描不得抛异常
                Assert.AreEqual(1, store2.Count, "坏文件应被跳过，好账号仍可用");
                Assert.IsTrue(store2.Load(good.AccountId) != null, "好账号必须能正常读到");
            }
            finally { Cleanup(dir); }
        }

        public void Test密码哈希格式与校验()
        {
            string h1 = PasswordHasher.Hash("pass123456");
            string h2 = PasswordHasher.Hash("pass123456");

            Assert.AreNotEqual(h1, h2, "同一密码两次哈希必须不同（每次随机 salt）");
            Assert.IsTrue(h1.StartsWith("pbkdf2$sha256$", StringComparison.Ordinal), "格式前缀必须带算法与迭代数");
            Assert.IsTrue(h1.IndexOf("pass123456", StringComparison.Ordinal) < 0, "哈希串里绝不能出现明文密码");

            Assert.IsTrue(PasswordHasher.Verify("pass123456", h1, out _), "正确密码应通过");
            Assert.IsFalse(PasswordHasher.Verify("pass123457", h1, out _), "错误密码应失败");
            Assert.IsFalse(PasswordHasher.Verify("pass123456", "随便什么", out _), "格式错误应返回 false 而不是抛异常");
        }

        /// <summary>
        /// 源码契约：账号档案类型里不得出现"明文密码"字段。
        /// 这类事故一旦发生是**不可逆**的（泄露了就永远泄露），所以用扫描钉死而不是靠 code review。
        /// </summary>
        public void Test契约_账号档案不得存明文密码()
        {
            string root = ProjectPath("Script/Net/Account/AccountRecord.cs");
            string text = StripCommentLines(File.ReadAllText(root));

            Assert.IsTrue(text.IndexOf("public string Password;", StringComparison.Ordinal) < 0,
                "AccountRecord 不得有 Password（明文）字段，只能存 PasswordHash");
            Assert.IsTrue(text.IndexOf("PasswordHash", StringComparison.Ordinal) >= 0,
                "AccountRecord 必须保留 PasswordHash 字段");
            Assert.IsTrue(text.IndexOf("GuestKeyHash", StringComparison.Ordinal) >= 0,
                "设备密钥也只能存哈希（GuestKeyHash），不得存明文");
        }

        private static string ProjectPath(string relative)
        {
            string baseDir = AppContext.BaseDirectory ?? "";
            // res:// 不可用于 System.IO；测试进程的工作目录是工程根（Godot --path .）
            string fromCwd = Path.Combine(Directory.GetCurrentDirectory(), relative);
            if (File.Exists(fromCwd)) return fromCwd;
            string fromBase = Path.Combine(baseDir, relative);
            if (File.Exists(fromBase)) return fromBase;
            return fromCwd;
        }

        /// <summary>截出某个方法的**方法体**（按大括号配对，含最外层花括号）。</summary>
        /// <remarks>
        /// 不用"从签名截到下一个方法签名"那种写法：字符串/注释里出现 `private void` 就会截歪，
        /// 而且同一文件里两个方法都含同名判断时，只有按方法体取才分得清是谁的判断。
        /// 本文件的目标方法体里没有含花括号的字符串，配对数不会被打乱。
        /// </remarks>
        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            if (at < 0) return "";
            int open = text.IndexOf('{', at);
            if (open < 0) return "";
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(open, i - open + 1);
                }
            }
            return "";
        }

        /// <summary>剔掉整行注释（与其它契约测试同一套约定，防止"把代码注释掉"就假绿）。</summary>
        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            using var reader = new StringReader(src);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("*", StringComparison.Ordinal)
                    || t.StartsWith("/*", StringComparison.Ordinal)) continue;
                sb.AppendLine(line);
            }
            return sb.ToString();
        }
    }
}
