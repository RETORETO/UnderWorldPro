using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Net.Account;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.IO
{
    // SoloChallenge 的客户端半边：本地存档、难度解锁、账号同步。
    // 本文件不在服务端发布白名单内（服务端只需 Merge，见 Script/IO/SoloChallenge.cs）。
    internal static partial class SoloChallenge
    {
        internal sealed partial record Rival
        {
            internal int Cleared => Wins.GetValueOrDefault(Id);
            internal bool CanPlay(int tier) => tier >= 0 && tier < 3 && tier <= Cleared;
        }

        internal static readonly string[] Tiers = { "简单", "普通", "困难" };
        private const string FilePath = "user://solo_challenge.cfg";
        private static ConfigFile Local;
        private static Dictionary<string, int> Wins = new();
        private static string _section;
        internal static bool Pending { get; private set; }
        internal static event Action Changed;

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
