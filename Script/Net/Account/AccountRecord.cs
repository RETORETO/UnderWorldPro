using System.Collections.Generic;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A3】**一个玩家账号的完整档案**（落盘单元 = 一个文件）。
    ///
    /// 为什么"一个账号一个文件"而不是一张大表：
    ///  · 单账号写入只动自己的文件 —— 一次写坏不可能殃及别人（大表最怕的就是"一个 bug 写坏整库"）；
    ///  · 原子写（写临时文件 + rename）保证"要么旧内容、要么新内容"，崩溃不会留下半个文件；
    ///  · 备份 = 复制目录；排障 = 直接打开那个文件看（服务器上没有 sqlite3 也能救）；
    ///  · 规模：几十~几千玩家，启动时全量载入索引也只是毫秒级。
    /// 代价：没有跨账号事务 —— 但本业务没有任何跨账号的原子操作（注册/登录/存卡组都只涉及一个账号）。
    ///
    /// 字段全部 public：`System.Text.Json` 用 `IncludeFields` 序列化（与 `LobbySerializer` 同风格）。
    /// </summary>
    public class AccountRecord
    {
        /// <summary>档案格式版本（升格式时用；读到更高版本应拒绝加载而不是硬读）。</summary>
        public int Version = 1;

        /// <summary>内部账号 id（`a-` + 12 位十六进制）。**永不变**，令牌里存的就是它。</summary>
        public string AccountId;

        /// <summary>登录名（**昵称归一化后**的唯一名；游客为 null）。改名不在此字段做，避免动主键。</summary>
        public string LoginName;

        /// <summary>玩家最近使用的昵称（`主体#后缀` 形式，与大厅 `Nickname` 口径一致）。仅展示用。</summary>
        public string NickName;

        /// <summary>是否游客（true = 只有设备密钥，没有密码；绑定后转 false）。</summary>
        public bool IsGuest = true;

        /// <summary>`SHA-256(设备密钥)` 的十六进制（64 字符）。**不存设备密钥明文**：库泄露也伪造不了身份。</summary>
        public string GuestKeyHash;

        /// <summary>密码哈希（`PasswordHasher` 格式）；游客为 null。</summary>
        public string PasswordHash;

        public long CreatedAtUnix;
        public long UpdatedAtUnix;

        /// <summary>云端卡组（登录后以服务端为准；未登录不落库）。</summary>
        public List<StoredDeck> Decks = new List<StoredDeck>();

        /// <summary>已删除的云端名称与内容指纹；阻止其他设备的旧本地副本自动上传。</summary>
        public Dictionary<string, string> DeletedDecks;

        /// <summary>战绩（对局结算时累加；重启不丢）。</summary>
        public int Wins;
        public int Losses;
        public System.Collections.Generic.Dictionary<string, int> ChallengeWins;

        /// <summary>该账号是否已经"可找回/可跨设备"（绑了密码）。</summary>
        public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);

        public StoredDeck FindDeck(string name)
        {
            if (string.IsNullOrEmpty(name) || Decks == null) return null;
            foreach (var d in Decks)
                if (d != null && string.Equals(d.Name, name, System.StringComparison.Ordinal)) return d;
            return null;
        }
    }

    /// <summary>云端一份卡组：名字即主键（保存同名 = 覆盖），内容是 `DeckList` 的原始 JSON。</summary>
    public class StoredDeck
    {
        public string Name;
        public string Json;
        public long UpdatedAtUnix;

        /// <summary>内容长度（字节，按 UTF-8 计）。下发时用来估算，也用于配额校验。</summary>
        public int SizeBytes;
    }
}
