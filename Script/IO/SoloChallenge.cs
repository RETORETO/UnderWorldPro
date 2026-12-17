using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Net.Account;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.IO
{
    internal static class SoloChallenge
    {
        internal sealed record Rival(string Id, string Name, string Art)
        {
            internal BotDeckCatalog.Profile Deck => BotDeckCatalog.Profiles.First(p => p.Id == Id);
            internal int Cleared => Wins.GetValueOrDefault(Id);
            internal bool CanPlay(int tier) => tier >= 0 && tier < 3 && tier <= Cleared;
        }

        internal static readonly Rival[] Rivals =
        {
            new("red-black-bell", "钟鸣 BOT", "JC/JC045_zhongbaijisi"),
            new("white-anglican", "圣公会 BOT", "XQ/XQ031_molandazhujiao"),
            new("yellow-white-spells", "黄白法术 BOT", "XG/XG001_yinyaotanqiuzhe"),
            new("green-black-renown", "黑绿威名 BOT", "BH/BH007_quanjishou"),
        };

        internal static readonly string[] Tiers = { "简单", "普通", "困难" };
        private const string FilePath = "user://solo_challenge.cfg";
        private static ConfigFile Local;
        private static Dictionary<string, int> Wins = new();
        private static string _section;
        internal static bool Pending { get; private set; }
        internal static event Action Changed;

        // 每套卡组独立记录已通过的最高难度，0 未通关，1 简单，2 普通，3 困难。
        internal static bool Merge(ref Dictionary<string, int> target, Dictionary<string, int> incoming)
        {
            if (incoming == null) return false;
            bool changed = false;
            foreach (var bot in Rivals)
            {
                int n = incoming.GetValueOrDefault(bot.Id);
                if (n < 1 || n > 3 || n <= (target?.GetValueOrDefault(bot.Id) ?? 0)) continue;
                target ??= new();
                target[bot.Id] = n;
                changed = true;
            }
            return changed;
        }

        internal static void Load()
        {
            OnlineClientPrefs.EnsureLoaded();
            string section = OnlineClientPrefs.AccountBound
                ? "user_" + OnlineClientPrefs.LoginName.ToLowerInvariant().Sha256Text() : "guest";
            if (section == _section) return;
            if (Local == null)
            {
                Local = new ConfigFile();
                Local.Load(FilePath);
            }
            _section = section;
            Wins = new();
            Pending = Local.GetValue(section, "pending", false).AsBool();
            foreach (var bot in Rivals)
            {
                int n = Local.GetValue(section, bot.Id, 0).AsInt32();
                if (section != "guest" && Local.HasSectionKey("guest", bot.Id))
                {
                    n = Math.Max(n, Local.GetValue("guest", bot.Id).AsInt32());
                    // 游客进度仅在首次转入正式账号时合并。
                    Pending = true;
                }
                if (n is > 0 and <= 3) Wins[bot.Id] = n;
            }
            if (section != "guest" && Local.HasSection("guest"))
            {
                Local.EraseSection("guest");
                Save();
            }
            Changed?.Invoke();
        }

        private static void Save()
        {
            foreach (var pair in Wins) Local.SetValue(_section, pair.Key, pair.Value);
            Local.SetValue(_section, "pending", Pending);
            if (Local.Save(FilePath) != Error.Ok) GD.PushWarning("单人挑战进度写入失败");
        }

        internal static void Finish(Rival bot, BotDifficulty difficulty, int winner)
        {
            int tier = (int)difficulty;
            if (winner != 1 || !bot.CanPlay(tier) || tier != bot.Cleared) return;
            Wins[bot.Id] = tier + 1;
            Pending = true;
            Save();
            Changed?.Invoke();
        }

        internal static void Receive(ClientSession session, AccountView account)
        {
            Load();
            bool updated = Merge(ref Wins, account.ChallengeWins);
            bool upload = Wins.Any(p => p.Value > (account.ChallengeWins?.GetValueOrDefault(p.Key) ?? 0));
            if (updated || Pending != upload)
            {
                Pending = upload;
                Save();
            }
            if (updated) Changed?.Invoke();
            if (upload) Sync(session);
        }

        internal static void Sync(ClientSession session)
        {
            if (session?.ChallengeOwner == null) return;
            session.Send(new LobbyRequest { Kind = LobbyRequestKind.SyncChallenge,
                ChallengeOwner = session.ChallengeOwner, ChallengeWins = Wins });
        }
    }
}
