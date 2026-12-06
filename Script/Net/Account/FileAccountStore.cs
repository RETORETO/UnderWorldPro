using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A6】**文件存储实现**：`&lt;dataDir&gt;/accounts/&lt;accountId&gt;.json`，一个账号一个文件。
    ///
    /// 三条硬保证（这就是"频繁重启也不丢"的技术底座）：
    ///  1. **原子写**：先写 `xxx.json.tmp` 并 `Flush(flushToDisk:true)`，再 `File.Move(overwrite:true)`。
    ///     rename 在 POSIX 上是原子的 ⇒ 进程被 kill / 机器掉电，磁盘上**只可能**是"完整旧版本"或"完整新版本"，
    ///     不会出现半个 JSON（这是"直接往原文件写"永远做不到的）。
    ///  2. **即时落盘**：每次业务动作保存一次，不攒批 ⇒ 最多丢"当前这一个操作"。
    ///  3. **索引可从文件重建**：登录名/设备密钥的索引只存在内存，启动时扫目录重建。
    ///     索引不需要单独持久化 —— 少一个文件就少一种不一致。
    ///
    /// 容错：单个档案损坏**不影响启动**（跳过并记日志）；不会因为某个玩家的坏文件让全服打不开。
    /// 安全：`accountId` 必须匹配 `[a-z0-9-]`（防路径穿越，见 <see cref="IsSafeId"/>）。
    /// </summary>
    public sealed class FileAccountStore : IAccountStore
    {
        private const string AccountsSubDir = "accounts";
        private const int CurrentVersion = 1;

        private readonly string _dir;
        private readonly Dictionary<string, string> _byName = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _byGuest = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _known = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>日志钩子（默认 Console；Godot 侧替换为 GD.Print）。</summary>
        public Action<string> LogHook { get; set; }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            IncludeFields = true,
            // 档案是给人看/手工救的，键名保持 PascalCase 与字段名一致，别做命名策略转换
        };

        public FileAccountStore(string dataDir)
        {
            if (string.IsNullOrEmpty(dataDir)) throw new ArgumentException("数据目录不能为空", nameof(dataDir));
            _dir = Path.Combine(dataDir, AccountsSubDir);
            Directory.CreateDirectory(_dir);
            RebuildIndex();
        }

        /// <summary>账号文件所在目录（日志/运维用）。</summary>
        public string AccountsDir => _dir;

        public int Count => _known.Count;

        // ==================== 读 ====================

        public AccountRecord Load(string accountId)
        {
            if (!IsSafeId(accountId)) return null;
            string path = PathOf(accountId);
            if (!File.Exists(path)) return null;

            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrEmpty(text)) return null;
                var rec = JsonSerializer.Deserialize<AccountRecord>(text, JsonOptions);
                if (rec == null) return null;
                if (rec.Version > CurrentVersion)
                {
                    Log($"[AccountStore] 账号 {accountId} 的档案版本 {rec.Version} 高于本程序支持的 {CurrentVersion}，拒绝加载");
                    return null;
                }
                if (string.IsNullOrEmpty(rec.AccountId)) rec.AccountId = accountId;   // 手工编辑过的文件兜底
                if (rec.Decks == null) rec.Decks = new List<StoredDeck>();
                return rec;
            }
            catch (Exception ex)
            {
                Log($"[AccountStore] 读取账号 {accountId} 失败（跳过该档案，不影响其它玩家）：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        // ==================== 写 ====================

        public bool Save(AccountRecord record)
        {
            if (record == null || !IsSafeId(record.AccountId)) return false;

            string path = PathOf(record.AccountId);
            string tmp = path + ".tmp";
            try
            {
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);

                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    // 关键：真正刷到设备，不只刷到页缓存。写入量极小，这点代价换"掉电不丢"。
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tmp, path, overwrite: true);   // POSIX rename = 原子替换

                _known.Add(record.AccountId);
                // 🔴 索引必须"以本次落盘的内容为准"：`GuestKeyHash` / `LoginName` 都是**可变**的
                //   （退出登录会摘掉设备密钥、换绑会把密钥挂到别的账号上）。
                //   旧实现只会往里加、从不摘除 ⇒ 退出登录后 `_byGuest` 仍指向那个正式账号，
                //   `FindByGuestKeyHash` 一查就把它查回来 ⇒ 玩家"退了还是登录态"（线上报障的根因之一）。
                SyncIndexKey(_byName, record.AccountId, record.LoginName);
                SyncIndexKey(_byGuest, record.AccountId, record.GuestKeyHash);
                return true;
            }
            catch (Exception ex)
            {
                Log($"[AccountStore] 写入账号 {record.AccountId} 失败：{ex.GetType().Name}: {ex.Message}");
                TryDelete(tmp);
                return false;
            }
        }

        // ==================== 索引 ====================

        /// <summary>
        /// 档案文件是否真的还在。`Load` 返回 null 有两种原因，上层必须能区分：
        /// 文件没了（索引陈了 ⇒ 可以按新号重新注册）vs 文件在但读不出/版本过高（不能当新号）。
        /// </summary>
        public bool Exists(string accountId) => IsSafeId(accountId) && File.Exists(PathOf(accountId));

        public string FindByLoginName(string normalizedLoginName)
            => string.IsNullOrEmpty(normalizedLoginName) ? null
               : (_byName.TryGetValue(normalizedLoginName, out var id) ? id : null);

        public string FindByGuestKeyHash(string guestKeyHash)
            => string.IsNullOrEmpty(guestKeyHash) ? null
               : (_byGuest.TryGetValue(guestKeyHash, out var id) ? id : null);

        /// <summary>
        /// 把"指向 <paramref name="accountId"/> 的索引项"校正成只有 <paramref name="keepKey"/> 一个：
        /// 摘掉本账号的旧键（改名 / 退出登录解除设备密钥），再登记当前键。
        /// 别的账号的键一概不碰 —— 索引是全局的，顺手清理会误伤。
        /// </summary>
        private void SyncIndexKey(Dictionary<string, string> index, string accountId, string keepKey)
        {
            List<string> stale = null;
            foreach (var kv in index)
            {
                if (!string.Equals(kv.Value, accountId, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(keepKey) && string.Equals(kv.Key, keepKey, StringComparison.Ordinal)) continue;
                (stale ??= new List<string>()).Add(kv.Key);
            }
            if (stale != null) foreach (string k in stale) index.Remove(k);
            if (!string.IsNullOrEmpty(keepKey)) index[keepKey] = accountId;
        }

        public bool Delete(string accountId)
        {
            if (!IsSafeId(accountId)) return false;
            string path = PathOf(accountId);
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Log($"[AccountStore] 删除账号 {accountId} 失败：{ex.GetType().Name}: {ex.Message}");
                return false;
            }

            // 索引里可能有别的账号也满足这两个键（理论不会，但手上留一手：只删"确实指向它"的条目）
            foreach (var kv in new List<KeyValuePair<string, string>>(_byName))
                if (string.Equals(kv.Value, accountId, StringComparison.Ordinal)) _byName.Remove(kv.Key);
            foreach (var kv in new List<KeyValuePair<string, string>>(_byGuest))
                if (string.Equals(kv.Value, accountId, StringComparison.Ordinal)) _byGuest.Remove(kv.Key);

            _known.Remove(accountId);
            return true;
        }

        /// <summary>
        /// 启动时扫描目录重建索引。只读文件名 + 各档案的两个索引字段，不把全部内容留在内存。
        /// 坏文件跳过（留给人工处理），不让启动失败。
        /// </summary>
        private void RebuildIndex()
        {
            int ok = 0, bad = 0;
            try
            {
                foreach (string path in Directory.EnumerateFiles(_dir, "*.json"))
                {
                    string id = Path.GetFileNameWithoutExtension(path);
                    if (!IsSafeId(id)) continue;
                    var rec = Load(id);
                    if (rec == null) { bad++; continue; }
                    _known.Add(id);
                    if (!string.IsNullOrEmpty(rec.LoginName)) _byName[rec.LoginName] = id;
                    if (!string.IsNullOrEmpty(rec.GuestKeyHash)) _byGuest[rec.GuestKeyHash] = id;
                    ok++;
                }
            }
            catch (Exception ex)
            {
                Log($"[AccountStore] 扫描账号目录失败：{ex.GetType().Name}: {ex.Message}");
            }
            Log($"[AccountStore] 账号目录已就绪：{_dir}（可用 {ok} 个，损坏跳过 {bad} 个）");
        }

        // ==================== 工具 ====================

        private string PathOf(string accountId) => Path.Combine(_dir, accountId + ".json");

        /// <summary>
        /// 账号 id 白名单：小写字母/数字/连字符，长度 1–48。
        /// **必须校验**：`Load` 的入参来自令牌，而令牌虽然验过签，仍不该把"字符串能否当文件名"这件事交给运气
        /// （`../` 之类会让读写跑到数据目录之外）。
        /// </summary>
        public static bool IsSafeId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 48) return false;
            foreach (char c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { /* 清理失败无害 */ }
        }

        private void Log(string msg) => LogHook?.Invoke(msg);
    }
}
