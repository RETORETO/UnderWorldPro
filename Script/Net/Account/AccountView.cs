using System.Collections.Generic;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A8】**下发给客户端的账号视图**（不含任何敏感字段）。
    ///
    /// 为什么不直接下发 `AccountRecord`：那里面有密码哈希与设备密钥哈希。
    /// 下发类型必须"从白名单构造"（<see cref="From"/>），这样以后给档案加字段也不会意外泄露 ——
    /// 直接序列化内部记录是这类系统最常见的翻车点。
    /// </summary>
    public class AccountView
    {
        public string AccountId;
        /// <summary>登录名；null/空表示"还没绑定密码"（纯游客）。</summary>
        public string LoginName;
        public string NickName;
        public bool IsGuest;
        public bool HasPassword;
        public int Wins;
        public int Losses;
        public System.Collections.Generic.Dictionary<string, int> ChallengeWins;

        public static AccountView From(AccountRecord rec)
        {
            if (rec == null) return null;
            return new AccountView
            {
                AccountId = rec.AccountId,
                LoginName = rec.LoginName,
                NickName = rec.NickName,
                IsGuest = rec.IsGuest,
                HasPassword = rec.HasPassword,
                Wins = rec.Wins,
                Losses = rec.Losses,
                ChallengeWins = rec.ChallengeWins,
            };
        }
    }

    /// <summary>云端一份卡组的视图（列表/保存应答都用它；`Json` 在只列表时可省略）。</summary>
    public class DeckEntryView
    {
        public string Name;
        public string Json;
        public long UpdatedAtUnix;
        public int SizeBytes;

        public static DeckEntryView From(StoredDeck d, bool withJson)
        {
            if (d == null) return null;
            return new DeckEntryView
            {
                Name = d.Name,
                Json = withJson ? d.Json : null,
                UpdatedAtUnix = d.UpdatedAtUnix,
                SizeBytes = d.SizeBytes,
            };
        }

        public static List<DeckEntryView> FromAll(List<StoredDeck> decks, bool withJson)
        {
            var list = new List<DeckEntryView>();
            if (decks == null) return list;
            foreach (var d in decks)
            {
                var v = From(d, withJson);
                if (v != null) list.Add(v);
            }
            return list;
        }
    }
}
