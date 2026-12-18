using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Script.Net.Lobby;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A7】**账号业务**：身份解析、游客绑定、登录、云端卡组。
    ///
    /// 设计取向（对应两个已确认口径）：
    ///  · **游客 + 可选绑定**：一进游戏就有身份（设备密钥），不需要注册；想跨设备再绑个名字和密码。
    ///    所以"注册"在这里不是独立动作，而是"给当前游客补上登录名+密码"（<see cref="Bind"/>）。
    ///  · **卡组跟人走**：登录后卡组存服务端，客户端本地 `user://Decks` 降级为未登录时的草稿。
    ///
    /// 本类是纯托管的，不依赖 Godot、不依赖传输层 —— 测试直接调它就能覆盖全部业务分支。
    /// </summary>
    public sealed class AccountService
    {
        private readonly IAccountStore _store;
        private readonly AuthTokenService _tokens;

        /// <summary>日志钩子（默认 Console）。</summary>
        public Action<string> LogHook { get; set; }

        /// <summary>单个账号的云端卡组上限（份）。</summary>
        public int MaxDecks = 60;
        /// <summary>单份卡组内容上限（字节，按 UTF-8）。正常一副约 3–8KB，128KB 足够宽松。</summary>
        public int MaxDeckBytes = 128 * 1024;
        /// <summary>登录名长度范围（字符）。</summary>
        public int LoginNameMinLen = 2;
        public int LoginNameMaxLen = 16;
        /// <summary>密码长度范围（字符）。</summary>
        public int PasswordMinLen = 6;
        public int PasswordMaxLen = 64;
        /// <summary>同一登录名连续失败多少次后临时锁定（0 = 关闭该保护）。</summary>
        public int MaxLoginFailures = 5;
        /// <summary>锁定时长（秒）。</summary>
        public int LoginLockSeconds = 300;

        /// <summary>登录失败计数：归一化登录名 → (次数, 解锁时间)。只在内存，重启即清（不影响正确性）。</summary>
        private readonly Dictionary<string, (int Count, long UntilUnix)> _failures =
            new Dictionary<string, (int, long)>(StringComparer.Ordinal);

        public AccountService(IAccountStore store, AuthTokenService tokens)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        }

        public IAccountStore Store => _store;
        public int AccountCount => _store?.Count ?? 0;

        // ====================================================================
        // 身份解析（Hello）
        // ====================================================================

        /// <summary>
        /// Hello 时确定"这个连接是谁"。三条来源，优先级从高到低：
        ///  ① 有效令牌 → 令牌里的账号（换设备/重登后的主路径）；
        ///  ② 设备密钥 → 对应的游客账号；没有就**建一个**（首次进游戏）；
        ///  ③ 两者都没有（旧客户端）→ 建一个**不落盘的临时游客**，行为与加账号之前完全一致。
        ///
        /// 令牌失效（过期/密钥轮换/换服务器）时**不报错**，直接退化成 ② 或 ③：
        /// 让玩家以游客身份进去，而不是卡在登录页 —— 之后客户端会用 Bind/Login 明确修正。
        /// </summary>
        public AccountRecord ResolveOnHello(string authToken, string guestKey, string nickName, long nowUnix,
            out string issuedToken, out bool persisted)
        {
            issuedToken = null;
            persisted = false;

            // ① 令牌
            if (_tokens.TryValidate(authToken, nowUnix, out string tokenAccountId))
            {
                var byToken = _store.Load(tokenAccountId);
                if (byToken != null)
                {
                    Touch(byToken, nickName, nowUnix);
                    _store.Save(byToken);
                    issuedToken = _tokens.Issue(byToken.AccountId, nowUnix);
                    persisted = true;
                    return byToken;
                }
                Log($"[Account] 令牌指向的账号 {tokenAccountId} 已不存在（数据被清理？），按游客重新开始");
            }

            // ② 设备密钥
            string hash = HashGuestKey(guestKey);
            if (hash != null)
            {
                string existingId = _store.FindByGuestKeyHash(hash);
                var existing = _store.Load(existingId);
                if (existing != null)
                {
                    Touch(existing, nickName, nowUnix);
                    _store.Save(existing);
                    issuedToken = _tokens.Issue(existing.AccountId, nowUnix);
                    persisted = true;
                    return existing;
                }

                // 首次进游戏：为这台设备建一个游客账号
                var guest = NewRecord(isGuest: true, guestKeyHash: hash, nickName: nickName, nowUnix: nowUnix);
                if (_store.Save(guest))
                {
                    issuedToken = _tokens.Issue(guest.AccountId, nowUnix);
                    persisted = true;
                    Log($"[Account] 新游客账号 {guest.AccountId}（设备密钥首次出现）");
                    return guest;
                }
                Log("[Account] 游客账号落盘失败，本次以临时身份继续（重启后该游客号将不存在）");
            }

            // ③ 临时游客（不落盘）
            var temp = NewRecord(isGuest: true, guestKeyHash: null, nickName: nickName, nowUnix: nowUnix);
            return temp;
        }

        // ====================================================================
        // 绑定（游客 → 有登录名+密码的账号）
        // ====================================================================

        /// <summary>
        /// 给**当前游客**补上登录名与密码（= 原地升级，不换号）。
        ///
        /// 与 <see cref="Login"/> 的区别：这里登录名**已被占用就直接拒绝**（`LoginNameTaken`），
        /// 绝不会"撞上别人的同名账号然后登进去" —— 因为玩家的意图是"把这个名字给我"。
        /// 已绑定的账号再调会被 `AlreadyBound` 拒绝（要换号请走登录）。
        /// </summary>
        public AccountResult Bind(AccountRecord current, string loginName, string password, long nowUnix)
        {
            if (current == null) return AccountResult.Fail(LobbyErrorCode.NotLoggedIn, "尚未建立身份，请重新连接。");
            if (current.HasPassword || !string.IsNullOrEmpty(current.LoginName))
                return AccountResult.Fail(LobbyErrorCode.AlreadyBound, "这个账号已经绑定过了，请直接登录。");

            string name = NormalizeLoginName(loginName);
            if (!ValidateLoginName(name, out string nameErr))
                return AccountResult.Fail(LobbyErrorCode.LoginNameInvalid, nameErr);
            if (!ValidatePassword(password, out string pwdErr))
                return AccountResult.Fail(LobbyErrorCode.PasswordInvalid, pwdErr);

            string taken = _store.FindByLoginName(name);
            if (!string.IsNullOrEmpty(taken) && !string.Equals(taken, current.AccountId, StringComparison.Ordinal))
                return AccountResult.Fail(LobbyErrorCode.LoginNameTaken, "这个登录名已经被占用了，换一个吧。");

            current.LoginName = name;
            current.PasswordHash = PasswordHasher.Hash(password);
            current.IsGuest = false;
            current.NickName = name;      // 口径：大厅玩家名默认与账号一致
            current.UpdatedAtUnix = nowUnix;

            if (!_store.Save(current))
                return AccountResult.Fail(LobbyErrorCode.StorageUnavailable, "保存失败：服务端存储暂时不可用，请稍后再试。");

            Log($"[Account] 账号 {current.AccountId} 已绑定登录名 {name}");
            return AccountResult.Success(current, _tokens.Issue(current.AccountId, nowUnix));
        }

        // ====================================================================
        // 登录（切换到另一个账号）
        // ====================================================================

        /// <summary>
        /// **登录即注册**（2026-11-13 口径）：登录名在库里存在 ⇒ 校验密码后登录；
        /// **不存在 ⇒ 直接创建这个账号**，不再有独立的注册步骤 —— 玩家只需要面对一个输入框。
        ///
        /// 两条路径都做同一件事：把**当前设备这个游客号的数据并进来**（卡组按名字合并、目标优先；
        /// 战绩相加；设备密钥转到正式账号上，于是这台机器以后免登录）。
        /// 所以"先玩了几局、存了几副卡组，再起名注册"不会丢东西。
        ///
        /// 安全性：登录名已存在而密码不对 ⇒ `AuthFailed`，文案统一为"登录名或密码不正确"，
        /// 不区分"没这个账号"与"密码错"（否则登录接口可以被用来枚举哪些名字已注册）。
        /// 代价是"起了一个别人的名字 + 恰好密码也一样"会登进别人的号 —— 这是单口令登录的固有取舍，
        /// 想严格区分请走 <see cref="Bind"/>（它会明确回 `LoginNameTaken`）。
        /// </summary>
        public AccountResult Login(string loginName, string password, long nowUnix, AccountRecord current = null)
        {
            string name = NormalizeLoginName(loginName);
            if (!ValidateLoginName(name, out string nameErr))
                return AccountResult.Fail(LobbyErrorCode.LoginNameInvalid, nameErr);
            if (!ValidatePassword(password, out string pwdErr))
                return AccountResult.Fail(LobbyErrorCode.PasswordInvalid, pwdErr);

            if (_failures.TryGetValue(name, out var st) && st.UntilUnix > nowUnix)
            {
                long remain = st.UntilUnix - nowUnix;
                return AccountResult.Fail(LobbyErrorCode.TooManyAttempts,
                    $"尝试次数过多，请 {Script.IO.WebSafeText.Int((int)remain)} 秒后再试。");
            }

            string existingId = _store.FindByLoginName(name);
            AccountRecord existing = string.IsNullOrEmpty(existingId) ? null : _store.Load(existingId);

            // ---- 路径 A0：索引是陈的 ⇒ 摘掉它，当成新账号注册 ----
            // 管理员在服务运行期间删过档案文件（清理测试号最常见）时，内存索引仍指着那个 id：
            // 不摘掉的话这个名字从此**既登不上也注册不了**（`Load` 取不到，又被"已存在"挡在下面）。
            // 只在"文件确实没了"时这么做：文件在却读不出来（损坏 / 版本过高）不能当新号，
            // 否则会把还能人工救回来的档案覆盖掉。
            if (!string.IsNullOrEmpty(existingId) && existing == null && !_store.Exists(existingId))
            {
                Log($"[Account] 索引里的账号 {existingId}（{name}）档案已不存在 ⇒ 摘掉索引，按新账号注册");
                _store.Delete(existingId);
                existingId = null;
            }

            // ---- 路径 A：账号已存在 ⇒ 验证密码 ----
            if (!string.IsNullOrEmpty(existingId))
            {
                var rec = existing;
                if (rec == null || !rec.HasPassword)
                    return BumpFailure(name, nowUnix, "登录名或密码不正确。");

                if (!PasswordHasher.Verify(password, rec.PasswordHash, out bool needsRehash))
                    return BumpFailure(name, nowUnix, "登录名或密码不正确。");

                // 顺手上调旧迭代数（用户无感），失败也不影响这次登录
                if (needsRehash)
                {
                    rec.PasswordHash = PasswordHasher.Hash(password);
                    Log($"[Account] 账号 {rec.AccountId} 的密码哈希迭代数已上调");
                }

                string discard = AdoptGuest(rec, current);   // 只改内存，删旧号要等新档写成功之后
                rec.NickName = name;                          // 口径：大厅玩家名默认与账号一致
                rec.UpdatedAtUnix = nowUnix;

                if (!_store.Save(rec))
                    return AccountResult.Fail(LobbyErrorCode.StorageUnavailable,
                        "登录成功但保存失败：服务端存储暂时不可用，请稍后再试。");

                if (!string.IsNullOrEmpty(discard)) _store.Delete(discard);

                _failures.Remove(name);
                Log($"[Account] 账号 {rec.AccountId}（{name}）登录成功");
                return AccountResult.Success(rec, _tokens.Issue(rec.AccountId, nowUnix));
            }

            // ---- 路径 B：账号不存在 ⇒ 直接注册 ----
            // 当前是"纯游客"时**原地升级**（不新建文件、不产生孤儿号，卡组和战绩天然保留）；
            // 否则（已绑定别的账号 / 没有身份）建一个新的。
            AccountRecord target = IsPureGuest(current)
                ? current
                : NewRecord(isGuest: true, guestKeyHash: null, nickName: name, nowUnix: nowUnix);

            target.LoginName = name;
            target.PasswordHash = PasswordHasher.Hash(password);
            target.IsGuest = false;
            target.NickName = name;
            target.UpdatedAtUnix = nowUnix;

            if (!_store.Save(target))
                return AccountResult.Fail(LobbyErrorCode.StorageUnavailable, "保存失败：服务端存储暂时不可用，请稍后再试。");

            Log($"[Account] 新账号 {target.AccountId}（{name}）已创建（登录即注册）");
            return AccountResult.Success(target, _tokens.Issue(target.AccountId, nowUnix));
        }

        /// <summary>换绑定设备：把当前设备密钥挂到已有账号上（"旧设备/浏览器迁移"）。</summary>
        public AccountResult AttachGuestKey(AccountRecord target, string guestKey, long nowUnix)
        {
            if (target == null) return AccountResult.Fail(LobbyErrorCode.NotLoggedIn, "尚未建立身份。");
            string hash = HashGuestKey(guestKey);
            if (hash == null) return AccountResult.Fail(LobbyErrorCode.AuthFailed, "设备凭据无效。");

            string other = _store.FindByGuestKeyHash(hash);
            string discard = null;
            if (!string.IsNullOrEmpty(other) && !string.Equals(other, target.AccountId, StringComparison.Ordinal))
            {
                discard = AdoptGuest(target, _store.Load(other));   // 只改内存；删除留到写盘成功之后
            }

            target.GuestKeyHash = hash;
            target.UpdatedAtUnix = nowUnix;
            if (!_store.Save(target))
                return AccountResult.Fail(LobbyErrorCode.StorageUnavailable, "保存失败：服务端存储暂时不可用。");

            if (!string.IsNullOrEmpty(discard)) _store.Delete(discard);
            return AccountResult.Success(target, _tokens.Issue(target.AccountId, nowUnix));
        }

        /// <summary>
        /// 【账号 · 2026-11-13】**退出登录**：把"本设备免登录"的凭据从账号上摘下来，
        /// 再按设备密钥重新解析出一个游客号交给这条会话。
        ///
        /// 🔴 只做 `ResolveOnHello(null, guestKey, …)` 是**不够**的（线上报障的根因）：
        ///   "登录即注册"走的是**原地升级**（游客号直接变成正式账号），`GuestKeyHash` 一直留在档案上；
        ///   于是退号时按设备密钥一查，又查到那个刚退出的账号 ⇒ 玩家看到的按钮永远停在「退出登录」，
        ///   而且他在别的设备上退号后再进来仍然是登录态。
        ///   所以必须先把 `GuestKeyHash` 摘掉：退出登录的语义就是"这台设备不再直接顶这个账号"。
        ///
        /// 纪律：
        ///  · **只摘自己那一份**（`GuestKeyHash == 本设备哈希`）。若本设备密钥挂在别的账号上，
        ///    说明这台机器上一个人退号、另一个人登录着，绝不能顺手把别人的免登录也摘了；
        ///  · 摘完立刻落盘，**写失败就报错**（否则客户端以为退出了，重启后又登回来）；
        ///  · 退出后**不删**任何卡组与战绩：云端卡组跟着账号走，本地卡组跟着设备走，两边都不会少。
        /// </summary>
        /// <returns>退出后应交给会话的游客档案；失败返回 null 并填 <paramref name="code"/>/<paramref name="text"/>。</returns>
        public AccountRecord Logout(AccountRecord current, string guestKey, string nickName, long nowUnix,
            out string issuedToken, out bool persisted, out LobbyErrorCode code, out string text)
        {
            issuedToken = null;
            persisted = false;
            code = LobbyErrorCode.None;
            text = "";

            string hash = HashGuestKey(guestKey);
            if (current != null && current.HasPassword && hash != null
                && string.Equals(current.GuestKeyHash, hash, StringComparison.Ordinal))
            {
                current.GuestKeyHash = null;
                current.UpdatedAtUnix = nowUnix;
                if (!_store.Save(current))
                {
                    code = LobbyErrorCode.StorageUnavailable;
                    text = "退出登录失败：服务端存储暂时不可用，请稍后再试。";
                    return null;
                }
                Log($"[Account] 账号 {current.AccountId}（{current.LoginName}）已退出登录，本设备免登录凭据已解除");
            }
            else if (current != null && current.HasPassword)
            {
                // 【2026-11-14】现场诊断：这条分支以前是**完全静默**的 —— 凭据没摘掉照样往下解析，
                // 退号就可能"退成同一个人"或"退成临时游客"，客户端只看到按钮没变。留一行痕好定位。
                Log($"[Account] 退号：账号 {current.AccountId}（{current.LoginName}）的免登录凭据**未**摘除"
                    + $"（{(hash == null ? "本会话没有有效设备密钥" : "设备密钥与该档案记录的不一致")}）");
            }

            // 摘掉凭据之后再解析：这一步必然拿到一个**游客号**（设备密钥已不对应任何正式账号）。
            var guest = ResolveOnHello(null, guestKey, nickName, nowUnix, out issuedToken, out persisted);
            if (guest == null)
            {
                code = LobbyErrorCode.StorageUnavailable;
                text = "退出登录失败：服务端存储暂时不可用，请稍后再试。";
                return null;
            }
            if (current != null && string.Equals(guest.AccountId, current.AccountId, StringComparison.Ordinal))
            {
                // 只有"档案本身是游客"才会走到这里（正式账号的凭据在上面已摘）：对游客而言退号本就没有意义，
                // 但仍然留痕，免得以后有人把它当成 bug 反复查。
                Log($"[Account] 退号后仍是同一账号 {guest.AccountId}（该档案本来就是游客）");
            }
            return guest;
        }

        // ====================================================================
        // 云端卡组
        // ====================================================================

        /// <summary>列出云端卡组（按更新时间倒序；只给元数据，内容由 <see cref="AccountRecord.Decks"/> 自带）。</summary>
        public List<StoredDeck> ListDecks(AccountRecord rec)
        {
            var list = new List<StoredDeck>();
            if (rec?.Decks == null) return list;
            foreach (var d in rec.Decks) if (d != null) list.Add(d);
            list.Sort((a, b) => b.UpdatedAtUnix != a.UpdatedAtUnix
                ? b.UpdatedAtUnix.CompareTo(a.UpdatedAtUnix)
                : string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        /// <summary>
        /// 【账号 · 2026-11-13】**批量同步**：把客户端本地的一批卡组并进云端（登录后自动做一次）。
        ///
        /// 规则（用户口径）：
        ///  · **完全一致**（卡组名 + JSON 内容都一样）⇒ 跳过，不产生副本 —— 反复同步不会让云端越叠越多；
        ///  · **名字相同但内容不同** ⇒ 自动重命名（`名字 (2)`、`名字 (3)`…）直到不再冲突；
        ///    若某个候选名**已经存着一模一样的内容**，直接复用它（不重复建）。
        ///
        /// 单条不合格（名字非法/内容超限/配额满）只跳过那一条，**不让整批失败** ——
        /// 同步是"尽力保全"，不是"全有或全无"：能救回来的卡组越多越好。
        /// </summary>
        public bool SyncDecks(AccountRecord rec, List<StoredDeck> incoming, long nowUnix,
            out List<StoredDeck> final, out int added, out int renamed,
            out LobbyErrorCode code, out string text)
        {
            final = null; added = 0; renamed = 0;
            code = LobbyErrorCode.None; text = null;

            if (rec == null) { code = LobbyErrorCode.NotLoggedIn; text = "尚未建立身份。"; return false; }
            rec.Decks ??= new List<StoredDeck>();

            int skipped = 0;
            int skippedInvalid = 0;
            if (incoming != null)
            {
                foreach (var item in incoming)
                {
                    if (item == null) { skipped++; continue; }

                    string name = NormalizeDeckName(item.Name);
                    if (!ValidateDeckName(name, out _)) { skippedInvalid++; continue; }
                    // 本地副本仍可使用，只有玩家显式保存才恢复已删除的同名云端卡组。
                    if (rec.DeletedDecks?.ContainsKey(name) == true) { skipped++; continue; }

                    string json = item.Json;
                    if (string.IsNullOrEmpty(json)) { skippedInvalid++; continue; }
                    int size = Encoding.UTF8.GetByteCount(json);
                    if (size > MaxDeckBytes) { skippedInvalid++; continue; }
                    if (WasDeletedUnderSuffix(rec, name, json)) { skipped++; continue; }

                    var existing = rec.FindDeck(name);
                    if (existing != null)
                    {
                        // 名字+内容都一致 ⇒ 已经同步过了
                        if (string.Equals(existing.Json, json, StringComparison.Ordinal)) { skipped++; continue; }

                        // 同名不同内容 ⇒ 找一个不冲突的名字
                        string candidate = FindFreeDeckName(rec, name, json, out bool sameContentExists);
                        if (candidate == null) { skipped++; continue; }
                        if (sameContentExists) { skipped++; continue; }   // 已有同内容的另一份，不重复建

                        if (rec.Decks.Count >= MaxDecks) { skipped++; continue; }
                        rec.Decks.Add(new StoredDeck
                        {
                            Name = candidate,
                            Json = json,
                            SizeBytes = size,
                            UpdatedAtUnix = nowUnix,
                        });
                        added++;
                        renamed++;
                        continue;
                    }

                    if (rec.Decks.Count >= MaxDecks) { skipped++; continue; }
                    rec.Decks.Add(new StoredDeck
                    {
                        Name = name,
                        Json = json,
                        SizeBytes = size,
                        UpdatedAtUnix = nowUnix,
                    });
                    added++;
                }
            }

            if (added > 0)
            {
                rec.UpdatedAtUnix = nowUnix;
                if (!_store.Save(rec))
                {
                    code = LobbyErrorCode.StorageUnavailable;
                    text = "同步失败：服务端存储暂时不可用，请稍后再试。";
                    return false;
                }
            }

            final = ListDecks(rec);
            Log($"[Account] 账号 {rec.AccountId} 卡组同步完成：新增 {added}（其中改名 {renamed}）"
                + $"，跳过 {skipped}，不合格 {skippedInvalid}，云端共 {rec.Decks.Count} 份");
            return true;
        }

        /// <summary>
        /// 为一个"同名但内容不同"的卡组找可用名字：`名字 (2)`、`名字 (3)`…
        /// 返回 null = 找不到（名字变长后不合法 / 试到头了）。
        /// `sameContentExists` 为 true 表示"这个候选名上已经存着一模一样的内容"，调用方应直接跳过。
        /// </summary>
        private string FindFreeDeckName(AccountRecord rec, string baseName, string json, out bool sameContentExists)
        {
            sameContentExists = false;
            int limit = MaxDecks + 2;
            for (int i = 2; i <= limit; i++)
            {
                string candidate = baseName + " (" + Script.IO.WebSafeText.Int(i) + ")";
                if (!ValidateDeckName(candidate, out _)) continue;
                if (rec.DeletedDecks?.ContainsKey(candidate) == true) continue;

                var other = rec.FindDeck(candidate);
                if (other == null) return candidate;
                if (string.Equals(other.Json, json, StringComparison.Ordinal))
                {
                    sameContentExists = true;
                    return null;
                }
            }
            return null;
        }

        /// <summary>保存/覆盖一份卡组（同名覆盖）。名字与内容都做校验与配额检查。</summary>
        public bool UpsertDeck(AccountRecord rec, string name, string json, long nowUnix,
            out LobbyErrorCode code, out string text)
        {
            code = LobbyErrorCode.None;
            text = null;

            if (rec == null) { code = LobbyErrorCode.NotLoggedIn; text = "尚未建立身份。"; return false; }

            string deckName = NormalizeDeckName(name);
            if (!ValidateDeckName(deckName, out text)) { code = LobbyErrorCode.DeckNameInvalid; return false; }
            if (string.IsNullOrEmpty(json)) { code = LobbyErrorCode.InvalidDeck; text = "卡组内容为空。"; return false; }

            int size = Encoding.UTF8.GetByteCount(json);
            if (size > MaxDeckBytes)
            {
                code = LobbyErrorCode.DeckTooLarge;
                text = $"卡组内容过大（{Script.IO.WebSafeText.Int(size)} 字节，上限 {Script.IO.WebSafeText.Int(MaxDeckBytes)}）。";
                return false;
            }

            rec.Decks ??= new List<StoredDeck>();
            var existing = rec.FindDeck(deckName);
            bool isNew = existing == null;
            if (isNew)
            {
                if (rec.Decks.Count >= MaxDecks)
                {
                    code = LobbyErrorCode.DeckQuotaExceeded;
                    text = $"云端卡组数量已达上限（{Script.IO.WebSafeText.Int(MaxDecks)} 份），请先删掉一些。";
                    return false;
                }
                existing = new StoredDeck { Name = deckName };
                rec.Decks.Add(existing);
            }

            var previous = (existing.Json, existing.SizeBytes, existing.UpdatedAtUnix, AccountUpdatedAt: rec.UpdatedAtUnix);
            string deletedHash = null;
            bool wasDeleted = rec.DeletedDecks?.TryGetValue(deckName, out deletedHash) == true;
            if (wasDeleted) rec.DeletedDecks.Remove(deckName);

            existing.Json = json;
            existing.SizeBytes = size;
            existing.UpdatedAtUnix = nowUnix;
            rec.UpdatedAtUnix = nowUnix;

            if (!_store.Save(rec))
            {
                if (isNew) rec.Decks.Remove(existing);
                else (existing.Json, existing.SizeBytes, existing.UpdatedAtUnix) =
                    (previous.Json, previous.SizeBytes, previous.UpdatedAtUnix);
                rec.UpdatedAtUnix = previous.AccountUpdatedAt;
                if (wasDeleted) rec.DeletedDecks[deckName] = deletedHash;
                code = LobbyErrorCode.StorageUnavailable;
                text = "保存失败：服务端存储暂时不可用，请稍后再试。";
                return false;
            }
            return true;
        }

        public bool DeleteDeck(AccountRecord rec, string name, long nowUnix)
            => DeleteDeck(rec, name, nowUnix, out _);

        /// <summary>删除和自动同步屏蔽记录一起落盘；写入失败时保持原卡组。</summary>
        public bool DeleteDeck(AccountRecord rec, string name, long nowUnix, out LobbyErrorCode code)
        {
            if (rec == null) { code = LobbyErrorCode.NotLoggedIn; return false; }
            string deckName = NormalizeDeckName(name);
            var existing = rec.FindDeck(deckName);
            if (existing == null) { code = LobbyErrorCode.DeckNotFound; return false; }

            int index = rec.Decks.IndexOf(existing);
            long previousUpdatedAt = rec.UpdatedAtUnix;
            rec.DeletedDecks ??= new Dictionary<string, string>(StringComparer.Ordinal);
            bool wasDeleted = rec.DeletedDecks.TryGetValue(deckName, out var previousHash);
            rec.DeletedDecks[deckName] = DeckFingerprint(existing.Json);
            rec.Decks.RemoveAt(index);
            rec.UpdatedAtUnix = nowUnix;
            if (_store.Save(rec)) { code = LobbyErrorCode.None; return true; }

            rec.Decks.Insert(index, existing);
            rec.UpdatedAtUnix = previousUpdatedAt;
            if (wasDeleted) rec.DeletedDecks[deckName] = previousHash;
            else rec.DeletedDecks.Remove(deckName);
            code = LobbyErrorCode.StorageUnavailable;
            return false;
        }

        private static bool WasDeletedUnderSuffix(AccountRecord rec, string name, string json)
        {
            if (rec.DeletedDecks == null || rec.DeletedDecks.Count == 0) return false;
            string prefix = name + " (";
            string hash = null;
            foreach (var entry in rec.DeletedDecks)
            {
                string key = entry.Key;
                if (!key.StartsWith(prefix, StringComparison.Ordinal) || !key.EndsWith(")", StringComparison.Ordinal)
                    || key.Length <= prefix.Length + 1) continue;
                bool numeric = true;
                for (int i = prefix.Length; i < key.Length - 1; i++)
                    if (key[i] < '0' || key[i] > '9') { numeric = false; break; }
                if (numeric && string.Equals(entry.Value, hash ??= DeckFingerprint(json), StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static string DeckFingerprint(string json)
            => ToHexLower(SHA256.HashData(Encoding.UTF8.GetBytes(json ?? "")));

        /// <summary>取单份卡组（对局中用：客户端只按名字要内容，不必每次拉全量）。</summary>
        public StoredDeck GetDeck(AccountRecord rec, string name)
            => rec?.FindDeck(NormalizeDeckName(name));

        // ====================================================================
        // 归一化 / 校验
        // ====================================================================

        /// <summary>
        /// 登录名归一化：去首尾空白 + **仅 ASCII** 大小写折叠。
        /// 不用 `ToLower()`/`ToLowerInvariant()`：Web 上它们走 ICU（本工程已有明确的红线），
        /// 而登录名只需要"英文不区分大小写"，ASCII 折叠完全够用，且行为在两端逐字一致。
        /// </summary>
        public static string NormalizeLoginName(string s)
            => Script.IO.WebSafeText.ToLowerAscii(Script.IO.WebSafeText.TrimAscii(s ?? ""));

        /// <summary>卡组名归一化：去首尾空白（**不做**大小写折叠 —— 中文卡组名很常见，折叠会让玩家困惑）。</summary>
        public static string NormalizeDeckName(string s)
            => Script.IO.WebSafeText.TrimAscii(s ?? "");

        /// <summary>
        /// 登录名校验。**口径（2026-11-13）：不限字符或文字** —— 中文、emoji、标点、空格（中间）都可以，
        /// 只禁两样：① 控制字符（换行/制表会破坏日志与界面排版）；
        /// ② 首尾空白（已在 <see cref="NormalizeLoginName"/> 里 trim，这里只兜住"全空白"）。
        ///
        /// 为什么可以放开：登录名**只做索引键**，不参与任何路径拼接（文件名用服务端生成的 `a-xxx`），
        /// 也不参与令牌负载（令牌里只有 accountId）。早期限制的 `/ \ |` 是为这两处加的，
        /// 现在都不需要了。
        /// </summary>
        public bool ValidateLoginName(string normalized, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(normalized)) { error = "登录名不能为空。"; return false; }
            int len = normalized.Length;
            if (len < LoginNameMinLen || len > LoginNameMaxLen)
            {
                error = $"登录名长度需在 {Script.IO.WebSafeText.Int(LoginNameMinLen)}–"
                      + $"{Script.IO.WebSafeText.Int(LoginNameMaxLen)} 个字符之间。";
                return false;
            }
            foreach (char c in normalized)
            {
                if (c < 0x20 || c == 0x7F)
                {
                    error = "登录名不能包含换行、制表等控制字符。";
                    return false;
                }
            }
            return true;
        }

        public bool ValidatePassword(string password, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(password)) { error = "密码不能为空。"; return false; }
            if (password.Length < PasswordMinLen)
            {
                error = $"密码至少 {Script.IO.WebSafeText.Int(PasswordMinLen)} 位。";
                return false;
            }
            if (password.Length > PasswordMaxLen)
            {
                error = $"密码不得超过 {Script.IO.WebSafeText.Int(PasswordMaxLen)} 位。";
                return false;
            }
            return true;
        }

        public bool ValidateDeckName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name)) { error = "卡组名不能为空。"; return false; }
            if (name.Length > 32) { error = "卡组名不得超过 32 个字符。"; return false; }
            foreach (char c in name)
            {
                if (c < 0x20 || c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' ||
                    c == '"' || c == '<' || c == '>' || c == '|')
                {
                    error = "卡组名不能包含 \\ / : * ? \" < > | 或控制字符。";
                    return false;
                }
            }
            return true;
        }

        /// <summary>设备密钥 → 索引键。空/过短的密钥视为"没有设备密钥"（返回 null）。</summary>
        public static string HashGuestKey(string guestKey)
        {
            if (string.IsNullOrEmpty(guestKey) || guestKey.Length < 16) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(guestKey);
            return ToHexLower(SHA256.HashData(bytes));
        }

        /// <summary>
        /// 手写小写十六进制。**不用** `Convert.ToHexString(...).ToLowerInvariant()`：
        /// `ToLower*` 在本工程是 Web 红线（wasm 上走 ICU），虽然这段只在服务端跑，
        /// 但守门测试按源码扫描，留一个例外就要解释一次，不如直接绕开。
        /// </summary>
        private static string ToHexLower(byte[] data)
        {
            const string digits = "0123456789abcdef";
            var sb = new StringBuilder(data.Length * 2);
            foreach (byte b in data)
            {
                sb.Append(digits[(b >> 4) & 0xF]);
                sb.Append(digits[b & 0xF]);
            }
            return sb.ToString();
        }

        // ====================================================================
        // 内部
        // ====================================================================

        /// <summary>
        /// 是否"纯游客号"：只有设备密钥，没有登录名/密码。
        /// 只有这种号可以被正式账号吞并（<see cref="AdoptGuest"/>）或被原地升级（登录即注册）。
        /// 已绑定的账号**永远**不满足这个条件 —— 那是在动别人的数据。
        /// </summary>
        private static bool IsPureGuest(AccountRecord rec)
            => rec != null && rec.IsGuest && !rec.HasPassword && string.IsNullOrEmpty(rec.LoginName);

        /// <summary>
        /// 把当前设备的游客号并入 <paramref name="target"/>（卡组按名字合并、目标已有同名则保留目标那份；
        /// 战绩相加；设备密钥转到目标上，于是这台机器下次直接进正式账号）。
        ///
        /// **只改内存，不删旧号**：返回"待删除的游客号 id"，由调用方在目标档案**写成功之后**再删。
        /// 顺序反了会在"写新档失败"的情况下把玩家的卡组真删掉 —— 这正是最不该出现的失败模式。
        /// </summary>
        private string AdoptGuest(AccountRecord target, AccountRecord guest)
        {
            if (target == null || guest == null) return null;
            if (string.Equals(target.AccountId, guest.AccountId, StringComparison.Ordinal)) return null;
            if (!IsPureGuest(guest)) return null;

            MergeInto(target, guest);
            if (!string.IsNullOrEmpty(guest.GuestKeyHash)) target.GuestKeyHash = guest.GuestKeyHash;
            Log($"[Account] 游客号 {guest.AccountId} 的数据并入账号 {target.AccountId}"
                + $"（合并后 {target.Decks.Count} 份卡组 / 战绩 {target.Wins}-{target.Losses}）");
            return guest.AccountId;
        }

        private AccountRecord NewRecord(bool isGuest, string guestKeyHash, string nickName, long nowUnix)
        {
            return new AccountRecord
            {
                Version = 1,
                AccountId = NewAccountId(),
                LoginName = null,
                NickName = string.IsNullOrEmpty(nickName) ? null : nickName,
                IsGuest = isGuest,
                GuestKeyHash = guestKeyHash,
                PasswordHash = null,
                CreatedAtUnix = nowUnix,
                UpdatedAtUnix = nowUnix,
                Decks = new List<StoredDeck>(),
            };
        }

        private static string NewAccountId()
            => "a-" + ToHexLower(RandomNumberGenerator.GetBytes(6));

        private void Touch(AccountRecord rec, string nickName, long nowUnix)
        {
            if (!string.IsNullOrEmpty(nickName) && !string.Equals(rec.NickName, nickName, StringComparison.Ordinal))
            {
                rec.NickName = nickName;
                rec.UpdatedAtUnix = nowUnix;
            }
        }

        private AccountResult BumpFailure(string name, long nowUnix, string text)
        {
            int count = _failures.TryGetValue(name, out var st) ? st.Count + 1 : 1;
            long until = 0;
            if (MaxLoginFailures > 0 && count >= MaxLoginFailures)
            {
                until = nowUnix + (LoginLockSeconds > 0 ? LoginLockSeconds : 300);
                count = 0;
                Log($"[Account] 登录名 {name} 连续失败达到 {MaxLoginFailures} 次，锁定到 {until}");
            }
            _failures[name] = (count, until);
            return AccountResult.Fail(LobbyErrorCode.AuthFailed, text);
        }

        /// <summary>把"旧游客号"的数据并入目标账号：卡组按名字合并（**目标已有同名的保留目标那份**），战绩相加。</summary>
        private static void MergeInto(AccountRecord target, AccountRecord old)
        {
            target.Decks ??= new List<StoredDeck>();
            old.Decks ??= new List<StoredDeck>();
            foreach (var d in old.Decks)
            {
                if (d == null) continue;
                if (target.FindDeck(d.Name) == null) target.Decks.Add(d);
            }
            Script.IO.SoloChallenge.Merge(ref target.ChallengeWins, old.ChallengeWins);
            target.Wins += old.Wins;
            target.Losses += old.Losses;
        }

        private void Log(string msg) => LogHook?.Invoke(msg);
    }

    /// <summary>账号业务的结果（成功携带档案与新令牌；失败携带可直接展示给玩家的文案）。</summary>
    public sealed class AccountResult
    {
        public bool Ok;
        public LobbyErrorCode Code;
        public string Text;
        public AccountRecord Record;
        public string Token;

        public static AccountResult Success(AccountRecord rec, string token)
            => new AccountResult { Ok = true, Record = rec, Token = token, Code = LobbyErrorCode.None };

        public static AccountResult Fail(LobbyErrorCode code, string text)
            => new AccountResult { Ok = false, Code = code, Text = text };
    }
}
