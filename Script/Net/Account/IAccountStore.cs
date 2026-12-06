using System;
using System.Collections.Generic;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A4】**账号存储抽象**。
    ///
    /// 存在的理由不是"以后可能要换数据库"这种空话，而是三件具体事：
    ///  1. 测试要能在**内存**里跑完整业务流程（不碰磁盘、不依赖临时目录权限）；
    ///  2. 服务端若哪天要接 SQLite/远端库，上层 `AccountService` 一行不改；
    ///  3. Web 客户端会一起编译这些代码（不调用），抽象能让"客户端不含任何写盘路径"这件事变得显然。
    ///
    /// 实现契约（实现方必须保证）：
    ///  · `Save` **成功返回才代表落盘完成**（原子写：临时文件 + rename）；失败必须返回 false，不许吞掉；
    ///  · `Save` 之后立刻 `Load` 到的必须是新内容（顺序一致）；
    ///  · 索引（登录名 / 设备密钥哈希）在 `Save` 里同步更新，保证同一进程内立即可查。
    /// </summary>
    public interface IAccountStore
    {
        /// <summary>按内部 id 取档案；不存在返回 null。</summary>
        AccountRecord Load(string accountId);

        /// <summary>写入档案（不存在则创建）。返回是否成功落盘。</summary>
        bool Save(AccountRecord record);

        /// <summary>按登录名找账号 id（找不到返回 null）。登录名由调用方先做归一化。</summary>
        string FindByLoginName(string normalizedLoginName);

        /// <summary>按设备密钥哈希找账号 id（找不到返回 null）。</summary>
        string FindByGuestKeyHash(string guestKeyHash);

        /// <summary>
        /// 删除一个账号档案（用于"游客号被正式账号吞并后作废"）。
        /// 删除必须同时清索引，否则同名/同设备还会指向一个已经不存在的 id。
        /// **档案已经不在时也必须把它留下的索引项清掉**（索引可以是陈的：管理员在服务运行期间删过文件）。
        /// </summary>
        bool Delete(string accountId);

        /// <summary>
        /// 该 id 的档案是否**真的还在**。
        /// 用来区分 `Load` 返回 null 的两种情形：文件没了（索引陈了，可以按新号注册）
        /// vs 文件在但读不出来/版本过高（不能当新号，否则会覆盖救助点）。
        /// </summary>
        bool Exists(string accountId);

        /// <summary>已存在的账号数量（运维/日志用）。</summary>
        int Count { get; }
    }

    /// <summary>
    /// 【账号 · A5】内存实现：**测试专用**（服务端运行一律用文件实现）。
    /// 语义与文件实现保持一致（索引同步更新、Save 后 Load 得到同一实例）。
    /// </summary>
    public sealed class InMemoryAccountStore : IAccountStore
    {
        private readonly Dictionary<string, AccountRecord> _byId = new Dictionary<string, AccountRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _byName = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _byGuest = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>让测试能模拟"磁盘写失败"（验证上层必须把失败告诉玩家，而不是假装成功）。</summary>
        public bool FailNextSave { get; set; }

        public int Count => _byId.Count;

        public AccountRecord Load(string accountId)
            => string.IsNullOrEmpty(accountId) ? null
               : (_byId.TryGetValue(accountId, out var r) ? r : null);

        public bool Save(AccountRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.AccountId)) return false;
            if (FailNextSave) { FailNextSave = false; return false; }

            _byId[record.AccountId] = record;
            // 与 `FileAccountStore` 同一条纪律：键是可变的，落盘时必须以**本次内容**为准，
            // 否则"退出登录摘掉 GuestKeyHash"之后索引还指向它（测试就会假绿）。
            SyncIndexKey(_byName, record.AccountId, record.LoginName);
            SyncIndexKey(_byGuest, record.AccountId, record.GuestKeyHash);
            return true;
        }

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

        public string FindByLoginName(string normalizedLoginName)
            => string.IsNullOrEmpty(normalizedLoginName) ? null
               : (_byName.TryGetValue(normalizedLoginName, out var id) ? id : null);

        public string FindByGuestKeyHash(string guestKeyHash)
            => string.IsNullOrEmpty(guestKeyHash) ? null
               : (_byGuest.TryGetValue(guestKeyHash, out var id) ? id : null);

        public bool Delete(string accountId)
        {
            if (string.IsNullOrEmpty(accountId)) return false;

            // 与文件实现同一条纪律：**不管档案还在不在，都清掉"指向它的索引"**。
            // 早期写法在档案已不存在时直接 return false，索引就永久陈在那里：
            // 那个登录名从此既登不上（Load 取不到）又注册不了（"已存在"分支直接否掉）。
            foreach (var kv in new List<KeyValuePair<string, string>>(_byName))
                if (string.Equals(kv.Value, accountId, StringComparison.Ordinal)) _byName.Remove(kv.Key);
            foreach (var kv in new List<KeyValuePair<string, string>>(_byGuest))
                if (string.Equals(kv.Value, accountId, StringComparison.Ordinal)) _byGuest.Remove(kv.Key);

            return _byId.Remove(accountId);
        }

        public bool Exists(string accountId)
            => !string.IsNullOrEmpty(accountId) && _byId.ContainsKey(accountId);
    }
}
